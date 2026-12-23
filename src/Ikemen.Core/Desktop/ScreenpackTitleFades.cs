// Title Info fade definitions and color fade timing from Ikemen GO v1.0.0 src/{rect,script}.go.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Numerics;

namespace Ikemen.Core;

public readonly record struct ScreenpackFadeStyle(int Time, byte Red, byte Green, byte Blue, int Animation,
    ScreenpackSoundCue Sound)
{
    public Vector2 AnimationLocalSize { get; init; }
}

/// <summary>The effective Title Info fades, including the embedded motif defaults.</summary>
public sealed record ScreenpackTitleFades(ScreenpackFadeStyle Enter, ScreenpackFadeStyle Leave)
{
    public static ScreenpackTitleFades Load(DesktopStartupPlan startup) => Load(startup, "Title Info");

    public static ScreenpackTitleFades Load(DesktopStartupPlan startup, string sectionName) =>
        Load(startup, sectionName, sectionName == "VS Screen" ? 15 : 10);

    internal static ScreenpackTitleFades Load(DesktopStartupPlan startup, string sectionName, int defaultTime) =>
        Load(startup.Motif, startup.Language, sectionName, defaultTime);

    internal static ScreenpackTitleFades Load(DesktopConfiguration motif, string language, string sectionName, int defaultTime)
    {
        var section = new ScreenpackMenuStyle.Settings(null, motif, sectionName, language);
        return new(Read("fadein"), Read("fadeout"));

        ScreenpackFadeStyle Read(string key)
        {
            var color = section.Parts(key + ".col");
            var sound = section.Parts(key + ".snd");
            return new(section.Integer(key + ".time", defaultTime),
                unchecked((byte)Component(color, 0, 0)), unchecked((byte)Component(color, 1, 0)),
                unchecked((byte)Component(color, 2, 0)), section.Integer(key + ".anim", -1),
                new(Component(sound, 0, section.Value(key + ".snd") == "" ? 0 : -1), Component(sound, 1, 0)))
            {
                AnimationLocalSize = section.IntegerVector(key + ".localcoord", Vector2.Zero),
            };
        }
    }

    private static int Component(string[] parts, int index, int fallback) =>
        index < parts.Length && int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : fallback;
}

/// <summary>Samples a color or AIR fade before stepping its UI clock.</summary>
public sealed class ScreenpackColorFade
{
    private readonly int duration;
    private readonly bool animated;
    private int remaining;

    public ScreenpackColorFade(ScreenpackFadeStyle style, bool entering, int animationLength = 0)
    {
        IsEntering = entering;
        animated = animationLength > 0;
        duration = animated ? animationLength : Math.Max(0, style.Time);
        remaining = duration;
    }

    public bool IsEntering { get; }
    public bool IsFading => remaining > 0;
    public bool IsLastFadingFrame => remaining == 1;
    public bool IsActive => duration > 0 && remaining >= 0;
    public bool IsFirstFrame => IsFading && remaining == duration;

    // Fade.init advances the AIR action on the initiating UI tick. Fade.step's
    // update on that same tick is ignored by Anim.Update.
    public int? AnimationTick => SampleAnimation(steppedAtInit: true);

    // During battle Motif.act initializes the demo *after* Motif.step. Its first advance
    // therefore belongs to the next UI frame, not to the frame which initialized the fade.
    internal int? SampleAnimation(bool steppedAtInit) =>
        animated && IsActive ? Math.Max(0, duration - remaining - (steppedAtInit ? 1 : 0)) : null;

    // Motif.step advances existing fades BEFORE MotifContinue.step and Motif.act start a new one.
    // Unlike a title refresh, its first step is on the next UI frame, not the initiating frame.
    internal int? PostMatchAnimationTick => animated && IsActive ? duration - remaining : null;

    public byte Alpha => IsActive && !animated ? AlphaAt(duration, IsEntering, duration - remaining) : (byte)0;

    internal static byte AlphaAt(int duration, bool entering, int elapsed)
    {
        long amount = entering ? duration + 1L - elapsed : elapsed;
        return (byte)Math.Min(255, 255 * amount / duration);
    }

    public void Advance()
    {
        if (IsActive) remaining--;
    }
}
