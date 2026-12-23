// Ikemen GO v1.0.0 motif.go: Motif.processStateTransitions and MotifContinue.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Combat;

internal enum ScriptContinuePhase { Inactive, Choosing, ConfirmedYes, ConfirmedNo }

/// <summary>Live presentation signals, independent of the requested mode, pause controllers
/// and match result. Only this small object needs to survive a handoff to the ranking UI.</summary>
public sealed class MatchMotifActivity
{
    public bool Menu { get; set; }
    public bool Challenger { get; set; }
    public bool Hiscore { get; set; }
    internal MatchMotifActivity Copy() => (MatchMotifActivity)MemberwiseClone();
}

public sealed partial class FightingMatch
{
    public MatchMotifActivity MotifActivity { get; private set; } = new();
    private bool startedPostMatch;
    private bool advancedSettlement;
    private ScriptContinuePhase scriptContinuePhase;
    private bool scriptVictoryActive;
    private bool scriptResultsActive;
    private bool scriptDemoActive;

    // The local audit must detect a missed late motif update even when the next
    // character step does not branch on that flag or consume random state.
    internal int OfflinePostMatchFlags =>
        (int)scriptContinuePhase |
        (scriptVictoryActive ? 1 << 2 : 0) | (scriptResultsActive ? 1 << 3 : 0) |
        (startedPostMatch ? 1 << 4 : 0) | (advancedSettlement ? 1 << 5 : 0) |
        (musicControllerExists ? 1 << 6 : 0) | (MotifActivity.Menu ? 1 << 7 : 0) |
        (MotifActivity.Challenger ? 1 << 8 : 0) | (MotifActivity.Hiscore ? 1 << 9 : 0);

    /// <summary>Reports the demo presentation after its late motif step, not the requested game mode.</summary>
    public void SetDemoScriptState(bool active) => scriptDemoActive = active;

    /// <summary>Reports the actual Win/Results phase, including its whole fade-out tail.</summary>
    public void SetResultsScriptState(bool active)
    {
        if (active) RequireSettlement();
        scriptResultsActive = active;
    }

    /// <summary>Reports the active Victory presentation, independent of the resolved battle result.</summary>
    public void SetVictoryScriptState(bool active)
    {
        if (active) RequireSettlement();
        scriptVictoryActive = active;
    }

    /// <summary>Reports the active host phase to character scripts without exposing the highlighted option.</summary>
    public void SetContinueScriptState(bool active, bool? confirmed = null)
    {
        RequireSettlement();
        scriptContinuePhase = !active ? ScriptContinuePhase.Inactive : confirmed switch
        {
            true => ScriptContinuePhase.ConfirmedYes,
            false => ScriptContinuePhase.ConfirmedNo,
            null => ScriptContinuePhase.Choosing
        };
    }

    /// <summary>Applies the motif's state choices to the finished actors. An empty list disables a player slot.</summary>
    public void PresentPostMatch(IReadOnlyList<int> loserStates, IReadOnlyList<int> winnerStates) =>
        PresentPostMatchBySide(WinnerTeam == 1 ? winnerStates : loserStates, WinnerTeam == 2 ? winnerStates : loserStates);

    /// <summary>Applies Continue poses by outcome and stable player-slot order.</summary>
    public void PresentPostMatch(ContinuePoses poses)
    {
        RequireSettlement();
        var round = ReadRoundDecision();
        int winners = 0, losers = 0;
        foreach (var actor in AllRootActors().OrderBy(actor => actor.Slot))
        {
            bool won = actor.State.TeamSide is 1 or 2 && round.Won((actor.Slot & 1) != 0 ? 1 : 2);
            ApplyPostMatchState(actor, poses.ForMember(won, won ? winners++ : losers++));
        }
    }

    /// <summary>Applies results-screen state choices to fixed team sides.</summary>
    public void PresentPostMatchBySide(IReadOnlyList<int> player1States, IReadOnlyList<int> player2States)
    {
        RequireSettlement();
        ApplyPostMatchState(first, player1States);
        ApplyPostMatchState(second, player2States);
    }

    /// <summary>Applies the results theme to each team leader and then to the remaining actors in slot order.</summary>
    public void PresentResultsStates(ScreenpackMatchResults screen)
    {
        RequireSettlement();
        var firstLeader = FindRoot(first.State.TeamLeader) ?? first;
        var secondLeader = FindRoot(second.State.TeamLeader) ?? second;
        ApplyPostMatchState(firstLeader, screen.Player1States);
        ApplyPostMatchState(secondLeader, screen.Player2States);

        int firstPartner = 0, secondPartner = 0;
        foreach (var actor in roots)
        {
            if (actor == firstLeader || actor == secondLeader) continue;
            var states = actor.State.TeamSide == 1
                ? screen.FirstPartnerStates.ElementAtOrDefault(Math.Min(firstPartner++, 2))
                : screen.SecondPartnerStates.ElementAtOrDefault(Math.Min(secondPartner++, 2));
            ApplyPostMatchState(actor, states ?? []);
        }
    }

