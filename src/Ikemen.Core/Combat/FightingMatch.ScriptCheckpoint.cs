// Ikemen GO v1.0.0 system.go runMatch and state.go GameState.SaveState/LoadState.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Combat;

[Flags]
internal enum ScriptCheckpointRequest { None = 0, Save = 1, Load = 2 }

public sealed partial class FightingMatch
{
    private FightingMatch? scriptCheckpoint;
    private States.ScriptArgumentScratch scriptArgumentScratch;
    private ScriptCheckpointRequest scriptCheckpointRequest;
    private bool nextActionPrepared;

    private FightingMatch? PendingScriptRestore =>
        scriptCheckpointRequest == ScriptCheckpointRequest.Load ? scriptCheckpoint : null;

    // The desktop and scripts use the same saved world. Consume commands before
    // testing for pause, including on draws where no actor will be stepped.
    internal ScriptCheckpointRequest ConsumeLocalCheckpoint(ref ScriptCheckpointRequest shortcuts)
    {
        if (pendingLocalAction.HasValue || externalInput || rollbackInput)
            return ScriptCheckpointRequest.None;
        scriptCheckpointRequest |= shortcuts;
        shortcuts = ScriptCheckpointRequest.None;
        if (scriptCheckpointRequest == ScriptCheckpointRequest.None) return ScriptCheckpointRequest.None;

        bool saving = (scriptCheckpointRequest & ScriptCheckpointRequest.Save) != 0;
        ApplyScriptCheckpoint();
        if (saving) return ScriptCheckpointRequest.Save;
        return scriptCheckpoint is null ? ScriptCheckpointRequest.None : ScriptCheckpointRequest.Load;
    }

    private void QueueScriptCheckpoint(ScriptCheckpointRequest request)
    {
        // The GGPO loop has its own state storage and never consumes the script flags.
        if (!rollbackInput) scriptCheckpointRequest |= request;
    }

    private void ApplyScriptCheckpoint()
    {
        var request = scriptCheckpointRequest;
        if (request == ScriptCheckpointRequest.None) return;
        scriptCheckpointRequest = ScriptCheckpointRequest.None;

        if ((request & ScriptCheckpointRequest.Save) != 0)
        {
            // Slot zero is shared by every fighter for the lifetime of this runMatch segment.
            var checkpoint = CopyMatch();
            checkpoint.scriptCheckpoint = null;
            // Go's GameState uses the live group's length for both length and capacity.
            checkpoint.scriptArgumentScratch.CompactForCheckpoint();
            scriptCheckpoint = checkpoint;
            Console.WriteLine($"{tick}: Game state saved");
        }
        else if (scriptCheckpoint is { } checkpoint)
        {
            // A detached snapshot has no observers. A script load replaces the actors and
            // RNG of this same live session, whose external call counts must continue.
            var liveCounters = random.Consumption;
            checkpoint.CopyMatch(retainedSounds: sounds, retainedDummy: trainingDummy, restoreTarget: this);
            ObserveConsumption(liveCounters);
            sounds.RestoreScriptClock(tick, gameTime);
            Console.WriteLine($"{tick}: Game state loaded");
        }
        else Console.WriteLine($"{tick}: No game state available for loading");
    }

    private void AdoptScriptCheckpoint(FightingMatch restored)
    {
        // The input cursor, device/mixer ownership and checkpoint slot belong to the live session.
        // Go's FightScreen.Clone also shares the live action queue with local checkpoints.
        nextActionPrepared = restored.nextActionPrepared;
        scriptArgumentScratch = restored.scriptArgumentScratch;
        camera = restored.camera;
        cameraInterpolation = restored.cameraInterpolation;
        first = restored.first;
        second = restored.second;
        roster = restored.roster;
        roots = restored.roots;
        rootRunOrder = restored.rootRunOrder;
        stageActors = restored.stageActors;
        helpers = restored.helpers;
        characterRunOrder = restored.characterRunOrder;
        retiredHelperEffects = restored.retiredHelperEffects;
        collisionActors = restored.collisionActors;
        collisionOrder = restored.collisionOrder;
        lastCharacterId = restored.lastCharacterId;
        stagedTurnsIds = restored.stagedTurnsIds;
        firstCpu = restored.firstCpu;
        secondCpu = restored.secondCpu;
        partnerCpus = restored.partnerCpus;
        random = restored.random;
        intro = restored.intro;
        announcements = restored.announcements;
        time = restored.time;
        playedRoundTicks = restored.playedRoundTicks;
        tick = restored.tick;
        gameTime = restored.gameTime;
        rollbackMatchTime = restored.rollbackMatchTime;
        checksumRoundState = restored.checksumRoundState;
        checksumRoundTime = restored.checksumRoundTime;
        pausedStageTicks = restored.pausedStageTicks;
        stageBackgroundPaused = restored.stageBackgroundPaused;
        stageTicksBeforeRound = restored.stageTicksBeforeRound;
        firstCombo = restored.firstCombo;
        secondCombo = restored.secondCombo;
        pause = restored.pause;
        dialogue = restored.dialogue;
        environmentShake = restored.environmentShake;
        cameraZoomEffect = restored.cameraZoomEffect;
        stagePalette = restored.stagePalette;
        environmentColor = restored.environmentColor;
        stageBackgrounds = restored.stageBackgrounds;
        fightStoryboard = restored.fightStoryboard;
        fightStoryboardDefinition = restored.fightStoryboardDefinition;
        storyboardSkip = restored.storyboardSkip;
        storyboardCancel = restored.storyboardCancel;
        storyboardFrame = restored.storyboardFrame;
        storyboardSerial = restored.storyboardSerial;
        storyboardButtons = restored.storyboardButtons;
        storyboardMusicStarted = restored.storyboardMusicStarted;
        score = restored.score;
        feedback = restored.feedback;
        fightTexts = restored.fightTexts;
        projectileFrames = restored.projectileFrames;
        contacts = restored.contacts;
        musicSelections = restored.musicSelections;
        roundAssertions = restored.roundAssertions;
        roundNumber = restored.roundNumber;
        firstWins = restored.firstWins;
        secondWins = restored.secondWins;
        draws = restored.draws;
        winner = restored.winner;
        winPoseTime = restored.winPoseTime;
        forceWinTime = restored.forceWinTime;
        finish = restored.finish;
        introSkipCall = restored.introSkipCall;
        winPoseSkipped = restored.winPoseSkipped;
        firstRoundDecisive = restored.firstRoundDecisive;
        secondRoundDecisive = restored.secondRoundDecisive;
        knockoutSlowRemaining = restored.knockoutSlowRemaining;
        shutterRemaining = restored.shutterRemaining;
        fadeInTick = restored.fadeInTick;
        fadeOutTick = restored.fadeOutTick;
        firstWinQuality = restored.firstWinQuality;
        secondWinQuality = restored.secondWinQuality;
        firstWinTrigger = restored.firstWinTrigger;
        secondWinTrigger = restored.secondWinTrigger;
        WinStreaks = restored.WinStreaks;
        WinCounts = restored.WinCounts;
        PresentationSpeedMultiplier = restored.PresentationSpeedMultiplier;
        previousRoundsTime = restored.previousRoundsTime;
        scriptTimerHistory = restored.scriptTimerHistory;
        recordedFightTimer = restored.recordedFightTimer;
        previousSurvivalTurns = restored.previousSurvivalTurns;
        firstWinIcons = restored.firstWinIcons;
        secondWinIcons = restored.secondWinIcons;
        startedPostMatch = restored.startedPostMatch;
        advancedSettlement = restored.advancedSettlement;
    }
}
