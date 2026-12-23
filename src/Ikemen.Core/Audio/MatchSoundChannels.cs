// Ikemen GO v1.0.0 Char.playSound/getOwnChannels and SoundChannels.Request/Get/Tick.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Ikemen.Core.Audio;

public sealed record SoundChannelFrame(int Channel, int Voice, int Group, int Number, int Samples, float VolumeScale, bool Loop)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Pan { get; init; }
    internal float FrequencyMultiplier { get; init; } = 1;
    // SoundVar(length) reads the stream header. Cursor and loops stay within decoded samples.
    internal int? DeclaredSamples { get; init; }
    internal long StartPosition { get; init; }
    internal long LoopStart { get; init; }
    internal long LoopEnd { get; init; }
    internal SoundLoopRegion LoopRegion { get; init; }
}

/// <summary>The half-open source sample interval revisited by a looping sound.</summary>
public readonly record struct SoundLoopRegion(int Start, int End)
{
    internal static SoundLoopRegion ForSound(int samples, long start, long end)
    {
        int first = start >= 0 && start < samples ? (int)start : 0;
        return new(first, end > first && end < samples ? (int)end : samples);
    }
}

/// <summary>Linear channel gains for one playing voice before the game's master and sound effect gains.</summary>
public readonly record struct CombatStereoGain(int Slot, int Voice, float Left, float Right)
{
    internal float? UnclampedLeft { get; init; }
    internal float? UnclampedRight { get; init; }

    /// <summary>Applies a character volume adjustment before limiting the two output channels independently.</summary>
    public (float Left, float Right) AtVolume(float scale) =>
        (Math.Clamp((UnclampedLeft ?? Left) * scale, 0, 2),
         Math.Clamp((UnclampedRight ?? Right) * scale, 0, 2));
}

/// <summary>A live loop update with a source cursor for voices that have not started mixing.</summary>
public readonly record struct SoundLoopChange(int Wraps, int Sample)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RegionChanged { get; init; }
}

// A relative voice follows its performer until that actor leaves the roster. Scale is captured when placement is assigned.
internal readonly record struct SoundPlacement(float Offset, int? PerformerId, float Scale, float Position);

[Flags]
internal enum SoundStopTrigger { None = 0, Hit = 1, StateEntry = 2 }

