// Ikemen GO v1.0.0 system.go System.action and System.uiAction.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private readonly record struct LocalAction(ActorTick Sample, TwoPlayerInputFrame PhysicalInput, bool Opening,
        (int RngState, bool DialogueActive) MotifEnd, float? LastExplodFraction = null);
    private LocalAction? pendingLocalAction;

    private bool LocalSingles => !externalInput && !definition.HasTurns && !definition.HasPartnerSlots &&
        definition.OfflineTeamSizes == (1, 1);

    /// <summary>Whether the match data represents a local Arcade battle with both sides in Single.</summary>
    public bool AllowsSplitArcadeActions => LocalSingles && ModeContext?.Name == "arcade";

    // A Turns reserve replaces the outgoing root between rounds. It never needs a
    // parallel input on the pending actor pass, unlike a Simul or Tag partner.
    private bool LocalQuickVersusPair => ModeContext?.Name == "quickvs" && !externalInput &&
        !definition.HasPartnerSlots && (definition.HasTurns || definition.OfflineTeamSizes == (1, 1));

    /// <summary>The local QuickVS slowdown path is limited to the standard 60/60 scheduler.</summary>
    public bool AllowsSplitQuickVersusActions(int logicRate, int renderRate) =>
        LocalQuickVersusPair && logicRate == 60 && renderRate == 60;

    // The desktop host additionally checks for live local input and the supported presentation rate.
    private bool AllowsSplitLocalAction => AllowsSplitArcadeActions ||
        LocalQuickVersusPair && intro < 0 && PresentationSpeedMultiplier < 1;

    /// <summary>Whether this local actor pass must leave collision for a later draw.</summary>
    public bool ShouldSplitLocalAction(DesktopMatchClock clock) =>
        clock.LogicPending && !clock.CompletesLogicTick && AllowsSplitLocalAction;

    /// <summary>Samples actors and runs the motif pass for a local singles Arcade tick with a later collision pass.</summary>
    /// <remarks>The returned frame is a draw sample. The frame cursor advances at the collision pass.</remarks>
    public CombatFrame BeginArcadeAction(TwoPlayerInputFrame input, Action<CombatCollisionObservation>? observe = null)
    {
        if (!AllowsSplitArcadeActions)
            throw new InvalidOperationException("Split combat actions belong to local singles Arcade.");
        return BeginLocalAction(input, observe);
    }

    /// <summary>Latches a local action once. The returned draw sample has no collision or clock commit.</summary>
    public CombatFrame BeginLocalAction(TwoPlayerInputFrame input, Action<CombatCollisionObservation>? observe = null)
    {
        if (!AllowsSplitLocalAction)
            throw new InvalidOperationException("This match does not support a pending local action.");
        const MatchRoundClockOrder order = MatchRoundClockOrder.LaterCollision;
        bool opening = IntroPending;
        if (opening)
        {
            RequireActiveAssetAttempt();
            ApplyScriptCheckpoint();
            if (!nextActionPrepared && AdvanceRoundBeforeActors(order)) AdvanceRound(input.RoundSkipRequested);
        }
        else PrepareCombatAction(input, order);

        long frame = opening ? -1 : NextFrame;
        var action = RunActorAction(input, null, completesTick: false);
        MoveProjectiles(completesTick: false);
        contacts = [];
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.ActorsUpdated, frame));
        UpdateCameraAndClamp(SampleCameraTracking(resetsPush: false));
        fightTexts.Advance();
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.ActionEnd, frame));
        AdvanceBattleMotif(input, null);
        pendingLocalAction = new(action, input, opening, (random.State, dialogue.Active), cameraInterpolation);
        SamplePendingExplods();
        SampleProjectiles(beforeCollision: true);
        return Capture(frame, action);
    }

    /// <summary>Updates the presenting pass, completing the pending actors' logic tick at its trailing boundary.</summary>
    public CombatFrame AdvancePendingArcadeAction(float interpolation, bool completesTick,
        Action<CombatCollisionObservation>? observe = null) =>
        AdvancePendingLocalAction(interpolation, completesTick, observe);

    /// <summary>Draws the pending action or completes it at the clock's trailing boundary.</summary>
    public CombatFrame AdvancePendingLocalAction(float interpolation, bool completesTick,
        Action<CombatCollisionObservation>? observe = null)
    {
        if (pendingLocalAction is not { } pending)
            throw new InvalidOperationException("There is no local action awaiting collision.");
        if (!float.IsFinite(interpolation) || interpolation is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(interpolation));
        cameraInterpolation = definition.InterpolatesPositions ? interpolation : 1;
        long frame = pending.Opening ? -1 : NextFrame;
        if (!completesTick)
        {
            UpdateCameraAndClamp(SampleCameraTracking(resetsPush: false));
            pendingLocalAction = pending with { LastExplodFraction = cameraInterpolation };
            SamplePendingExplods();
            SampleProjectiles(beforeCollision: true);
            return Capture(frame, pending.Sample, sampleStereo: false);
        }

        AdvanceRoundAtCollision(MatchRoundClockOrder.LaterCollision, pending.PhysicalInput);
        var tracking = SampleCameraTracking();
        CompleteProjectileMovement();
        ResolveCollisions(frame, observe);
        TickStageControllers();
        TickCollisionActors();
        TickNeutralActors();
        CommitCombatTime();
        UpdateCamera(tracking);
        SkipCharacterIntro(pending.PhysicalInput.RoundSkipRequested);
        ClampToCamera();
        AdvanceCollisionEffects(gameTime);
        SamplePausingExplods(null);
        AdvanceKnockoutSlowdown();
        ObservePhase(CombatPhase.Speed);
        RecordRollbackRoundState();

        // The motif already consumed this tick's input on the actor pass.
        var action = pending.Sample with { PreMotifRngState = random.State };
        pendingLocalAction = null;
        if (!pending.Opening)
            return CaptureCombatTick(action, observe) with { ArcadeMotifEnd = pending.MotifEnd };

        var introFrame = Capture(frame, action) with { ArcadeMotifEnd = pending.MotifEnd };
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.FrameCaptured, frame));
        return CompleteIntroTick(prepareNextAction: false)
            ? introFrame with { RoundRestarted = true, SoundEvents = sounds.Events() } : introFrame;
    }

    // Every presentation between the actor step and collision submits its own
    // Explod list. Reuse the actual clock fraction without advancing the objects.
    private void SamplePendingExplods()
    {
        foreach (var actor in AllRootActors())
            if (!actor.ExecutionDisabled) actor.State.SamplePendingExplods(gameTime, cameraInterpolation);
        foreach (var owner in HelperEffectOwners()) owner.SamplePendingExplods(gameTime, cameraInterpolation);
    }
}
