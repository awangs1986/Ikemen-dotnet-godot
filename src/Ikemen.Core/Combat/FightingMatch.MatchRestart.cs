// Ikemen GO v1.0.0 system.go runMatch, resetRound and RoundStartBackup.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.IO;
using System.Linq;
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

internal readonly record struct MatchRestartRequest(int ReloadSlots, int WrittenReloadSlots, string? StageDefinition,
    string?[] CharacterDefinitions, int PreserveSlots, int?[] Palettes, bool ResetMatch, string CallerDefinition, string Location);

public sealed partial class FightingMatch
{
    private const int AllPlayerReloadSlots = 0xFF;
    private FightingMatch? firstRoundStart, currentRoundStart;
    private bool roundResetRequested, matchResetRequested, externalInput, rollbackInput;
    private bool reloadStageRequested, reloadFightScreenRequested, resetTrainingOnReload;
    private string? assetReloadRequested;
    private int reloadSlots;
    private MatchSetup? initialAssetSelection;
    private MatchAssetOverrides? assetOverrides;
    private int preserveRestartSlots;

    /// <summary>True after the triggering tick. The host can replace the attempt before sampling input again.</summary>
    public bool AssetRestartPending { get; private set; }

    /// <summary>
    /// Queues a local Shift+F4 full match reload from disk (upstream <c>script.go:5864</c> <c>reload()</c>
    /// and <c>debug.lua:40</c>): marks all fighter slots, stage, and fight screen for reload and flags
    /// training settings to reset on the replacement match.
    /// </summary>
    public bool RequestDebugReload()
    {
        if (externalInput || rollbackInput || startedPostMatch || advancedSettlement || Complete)
            return false;
        reloadSlots = AllPlayerReloadSlots;
        reloadStageRequested = true;
        reloadFightScreenRequested = true;
        resetTrainingOnReload = trainingDummy is not null;
        preserveRestartSlots = 0;
        assetReloadRequested = "debug:reload";
        AssetRestartPending = true;
        return true;
    }