public sealed record CombatSoundEvent(int Tick, int Slot, int Ordinal, int Channel, int Voice, int Group, int Number,
    float VolumeScale, bool Loop, bool Stopped)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FromFightEffects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EffectLibrary { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VolumeChanged { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? FrequencyMultiplier { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FrequencyChanged { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int StartSample { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SeekSample { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SoundLoopRegion? LoopRegion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RemainingWraps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SoundLoopChange? LoopChange { get; init; }
}

internal sealed class MatchSoundChannels(int capacity, SoundBank? fightEffects = null, int playerSlots = 2)
{
    private readonly record struct Cursor(double Sample, int Wraps);

    private sealed record Active(SoundChannelFrame State, int OwnerId, int Started, int Rate, int Priority,
        bool FromFightEffects, string? EffectLibrary, SoundPlacement Placement, SoundStopTrigger StopTriggers)
    {
        // The cursor has its own tick anchor. Channel replacement still uses the allocation timestamp.
        public int GameTime { get; init; }
        public int CursorTick { get; init; } = Started;
        public double SampleAtCursorTick { get; init; }
        public int WrapsAtCursorTick { get; init; }
        // The original expiry check keeps the loop flag recorded at PlaySnd, even after ModifySnd.
        public bool RetainAtEnd { get; init; } = State.Loop;

        public Cursor CursorAt(int tick)
        {
            double elapsed = (tick - CursorTick) * (double)Rate * State.FrequencyMultiplier / 60;
            var region = State.LoopRegion;
            int wraps = WrapsAtCursorTick;
            int width = region.End - region.Start;
            double untilWrap = Math.Max(0, region.End - SampleAtCursorTick);
            if (wraps == 0 || width <= 0 || elapsed <= 0 || elapsed < untilWrap)
                return new(Math.Clamp(SampleAtCursorTick + elapsed, 0, State.Samples), wraps);

            double afterFirstWrap = elapsed - untilWrap;
            if (wraps < 0) return new(region.Start + afterFirstWrap % width, -1);
            // The final wrap resumes from the loop start and advances through the entire tail.
            double beforeLastPass = (wraps - 1) * (double)width;
            if (afterFirstWrap >= beforeLastPass)
                return new(Math.Min(region.Start + afterFirstWrap - beforeLastPass, State.Samples), 0);
            return new(region.Start + afterFirstWrap % width, wraps - 1 - (int)(afterFirstWrap / width));
        }
    }
    // Helpers share their player slot's physical voices and retain their own named channels.
    private readonly Active?[][] slots = Enumerable.Repeat(Array.Empty<Active?>(), playerSlots).ToArray();
    private readonly List<CombatSoundEvent> events = new();
    private readonly List<(int Slot, Active Voice)> pendingRestoreStops = new();
    private int gameTime;
    internal SoundBank? FightEffects { get; } = fightEffects;
    internal bool PlaybackSuppressed { get; set; }
    internal int Tick { get; private set; } = -1;

    internal MatchSoundChannels Copy()
    {
        var copy = new MatchSoundChannels(capacity, FightEffects, playerSlots) { PlaybackSuppressed = PlaybackSuppressed, Tick = Tick };
        for (int slot = 0; slot < slots.Length; slot++)
            copy.slots[slot] = (Active?[])slots[slot].Clone();
        copy.gameTime = gameTime;
        copy.events.AddRange(events);
        copy.pendingRestoreStops.AddRange(pendingRestoreStops);
        return copy;
    }

    internal void BeginTick(int tick, int? scriptGameTime = null)
    {
        Tick = tick;
        gameTime = scriptGameTime ?? tick;
        events.Clear();
        foreach (var (slot, voice) in pendingRestoreStops) Publish(slot, voice, true);
        pendingRestoreStops.Clear();
        foreach (var voices in slots)
            for (int i = 0; i < voices.Length; i++)
                if (voices[i] is { RetainAtEnd: false } v && v.CursorAt(tick).Sample >= v.State.Samples)
                    voices[i] = null;
    }

    // The original keeps the mixer live and resets only voices that started in the abandoned future.
    internal void RestoreScriptClock(int tick, int restoredGameTime)
    {
        for (int slot = 0; slot < slots.Length; slot++)
        {
            var voices = slots[slot];
            for (int i = 0; i < voices.Length; i++)
            {
                if (voices[i] is not { } voice) continue;
                if (voice.GameTime >= restoredGameTime)
                {
                    pendingRestoreStops.Add((slot + 1, voice));
                    voices[i] = null;
                }
                else
                {
                    var cursor = voice.CursorAt(Tick + 1);
                    voices[i] = voice with
                    {
                        CursorTick = tick, SampleAtCursorTick = cursor.Sample, WrapsAtCursorTick = cursor.Wraps,
                    };
                }
            }
        }
        Tick = tick - 1;
    }

    internal CombatSoundEvent[] Events() => events.ToArray();

    internal SoundChannelFrame[] Snapshot(int slot, int ownerId) =>
        slots[slot - 1].OfType<Active>().Where(v => v.OwnerId == ownerId).Select(v => v.State).ToArray();

    internal SoundChannelFrame? Get(int slot, int ownerId, int channel) => Find(slot, ownerId, channel)?.State;

    internal int Priority(int slot, int ownerId, int channel) => Find(slot, ownerId, channel)?.Priority ?? 0;

    internal int Position(int slot, int ownerId, int channel) => (int)(Find(slot, ownerId, channel)?.CursorAt(Tick).Sample ?? 0);

    internal int RemainingWraps(int slot, int ownerId, int channel) => Find(slot, ownerId, channel)?.CursorAt(Tick).Wraps ?? 0;

    private Active? Find(int slot, int ownerId, int channel)
    {
        foreach (var voice in slots[slot - 1])
        {
            // SoundVar with a negative channel reads the slot's first physical voice.
            if (voice is not null && (channel < 0 || voice.OwnerId == ownerId && voice.State.Channel == channel))
                return voice;
        }
        return null;
    }

    internal void Play(int slot, int ownerId, SoundEntry? sound, int channel, int volume, int wraps, bool lowPriority, int priority,
        bool fromFightEffects, string? effectLibrary = null, SoundPlacement placement = default,
        SoundStopTrigger stopTriggers = SoundStopTrigger.None, float frequency = 1, long startPosition = 0,
        long loopStart = 0, long loopEnd = 0)
    {
        if (PlaybackSuppressed || sound is null) return;
        // Request normalizes an out-of-range ID, but Char.playSound assigns priority
        // from the original request. An explicitly negative channel starts at zero.
        int assignedPriority = channel < 0 ? 0 : priority;
        if (channel < 0 || channel >= capacity) channel = -1;
        var voices = slots[slot - 1];
        if (voices.Length == 0) slots[slot - 1] = voices = new Active?[capacity];
        int index = channel < 0 ? -1 : Array.FindIndex(voices,
            v => v is not null && v.OwnerId == ownerId && v.State.Channel == channel);
        if (index >= 0)
        {
            if (lowPriority || priority < voices[index]!.Priority) return;
        }
        else
        {
            index = Array.IndexOf(voices, null);
            if (index < 0)
            {
                if (lowPriority) return;
                int negative = -1, positive = -1;
                for (int i = 0; i < voices.Length; i++)
                {
                    var existing = voices[i]!;
                    if (priority < existing.Priority) continue;
                    if (existing.State.Channel < 0)
                    {
                        if (negative < 0 || existing.Started < voices[negative]!.Started) negative = i;
                    }
                    else if (positive < 0 || existing.Started < voices[positive]!.Started) positive = i;
                }
                index = negative >= 0 ? negative : positive;
                if (index < 0) return;
            }
        }
        float scale = VolumeScale(volume);
        int startSample = ValidPosition(startPosition, sound.Samples) ?? 0;
        var region = SoundLoopRegion.ForSound(sound.Samples, loopStart, loopEnd);
        var state = new SoundChannelFrame(channel, index, sound.Group, sound.Number, sound.Samples, scale, wraps < 0)
        {
            DeclaredSamples = sound.DeclaredSamples != sound.Samples ? sound.DeclaredSamples : null,
            Pan = placement.Offset,
            FrequencyMultiplier = FrequencyMultiplier(frequency),
            StartPosition = startPosition,
            LoopStart = region.Start,
            LoopEnd = region.End,
            LoopRegion = region,
        };
        var active = new Active(state, ownerId, Tick, sound.SampleRate, assignedPriority,
            fromFightEffects, effectLibrary, placement, stopTriggers) { GameTime = gameTime, SampleAtCursorTick = startSample, WrapsAtCursorTick = wraps };
        voices[index] = active;
        Publish(slot, active, false, startSample: startSample);
    }

    // SoundEffect.Stream uses the camera viewport and clamps the two channels independently.
    internal CombatStereoGain[]? CaptureStereo(float leftEdge, float width, float range, Func<int, float?> findPosition)
    {
        List<CombatStereoGain>? gains = null;
        float rightEdge = leftEdge + width;
        float ranged = range / 100, center = (100 - range) / 200;
        for (int slot = 0; slot < slots.Length; slot++)
        {
            var voices = slots[slot];
            for (int i = 0; i < voices.Length; i++)
            {
                if (voices[i] is not { } voice) continue;
                var placement = voice.Placement;
                float source = (rightEdge - leftEdge) / 2;
                if (placement.PerformerId is { } performer)
                {
                    if (findPosition(performer) is { } position && position != placement.Position)
                    {
                        placement = placement with { Position = position };
                        voices[i] = voice with { Placement = placement };
                    }
                    source = rightEdge - placement.Position * placement.Scale;
                }
                float ratio = (source - placement.Offset) / width;
                float volume = voice.State.VolumeScale / 100 * 2;
                float left = volume * (ratio * ranged + center);
                float right = volume * ((1 - ratio) * ranged + center);
                (gains ??= []).Add(new(slot + 1, i, Math.Clamp(left, 0, 2), Math.Clamp(right, 0, 2))
                    { UnclampedLeft = left, UnclampedRight = right });
            }
        }
        return gains?.ToArray();
    }

    internal void StopAll()
    {
        for (int slot = 1; slot <= slots.Length; slot++) Stop(slot, null, -1);
    }

    internal void Stop(int slot, int? ownerId, int channel, SoundStopTrigger trigger = SoundStopTrigger.None)
    {
        var voices = slots[slot - 1];
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] is not { } voice || (ownerId.HasValue && ownerId.Value != voice.OwnerId) ||
                (channel >= 0 && voice.State.Channel != channel) || (voice.StopTriggers & trigger) != trigger) continue;
            voices[i] = null;
            Publish(slot, voice, true);
        }
    }

    // Updates apply to the existing voice. Playback starts and timestamps are preserved.
    internal void Modify(int slot, int ownerId, int channel, SoundPlacement? placement = null,
        float? volume = null, int? priority = null, bool? stopOnHit = null, bool? stopOnStateEntry = null,
        float? frequency = null, long? position = null, int? wraps = null, long? loopStart = null, long? loopEnd = null,
        float? rawPan = null)
    {
        if (placement is null && volume is null && priority is null && stopOnHit is null && stopOnStateEntry is null &&
            frequency is null && position is null && wraps is null && loopStart is null && loopEnd is null)
            return;
        var voices = slots[slot - 1];
        float? scale = volume is { } gain ? VolumeScale(gain) : null;
        float? multiplier = frequency is { } rate ? FrequencyMultiplier(rate) : null;
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] is not { } voice || voice.OwnerId != ownerId ||
                (channel >= 0 && voice.State.Channel != channel)) continue;
            var state = voice.State;
            // A changed supplied endpoint writes both values. The other operand defaults to zero.
            if ((loopStart.HasValue && loopStart.Value != state.LoopStart) ||
                (loopEnd.HasValue && loopEnd.Value != state.LoopEnd))
            {
                long start = loopStart.GetValueOrDefault(), end = loopEnd.GetValueOrDefault();
                state = state with
                {
                    LoopStart = start,
                    LoopEnd = end,
                    // Live operands remain available to SoundVar. Bound the playback interval so it can advance.
                    LoopRegion = SoundLoopRegion.ForSound(state.Samples, start, end),
                };
            }
            bool regionChanged = state.LoopRegion != voice.State.LoopRegion;
            // ModifySnd compares the authored value to each stored, already signed/scaled
            // offset before SetPan. SndPan always writes. The anchor is a position reference,
            // not its current X coordinate, so motion alone must not force a second sign flip.
            var nextPlacement = placement ?? voice.Placement;
            if (rawPan == voice.Placement.Offset && nextPlacement.Scale == voice.Placement.Scale &&
                nextPlacement.PerformerId == voice.Placement.PerformerId)
                nextPlacement = voice.Placement;
            var updated = voice with
            {
                Placement = nextPlacement,
                Priority = priority ?? voice.Priority,
                StopTriggers = SetStopTrigger(SetStopTrigger(voice.StopTriggers, SoundStopTrigger.Hit, stopOnHit),
                    SoundStopTrigger.StateEntry, stopOnStateEntry),
                State = state with
                {
                    Pan = nextPlacement.Offset,
                    VolumeScale = scale ?? voice.State.VolumeScale,
                    FrequencyMultiplier = multiplier ?? voice.State.FrequencyMultiplier,
                    Loop = wraps is { } count ? count < 0 : voice.State.Loop,
                },
            };
            bool frequencyChanged = updated.State.FrequencyMultiplier != voice.State.FrequencyMultiplier;
            int? seekSample = position is { } sample ? ValidPosition(sample, voice.State.Samples) : null;
            if (frequencyChanged || seekSample.HasValue || wraps.HasValue || regionChanged)
            {
                var cursor = voice.CursorAt(Tick);
                updated = updated with
                {
                    SampleAtCursorTick = seekSample is { } offset ? offset : cursor.Sample,
                    CursorTick = Tick,
                    WrapsAtCursorTick = wraps ?? cursor.Wraps,
                };
            }
            bool volumeChanged = updated.State.VolumeScale != voice.State.VolumeScale;
            SoundLoopChange? loopChange = null;
            if (wraps.HasValue || regionChanged && updated.WrapsAtCursorTick != 0)
                loopChange = new SoundLoopChange(updated.WrapsAtCursorTick, (int)updated.SampleAtCursorTick)
                    { RegionChanged = regionChanged };
            voices[i] = updated;
            if (volumeChanged || frequencyChanged || seekSample.HasValue || loopChange.HasValue)
                Publish(slot, updated, stopped: false, volumeChanged, frequencyChanged, seekSample: seekSample,
                    loopChange: loopChange);
        }
    }

    private static int? ValidPosition(long sample, int length) => sample >= 0 && sample <= length ? (int)sample : null;

    private static SoundStopTrigger SetStopTrigger(SoundStopTrigger active, SoundStopTrigger trigger, bool? enabled) =>
        enabled switch { true => active | trigger, false => active & ~trigger, null => active };

    private static float VolumeScale(float volume) => Math.Clamp(volume, 0, 512) / 256f * 100;
    private static float FrequencyMultiplier(float frequency) => Math.Clamp(frequency, .01f, 5);

    private void Publish(int slot, Active voice, bool stopped, bool volumeChanged = false, bool frequencyChanged = false,
        int startSample = 0, int? seekSample = null, SoundLoopChange? loopChange = null)
    {
        var state = voice.State;
        int wraps = voice.CursorAt(Tick).Wraps;
        events.Add(new(Tick, slot, events.Count, state.Channel, state.Voice, state.Group, state.Number,
            state.VolumeScale, state.Loop, stopped)
        {
            FromFightEffects = voice.FromFightEffects, EffectLibrary = voice.EffectLibrary, VolumeChanged = volumeChanged,
            FrequencyMultiplier = frequencyChanged || state.FrequencyMultiplier != 1 ? state.FrequencyMultiplier : null,
            FrequencyChanged = frequencyChanged,
            StartSample = startSample, SeekSample = seekSample,
            LoopRegion = wraps != 0 && state.LoopRegion != new SoundLoopRegion(0, state.Samples) ? state.LoopRegion : null,
            RemainingWraps = Math.Max(0, wraps),
            LoopChange = loopChange,
        });
    }
}