    /// <summary>Applies each victory state list in loaded slot order.</summary>
    public void PresentVictoryStates(ScreenpackVictory screen)
    {
        RequireSettlement();
        int firstIndex = 0, secondIndex = 0;
        int losingSide = WinnerTeam == 2 ? 1 : 2;
        foreach (var actor in AllRootActors())
        {
            // Neutral stage characters never win and consume the remaining losing-side lists.
            int side = actor.State.TeamSide == 0 ? losingSide : actor.State.TeamSide;
            var states = side == 1
                ? screen.FirstSideStates.ElementAtOrDefault(Math.Min(firstIndex++, 3))
                : screen.SecondSideStates.ElementAtOrDefault(Math.Min(secondIndex++, 3));
            ApplyPostMatchState(actor, states ?? []);
        }
    }

    private void ApplyPostMatchState(Actor actor, IReadOnlyList<int> states)
    {
        if (states.Count == 0)
        {
            DisableSlot(actor, disabled: true);
            return;
        }
        foreach (int state in states)
        {
            if (state < 0) return;
            if (!actor.State.TryEnterPresentationState(state)) continue;
            DisableSlot(actor, disabled: false);
            return;
        }
    }

    private void DisableSlot(Actor actor, bool disabled)
    {
        actor.State.ExecutionDisabled = disabled;
        foreach (var helper in helpers)
            if (helper.State.PlayerNumber == actor.State.PlayerNumber) helper.State.ExecutionDisabled = disabled;
    }

    public int PostMatchAnimationLength =>
        Math.Max(first.State.Animation?.PlaybackLength ?? 0, second.State.Animation?.PlaybackLength ?? 0);

    /// <summary>Advances the transition from the last combat frame to the first results screen.</summary>
    public CombatFrame StepSettlement(TwoPlayerInputFrame input) => StepSettlement(input, null);

    /// <summary>Advances the handoff with any absolute input samples from active partners.</summary>
    public CombatFrame StepSettlement(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners)
    {
        RequireSettlement();
        if (startedPostMatch) throw new InvalidOperationException("The match settlement has already started.");
        if (partners is not null) ValidatePartnerInputs(partners);
        ApplyScriptCheckpoint();
        // System.runNextRound resets match effects before System.action runs the handoff frame.
        ResetHelpers(keepPreserved: false);
        fightTexts.Clear();
        foreach (var actor in AllRootActors()) actor.State.ClearRoundAttackEffects();
        projectileFrames = [];
        pause.Reset();
        environmentShake.Clear();
        cameraZoomEffect.Clear();
        stagePalette.ResetGlobal();
        environmentColor = default;
        roundAssertions.BeginTick();
        advancedSettlement = true;
        return StepPostMatchCore(input, characterSounds: true, partners);
    }

    /// <summary>Advances the finished fighters and stage during a motif sequence without recording a match input.</summary>
    public CombatFrame StepPostMatch(bool characterSounds) =>
        StepPostMatch(new(-1, InputBits.None, InputBits.None), characterSounds);

    /// <summary>Advances a motif sequence with its current controller sample.</summary>
    public CombatFrame StepPostMatch(TwoPlayerInputFrame input, bool characterSounds) =>
        StepPostMatch(input, characterSounds, null);

    public CombatFrame StepPostMatch(TwoPlayerInputFrame input, bool characterSounds, IReadOnlyList<PlayerSlotInput>? partners)
    {
        RequireSettlement();
        if (partners is not null) ValidatePartnerInputs(partners);
        ApplyScriptCheckpoint();
        return StepPostMatchCore(input, characterSounds, partners);
    }

    private CombatFrame StepPostMatchCore(TwoPlayerInputFrame input, bool characterSounds, IReadOnlyList<PlayerSlotInput>? partners)
    {
        // System.runNextRound clears battle channels before any post-match sequence.
        if (!startedPostMatch)
        {
            RestorePostMatchTeamLife();
            sounds.StopAll();
            startedPostMatch = true;
        }
        // MotifContinue suppresses PlaySnd itself, so SoundVar never sees a muted voice.
        sounds.PlaybackSuppressed = !characterSounds;
        if (advancedSettlement) AdvanceRound(input.RoundSkipRequested);
        var frame = Capture(-1, RunActors(input, partners));
        tick++;
        return frame with { HideHud = true };
    }

    private void RestorePostMatchTeamLife()
    {
        // System.runNextRound: an eligible side refreshes only roots that did
        // not win the round. Ordinary draws are eligible on both sides.
        var round = ReadRoundDecision();
        foreach (var root in AllRootActors())
        {
            var leader = (root.Slot & 1) == 1 ? first : second;
            int side = leader.State.TeamSide;
            bool turns = leader.State.TeamMode == TeamMode.Turns;
            if (!round.Won(side) && (round.Lost(side) || turns)) continue;
            if (turns && root != leader) continue;
            if (!round.Won(root.State.TeamSide)) root.State.RestoreAuthoredPostMatchLife();
        }
    }

    private void RequireSettlement()
    {
        if (!Complete) throw new InvalidOperationException("The match is still running.");
    }
}