    /// <summary>Loads a complete replacement attempt, leaving this match intact if a dependency fails.</summary>
    public (MatchDefinition Definition, FightingMatch Match) RestartAssets()
    {
        if (!AssetRestartPending) throw new InvalidOperationException("No battle assets are scheduled for reload.");
        var original = initialAssetSelection ?? definition.Setup;
        var selection = assetOverrides?.Apply(original) ?? original;
        int? nextTrainingDifficulty = resetTrainingOnReload
            ? initialTrainingDifficulty ?? trainingDummy?.Settings.AiLevel
            : trainingDummy?.Settings.AiLevel;
        MatchDefinition assets;
        FightingMatch next;
        try
        {
            assets = definition.ReloadBattleAssets(selection, reloadSlots, reloadStageRequested, reloadFightScreenRequested)
                .WithMaximumPower(MaximumPower)
                .WithLogicTicksPerSecond(definition.LogicTicksPerSecond);
            if (definition.DebugRoundResetEnabled) assets = assets.WithDebugRoundReset();
            next = new FightingMatch(assets, random.State, first.State.AiLevel, second.State.AiLevel, firstWinsRequired,
                startAtIntro: true, trainingDifficulty: nextTrainingDifficulty, preMatchTime: turnsGameTimeOrigin,
                music: new(musicControllerExists, canOpenMusicTrack ?? (_ => true)) { ProbeTrack = probeMusicTrack })
            {
                NextFrame = NextFrame,
                WinCounts = WinCounts,
                WinStreaks = WinStreaks,
                initialAssetSelection = original,
                assetOverrides = assetOverrides,
                scriptTimerHistory = scriptTimerHistory,
                previousRoundsTime = previousRoundsTime + (recordedFightTimer ?? 0),
                debugGameFps = debugGameFps,
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or CharacterImportException)
        {
            throw new InvalidDataException($"{assetReloadRequested}: MatchRestart could not load the next attempt: {error.Message}", error);
        }

        if (!resetTrainingOnReload && DummySettings is { } settings) next.SetTrainingDummy(settings);
        if (MaximumPower) next.SetDebugMaximumPower(true);
        foreach (var actor in next.AllRootActors())
        {
            int bit = 1 << (actor.Slot - 1);
            if ((reloadSlots & preserveRestartSlots & bit) != 0 && FindRoot(actor.Slot) is { } previous)
                actor.State.RestoreMatchRestartVariables(previous.State);
        }
        // A fresh first-round backup includes variables restored for reloading character slots.
        next.SaveRoundStart();
        return (assets, next);
    }

    /// <summary>Identifies synchronized input before advancing the battle through its first tick.</summary>
    public void UseSynchronizedMatchInput(bool rollback = false)
    {
        externalInput = true;
        rollbackInput |= rollback;
    }

    private void SaveRoundStart()
    {
        if (!definition.DebugRoundResetEnabled && !AllRootActors().Any(actor => actor.Fighter.Program.UsesMatchRestart))
        {
            currentRoundStart = null;
            return;
        }

        // Backups belong to the simulation state. Forks share them as read-only sources.
        var backup = CopyMatch();
        backup.firstRoundStart = backup.currentRoundStart = null;
        currentRoundStart = backup;
        if (roundNumber == 1) firstRoundStart = backup;
    }

    private void QueueMatchRestart(MatchRestartRequest request)
    {
        preserveRestartSlots = request.PreserveSlots;
        matchResetRequested |= request.ResetMatch;
        if (externalInput) return;
        reloadSlots = (reloadSlots & ~request.WrittenReloadSlots) | request.ReloadSlots;
        if (request.ReloadSlots != 0 || request.StageDefinition is not null)
            assetReloadRequested = request.Location;
        else if (!matchResetRequested)
            roundResetRequested = true;

        if (assetReloadRequested is not null)
            assetOverrides = (assetOverrides ?? MatchAssetOverrides.Empty).Apply(request, definition.ContentRoot);
        else
            assetOverrides = null;
    }

    private bool ApplyMatchRestart()
    {
        // The rollback loop never consumes the local match-reset flags.
        if (rollbackInput) return false;

        // Upstream system.go:4135 runs matchResetFlg -> resetRound() before reloadFlg.
        // RestoreRoundStart clears any dropped reloadSlots/assetOverrides from the same pass.
        if (matchResetRequested)
        {
            matchResetRequested = false;
            if (definition.FirstSide.IsTurns && firstWins > 0 || definition.SecondSide.IsTurns && secondWins > 0 ||
                firstRoundStart is { } initial && initial.ActiveLineup != ActiveLineup)
                Console.WriteLine("Warning: MatchRestart with resetmatch=1 is disabled in Turns mode after character switch");
            else if (firstRoundStart is { } firstRound)
            {
                currentRoundStart = firstRound;
                RestoreRoundStart(firstRound);
                return true;
            }
        }

        if (roundResetRequested && !startedPostMatch && !advancedSettlement && currentRoundStart is { } currentRound)
        {
            RestoreRoundStart(currentRound);
            return true;
        }

        if (assetReloadRequested is not null)
        {
            // runMatch exits before its next checkpoint consumer and the next attempt starts with an empty slot.
            scriptCheckpointRequest = ScriptCheckpointRequest.None;
            AssetRestartPending = true;
        }
        return false;
    }

    private void RestoreRoundStart(FightingMatch backup)
    {
        var restored = backup.CopyMatch(random, sounds, trainingDummy);
        foreach (var actor in restored.AllRootActors())
            if ((preserveRestartSlots & (1 << (actor.Slot - 1))) != 0 && FindRoot(actor.Slot) is { } previous)
                actor.State.RestoreMatchRestartVariables(previous.State);

        // Keep session input numbering, GameTime, RNG, CPU input and the current training settings.
        // RoundStartBackup restores the lineup, tallies and IDs. resetRound clears the active effects.
        // RoundStartBackup restores the stage fields before resetRound
        // checks resetbg. The live SFF and BG instances persist if not rewound.
        if (restored.Stage.ResetBackground)
        {
            stageBackgrounds = restored.stageBackgrounds;
            stageBackgrounds.RewindAnimations();
            stageTicksBeforeRound = 0;
            stagePalette = restored.stagePalette;
        }
        else
        {
            stageBackgrounds.SetGroundLink(restored.Stage.GroundOffsetLink);
            stageTicksBeforeRound += tick - pausedStageTicks;
        }
        stagePalette.Reset(restored.Stage.ResetBackground);
        sounds.StopAll();
        roundResetRequested = false;
        // resetRound clears the triggers from the same pass and leaves the existing checkpoint slot intact.
        scriptCheckpointRequest = ScriptCheckpointRequest.None;
        assetReloadRequested = null;
        reloadStageRequested = reloadFightScreenRequested = resetTrainingOnReload = false;
        reloadSlots = 0;
        assetOverrides = null;
        preserveRestartSlots = 0;
        roundNumber = restored.roundNumber;
        firstWins = restored.firstWins;
        secondWins = restored.secondWins;
        draws = restored.draws;
        firstWinIcons = restored.firstWinIcons;
        secondWinIcons = restored.secondWinIcons;
        // RoundStartBackup does not rewind scoreRounds or timerRounds, even when restarting round one.
        previousRoundsTime += recordedFightTimer ?? 0;
        recordedFightTimer = null;
        previousSurvivalTurns = restored.previousSurvivalTurns;
        score.RestartRound();
        tick = pausedStageTicks = playedRoundTicks = 0;
        intro = timing.StartWait + timing.ControlTime + 1;
        time = trainingDummy is null ? timing.TimeLimit : -1;
        finish = RoundFinish.Pending;
        winner = -1;
        firstWinQuality = secondWinQuality = RoundWinQuality.Normal;
        firstWinTrigger = secondWinTrigger = RoundWinTrigger.Normal;
        winPoseTime = timing.OverWinTime;
        forceWinTime = timing.ForceWinTime;
        knockoutSlowRemaining = timing.KnockoutSlowTime;
        PresentationSpeedMultiplier = 1;
        introSkipCall = winPoseSkipped = startedPostMatch = advancedSettlement = false;
        shutterRemaining = 0;
        fadeInTick = 0;
        fadeOutTick = null;
        announcements = BeginRoundAnnouncements(skipFight: trainingDummy is not null);
        dialogue.ResetRound();
        lifebarActions?.Clear();
        ResetCombos();
        pause.Reset();
        roundAssertions.Reset();
        environmentColor = default;
        environmentShake.Clear();
        cameraZoomEffect.Clear();
        fightTexts.Clear();
        projectileFrames = [];
        camera = restored.camera;
        first = restored.first;
        second = restored.second;
        roots = restored.roots;
        rootRunOrder = restored.rootRunOrder;
        stageActors = restored.stageActors;
        helpers = restored.helpers;
        roster = restored.roster;
        lastCharacterId = restored.lastCharacterId;
        stagedTurnsIds = restored.stagedTurnsIds;
        retiredHelperEffects.Clear();
        characterRunOrder.Clear();
        collisionActors.Clear();
        collisionOrder.Clear();

        foreach (var actor in AllRootActors().Concat(helpers))
        {
            actor.State.ResetCommandBanks();
            actor.State.ClearRoundAttackEffects();
            ConnectScriptServices(actor.State);
        }
    }
}
