// Ikemen GO v1.0.0 external/script/debug.lua and script.go setLife, setTime and selfState.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.Combat;

// One value read from the live match, never a reference to a presenter or the pre-rollback actor.
internal readonly record struct ScriptDebugMode(float Acceleration, int LogicRate, bool CollisionDisplay,
    bool DisplayVisible, bool LifebarHidden, bool RoundReset, bool WireframeDisplay)
{
    internal static ScriptDebugMode Standalone => new(1, 60, false, false, false, false, false);
}

/// <summary>Immutable view of a root or helper at the shortcut boundary, including inactive instances.</summary>
public readonly record struct DebugPlayerInstance(int Slot, int Id, bool Helper, int State, int Time, bool Disabled);

public sealed partial class FightingMatch
{
    private float debugAcceleration = 1;
    private float debugGameFps;
    private int? acceleratedLogicRate;
    private bool debugLifebarHidden, debugDisplayVisible;

    /// <summary>Current measured gameplay FPS reported by the host (upstream <c>getGameFPS()</c>).</summary>
    public float GameFps => debugGameFps;

    /// <summary>Updates the live gameplay FPS measured by the host loop (upstream <c>UpdateDebugFPS</c>).</summary>
    public void SetGameFps(float fps)
    {
        if (!float.IsFinite(fps) || fps < 0)
            throw new ArgumentOutOfRangeException(nameof(fps));
        debugGameFps = fps;
    }

    /// <summary>Toggle each live instance of one local player independently, including owned helpers.</summary>
    /// <returns>The number of affected instances. Empty slots have no effect.</returns>
    public int ToggleDebugPlayer(int slot)
    {
        if (externalInput || rollbackInput || slot < 1 || FindRoot(slot) is not { } root) return 0;
        root.State.ExecutionDisabled = !root.State.ExecutionDisabled;
        int count = 1;
        foreach (var helper in helpers)
        {
            var state = helper.State;
            if (state.PlayerNumber != slot) continue;
            state.ExecutionDisabled = !state.ExecutionDisabled;
            count++;
        }
        return count;
    }

    /// <summary>Capture each instance's actual execution flag without polling controllers or advancing the fight.</summary>
    public IReadOnlyList<DebugPlayerInstance> ReadDebugPlayers()
    {
        var instances = new List<DebugPlayerInstance>();
        foreach (var actor in AllRootActors()) Add(actor);
        foreach (var helper in helpers) Add(helper);
        return instances.AsReadOnly();

        void Add(Actor actor)
        {
            var state = actor.State;
            instances.Add(new(state.PlayerNumber, state.ScriptId, state.IsHelper, state.StateNumber, state.StateTime,
                state.ExecutionDisabled));
        }
    }

    /// <summary>Queue a local F4 for the next actor pass. Scripts see the flag before runMatch consumes it.</summary>
    public bool RequestDebugRoundReset()
    {
        if (!definition.DebugRoundResetEnabled || currentRoundStart is null || externalInput || rollbackInput ||
            AssetRestartPending || startedPostMatch || advancedSettlement || Complete)
            return false;
        roundResetRequested = true;
        return true;
    }

    /// <summary>Clear only this fight's script console. Clipboard, stdout and saved views are independent.</summary>
    public void ClearDebugConsole() => consoleHistory.Clear();

    /// <summary>The collision display switch, not the number of active boxes.</summary>
    public bool DebugCollisionDisplay { get; set; }

    /// <summary>The wireframe switch applies even to a stage without a 3D mesh.</summary>
    public bool DebugWireframeDisplay { get; set; }

    /// <summary>Debug visibility is independent of whether the selected actor has text to display.</summary>
    public void SetDebugDisplayVisible(bool visible) => debugDisplayVisible = visible;

    /// <summary>Set the global debug flag independently of dialogue, pause and character HUD masks.</summary>
    public void SetDebugLifebarHidden(bool hidden) => debugLifebarHidden = hidden;

    /// <summary>Expose the live multiplier and return its corresponding logic rate for the existing clock.</summary>
    public int SetDebugAcceleration(float multiplier, int baseLogicRate)
    {
        if (!float.IsFinite(multiplier) || multiplier <= 0)
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        int rate = DesktopGameplayOptions.ApplyDebugAcceleration(baseLogicRate, multiplier);
        debugAcceleration = multiplier;
        acceleratedLogicRate = rate;
        return rate;
    }

    /// <summary>Returns the current effective logic tick rate (upstream <c>sys.gameLogicSpeed()</c>).</summary>
    public int ReadScriptDebugLogicRate() => acceleratedLogicRate ?? definition.LogicTicksPerSecond;

    private ScriptDebugMode ReadScriptDebugMode() => new(debugAcceleration, ReadScriptDebugLogicRate(),
        DebugCollisionDisplay, debugDisplayVisible, debugLifebarHidden, roundResetRequested, DebugWireframeDisplay);

    private bool RoundDamageProtected => intro < 0 && intro <= -timing.OverHitTime && intro >= -timing.OverWaitTime;

    public bool MaximumPower { get; private set; }

    /// <summary>Changes the maximum-power setting and immediately fills every root's own meter on enable.</summary>
    public void SetDebugMaximumPower(bool enabled)
    {
        MaximumPower = enabled;
        if (enabled)
            foreach (var actor in AllRootActors()) actor.State.FillOwnPower();
    }

    /// <summary>Applies the debug life shortcut to the odd or even player slots, or both when omitted.</summary>
    public void SetDebugLife(int amount, int? side = null)
    {
        if (side is not (null or 1 or 2)) throw new ArgumentOutOfRangeException(nameof(side));
        foreach (var actor in roots)
        {
            var state = actor.State;
            // debug.lua passes the odd or even slot numbers from 1 to 8 to kill().
            // Lua player(n) addresses the original slot even after ModifyPlayer changes allegiance.
            if (side is not null && state.SlotTeamSide != side) continue;
            state.SetDebugLife(amount, redLife: 0, RoundDamageProtected);
        }
    }

    /// <summary>Refills the power, guard and dizzy meters for the two leading player slots.</summary>
    public void FillDebugMeters()
    {
        first.State.FillDebugMeters(intro >= 0, RoundDamageProtected);
        second.State.FillDebugMeters(intro >= 0, RoundDamageProtected);
    }

    /// <summary>Refills the living fighters and returns the current timer to the configured limit.</summary>
    public void RefillDebugMatch()
    {
        foreach (var actor in roots)
        {
            var state = actor.State;
            state.SetDebugLife(state.LifeMax, state.LifeMax, RoundDamageProtected);
            state.FillDebugMeters(intro >= 0, RoundDamageProtected);
            state.ClearDebugDizzy();
        }
        time = trainingDummy is null ? timing.TimeLimit : -1;
    }

    /// <summary>Requests the authored standing state on each root fighter.</summary>
    public void RequestDebugStanding()
    {
        foreach (var actor in roots)
            actor.State.RequestDebugStanding();
    }

    /// <summary>Expires the current timer through the normal round decision on the next tick.</summary>
    public void ExpireDebugTimer() => time = 0;
}
