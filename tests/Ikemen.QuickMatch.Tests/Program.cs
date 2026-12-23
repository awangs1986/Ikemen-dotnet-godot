using System.IO.Compression;
using Ikemen.Core;
using Ikemen.Core.Combat;

var game = Directory.CreateTempSubdirectory("ikemen-quick-match-").FullName;
try
{
    ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), game);
    const string fighter = "chars/hit-confirm/robot.def";
    if (args is ["--offline-rollback-audit-only"])
    {
        OfflineRollbackAuditChecks.Run(game, fighter);
        return;
    }
    if (args is ["--debug-state-only"])
    {
        DebugModeStateChecks.Run(game, fighter);
        return;
    }
    if (args is ["--debug-selectors-only"])
    {
        DebugModeContractChecks.Run(game, fighter);
        return;
    }
    if (args is ["--command-ingress-only"])
    {
        CommandIngressChecks.Run(game, fighter);
        return;
    }
    if (args is ["--legacy-command-buffer-only"])
    {
        LegacyCommandBufferChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hit-palette-only"])
    {
        HitPaletteChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitdef-var-only"])
    {
        HitDefVarChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-contact-only"])
    {
        HitVarContactChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-air-attr-only"])
    {
        HitVarAirAttrChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-fall-shake-only"])
    {
        HitVarFallShakeChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-source-only"])
    {
        HitVarSourceChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-reaction-only"])
    {
        HitVarReactionChecks.Run(game, fighter);
        return;
    }
    if (args is ["--life-owner-only"])
    {
        LifeOwnerChecks.Run(game, fighter);
        return;
    }

    if (args is ["--defense-owner-only"])
    {
        DefenseOwnerChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitdef-friction-only"])
    {
        HitDefFrictionChecks.Run(game, fighter);
        return;
    }
    if (args is ["--zero-life-owner-only"])
    {
        ZeroLifeOwnerChecks.Run(game, fighter);
        return;
    }

    if (args is ["--hitvar-friction-only"])
    {
        HitVarFrictionChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-recovery-only"])
    {
        HitVarRecoveryChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hitvar-timing-only"])
    {
        HitVarTimingChecks.Run(game, fighter);
        return;
    }
    if (args is ["--same-frame-throw-only"])
    {
        SameFrameThrowChecks.Run(game, fighter);
        return;
    }
    if (args is ["--projectile-only"])
    {
        ProjectileContactChecks.Run(game, fighter);
        return;
    }
    if (args is ["--projectile-snapshot-only"])
    {
        CombatSnapshotChecks.CheckProjectileExpiry(game);
        return;
    }
    if (args is ["--debug-clipboard-cycle-only"])
    {
        DebugClipboardSelectionChecks.Run(game, fighter);
        return;
    }
    if (args is ["--debug-reload-fps-only"])
    {
        DebugReloadAndFpsChecks.Run(game, new MatchSetup(fighter, fighter, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini"));
        return;
    }
    if (args is ["--archive-only"])
    {
        ArchiveContentChecks.Run(game, fighter);
        return;
    }
    if (args is ["--modify-sound-pan-only"])
    {
        ModifySoundChecks.CheckPanIdentity(game, fighter);
        return;
    }
    if (args is ["--move-hit-player-only"])
    {
        MoveHitPlayerChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hit-filter-redirect-only"])
    {
        HitFilterRedirectChecks.Run(game, fighter);
        return;
    }
    if (args is ["--helper-pause-slot-only"])
    {
        HelperPauseSlotChecks.Run(game, fighter);
        return;
    }
    if (args is ["--hit-attribute-triggers-only"])
    {
        HitAttributeTriggerChecks.Run(game, fighter);
        return;
    }
    if (args is ["--helper-win-trigger-only"])
    {
        HelperWinTriggerChecks.Run(game, fighter);
        return;
    }
    if (args is ["--tick-rate-only"])
    {
        CombatSnapshotChecks.CheckTicksPerSecond(game, fighter);
        return;
    }
    if (args is ["--fight-time-only"])
    {
        CombatSnapshotChecks.CheckFightTime(game, fighter);
        return;
    }
    if (args is ["--helper-state-slot-only"])
    {
        HelperStateSlotChecks.Run(game, fighter);
        return;
    }
    if (args is ["--ancestor-distance-only"])
    {
        CombatSnapshotChecks.CheckAncestorDistance(game, fighter);
        return;
    }
    if (args is ["--creation-index-only"])
    {
        CombatSnapshotChecks.CheckCreationIndex(game, fighter);
        return;
    }
    if (args is ["--last-player-id-only"])
    {
        CombatSnapshotChecks.CheckLastPlayerId(game, fighter);
        return;
    }
    if (args is ["--fight-preload-only"])
    {
        FightMediaPreloadChecks.Run(game, fighter);
        return;
    }
    if (args is ["--legacy-cns-parameters-only"])
    {
        LegacyCnsParameterChecks.Run(game, fighter);
        return;
    }
    if (args is ["--synchronized-host-only"])
    {
        SynchronizedHostChecks.Run(game, fighter);
        return;
    }
    if (args is ["--debug-life-slots-only"])
    {
        FightDebugChecks.CheckLifeSlots(game, fighter);
        return;
    }
    if (args is ["--script-console-bank-only"])
    {
        ScriptConsoleBankChecks.Run(game, fighter);
        return;
    }
    if (args is ["--clipboard-redirect-only"])
    {
        ClipboardRedirectChecks.Run(game, fighter);
        return;
    }
    if (args is ["--helper-entry-history-only"])
    {
        HelperEntryHistoryChecks.Run(game, fighter);
        return;
    }
    if (args is ["--explod-helper-binding-fork-only"])
    {
        ExplodHelperBindingForkChecks.Run(game, fighter);
        return;
    }
    if (args is ["--character-data-only"])
    {
        CharacterDataChecks.Run(game, fighter);
        return;
    }
    var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
        "reference/config.ini", matchWins: 2);
    if (args is ["--animelem-interval-only"])
    {
        CheckLegacyAnimationIntervals(game, definition.Setup);
        return;
    }
    if (args is ["--win-icon-owner-slot-only"])
    {
        WinIconOwnerSlotChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--redirect-console-only"])
    {
        RedirectConsoleChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--range-console-only"])
    {
        RangeConsoleChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--life-sharing-only"])
    {
        LifeSharingChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--round-result-side-only"])
    {
        RoundResultSideChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--combo-version-only"])
    {
        var comboTape = CombatInputTape.Read(Path.Combine(AppContext.BaseDirectory, "keyboard.json"));
        FightComboChecks.CheckVersionedLayout(game, definition.Setup, comboTape, emit: true);
        return;
    }
    if (args is ["--stage-remap-only"])
    {
        StageRemapChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-palette-control-only"])
    {
        StagePaletteControlChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-link-only"])
    {
        StagePositionLinkChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-sine-control-only"])
    {
        StageSineControlChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-anim-control-only"])
    {
        StageAnimationControlChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-motion-control-only"])
    {
        StageMotionControlChecks.Run(game, definition.Setup);
        StageBackgroundControlChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-motion-only"])
    {
        StageBackgroundMotionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--palfx-wave-only"])
    {
        PaletteWaveChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--palfx-var-only"])
    {
        CharacterPaletteVariableChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--helper-team-meters-only"])
    {
        HelperTeamMeterChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--helper-chain-only"])
    {
        HelperChainChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--helper-spawn-only"])
    {
        HelperSpawnChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--fightfx-cast-prefix-only"])
    {
        TransformSpriteChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--fightfx-animation-prefix-only"])
    {
        FightFxAnimationPrefixChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-art-only"])
    {
        ExplodArtChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-depth-only"])
    {
        ExplodDepthChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-palfx-only"])
    {
        ExplodPalFxChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-palette-only"])
    {
        ExplodPaletteChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-projection-only"])
    {
        ExplodProjectionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-motion-only"])
    {
        ExplodMotionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-timers-only"])
    {
        ExplodTimerChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-interpolation-only"])
    {
        ExplodInterpolationChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--explod-frame-only"])
    {
        ExplodFrameSelectionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--game-option-only"])
    {
        GameOptionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--motif-var-only"])
    {
        MotifVarChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--modify-stage-zoom-only"])
    {
        StageCameraChecks.CheckRuntimeZoom(game, definition.Setup);
        return;
    }
    if (args is ["--modify-stage-y-only"])
    {
        StageCameraChecks.CheckRuntimeVertical(game, definition.Setup);
        return;
    }
    if (args is ["--modify-stage-depth-only"])
    {
        StageVariableChecks.CheckDepthEdits(game, definition.Setup);
        return;
    }
    if (args is ["--modify-stage-start-only"])
    {
        StageVariableChecks.CheckStartEdits(game, definition.Setup);
        return;
    }
    if (args is ["--modify-stage-limits-only"])
    {
        StageCameraChecks.CheckRuntimeLimits(game, definition.Setup);
        return;
    }
    if (args is ["--stage-var-profile-only"])
    {
        StageVariableChecks.CheckProfile(game, definition.Setup);
        return;
    }
    if (args is ["--motif-overlay-only"])
    {
        MotifOverlayChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--quickvs-commit-only"])
    {
        try { QuickVersusCommitChecks.Run(game, definition.Setup); }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = error is QuickVersusCommitChecks.Difference ? 1 : 2;
        }
        return;
    }
    if (args is ["--combat-phase-only"])
    {
        try { CombatPhaseChecks.Run(game, definition.Setup); }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return;
    }
    if (args is ["--collision-phase-only"])
    {
        try { CollisionPhaseChecks.Run(game, definition.Setup); }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = error is CollisionPhaseChecks.Difference ? 1 : 2;
        }
        return;
    }
    if (args is ["--player-push-team-only"])
    {
        PlayerPushTeamChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--continue-motif-only"])
    {
        ContinueMotifStateChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--undefined-numeric-only"])
    {
        UndefinedNumericChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--target-state-owner-only"])
    {
        TargetStateOwnerChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--command-bank-only"])
    {
        OrdinaryCommandBankChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--command-author-only"])
    {
        CommandAuthorChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--self-command-only"])
    {
        SelfCommandChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--zss-boundary-only"])
    {
        ZssBoundaryChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--modify-player-clocks-only"])
    {
        ModifyPlayerChecks.CheckPauseAndProtection(game, definition.Setup);
        return;
    }
    if (args is ["--modify-player-only"])
    {
        ModifyPlayerChecks.Run(game, definition.Setup);
        ModifyPlayerChecks.CheckHelperIdentity(game, definition.Setup);
        ModifyPlayerChecks.CheckAlive(game, definition.Setup);
        ModifyPlayerChecks.CheckAttackDefense(game, definition.Setup);
        ModifyPlayerChecks.CheckPublicNames(game, definition.Setup);
        ModifyPlayerChecks.CheckTeamSide(game, definition.Setup);
        ModifyPlayerChecks.CheckAiControl(game, definition.Setup);
        return;
    }
    if (args is ["--variable-operands-only"])
    {
        VariableOperandChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--redirect-posset-only"])
    {
        RedirectPosSetChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--settlement-life-only"])
    {
        SettlementLifeChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--noko-owner-only"])
    {
        NoKoOwnerChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--target-red-owner-only"])
    {
        TargetRedLifeOwnerChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--shared-red-bounds-only"])
    {
        SharedRedBoundsChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--ai-assertions-only"])
    {
        AiAssertionChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--camera-freeze-only"])
    {
        StageCameraChecks.CheckCameraFreeze(game, definition.Setup);
        return;
    }
    if (args is ["--no-intro-reset-only"])
    {
        EnvironmentColorChecks.CheckNoIntroReset(game, definition.Setup);
        return;
    }
    if (args is ["--timer-freeze-only"])
    {
        EnvironmentColorChecks.CheckTimerFreeze(game, definition.Setup);
        return;
    }
    if (args is ["--draw-under-only"])
    {
        DrawUnderChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--stage-draw-flags-only"])
    {
        EnvironmentColorChecks.CheckStageDrawFlags(game, definition.Setup);
        return;
    }
    if (args is ["--stage-placement-only"])
    {
        StageVariableChecks.CheckLocalizedPlacement(game, definition.Setup);
        return;
    }
    if (args is ["--stage-localcoord-only"])
    {
        StageVariableChecks.CheckLocalCoordinates(game, definition.Setup);
        return;
    }
    if (args is ["--alpha-only"])
    {
        TransparencyChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--draw-pal-only"])
    {
        DrawPalChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--sprite-var-only"])
    {
        SpritePlayerChecks.CheckSpriteVariables(game, definition.Setup);
        return;
    }
    if (args is ["--command-snapshot-only"])
    {
        CombatSnapshotChecks.CheckIndependentCommandBuffers(game);
        return;
    }
    if (args is ["--state-transition-facing-only"])
    {
        StateTransitionFacingChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--shared-changeanim-only"])
    {
        SharedChangeAnimChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--script-checkpoint-only"])
    {
        ScriptCheckpointChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--character-fx-pack-only"])
    {
        CharacterFightEffectChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--fightfx-sound-prefix-only"])
    {
        FightFxSoundPrefixChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--sound-operand-order-only"])
    {
        SoundOperandOrderChecks.Run(game, definition.Setup);
        return;
    }
    if (args is ["--sound-priority-only"])
    {
        ModifySoundChecks.CheckPriority(game, fighter);
        return;
    }
    if (args is ["--music-readback-only"])
    {
        MatchMusicChecks.CheckScriptReadback(game, definition.Setup);
        return;
    }
    CombatSnapshotChecks.CheckCreationIndex(game, fighter);
    ModifyPlayerChecks.Run(game, definition.Setup);
    ModifyPlayerChecks.CheckHelperIdentity(game, definition.Setup);
    ModifyPlayerChecks.CheckAlive(game, definition.Setup);
    ModifyPlayerChecks.CheckAttackDefense(game, definition.Setup);
    ModifyPlayerChecks.CheckPublicNames(game, definition.Setup);
    ModifyPlayerChecks.CheckTeamSide(game, definition.Setup);
    LifeSharingChecks.Run(game, definition.Setup);
    ModifyPlayerChecks.CheckAiControl(game, definition.Setup);
    ModifyPlayerChecks.CheckPauseAndProtection(game, definition.Setup);
    RoundResultSideChecks.Run(game, definition.Setup);
    RollbackMatchChecks.Run(game);
    MoveHitPlayerChecks.Run(game, fighter);
    LegacyCommandBufferChecks.Run(game, fighter);
    CombatPhaseChecks.Run(game, definition.Setup);
    QuickVersusCommitChecks.Run(game, definition.Setup);
    CollisionPhaseChecks.Run(game, definition.Setup);
    PlayerPushTeamChecks.Run(game, definition.Setup);
    OrdinaryCommandBankChecks.Run(game, definition.Setup);
    CommandAuthorChecks.Run(game, definition.Setup);
    SelfCommandChecks.Run(game, definition.Setup);
    TargetStateOwnerChecks.Run(game, definition.Setup);
    UndefinedNumericChecks.Run(game, definition.Setup);
    MotifVarChecks.Run(game, definition.Setup);
    GameOptionChecks.Run(game, definition.Setup);
    ContinueMotifStateChecks.Run(game, definition.Setup);
    MotifOverlayChecks.Run(game, definition.Setup);
    OfflineRollbackAuditChecks.Run(game, fighter);
    FightMediaPreloadChecks.Run(game, fighter);
    LegacyCnsParameterChecks.Run(game, fighter);
    SynchronizedHostChecks.Run(game, fighter);
    CharacterDataChecks.Run(game, fighter);
    HelperSpawnChecks.Run(game, definition.Setup);
    HelperChainChecks.Run(game, definition.Setup);
    HelperTeamMeterChecks.Run(game, definition.Setup);
    HelperEntryHistoryChecks.Run(game, fighter);
    ExplodHelperBindingForkChecks.Run(game, fighter);
    ExplodFrameSelectionChecks.Run(game, definition.Setup);
    ExplodInterpolationChecks.Run(game, definition.Setup);
    ExplodTimerChecks.Run(game, definition.Setup);
    ExplodMotionChecks.Run(game, definition.Setup);
    ExplodProjectionChecks.Run(game, definition.Setup);
    ExplodPaletteChecks.Run(game, definition.Setup);
    ExplodPalFxChecks.Run(game, definition.Setup);
    ExplodDepthChecks.Run(game, definition.Setup);
    ExplodArtChecks.Run(game, definition.Setup);
    FightFxAnimationPrefixChecks.Run(game, definition.Setup);
    ClipboardRedirectChecks.Run(game, fighter);
    HitAttributeTriggerChecks.Run(game, fighter);
    LifeOwnerChecks.Run(game, fighter);
    HitFilterRedirectChecks.Run(game, fighter);
    DefenseOwnerChecks.Run(game, fighter);
    StageVariableChecks.CheckLocalCoordinates(game, definition.Setup);
    ZeroLifeOwnerChecks.Run(game, fighter);
    StageVariableChecks.CheckLocalizedPlacement(game, definition.Setup);
    StageVariableChecks.Run(game, definition.Setup);
    StageVariableChecks.CheckStartEdits(game, definition.Setup);
    StageVariableChecks.CheckDepthEdits(game, definition.Setup);
    StageVariableChecks.CheckProfile(game, definition.Setup);
    StageConstantChecks.Run(game, definition.Setup);
    CharacterConstantChecks.Run(game, definition.Setup);
    StageBackgroundChecks.Run(game, definition.Setup);
    StageBackgroundMotionChecks.Run(game, definition.Setup);
    StageMotionControlChecks.Run(game, definition.Setup);
    StageSineControlChecks.Run(game, definition.Setup);
    StagePositionLinkChecks.Run(game, definition.Setup);
    StagePaletteControlChecks.Run(game, definition.Setup);
    StageRemapChecks.Run(game, definition.Setup);
    StageAnimationControlChecks.Run(game, definition.Setup);
    StageCameraChecks.Run(game, definition.Setup);
    HelperPauseSlotChecks.Run(game, fighter);
    StageCameraChecks.CheckRuntimeZoom(game, definition.Setup);
    StageCameraChecks.CheckRuntimeVertical(game, definition.Setup);
    StageCameraChecks.CheckRuntimeLimits(game, definition.Setup);
    SettlementLifeChecks.Run(game, definition.Setup);
    AiAssertionChecks.Run(game, definition.Setup);
    NoKoOwnerChecks.Run(game, definition.Setup);
    VariableOperandChecks.Run(game, definition.Setup);
    RedirectPosSetChecks.Run(game, definition.Setup);
    SharedRedBoundsChecks.Run(game, definition.Setup);
    TargetRedLifeOwnerChecks.Run(game, definition.Setup);
    RangeConsoleChecks.Run(game, definition.Setup);
    RedirectConsoleChecks.Run(game, definition.Setup);
    WinIconOwnerSlotChecks.Run(game, definition.Setup);
    StageCameraChecks.CheckCameraFreeze(game, definition.Setup);
    StageCameraChecks.CheckVerticalOpening(game, definition.Setup);
    CameraZoomEffectChecks.Run(game, definition.Setup);
    StageBackgroundControlChecks.Run(game, definition.Setup);
    EnvironmentColorChecks.Run(game, definition.Setup);
    EnvironmentColorChecks.CheckTimerFreeze(game, definition.Setup);
    EnvironmentColorChecks.CheckNoIntroReset(game, definition.Setup);
    EnvironmentColorChecks.CheckStageDrawFlags(game, definition.Setup);
    DrawUnderChecks.Run(game, definition.Setup);
    AllPaletteChecks.Run(game, definition.Setup);
    ActorPaletteOwnershipChecks.Run(game, definition.Setup);
    PaletteWaveChecks.Run(game, definition.Setup);
    CharacterPaletteVariableChecks.Run(game, definition.Setup);
    HitChainChecks.Run(game, fighter);
    HitVarChainChecks.Run(game, fighter);
    HitVarTimingChecks.Run(game, fighter);
    HitVarRecoveryChecks.Run(game, fighter);
    HitDefVarChecks.Run(game, fighter);
    HitVarContactChecks.Run(game, fighter);
    HitVarAirAttrChecks.Run(game, fighter);
    HitVarFallShakeChecks.Run(game, fighter);
    HitVarSourceChecks.Run(game, fighter);
    HitVarReactionChecks.Run(game, fighter);
    HitDefFrictionChecks.Run(game, fighter);
    HitVarFrictionChecks.Run(game, fighter);
    FallVelocityEditChecks.Run(game, fighter);
    HitVelocityRedirectChecks.Run(game, fighter);
    TurnRedirectChecks.Run(game, fighter);
    CtrlSetRedirectChecks.Run(game, fighter);
    PosFreezeChecks.Run(game, fighter);
    HitPriorityChecks.Run(game, fighter);
    SameFrameThrowChecks.Run(game, fighter);
    SpriteRemapChecks.Run(game, definition.Setup);
    SignTriggerChecks.Run(game, definition.Setup);
    MathTriggerChecks.Run(game, definition.Setup);
    HelperStateSlotChecks.Run(game, fighter);
    AnimationTriggerChecks.Run(game, definition.Setup);
    SharedChangeAnimChecks.Run(game, definition.Setup);
    StateTransitionFacingChecks.Run(game, definition.Setup);
    SpritePlayerChecks.Run(game, definition.Setup);
    SpritePlayerChecks.CheckSpriteVariables(game, definition.Setup);
    DrawPalChecks.Run(game, definition.Setup);
    ZssBoundaryChecks.Run(game, definition.Setup);
    AnalogVectorChecks.Run(game, definition.Setup);
    ShiftInputChecks.Run(game, definition.Setup);
    TransparencyChecks.Run(game, definition.Setup);
    TransformSpriteChecks.Run(game, definition.Setup);
    CombatParameterChecks.Run(game, definition.Setup);
    CheckCnsDiagnosticLocations(game, fighter);
    CheckMissingAnimationElement(game, definition.Setup);
    CheckLegacyAnimationIntervals(game, definition.Setup);
    // Pinned Go 81c6da71, rounds observer, robot keyboard fixture; change only setCom(player, 0) to 8.
    var match = definition.Start(783, 8, 8);
    var expected = new Dictionary<int, (int Random, int P1, int P2, int Life2)>
    {
        [0] = (1595652888, 0, 0, 130), [9] = (1639706603, 12, 0, 130),
        [59] = (667553998, 50, 10, 130), [199] = (628129539, 20, 210, 130),
        [399] = (919561921, 0, 210, 130), [599] = (1018157243, 12, 50, 65)
    };
    using var trace = new MemoryStream();
    using var writer = new BinaryWriter(trace);
    for (int i = 0; i < 600; i++)
    {
        var frame = match.Step(new(i, InputBits.None, InputBits.None));
        writer.Write(i);
        writer.Write(frame.Tick);
        writer.Write(frame.RngState);
        writer.Write(frame.RoundState);
        writer.Write(frame.Time);
        foreach (var player in new[] { frame.Player1, frame.Player2 })
        {
            writer.Write(player.State);
            writer.Write(player.StateTime);
            writer.Write(player.Action);
            writer.Write(player.Position.X);
            writer.Write(player.Position.Y);
            writer.Write(player.Position.Z);
            writer.Write(player.Life);
        }
        if (!expected.TryGetValue(i, out var reference)) continue;
        var actual = (frame.RngState, frame.Player1.State, frame.Player2.State, frame.Player2.Life);
        if (actual != reference) throw new Exception($"CPU frame {i}: expected {reference}, got {actual}.");
    }
    var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(trace.ToArray()));
    if (digest != "660493CA768746B8CE2DF6F5F31700BF820452E9C3F436567D7408F7D1269959")
        throw new Exception($"600 original CPU frames differ: {digest}.");
    Console.WriteLine("PASS two CPU slots move and fight on the pinned Go frame schedule");

    // Windows original release/observer, both slots using the same robot, palettes 1 and 2.
    // The official f_printTable includes process-local table addresses; keep every other field and nesting.
    var tape = CombatInputTape.Read(Path.Combine(AppContext.BaseDirectory, "keyboard.json"));
    CheckHitShakePresentation(definition, tape);
    FightComboChecks.CheckVersionedLayout(game, definition.Setup, tape);
    FightComboChecks.Run(game, definition.Setup, tape);
    FightDebugChecks.CheckLifeSlots(game, fighter);
    FightDebugChecks.Run(definition);
    FightDebugChecks.CheckLifebarScriptFlag(game, definition.Setup);
    FightDebugChecks.CheckWireframeScriptFlag(game, definition.Setup);
    FightDebugChecks.CheckCollisionDisplay(game, definition.Setup);
    FightDebugChecks.CheckDebugRoundReset(game, definition.Setup);
    FightDebugChecks.CheckMaximumPower(game, fighter);
    DebugClipboardSelectionChecks.Run(game, fighter);
    DebugReloadAndFpsChecks.Run(game, definition.Setup);
    var session = definition.Start(tape.Seed);
    var log = new QuickMatchLog(definition, 0, 0, 1, 2);
    string output = Path.Combine(game, "quick-match.log");
    bool prematureWriteRejected = false;
    try { log.Write(output); }
    catch (InvalidOperationException) { prematureWriteRejected = true; }
    if (!prematureWriteRejected || File.Exists(output)) throw new Exception("Incomplete match produced a log.");

    var interrupted = definition.Start(tape.Seed);
    var interruptedLog = new QuickMatchLog(definition, 0, 0, 1, 2);
    interruptedLog.Observe(interrupted.Step(tape.Frames[0]));
    string interruptedOutput = Path.Combine(game, "interrupted-quick-match.log");
    interruptedLog.WriteInterrupted(interruptedOutput, interrupted);
    string partial = File.ReadAllText(interruptedOutput);
    if (!partial.Contains("[\"MatchTime\"] => 0", StringComparison.Ordinal) ||
        !partial.Contains("[\"WinSide\"] => -1", StringComparison.Ordinal) ||
        !partial.Contains("[\"LastRound\"] => 0", StringComparison.Ordinal) ||
        partial.Contains("[\"Fighters\"]", StringComparison.Ordinal))
        throw new Exception("An interrupted quick match should only report statistics already recorded.");
    Console.WriteLine("PASS an explicit pause exit writes the original interrupted quick-match totals");

    foreach (var input in tape.Frames) log.Observe(session.Step(input));
    log.Write(output);
    CompareLog(output, "robot-keyboard-expected.txt");
    string blockedReport = Path.Combine(game, "missing-log-parent", "result.log");
    foreach (var (target, message) in new[] { ("", "destination is empty"), (blockedReport, blockedReport), (game, game) })
    {
        try
        {
            log.Write(target);
            throw new InvalidOperationException("An invalid report destination was accepted.");
        }
        catch (IOException problem) when (problem.Message.Contains(message, StringComparison.Ordinal)) { }
    }
    if (Directory.Exists(Path.GetDirectoryName(blockedReport)) || !File.Exists(output))
        throw new Exception("A failed log attempt changed a directory or an existing report.");

    Console.WriteLine("PASS keyboard match writes the same two-round stats as the Windows original");

    var shortRound = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
        "reference/config.ini", roundTimeTicks: 60, matchWins: 1, maxDraws: 0);
    session = shortRound.Start(783);
    log = new QuickMatchLog(shortRound, 0, 0, 1, 2);
    while (!session.Complete) log.Observe(session.Step(new(session.NextFrame, InputBits.None, InputBits.None)));
    log.Write(output);
    CompareLog(output, "robot-draw-expected.txt");
    Console.WriteLine("PASS the real timeout records the original winner, life, awarded wins and timer");
    QuickMatchPaletteChecks.Run(game, fighter);
    QuickMatchStartingStatsChecks.Run(game, fighter);
    QuickMatchTeamChecks.Run(game, fighter);
    VictoryQuoteChecks.Run(game, fighter);
    MatchMusicChecks.Run(game, definition.Setup);
    var training = shortRound.StartTraining(tape.Seed);
    CombatFrame? opening = null;
    while (training.IntroPending) opening = training.StepIntro();
    if (opening is null || opening.Time != -1 || opening.Player1.Hit.Power == 0 || opening.Player2.Hit.Power == 0)
        throw new Exception("Training must begin untimed and give both sides their starting power.");
    bool sawLethalDamage = false, recovered = false;
    for (int i = 0; i < 540; i++)
    {
        var input = i < tape.Frames.Count ? tape.Frames[i] : new(i, InputBits.None, InputBits.None);
        var frame = training.Step(input);
        if (frame.Time != -1 || frame.Round.Number != 1 || frame.Round.Finish != RoundFinish.Pending || training.Complete)
            throw new Exception($"Training ended or changed its time at frame {i}.");
        sawLethalDamage |= frame.Player1.Life == 0 || frame.Player2.Life == 0;
        if (sawLethalDamage)
            recovered |= frame.Player1.Life == frame.Player1.MaximumLife && frame.Player2.Life == frame.Player2.MaximumLife;
    }
    if (!sawLethalDamage || !recovered)
        throw new Exception("Training must survive a lethal hit and restore the fighters after recovery.");
    Console.WriteLine("PASS Training starts at full power, never counts down or finishes after lethal damage, and restores life");

    TrainingDummyChecks.Run(game, shortRound, tape);
    CheckGameVarLifePersistence(game, fighter);
    ModifySoundChecks.Run(game, fighter);
    SoundOperandOrderChecks.Run(game, definition.Setup);
    FightFxSoundPrefixChecks.Run(game, definition.Setup);
    CharacterFightEffectChecks.Run(game, definition.Setup);
    HitPaletteChecks.Run(game, fighter);
    ModifySoundChecks.CheckPanIdentity(game, fighter);
    ImpactSoundChecks.Run(game, fighter);
    ProjectileContactChecks.Run(game, fighter);
    CheckFightText(game, fighter);
    RemoveTextChecks.Run(game, definition.Setup);
    MatchRestartChecks.Run(game, definition.Setup);
    MatchAssetReloadChecks.Run(game, definition.Setup);
    ScriptConsoleBankChecks.Run(game, fighter);
    ScriptCheckpointChecks.Run(game, definition.Setup);
    ModifyTextChecks.Run(game, definition.Setup);
    LifebarActionFontChecks.Run(game, definition.Setup);
    RoundAnnouncementChecks.Run(game, fighter, tape);
    KnockoutSlowdownChecks.Run(game, fighter, tape);
    FightWinCountChecks.Run(game, definition, tape);
    CombatSnapshotChecks.Run(game, definition, tape);
    CombatSnapshotChecks.CheckAncestorDistance(game, fighter);
    CombatSnapshotChecks.CheckLastPlayerId(game, fighter);
    CombatSnapshotChecks.CheckTicksPerSecond(game, fighter);
    CombatSnapshotChecks.CheckFightTime(game, fighter);
    FallDefenseChecks.Run(game, fighter);
    TurnsRosterChecks.Run(game, fighter);
    SimulChecks.Run(game, fighter);
    HelperWinTriggerChecks.Run(game, fighter);
    TagTeamChecks.Run(game, fighter);
    ArcadeMusicChecks.Run(game);
    SurvivalCampaignChecks.Run(game);

    string moves = Path.Combine(game, "chars", "hit-confirm", "round.cns");
    File.WriteAllText(moves, File.ReadAllText(moves).Replace("attr = S, NA", "attr = S, SA")
        .Replace("damage = 65, 0", "damage = 65, 0\nscore = 7.75, 3.75"));
    var scored = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
        "reference/config.ini", matchWins: 2);
    session = scored.Start(tape.Seed);
    log = new QuickMatchLog(scored, 0, 0, 1, 2);
    foreach (var input in tape.Frames) log.Observe(session.Step(input));
    log.Write(output);
    string result = File.ReadAllText(output);
    // Two scoring contacts per round; stats.go truncates each side's subtotal before summing rounds.
    if (!System.Text.RegularExpressions.Regex.IsMatch(result, @"\[""TotalScore""\] => table: \w+ \{\s+\[1\] => 30\s+\[2\] => 14")
        || result.Split("[\"WinSpecial\"] => true").Length != 3)
        throw new Exception("Changing a move's score and hit type did not change the settled match statistics.");
    Console.WriteLine("PASS the match log reflects the game's scoring and special-finisher rules");

    CheckCharacterMaps(game, fighter);
}
finally
{
    Directory.Delete(game, true);
}

static void CheckHitShakePresentation(MatchDefinition definition, CombatInputTape tape)
{
    var match = definition.Start(tape.Seed);
    var shakenSlots = new HashSet<int>();
    bool sawUnshiftedShake = false;
    foreach (var input in tape.Frames)
    {
        var frame = match.Step(input);
        foreach (var fighter in new[] { frame.Player1, frame.Player2 })
        {
            float foot = fighter.Position.X * fighter.StageScale + fighter.SpriteOffset.X;
            bool shake = fighter.Hit.Shake > 0;
            bool shifted = shake && (fighter.StateTime & 1) != 0;
            // This fixture has a 320-unit stage and a 320-unit game width.
            float expected = shifted ? foot - fighter.Facing : foot;
            if (fighter.SpriteOrigin.X != expected)
                throw new Exception($"Frame {frame.Frame}, P{fighter.Slot} draw X: expected {expected}, got {fighter.SpriteOrigin.X}.");
            if (shifted) shakenSlots.Add(fighter.Slot);
            sawUnshiftedShake |= shake && !shifted;
        }
    }
    if (shakenSlots.Count != 2 || !sawUnshiftedShake)
        throw new Exception("The input tape must exercise hit shake on both sides and both state-time parities.");
    Console.WriteLine("PASS hit shake offsets only the rendered fighter on odd reaction ticks, in both directions");
}


static void CheckMissingAnimationElement(string game, MatchSetup setup)
{
    string folder = Path.GetDirectoryName(setup.Player1)!;
    string fighter = Path.Combine(folder, "animation-element.def");
    File.WriteAllText(Path.Combine(game, fighter),
        File.ReadAllText(Path.Combine(game, setup.Player1)).Replace("st = moves.cns", "st = animation-element.zss"));
    File.WriteAllText(Path.Combine(game, folder, "animation-element.zss"), """
        [Statedef 200;
        type: S; movetype: A; physics: N;
        anim: 200; ctrl: 0; velset: 0, 0;]

        if animElem = 3 || animElem = 13 {
            posAdd { x: 10 }
        }
        """);

    var match = (setup with { Player1 = fighter }).Load(game).Start(783);
    // Action 200 has four elements. Element 3 starts after two frames of element 1 and one of element 2.
    int[] expectedPositions = [-52, -52, -52, -42, -42, -42];
    for (int tick = 0; tick < expectedPositions.Length; tick++)
    {
        var frame = match.Step(new(tick, tick == 0 ? InputBits.A : InputBits.None, InputBits.None));
        if (frame.Player1.State != 200 || frame.Player1.Position.X != expectedPositions[tick])
            throw new InvalidOperationException($"AnimElem at frame {tick}: expected state 200 at {expectedPositions[tick]}, got {frame.Player1.State} at {frame.Player1.Position.X}.");
    }
    Console.WriteLine("PASS legacy AnimElem advances only for the existing element on its first tick");
}

static void CheckLegacyAnimationIntervals(string game, MatchSetup setup)
{
    string folder = Path.GetDirectoryName(setup.Player1)!;
    string fighter = Path.Combine(folder, "animation-interval.def");
    File.WriteAllText(Path.Combine(game, fighter),
        File.ReadAllText(Path.Combine(game, setup.Player1)).Replace("st = moves.cns", "st = animation-interval.cns"));
    File.WriteAllText(Path.Combine(game, folder, "animation-interval.cns"), """
        [Statedef 200]
        type = S
        movetype = A
        physics = N
        anim = 200
        ctrl = 0
        velset = 0, 0

        [State 200, scalar control]
        type = PosAdd
        trigger1 = AnimElem = 2, = 0
        x = 0.0625

        [State 200, inclusive]
        type = PosAdd
        trigger1 = AnimElem = 2, = [0,1]
        x = 0.03125

        [State 200, mixed boundaries]
        type = PosAdd
        trigger1 = AnimElem = 2, (0,1]
        x = 0.125

        [State 200, negated and exclusive]
        type = PosAdd
        trigger1 = AnimElem = 2, != (-2,2)
        x = 0.25

        [State 200, absent animation element remains undefined]
        type = PosAdd
        trigger1 = AnimElem = 13, != [0,1]
        x = 0.5

        [State 200, inclusive lower only]
        type = PosAdd
        trigger1 = AnimElem = 2, = [-1,1)
        x = 1
        """);

    var match = (setup with { Player1 = fighter }).Load(game).Start(783);
    // Element 2 starts on game tick 2. Compare increments to expose each trigger independently.
    int[] expected = [8, 32, 35, 5, 8];
    float previous = -52;
    for (int tick = 0; tick < expected.Length; tick++)
    {
        var frame = match.Step(new(tick, tick == 0 ? InputBits.A : InputBits.None, InputBits.None));
        float x = frame.Player1.Position.X;
        if (frame.Player1.State != 200 || (x - previous) * 32 != expected[tick])
            throw new InvalidOperationException($"AnimElem intervals at tick {tick}: expected increment {expected[tick]}, got {(x - previous) * 32}.");
        previous = x;
    }
    Console.WriteLine("PASS legacy AnimElem integer suffix ranges preserve endpoints, negation and missing elements");
}

static void CheckGameVarLifePersistence(string game, string fighter)
{
    string definitionPath = Path.Combine(game, fighter);
    string original = File.ReadAllText(definitionPath);
    File.WriteAllText(definitionPath, original.Replace("st4 = round.cns", "st4 = round.cns\nst5 = mode-probe.zss"));
    string scriptPath = Path.Combine(Path.GetDirectoryName(definitionPath)!, "mode-probe.zss");
    File.WriteAllText(scriptPath, """
        [Statedef +1]
        DisplayToClipboard { text: "%d"; params: GameVar(persistlife) }
        """);
    try
    {
        var defaults = new MatchSetup(fighter, fighter, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini");
        var mode = new MatchModeContext(1, 1) { Name = "survival", PersistLife = true };
        var persistent = (defaults with { ModeContext = mode }).Load(game);
        var input = new TwoPlayerInputFrame(0, InputBits.None, InputBits.None);
        string replayPath = Path.Combine(game, "mode-probe-replay.json");
        DiagnosticReplay.Write(replayPath, persistent, 783, [input]);
        var replay = DiagnosticReplay.Read(replayPath);
        if (persistent.Start(783).Step(input).Player1.DebugClipboard is not ["1"] ||
            defaults.Load(game).Start(783).Step(input).Player1.DebugClipboard is not ["0"] ||
            replay.LoadDefinition(game).Start(783).Step(input).Player1.DebugClipboard is not ["1"])
            throw new Exception("GameVar(persistlife) did not use the current match's mode configuration.");

        try
        {
            replay.LoadDefinition(game, defaults with { ModeContext = mode with { PersistLife = false } });
            throw new Exception("A diagnostic replay accepted a different life-persistence rule.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("life persistence")) { }

        // FC-04: verify all 13 previously ignored MatchSetup fields reject mismatches while matching setup passes.
        _ = replay.LoadDefinition(game, persistent.Setup);
        var mutators = new (string Name, Func<MatchSetup, MatchSetup> Mutate)[]
        {
            ("LifePercentage", s => s with { LifePercentage = 50 }),
            ("AutoGuard", s => s with { AutoGuard = !(s.AutoGuard ?? false) }),
            ("Dizzy", s => s with { Dizzy = !(s.Dizzy ?? false) }),
            ("GuardBreak", s => s with { GuardBreak = !(s.GuardBreak ?? false) }),
            ("RedLife", s => s with { RedLife = !(s.RedLife ?? false) }),
            ("Player1Palette", s => s with { Player1Palette = (s.Player1Palette ?? 1) + 1 }),
            ("Player2Palette", s => s with { Player2Palette = (s.Player2Palette ?? 1) + 1 }),
            ("StereoEffects", s => s with { StereoEffects = !(s.StereoEffects ?? false) }),
            ("PanningRange", s => s with { PanningRange = (s.PanningRange ?? 30) + 10 }),
            ("Player1SimulPartners", s => s with { Player1SimulPartners = [new SimulPartner(fighter)] }),
            ("Player2SimulPartners", s => s with { Player2SimulPartners = [new SimulPartner(fighter)] }),
            ("Player1TagPartners", s => s with { Player1TagPartners = [new TagPartner(fighter)] }),
            ("Player2TagPartners", s => s with { Player2TagPartners = [new TagPartner(fighter)] }),
        };
        foreach (var (name, mutate) in mutators)
        {
            try
            {
                replay.LoadDefinition(game, mutate(persistent.Setup));
                throw new Exception($"FC-04 DiagnosticReplay.LoadDefinition ignored mismatch on {name}.");
            }
            catch (InvalidDataException) { }
        }
        Console.WriteLine("PASS GameVar life persistence is match-local and survives diagnostic replay");
        Console.WriteLine("PASS FC-04 DiagnosticReplay.LoadDefinition rejects all 13 MatchSetup field mismatches");
    }
    finally { File.WriteAllText(definitionPath, original); }
}

static void CheckFightText(string game, string fighter)
{
    string commandPath = Path.Combine(game, "chars/hit-confirm/fighter.cmd");
    string command = File.ReadAllText(commandPath);
    string definitionPath = Path.Combine(game, fighter);
    string character = File.ReadAllText(definitionPath);
    string zssPath = Path.Combine(game, "chars/hit-confirm/text-probe.zss");
    string configPath = Path.Combine(game, "reference/config.ini");
    string config = File.ReadAllText(configPath);
    try
    {
        File.WriteAllText(configPath, config.Replace("GameWidth = 320", "GameWidth = 640")
            .Replace("GameHeight = 240", "GameHeight = 360\nFightAspectWidth = 16\nFightAspectHeight = 9"));
        File.AppendAllText(commandPath, """

        [Statedef -4]
        [State -4, Refresh a caption]
        type = Text
        triggerall = PlayerNo = 1
        trigger1 = GameTime = [8,9]
        text = "North"
        font = -1
        align = 0
        layerno = 2
        pos = screenWidth * 0.5, screenHeight * 0.5
        scale = 0.5, 0.75

        [State -4, Sustain a caption]
        type = Text
        trigger1 = PlayerNo = 2 && GameTime = 8
        text = "South"
        removetime = 3
        """);
        CheckTextFrames();
        File.WriteAllText(commandPath, command);
        File.WriteAllText(definitionPath, character.Replace("st4 = round.cns", "st4 = round.cns\nst5 = text-probe.zss"));
        File.WriteAllText(zssPath, """
        [Statedef -4]
        if PlayerNo = 1 && GameTime = [8,9] {
            text {
                text: "North";
                font: -1;
                layerno: 2;
                align: 0;
                pos: screenWidth * 0.5, screenHeight * 0.5;
                scale: 0.5, 0.75;
            }
        }
        if PlayerNo = 2 && GameTime = 8 {
            text {
                text: "South";
                removetime: 3;
            }
        }
        """);
        CheckTextFrames();
        Console.WriteLine("PASS CNS and ZSS Text preserve authored lifetime, viewport triggers, alignment, scale, and player order");

        void CheckTextFrames()
        {
            var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini").StartLive(783);
            string[] expected = ["", "North South", "North South", "South", ""];
            for (int tick = 0; tick < 12; tick++)
            {
                var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                if (tick < 7) continue;
                var texts = frame.Texts ?? [];
                string label = string.Join(' ', texts.Select(item => item.Text));
                if (label != expected[tick - 7]) throw new Exception($"Fight text at tick {tick}: got '{label}'.");
                if (tick == 8 && texts[0] != new FightTextFrame("North", 2, 0, 160, 90, 0.5f, 0.75f, 320))
                    throw new Exception($"Wrong screen-relative caption at tick 8: {texts[0]}.");
            }
        }
    }
    finally
    {
        File.WriteAllText(commandPath, command);
        File.WriteAllText(definitionPath, character);
        File.WriteAllText(configPath, config);
    }
}

static void CheckCharacterMaps(string game, string fighter)
{
    string definition = Path.Combine(game, fighter);
    File.AppendAllText(definition, """

    [Map]
    WalkBias = 1.5
    PowerBias = 4

    [en.Map]
    WalkBias = 2.5
    """);
    string script = Path.Combine(Path.GetDirectoryName(definition)!, "moves.cns");
    File.AppendAllText(script, """

    [StateDef -4]
    [State -4, verify original AI levels and DEF map keys]
    type = MapSet
    trigger1 = RoundState = 2
    trigger1 = AILevel = 3 && AILevelF = 3.5
    trigger1 = map(WalkBias) = 2.5 && map(PowerBias) = 4 && map(Absent) = 0 && map(bias) = 0
    map = "Bias"
    value = 1.25

    [State -4, update this fighter only]
    type = MapAdd
    trigger1 = RoundState = 2
    trigger1 = AILevel = 3 && AILevelF = 3.5
    map(BIAS) = 0.125

    [State -4, first player has the value in the same tick]
    type = VelSet
    trigger1 = RoundState = 2 && AILevelF = 3.5
    x = map(bias)

    [State -4, second player has no entry]
    type = VelSet
    trigger1 = RoundState = 2 && AILevelF = 2.25 && AILevel = 2
    x = map(bias) + 2.25

    [State -4, suppress only the script-facing level]
    type = AssertSpecial
    trigger1 = RoundState = 2 && AILevelF = 2.25
    flag = NoAILevel

    [State -4, observe suppression on the same tick]
    type = VelAdd
    trigger1 = RoundState = 2 && AILevel = 0 && AILevelF = 0
    x = (3 + AILevelF) / 2 - 0.5
    """);
    var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def",
        "reference/fight.def", "reference/config.ini", roundTimeTicks: 2, matchWins: 2).Start(783, 3.5f, 2.25f);
    var frame = match.Step(new(0, InputBits.None, InputBits.None));
    if (frame.Player1.Velocity.X != 1.375f || frame.Player2.Velocity.X != 2.75f)
        throw new Exception($"AI level and character maps differ: {frame.Player1.Velocity.X} / {frame.Player2.Velocity.X}.");
    for (int i = 1; i <= 1200 && (frame.Round.Number == 1 || frame.RoundState != 2); i++)
        frame = match.Step(new(i, InputBits.None, InputBits.None));
    if (frame.Round.Number != 2 || frame.RoundState != 2 || frame.Player1.Velocity.X != 1.5f)
        throw new Exception($"Character map did not carry into round 2: {frame.Round.Number} / {frame.Player1.Velocity.X}.");
    Console.WriteLine("PASS fractional AI levels and per-fighter map writes are visible on the same tick and survive normal round changes");
}


static void CompareLog(string output, string expectedFile)
{
    static string Normalize(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.ReplaceLineEndings("\n"), @"table: 0x[0-9a-fA-F]+", "table");
    string expected = Normalize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, expectedFile)));
    string actual = Normalize(File.ReadAllText(output));
    if (actual == expected) return;
    string[] left = expected.Split('\n'), right = actual.Split('\n');
    int row = left.Zip(right).TakeWhile(pair => pair.First == pair.Second).Count();
    throw new Exception($"Original log line {row + 1} differs: {left.ElementAtOrDefault(row)} / {right.ElementAtOrDefault(row)}");
}

static void CheckCnsDiagnosticLocations(string game, string fighter)
{
    string dir = Path.GetDirectoryName(fighter)!;
    string diagnosticDefinition = Path.Combine(dir, "t40-vel-diagnostic.def");
    string diagnosticScript = Path.Combine(game, dir, "t40-vel-diagnostic.cns");
    string original = File.ReadAllText(Path.Combine(game, fighter));
    File.WriteAllText(Path.Combine(game, diagnosticDefinition),
        original.Replace("st4 = round.cns", "st4 = round.cns\nst5 = t40-vel-diagnostic.cns"));
    const string script = "[Statedef 7010]\ntype = S\n[State 7010, velocities]\ntype = VelSet\nx = %\ntrigger1 = 1\n";
    Reject(script, "x", sourceLine: 5, reportedLine: 8);
    Reject(script.TrimEnd('\n'), "x", sourceLine: 5, reportedLine: 7);
    Reject(script + "; lane\n[Statedef 7011]\ntype = S\n", "x", sourceLine: 5, reportedLine: 7);
    Reject(script.Replace("trigger1 = 1", "trigger1 = ("), "trigger1", sourceLine: 6, reportedLine: 6);
    Console.WriteLine("PASS CNS diagnostics distinguish the authored field from the original controller read cursor");

    void Reject(string input, string field, int sourceLine, int reportedLine)
    {
        File.WriteAllText(diagnosticScript, input);
        try
        {
            _ = MatchDefinition.Load(game, diagnosticDefinition, fighter, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini");
        }
        catch (Ikemen.Core.States.StateCompileException error) when
            (error.Diagnostic.Field == field && error.Diagnostic.SourceLine == sourceLine &&
             error.Diagnostic.ReportedLine == reportedLine &&
             error.Diagnostic.Source.EndsWith("t40-vel-diagnostic.cns", StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException($"Missing expected diagnostic {field} at {sourceLine}/{reportedLine}.");
    }
}
