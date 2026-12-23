using System;
using System.Linq;

namespace Ikemen.Core.Combat;

/// <summary>Adjusts only attacks evaluated by this character's script in this active state.</summary>
public sealed record MoveTimingParameters
{
    /// <summary>Content-root-relative character DEF path, with forward slashes and original casing.</summary>
    public required string Character { get; init; }
    public required int State { get; init; }
    /// <summary>Replaces individual effective pauses after authored and match-wide inheritance.</summary>
    public HitPauseParameters? HitPause { get; init; }
    /// <summary>Overrides guard.hittime. Omitted guard slide/control times still follow the character's rules.</summary>
    public int? GuardHitTime { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Character) || Character.Contains('\\') || Character.Contains(':') ||
            Character.Split('/').Any(part => part is "" or "." or "..") ||
            !Character.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Moves.Character must be a content-root-relative DEF path with forward slashes.");
        CombatParameters.ValidateFrames(State, nameof(State));
        CombatParameters.ValidateFrames(GuardHitTime, nameof(GuardHitTime));
        HitPause?.Validate();
        if (GuardHitTime is null && (HitPause is null || HitPause == new HitPauseParameters()))
            throw new ArgumentException($"Move timing for {Character}, state {State} has no adjustments.");
    }
}
