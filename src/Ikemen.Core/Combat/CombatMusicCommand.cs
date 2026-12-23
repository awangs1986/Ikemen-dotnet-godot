using System;

namespace Ikemen.Core.Combat;

/// <summary>A character's request to the match host's background music player.</summary>
public abstract record CombatMusicCommand
{
    private CombatMusicCommand() { }

    public sealed record Play(BackgroundMusicTrack Track) : CombatMusicCommand;
    public sealed record Stop : CombatMusicCommand;
    public sealed record SetVolume(int Percent) : CombatMusicCommand;
    public sealed record Modify(int? Volume, long? LoopStart, long? LoopEnd, long? Position,
        float? Frequency) : CombatMusicCommand;
}

/// <summary>Supplies the session's existing music controller and the host's synchronous decoder check.</summary>
/// <remarks>The check may run again after a rollback. It must not start playback or consume match state.</remarks>
public readonly record struct CombatMusicSetup(bool ControllerExists, Func<BackgroundMusicTrack, bool> CanOpenTrack)
{
    /// <summary>Optional local host read of a newly selected source, without starting playback.</summary>
    public Func<BackgroundMusicTrack, CombatMusicScriptState, CombatMusicScriptState>? ProbeTrack { get; init; }
}

internal enum BackgroundMusicSource { Match, StageDef, CharParams, StageParams, LaunchParams, Motif }
internal readonly record struct BackgroundMusicLookup(BackgroundMusicSource Source, string Key);


/// <summary>Sample-frame coordinates from the transport, not simulated battle time.</summary>
public readonly record struct CombatMusicReadback(long Length, long Position, long LoopStart, long LoopEnd,
    int RemainingWraps, bool SupportsSeek = true)
{
    /// <summary>Applies the explicit script values without advancing the decoder or its loop.</summary>
    public CombatMusicReadback ApplyScriptEdit(CombatMusicCommand.Modify change)
    {
        long position = Position;
        if (SupportsSeek && change.Position is { } requested)
            position = requested >= 0 && requested <= Length ? requested : 0;
        return this with
        {
            Position = position,
            LoopStart = change.LoopStart ?? LoopStart,
            LoopEnd = change.LoopEnd ?? LoopEnd,
        };
    }
}

/// <summary>A single observation of music transport and script metadata at a fight boundary.</summary>
/// <remarks>Pass null transport when the backend cannot supply real source samples.</remarks>
public readonly record struct CombatMusicScriptState(string? FileName, int Loop, int StartPosition,
    int Volume, CombatMusicReadback? Transport);
