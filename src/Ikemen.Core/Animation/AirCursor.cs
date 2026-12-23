using System.Numerics;
using System.Text.Json.Serialization;

namespace Ikemen.Core.Animation;

/// <summary>Element indices are zero-based, as in the Go observation trace.</summary>
public readonly record struct AirFrameSample(int ElementIndex, int ElementTime, int Time,
    int AnimTime, bool LoopEnd, AirElement? Element)
{
    internal AirElement? InterpolationTarget { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpriteNumber? SpriteRemap { get; init; }

    /// <summary>Returns the drawn element with the sprite selection applied to its authored pose.</summary>
    public AirElement? GetSpriteElement() => Element is { } element && SpriteRemap is { } sprite
        ? element with { Group = sprite.Group, Number = sprite.Number } : Element;

    /// <summary>Resolves the AIR drawing pose for this sample without advancing the animation or its collision boxes.</summary>
    public AirVisualPose GetVisualPose()
    {
        if (Element is not { } current) return new(Vector2.Zero, AirDisplay.Default);
        var offset = new Vector2(current.OffsetX, current.OffsetY);
        var display = current.Display;
        if (InterpolationTarget is not { } next) return new(offset, display);

        float progress = (float)ElementTime / current.Duration;
        var interpolation = next.InterpolateInto;
        if (interpolation.HasFlag(AirInterpolation.Offset))
            offset += (new Vector2(next.OffsetX, next.OffsetY) - offset) * progress;
        if (interpolation.HasFlag(AirInterpolation.Scale))
            display = display with { Scale = display.Scale + (next.Display.Scale - display.Scale) * progress };
        if (interpolation.HasFlag(AirInterpolation.Angle))
            display = display with { Angle = display.Angle + (next.Display.Angle - display.Angle) * progress };
        if (interpolation.HasFlag(AirInterpolation.Blend) && display.Blend != AirBlend.Opaque)
            display = display with
            {
                SourceAlpha = InterpolateAlpha(display.SourceAlpha, next.Display.SourceAlpha),
                DestinationAlpha = InterpolateAlpha(display.DestinationAlpha, next.Display.DestinationAlpha)
            };
        return new(offset, display);

        int InterpolateAlpha(int start, int end) => (int)(start + (end - start) * progress);
    }
}

public readonly record struct AirVisualPose(Vector2 Offset, AirDisplay Display);

// Ikemen GO anim.go: Animation.UpdateSprite, animSeek and Action. Each fighter
// owns its cursor. Definitions and local collision rectangles can be shared.
public sealed class AirCursor
{
    private readonly AirAction action;
    private int index;
    private int elementTime;
    private int time;
    private bool loopEnd;

    public AirFrameSample State => new(index, elementTime, time, time - action.TotalTime,
        loopEnd, action.Elements.Count == 0 ? null : action.Elements[index]);
    public AirFrameSample Presented { get; private set; }

    internal int TotalTime => action.TotalTime;

    internal int PlaybackLength
    {
        get
        {
            int length = 0;
            foreach (var element in action.Elements)
                length += element.Duration == -1 ? 1 : System.Math.Max(0, element.Duration);
            return length;
        }
    }

    internal AirCursor(AirAction action)
    {
        this.action = action;
        Presented = State;
    }

    internal AirCursor Copy() => (AirCursor)MemberwiseClone();

    internal int? ElementTime(int element)
    {
        if (element <= 0 || element > action.Elements.Count) return null;
        return time - ElementStart(element - 1);
    }

    internal int? ElementNumber(int offset)
    {
        if (offset < -time) return null;
        int count = action.Elements.Count;
        if (count == 0) return 0;
        int remaining = unchecked(offset + elementTime);
        if (offset <= 0) return RewindElementNumber(remaining);

        int element = index;
        int lastLoopRemaining = 0;
        while (true)
        {
            int duration = action.Elements[element].Duration;
            remaining = unchecked(remaining - System.Math.Max(0, duration));
            if (remaining < 0 || element == count - 1 && duration == -1) return element + 1;
            element++;
            if (element < count) continue;
            if (remaining == lastLoopRemaining) return count;
            lastLoopRemaining = remaining;
            element = action.LoopStart;
        }
    }

    private int RewindElementNumber(int remaining)
    {
        int element = index;
        int last = action.Elements.Count - 1;
        int lastLoopRemaining = 0;
        while (remaining < 0)
        {
            element--;
            if (element < 0 || index >= action.LoopStart && element < action.LoopStart)
            {
                if (remaining == lastLoopRemaining) return last + 1;
                lastLoopRemaining = remaining;
                element = last;
                if (action.Elements[element].Duration == -1) return element + 1;
            }
            remaining = unchecked(remaining + System.Math.Max(0, action.Elements[element].Duration));
        }
        return element + 1;
    }

    private int ElementStart(int elementIndex)
    {
        int start = 0;
        for (int i = 0; i < elementIndex; i++)
            start += System.Math.Max(0, action.Elements[i].Duration);
        return start;
    }

    // Explod.setAnimElem stores the validated request separately from the ticking
    // cursor. An invalid element falls back to 1 *before* testing its elapsed time.
    internal void SetExplodElement(ref int element, ref int elapsed)
    {
        if (action.Elements.Count == 0) return;
        if (element < 1 || element > action.Elements.Count) element = 1;
        int duration = action.Elements[element - 1].Duration;
        if (elapsed < 0 || duration != -1 && elapsed >= duration) elapsed = 0;
        SetElement(element, elapsed);
    }

    // ChangeAnim selects the displayed element immediately, before the normal AIR tick.
    internal void SetElement(int element, int elapsed)
    {
        if (action.Elements.Count == 0) return;
        bool validElement = element >= 1 && element <= action.Elements.Count;
        index = validElement ? element - 1 : 0;
        int duration = action.Elements[index].Duration;
        elementTime = validElement && elapsed > 0 && (duration == -1 || elapsed < duration) ? elapsed : 0;
        loopEnd = false;
        PrepareDisplay();
        time = ElementStart(index) + elementTime;
        CapturePresentation();
    }

    /// <summary>Advance one normal active character tick after state evaluation.</summary>
    public void Advance()
    {
        if (action.Elements.Count == 0) return;
        RefreshPresentation();
        if (action.Elements[index].Duration <= 0) NextElement();
        if (index < action.Elements.Count)
        {
            elementTime++;
            if (elementTime >= action.Elements[index].Duration)
                NextElement();
        }
        if (index >= action.Elements.Count) index = action.LoopStart;

        if (action.TotalTime != -1 && time >= action.TotalTime)
            time = action.TotalTime - action.LoopTime;
        time++;
        if (action.TotalTime != -1 && time >= action.TotalTime)
            loopEnd = true;
    }

    internal void RefreshPresentation()
    {
        PrepareDisplay();
        CapturePresentation();
    }

    private void CapturePresentation()
    {
        var sample = State;
        // AIR interpolation targets the next authored element, including LoopStart at the end.
        if (elementTime > 0 && sample.Element is { Duration: > 0 })
        {
            int nextIndex = index + 1 < action.Elements.Count ? index + 1 : action.LoopStart;
            var next = action.Elements[nextIndex];
            if (next.InterpolateInto != AirInterpolation.None) sample = sample with { InterpolationTarget = next };
        }
        Presented = sample;
    }

    internal AirFrameSample PreviewPresentation()
    {
        int displayIndex = index, displayTime = elementTime;
        PrepareDisplay(ref displayIndex, ref displayTime);
        return State with
        {
            ElementIndex = displayIndex,
            ElementTime = displayTime,
            Element = action.Elements.Count == 0 ? null : action.Elements[displayIndex]
        };
    }

    private void PrepareDisplay() => PrepareDisplay(ref index, ref elementTime);

    private void PrepareDisplay(ref int index, ref int elementTime)
    {
        if (action.TotalTime <= 0) return;
        if (time >= action.TotalTime)
        {
            elementTime = 0;
            index = action.LoopStart;
        }
        // animSeek skips zero/negative elements but can end on a final -1 or the last empty frame.
        while (index < action.Elements.Count - 1 && action.Elements[index].Duration <= 0)
            index++;
        if (action.PreLoopTime < 0 && time >= action.TotalTime + action.PreLoopTime &&
            time >= action.TotalTime - action.LoopTime &&
            (time == action.TotalTime + action.PreLoopTime || time == action.TotalTime - action.LoopTime))
        {
            elementTime = 0;
            index = 0;
        }
    }

    private void NextElement()
    {
        if (action.TotalTime == -1 && index == action.Elements.Count - 1) return;
        elementTime = 0;
        do { index++; }
        while (index < action.Elements.Count &&
               !(action.TotalTime == -1 && index == action.Elements.Count - 1) &&
               action.Elements[index].Duration <= 0);
    }
}
