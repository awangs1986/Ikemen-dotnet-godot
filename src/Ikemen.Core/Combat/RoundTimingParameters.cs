using System;
using static Ikemen.Core.Combat.CombatParameters;

namespace Ikemen.Core.Combat;

/// <summary>Overrides for fight-screen timing fields. Durations use fight logic frames at normal speed.</summary>
public sealed record RoundTimingParameters
{
    /// <summary>Opening wait before the round announcement and the control countdown.</summary>
    public int? StartWait { get; init; }
    /// <summary>Countdown to release player control once the fight announcement begins.</summary>
    public int? ControlTime { get; init; }
    /// <summary>Start offset of the round announcement.</summary>
    public int? RoundCallTime { get; init; }
    /// <summary>Delay between the round call and the fight announcement.</summary>
    public int? FightCallTime { get; init; }
    /// <summary>Frames per displayed timer count before team-size scaling.</summary>
    public int? FramesPerCount { get; init; }
    /// <summary>Timing for committing the round outcome after the finishing contact.</summary>
    public int? OverHitTime { get; init; }
    /// <summary>Wait before the end-of-round sequence advances.</summary>
    public int? OverWaitTime { get; init; }
    /// <summary>Delay before the win pose.</summary>
    public int? OverWinTime { get; init; }
    /// <summary>Upper wait for the win pose when the fighters have yet to settle.</summary>
    public int? ForceWinTime { get; init; }
    /// <summary>End-of-round duration, bounded below by the authored fade-out duration.</summary>
    public int? OverTime { get; init; }
    /// <summary>Duration of each half of the opening shutter. Zero skips the shutter.</summary>
    public int? ShutterTime { get; init; }
    /// <summary>Duration of KO slowdown. Zero disables it.</summary>
    public int? KnockoutSlowTime { get; init; }
    /// <summary>Trailing frames spent returning to normal speed during KO slowdown.</summary>
    public int? KnockoutSlowFadeTime { get; init; }
    /// <summary>KO slowdown speed factor from 0.01 to 1.</summary>
    public float? KnockoutSlowSpeed { get; init; }

    internal void Validate()
    {
        ValidateFrames(StartWait, nameof(StartWait), minimum: 1);
        ValidateFrames(ControlTime, nameof(ControlTime), minimum: 1);
        ValidateFrames(RoundCallTime, nameof(RoundCallTime));
        ValidateFrames(FightCallTime, nameof(FightCallTime));
        ValidateFrames(FramesPerCount, nameof(FramesPerCount), minimum: 1);
        ValidateFrames(OverHitTime, nameof(OverHitTime), minimum: 1);
        ValidateFrames(OverWaitTime, nameof(OverWaitTime), minimum: 1);
        ValidateFrames(OverWinTime, nameof(OverWinTime), minimum: 1);
        ValidateFrames(ForceWinTime, nameof(ForceWinTime), minimum: 1);
        ValidateFrames(OverTime, nameof(OverTime), minimum: 1);
        ValidateFrames(ShutterTime, nameof(ShutterTime), maximum: int.MaxValue / 2);
        ValidateFrames(KnockoutSlowTime, nameof(KnockoutSlowTime));
        ValidateFrames(KnockoutSlowFadeTime, nameof(KnockoutSlowFadeTime));
        if (KnockoutSlowSpeed is { } speed && (!float.IsFinite(speed) || speed is < .01f or > 1f))
            throw new ArgumentOutOfRangeException(nameof(KnockoutSlowSpeed), speed, "Expected a speed factor from 0.01 to 1.");
    }
}
