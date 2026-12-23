// Ikemen GO v1.0.0 system.go runMatch, debugPaused and addFrameTime.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>Local fight controls independent of keyboard layout and the debug display.</summary>
public enum FightPlaybackCommand { Pause, Step, Save, Load }

/// <summary>Actions for the host before starting the next simulation pass.</summary>
/// <remarks>SessionAdjustment restores the session clock. It never subtracts actual draws or input reads.</remarks>
public readonly record struct FightPlaybackPass(bool Frozen, bool SingleStep, bool Saved, bool Loaded, int SessionAdjustment);

/// <summary>Consumes local shortcuts and character save/load requests on the same pass and in the same slot.</summary>
/// <remarks>One instance per live local fight. The caller owns the display, input history and audio devices.</remarks>
public sealed class DesktopFightPlayback(FightingMatch match, DesktopMatchClock clock)
{
    private readonly record struct SavedPass(DesktopMatchClock Timing, bool Paused, bool Stepping, int? Session);
    private SavedPass? saved;
    private ScriptCheckpointRequest requests;
    private int playerToggles;
    private bool togglePause, stepRequested;

    public bool Paused { get; private set; }

    /// <summary>Queue one of the nine stock local player shortcuts, even if its slot is empty.</summary>
    public void RequestPlayerToggle(int slot)
    {
        if (slot is < 1 or > 9) throw new ArgumentOutOfRangeException(nameof(slot));
        playerToggles |= 1 << (slot - 1);
    }

    /// <summary>Accumulate shortcut activations until the next loop begins. Repeats coalesce as in ShortcutKey.Activate.</summary>
    public void Request(FightPlaybackCommand command)
    {
        switch (command)
        {
            case FightPlaybackCommand.Pause: togglePause = true; break;
            case FightPlaybackCommand.Step: stepRequested = true; break;
            case FightPlaybackCommand.Save: requests |= ScriptCheckpointRequest.Save; break;
            case FightPlaybackCommand.Load: requests |= ScriptCheckpointRequest.Load; break;
            default: throw new ArgumentOutOfRangeException(nameof(command));
        }
    }

    /// <summary>Called once per pass, including frozen draws. A split collision finishes before the next stop.</summary>
    public FightPlaybackPass BeginPass(int? sessionClock)
    {
        if (togglePause) Paused = !Paused;
        bool stepping = stepRequested;
        togglePause = stepRequested = false;
        if (playerToggles != 0)
        {
            for (int slot = 1; slot <= 9; slot++)
                if ((playerToggles & (1 << (slot - 1))) != 0) match.ToggleDebugPlayer(slot);
            playerToggles = 0;
        }

        // An unfinished actor pass still owns its pending collision and physical input.
        // Keep the request until the entire pass can be captured or replaced.
        var action = match.ConsumeLocalCheckpoint(ref requests);
        int adjustment = 0;
        if (action == ScriptCheckpointRequest.Save)
            saved = new(clock.Copy(), Paused, stepping, sessionClock);
        else if (action == ScriptCheckpointRequest.Load && saved is { } state)
        {
            clock.RestorePass(state.Timing);
            Paused = state.Paused;
            stepping = state.Stepping;
            if (state.Session is int prior && sessionClock is int current)
                adjustment = unchecked(prior - current);
        }
        return new(Paused && !stepping && clock.LogicPending, stepping,
            action == ScriptCheckpointRequest.Save, action == ScriptCheckpointRequest.Load, adjustment);
    }
}
