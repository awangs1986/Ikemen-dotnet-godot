using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Godot;
using Ikemen.Samples;

/// <summary>Runs one desktop match and publishes its result on settlement or explicit exit.</summary>
internal sealed class VersusBattle : IDisposable
{
    private FightingMatch match;
    private DesktopRollbackBattle? rollbackBattle;
    private OfflineRollbackMatch? offlineRollback;
    private readonly OfflineRollbackEvidence? offlineEvidence;
    private int offlineRollbackWindows;
    private readonly bool usesOfflineQuickTurns;
    private readonly bool usesOfflineTurnsHandoff;
    private readonly DesktopNetplaySession? rollbackSession;
    private readonly StreamWriter? rollbackTrace;
    private bool rollbackPostMatchStarted;
    private bool resumedRollbackTurns;
    private bool? rollbackPostMatchSounds;
    private (InputBits First, InputBits Second) rollbackHeld;
    private readonly DesktopMatchClock clock;
    private readonly bool quickMatchPresentationRoundClock;
    private readonly int menuFramerate, renderFramerate, menuPhysicsBudget;
    private readonly GodotDesktopMusic? music;
    private readonly GodotAudioStartBatch audioStarts = new();
    private readonly DemoMatchPresentation? demo;
    private readonly BehaviorAcceptanceRun? acceptance;
    private readonly ArcadeCollisionEvidence? collisionEvidence;
    private readonly QuickVersusPhaseEvidence? quickEvidence;
    private readonly bool splitLocalActions;
    private PendingLocalInput? pendingLocalInput;

    private readonly record struct PendingLocalInput(TwoPlayerInputFrame Input, int? SessionClock,
        int SoundEventCount, int MusicCommandCount);
    private BackgroundMusicTrack? playedStageMusic;
    private bool nextRound, matchMenuOpen, observesArcadeUiClock;
    internal Func<VersusBattle, TwoPlayerInputFrame, bool>? TryLocalChallenger { get; set; }
    internal Func<VersusBattle, TwoPlayerInputFrame, bool>? TryAuditedChallenger { get; set; }
    private TwoPlayerInputFrame sampledPhysicalInput;
    private TwoPlayerInputFrame previousAuditedActorInput;

    private bool matchLineupObserved;
    private bool turnsRoundSynchronized;
    private bool turnsHandoffRead;
    private MatchWinCounts resolvedRoundWins;
    private Task? turnsPreload;
    private (int First, int Second) loadedTurnsLineup;
    private SpriteDuelPresentation view;
    private GodotFightDebugKeys? debugKeys;
    private DesktopFightPlayback? playback;
    private FightPlaybackPass playbackPass;
    private bool savedNextRound;
    internal int SessionClockAdjustment { get; private set; }
    private readonly Func<MatchDefinition, FightingMatch, SpriteDuelPresentation> createView;
    private readonly Func<FightingMatch, GodotFightDebugKeys>? createDebugKeys;
    private readonly DesktopFightDebugState debugState;
    private readonly DesktopDebugFps debugFps;
    private readonly DesktopGameplayOptions debugOptions;
    private readonly bool allowDebugDisplay;
    private readonly bool commandDebugShortcuts;

    /// <summary>Current EMA-smoothed gameplay FPS measured by this battle loop (upstream <c>getGameFPS()</c>).</summary>
    public float GameFps => debugFps.Value;

    /// <summary>Callback invoked when Shift+F4 closes an open pause menu (upstream <c>debug.lua:40</c> <c>closeMenu()</c>).</summary>
    public Action? ClosePauseMenu { get; set; }

    /// <summary>Formats the upstream <c>debug.lua:206</c> <c>engineInfo()</c> debug line.</summary>
    public string FormatEngineInfo()
    {
        int vsync = debugOptions.Get(DesktopGameplayOption.VSync) != 0 ? 1 : 0;
        int logicRate = match.ReadScriptDebugLogicRate();
        int speedPercent = 100 * logicRate / 60;
        return debugFps.FormatEngineInfo(match.GameTime, vsync, logicRate, speedPercent);
    }

    /// <summary>Handles only the DebugKeys-gated Shift+F4 reload shortcut (valid even while paused).</summary>
    public bool HandleDebugReloadInput(InputEvent input) => debugKeys?.HandleReloadInput(input) == true;

    private void RecordDebugFps() => match.SetGameFps(debugFps.Update());
    private readonly QuickVersusMatch selection;
    private readonly GodotInputSource devices;
    private readonly LocalButtonAssist[]? deviceAssist;
    private readonly (InputBits Raw, InputBits Filtered, PlayerAnalogInput Analog)?[]? assistedSamples;
    private readonly PlayerSlotInput[] partnerInputs;
    private readonly int[] partnerDevices;
    private readonly InputBits[]? cooperativeHeldButtons;
    private bool IsNetworkCooperative => ModeName is "netplayteamcoop" or "netplaysurvivalcoop";
    // Keep the original "quickvs" script context even though the CLI can use network controllers.
    private bool UsesSynchronizedControllers => commandLineNetplay || IsNetworkCooperative || ModeName == "netplayversus";
    private bool IsCooperativeCampaign => IsNetworkCooperative || ModeName is "teamcoop" or "survivalcoop";
    private bool IsVersusCoop => ModeName == "versuscoop";
    private bool IsCooperative => IsCooperativeCampaign || IsVersusCoop;
    private GodotForceFeedback? feedback;
    private readonly Func<MatchDefinition, GodotForceFeedback?> createFeedback;
    private readonly bool allowOpponentInput;
    private readonly bool quickMatch;
    private readonly bool commandLineNetplay;
    private readonly bool offlineCampaignMotif;
    private readonly TeamMode? supportedTeamChallengerFormat;
    internal bool ObservesArcadeReturn { get; }
    private bool ObservesLocalBattleReturn { get; }
    private bool ObservesLocalMotifReturn => ObservesArcadeReturn || ObservesLocalBattleReturn;
    // These modes finish the battle trace after the live handoff tick.
    private bool CaptureSettlementTick => quickMatch || ModeName == "randomtest";
    private bool ObservesReplayReturn => replayInput is not null && ModeName == "netplayversus";
    private bool CaptureSurvivalResults => acceptance is not null && ModeName is ("survival" or "survivalcoop");
    private (CombatFrame Frame, int? SessionClock)? survivalHandoff;
    private InputBits heldMenuButtons;
    private readonly CombatInputTape? tape;
    private readonly Func<long, TwoPlayerInputFrame?>? replayInput;
    private readonly Func<long, bool, TwoPlayerInputFrame?>? synchronizedInput;
    private int pendingPresentations;
    private QuickMatchLog? log;
    private readonly int seed;
    private readonly List<CombatFrame>? trace;
    private readonly string? tracePath, roundsPath;
    public int? WinnerTeam => match.WinnerTeam;
    public int RngState => match.RngState;
    public int GameTime => match.GameTime;
    public bool SampledFightStoryboard => match.SampledFightStoryboard;
    public string? ModeName => selection.Definition.Setup.ModeContext?.Name;
    internal (int First, int Second) ActiveLineup => match.ActiveLineup;
    internal (string Player1, string Player2, string Stage) ActiveMatchPaths =>
        (selection.Definition.Setup.Player1, selection.Definition.Setup.Player2, selection.Definition.Setup.Stage);
    public bool UsesFullScreenpack => selection.UsesFullScreenpack;
    // In stock Online Versus, Simul and Tag partner indices are remapped to their side.
    // Victory checks those same side buffers instead of the recorded partner indices.
    internal int? ReplayVictoryRemappedControllers => ModeName == "netplayversus"
        ? partnerInputs.Aggregate(0, (mask, input) => mask | (1 << (input.Slot - 1)))
        : null;
    public MatchWinStreaks WinStreaks => match.WinStreaks;
    public MatchWinCounts WinCounts => match.WinCounts;
    public MatchScoreTotals RecordedScores => match.RecordedScores;
    public bool RecordSurvivalResult(SurvivalCampaign campaign) => campaign.RecordResult(match);
    public bool IsComplete => match.Complete;
    internal MatchMotifActivity MotifActivity => match.MotifActivity;
    public bool InterruptionRequested { get; private set; }
    public int InterruptionMatchTime =>
        match.ReadMatchTime(collisionTickPending: !splitLocalActions && !clock.LogicPending);
    public void RequestInterruption() => InterruptionRequested = true;
    public bool UsesRollback => rollbackBattle is not null;
    internal bool UsesOfflineRollbackAudit => offlineRollback is not null;
    internal TeamMode? TeamChallengerDiagnosticFormat => UsesOfflineRollbackAudit ? supportedTeamChallengerFormat : null;
    internal (int First, int Second) TeamChallengerSizes => selection.Definition.OfflineTeamSizes;
    internal TeamMode TeamChallengerGuestFormat => TeamChallengerSizes.Second == 1
        ? TeamMode.Single : supportedTeamChallengerFormat ?? TeamMode.Single;
    public int? RollbackTurnsEndTime => resumedRollbackTurns ? match.GameTime : null;
    public bool NeedsTurnsSynchronization => UsesSynchronizedControllers && !turnsRoundSynchronized
        && match.TurnsMemberChangePending;
    public bool EndedAtReplayEof { get; private set; }
    public int ElapsedMatchTicks => match.ElapsedMatchTicks;
    public (int Winner, int ElapsedTicks) ReadRecordedMatchResult() => match.ReadRecordedMatchResult();
    public int? RankedResultSide => match.RankedResultSide;
    public int OpponentRoundsWon { get; private set; }
    public TrainingDummySettings DummySettings => match.DummySettings
        ?? throw new InvalidOperationException("The current match is not Training.");

    public IReadOnlyList<VictoryFighter> VictoryFighters(int side, int limit, bool includeKnockedOut) =>
        match.VictoryFighters(side, limit, includeKnockedOut);
    public BackgroundMusicTrack? SelectVictoryMusic(BackgroundMusic motif) => PostMatchValue(battle => battle.SelectVictoryMusic(motif));
    public string SelectVictoryQuote(string fallback) => PostMatchValue(battle => battle.SelectVictoryQuote(fallback));

    public void OpenPostMatchOverlay(bool characterSounds) => view.OpenPostMatchOverlay(characterSounds);

    public void PlayPostMatchMusic(string key)
    {
        if (music is null) return;
        if (OfflineMotif is not { HasPostMatchPass: true })
        {
            music.PlayPostMatch(key, match);
            return;
        }
        BackgroundMusic motif = music.MatchMotif;
        music.PlayMatch(PostMatchValue(battle => battle.SelectPostMatchMusic(motif, key)));
    }

    public int PostMatchAnimationLength => match.PostMatchAnimationLength;
    public void PresentPostMatch(ContinuePoses states) => PostMatchChange(battle => battle.PresentPostMatch(states));
    public void SetContinueScriptState(bool active, bool? confirmed = null) => PostMatchChange(battle => battle.SetContinueScriptState(active, confirmed));
    public void PresentVictoryStates(ScreenpackVictory layout) => PostMatchChange(battle => battle.PresentVictoryStates(layout));
    public void SetVictoryScriptState(bool active) => PostMatchChange(battle => battle.SetVictoryScriptState(active));
    public void PresentResultsStates(ScreenpackMatchResults screen) => PostMatchChange(battle => battle.PresentResultsStates(screen));
    public void SetResultsScriptState(bool active) => PostMatchChange(battle => battle.SetResultsScriptState(active));

    private bool UsesOfflineMotif => ModeName switch
    {
        "arcade" or "timeattack" or "challenger" => offlineCampaignMotif,
        "versus" or "watch" or "freebattle" or "survival" => true,
        _ => false,
    };
    private OfflineRollbackMatch? OfflineMotif => UsesOfflineMotif ? offlineRollback : null;

    private T PostMatchValue<T>(Func<FightingMatch, T> read) =>
        OfflineMotif is { HasPostMatchPass: true } audit ? audit.PostMatchChange(read) : read(match);

    private void PostMatchChange(Action<FightingMatch> apply) =>
        PostMatchValue(battle => { apply(battle); return true; });

    internal void CompleteOfflineMotifPass()
    {
        if (OfflineMotif?.CompletePostMatchPass().HasValue == true) offlineRollbackWindows++;
    }

    internal void BeginArcadeUiClock(int fightClock)
    {
        if (acceptance is not { } observer) return;
        observer.InvalidateArcadeUiClock();
        observesArcadeUiClock = ObservesArcadeReturn && offlineRollback is null &&
            replayInput is null && synchronizedInput is null && !UsesSynchronizedControllers &&
            tape is null && observer.BeginArcadeUiClock(fightClock);
    }

    internal void BeginSurvivalUiClock(int fightClock, bool continuation)
    {
        observesArcadeUiClock = CaptureSurvivalResults && offlineRollback is null &&
            replayInput is null && synchronizedInput is null && tape is null &&
            acceptance!.BeginSurvivalUiClock(fightClock, continuation);
    }

    private void ObserveArcadeFightUiAction()
    {
        if (observesArcadeUiClock) acceptance!.ObserveArcadeFightUiAction();
    }

    private void InvalidateArcadeUiClock()
    {
        if (!observesArcadeUiClock) return;
        acceptance!.InvalidateArcadeUiClock();
        observesArcadeUiClock = false;
    }

    public CombatFrame StepSettlement(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null)
    {
        if (UsesSynchronizedControllers)
        {
            input = RouteSynchronizedInput(input);
            partners = partnerInputs;
        }
        ObserveLiveMusic();
        var frame = OfflineMotif is { } audit
            ? view.PresentPostMatch(audit.BeginPostMatchPass(input, settlement: true,
                characterSounds: true, musicOpened: false))
            : view.StepSettlement(input, partners);
        ObserveArcadeFightUiAction();
        ApplyCombatMusic(frame, match.StageMusic);
        return frame;
    }
    private (CombatFrame Frame, int? SessionClock)? pendingLocalMotifObservation;

    public CombatFrame StepPostMatch(bool characterSounds, int? sessionClock = null, bool afterMotif = false)
    {
        bool battleInput = ObservesLocalMotifReturn || CaptureSurvivalResults && !acceptance!.CapturePostmatch;
        var input = battleInput ? ReadInput(-1) ?? SampleDevices(-1) : SampleDevices(-1);
        var frame = StepPostMatch(input, characterSounds, partnerInputs);
        if (ObservesLocalMotifReturn)
        {
            if (afterMotif) pendingLocalMotifObservation = (frame, sessionClock);
            else acceptance!.ObserveBattlePostmatch(frame, null, ModeName, match.RngState, sessionClock);
        }
        return frame;
    }

    // Keep the actor frame as sampled, but read motif state after the screen has
    // chosen its quote and music, at the same boundary as the Go observer.
    internal void CommitLocalMotifObservation()
    {
        CompleteOfflineMotifPass();
        if (pendingLocalMotifObservation is not { } sample) return;
        pendingLocalMotifObservation = null;
        acceptance!.ObserveBattlePostmatch(sample.Frame, null, ModeName, match.RngState, sample.SessionClock);
    }

    internal void ObserveContinueRefresh(int sessionClock, (int Before, int After, bool Accepted)? decision) =>
        acceptance?.ObserveContinueRefresh(sessionClock, decision);

    internal void ObserveDemoReturn()
    {
        var (winner, wins) = match.ReadRoundResult();
        acceptance?.ObserveDemoEnd((winner, wins, match.ReadMatchTime(collisionTickPending: false)));
    }

    internal void ObserveLocalMotifReturn()
    {
        CommitLocalMotifObservation();
        if (ObservesLocalMotifReturn && match.WinnerTeam is { } winner)
        {
            if (observesArcadeUiClock) acceptance!.ObserveArcadeFightUiCleanup();
            acceptance!.ObserveBattleReturn(winner, resolvedRoundWins, ModeName, match.ReadMatchTime(collisionTickPending: false));
        }
    }

    internal void ObserveReplayPostmatch(CombatFrame frame, int sessionClock)
    {
        if (ObservesReplayReturn)
            acceptance?.ObserveBattlePostmatch(frame, null, ModeName, match.RngState, sessionClock);
    }

    internal void ObserveReplayReturn()
    {
        if (ObservesReplayReturn && match.WinnerTeam is { } winner)
            acceptance?.ObserveBattleReturn(winner, resolvedRoundWins, ModeName, match.ReadMatchTime(collisionTickPending: false));
    }

    internal bool ObserveRollbackInterruption()
    {
        // AdvanceRollback can throw before the view follows the driver's restored match.
        if (rollbackBattle is not { HasConfirmedInput: true } driver || driver.Match.Complete) return false;
        acceptance?.ObserveBattleInterruption(ModeName, driver.Match.ReadMatchTime(collisionTickPending: false));
        return true;
    }

    internal void ObserveReplayInterruption()
    {
        if (ObservesReplayReturn)
            acceptance?.ObserveBattleInterruption(ModeName, match.ReadMatchTime(collisionTickPending: false));
    }

    public CombatFrame StepPostMatch(TwoPlayerInputFrame input, bool characterSounds) =>
        StepPostMatch(RouteSynchronizedInput(input), characterSounds, UsesSynchronizedControllers ? partnerInputs : null);

    private CombatFrame StepPostMatch(TwoPlayerInputFrame input, bool characterSounds, IReadOnlyList<PlayerSlotInput>? partners)
    {
        CombatFrame frame;
        if (OfflineMotif is { } audit)
            frame = view.PresentPostMatch(audit.BeginPostMatchPass(input, settlement: false, characterSounds,
                musicOpened: music?.HasOpenedTrack == true));
        else
        {
            SynchronizePostMatchMusic(match);
            ObserveLiveMusic();
            frame = view.StepPostMatch(input, characterSounds, partners);
        }
        ObserveArcadeFightUiAction();
        ApplyCombatMusic(frame, track: null, followStage: false);
        return frame;
    }

    public void ObserveSurvivalHandoff(bool settled)
    {
        if (survivalHandoff is not { } handoff) return;
        survivalHandoff = null;
        ObserveSurvivalResultFrame(handoff.Frame, settled, handoff.SessionClock);
    }

    public void ObserveSurvivalResultFrame(CombatFrame frame, bool settled, int? sessionClock)
    {
        if (!CaptureSurvivalResults) return;
        if (settled && observesArcadeUiClock) acceptance!.ObserveArcadeFightUiCleanup();
        acceptance!.ObserveBattlePostmatch(frame, settled ? match.WinnerTeam : null, ModeName, match.RngState,
            sessionClock, settled ? match.ReadMatchTime(collisionTickPending: false) : null);
    }

    private void ObserveLiveMusic()
    {
        // Neither a prerecorded input tape nor a network frame carries device playback timing.
        if (music is not null && tape is null && replayInput is null && synchronizedInput is null &&
            rollbackSession is null && !UsesSynchronizedControllers)
            match.ObserveMusicScriptState(music.CaptureScriptState(), music.MaximumScriptVolume);
    }

    private void SynchronizePostMatchMusic(FightingMatch battle)
    {
        if (music?.HasOpenedTrack == true) battle.ObserveMusicControllerOpened();
    }

    public void SetTrainingDummy(TrainingDummySettings settings)
    {
        bool changed = match.DummySettings != settings;
        match.SetTrainingDummy(settings);
        if (changed) offlineRollback?.DiscardPartialWindow();
    }
    public void SetPauseHudHidden(bool hidden) => view.SetPauseHudHidden(hidden);

    public void BeginMatchPause(int volume) => BeginOverlayPause(volume, challenger: false);
    public void BeginChallengerPause() => BeginOverlayPause(0, challenger: true);

    internal void BeginChallengerLeadIn()
    {
        InvalidateArcadeUiClock();
        MotifActivity.Menu = false;
        MotifActivity.Challenger = true;
    }

    // MotifChallenger.step runs after each live engine pass, even on interpolated
    // presentations. Do not drain a second pass or settle a KO underneath this overlay.
    internal bool AdvanceChallengerLeadIn(int sessionClock, bool freezeAfter)
    {
        if (!MotifActivity.Challenger || matchMenuOpen) return false;
        if (!match.Complete)
            Advance(renderFramerate, out _, liveSettlement: false, sessionClock: sessionClock, challengerPass: true);
        if (!freezeAfter && !match.Complete) return false;
        BeginChallengerPause();
        return true;
    }

    internal void StopChallengerCharacterSounds() => view.StopCharacterSounds();

    private void BeginOverlayPause(int volume, bool challenger)
    {
        InvalidateArcadeUiClock();
        // Both stop battle sampling, but the Challenger overlay is not a pause menu.
        matchMenuOpen = true;
        MotifActivity.Menu = !challenger;
        MotifActivity.Challenger = challenger;
        if (deviceAssist is not null) Array.Clear(deviceAssist);
        SetMenuPaused(true);
        view.PauseStageVideos();
        // The theme pauses BGM, not the pause-menu mixer. The next motif step stops
        // character channels independently; menu cues and announcements remain live.
        if (challenger) music?.SetCombatMusicPaused(true);
        else SetMatchPauseVolume(volume);
    }

    public void EndMatchPause()
    {
        matchMenuOpen = false;
        if (MotifActivity.Challenger) music?.SetCombatMusicPaused(false);
        MotifActivity.Menu = MotifActivity.Challenger = false;
        SetMatchPauseVolume(100);
        SetMenuPaused(false);
    }

    public bool BeginPausedExit(Node overlay, int depth, Vector2 size) => view.BeginPausedExit(overlay, depth, size);

    public bool AdvancePausedExit(Vector2 size) => view.AdvancePausedExit(size);

    public void WriteInterruptedLog()
    {
        if (selection.LogPath is { } path) log?.WriteInterrupted(path, match);
    }

    private void SetMatchPauseVolume(int percent)
    {
        view.SetMatchPauseVolume(percent);
        music?.SetMatchPauseVolume(percent, paused: matchMenuOpen);
    }

    public CommandListNavigation CommandListNavigation { get; } = new();
    public IReadOnlyList<FighterMoveList> CommandLists() => match.CommandLists();

    public bool HandleDebugInput(InputEvent input)
    {
        // input_sdl.go NewModifierKey and input.go ShortcutKey.Test: on macOS, Command
        // replaces Ctrl for shortcuts, not for gameplay keys. A second Ctrl never matches.
        if (!commandDebugShortcuts || input is not InputEventKey key)
            return DispatchDebugShortcut(input);
        if (key.CtrlPressed) return false;
        if (!key.MetaPressed) return DispatchDebugShortcut(input);
        if (!key.Pressed || key.Echo || key.AltPressed) return false;

        // Keep the original event intact if a shortcut is not consumed.
        using var command = new InputEventKey
        {
            Keycode = key.Keycode, PhysicalKeycode = key.PhysicalKeycode,
            Pressed = true, CtrlPressed = true, ShiftPressed = key.ShiftPressed
        };
        return DispatchDebugShortcut(command);
    }

    private bool DispatchDebugShortcut(InputEvent input) =>
        (allowDebugDisplay && (debugState.HandleDisplayInput(view, input) || view.HandleDebugInput(input))) ||
        debugKeys?.HandleInput(input) == true;
    public void CancelDemo() => demo?.RequestCancellation();

    public VersusBattle(Node host, DesktopStartupPlan startup, QuickVersusMatch selection, GodotInputSource devices, bool displayHud,
        bool diagnosticOptions = false, int? player1WinsRequired = null, int? battleSeed = null, bool allowOpponentInput = true,
        InputBits menuButtons = InputBits.None, bool training = false, int preMatchTime = 0, GodotDesktopMusic? music = null,
        DemoMatchPresentation? demo = null, Func<long, TwoPlayerInputFrame?>? replayInput = null,
        ScreenpackAssets? screenpackAssets = null, Func<long, TwoPlayerInputFrame?>? synchronizedInput = null,
        DesktopFightDebugState? debugState = null, DesktopNetplaySession? rollbackSession = null,
        bool observeArcadeReturn = false, bool commandLineNetplay = false,
        Func<long, bool, TwoPlayerInputFrame?>? networkInput = null, bool observeLocalBattleReturn = false,
        bool offlineCampaignMotif = false, ArcadeFlow.Mode? campaignMode = null, DesktopDebugFps? debugFps = null)
    {
        this.debugFps = debugFps ?? new DesktopDebugFps();
        var debug = debugState ?? new DesktopFightDebugState(startup);
        this.debugState = debug;
        if (debug.MaximumPowerOverride is { } maximumPower)
            selection = selection with { Definition = selection.Definition.WithMaximumPower(maximumPower) };
        this.selection = selection;
        this.commandLineNetplay = commandLineNetplay;
        this.offlineCampaignMotif = offlineCampaignMotif;
        quickMatch = startup.LaunchMode == DesktopLaunchMode.QuickVersus && ModeName == "quickvs";
        this.music = music;
        this.demo = demo;
        acceptance = (host as VersusMode)?.Acceptance;
        ObservesArcadeReturn = observeArcadeReturn && acceptance is { CaptureOpening: true };
        ObservesLocalBattleReturn = observeLocalBattleReturn && acceptance is { CaptureOpening: true };
        this.replayInput = replayInput;
        this.synchronizedInput = networkInput ?? (synchronizedInput is null ? null : (tick, _) => synchronizedInput(tick));
        this.rollbackSession = rollbackSession;
        this.devices = devices;
        if (startup.Configuration.ButtonAssist && demo is null && replayInput is null &&
            this.synchronizedInput is null && !UsesSynchronizedControllers)
        {
            deviceAssist = new LocalButtonAssist[devices.PlayerCount];
            assistedSamples = new (InputBits, InputBits, PlayerAnalogInput)?[devices.PlayerCount];
        }
        this.allowOpponentInput = allowOpponentInput;
        if (menuButtons != InputBits.None && !IsCooperative)
        {
            var initialInput = devices.Sample(0);
            heldMenuButtons = menuButtons & (selection.Player1.Input == 1 ? initialInput.Player1 : initialInput.Player2);
        }
        string? Output(string option) => diagnosticOptions && startup.CommandLine.TryGetValue(option, out var path)
            ? Path.GetFullPath(path, startup.ContentRoot) : null;
        if (Output("-ikemen-input") is { } input)
        {
            if (acceptance is not null)
                throw new InvalidDataException("An acceptance scenario cannot use a second diagnostic input tape.");
            tape = CombatInputTape.Read(input);
        }
        seed = tape?.Seed ?? battleSeed ?? acceptance?.Seed ?? (diagnosticOptions && startup.CommandLine.TryGetValue("-ikemen-seed", out var text)
            ? int.Parse(text, CultureInfo.InvariantCulture) : Random.Shared.Next(1, int.MaxValue));
        if (seed <= 0 || seed == int.MaxValue) throw new ArgumentOutOfRangeException("-ikemen-seed");
        tracePath = Output("-ikemen-trace");
        roundsPath = Output("-ikemen-rounds");
        if (tracePath is not null || roundsPath is not null) trace = new();
        var options = new DesktopGameplayOptions(startup);
        debugOptions = options;
        int logicRate = options.MatchTicksPerSecond;
        var def = selection.Definition.WithLogicTicksPerSecond(logicRate);
        partnerInputs = def.ActivePlayerSlots.Skip(2).Select(slot => new PlayerSlotInput(slot, InputBits.None)).ToArray();
        partnerDevices = partnerInputs.Select(input => DeviceForPartner(input.Slot)).ToArray();
        if (IsCooperative && !IsNetworkCooperative)
            cooperativeHeldButtons = Enumerable.Range(1, devices.PlayerCount)
                .Select(device => devices.SamplePlayer(device).Buttons & menuButtons).ToArray();
        var first = selection.Player1;
        var second = selection.Player2;
        createFeedback = assets =>
        {
            if (!startup.JoystickEnabled || !(assets.UsesOpeningForceFeedback || assets.HasTurnsReserves)) return null;
            var profiles = new Dictionary<int, int> { [1] = first.Input, [2] = IsCooperativeCampaign ? 0 : second.Input };
            for (int index = 0; index < partnerInputs.Length; index++)
                profiles.Add(partnerInputs[index].Slot, partnerDevices[index]);
            return new GodotForceFeedback(startup.Configuration, profiles);
        };
        bool openingFeedback = startup.JoystickEnabled && def.UsesOpeningForceFeedback;
        feedback = createFeedback(def);
        int offset = tape?.PreMatchTime ?? preMatchTime;
        long offlineFrames = options.OfflineRollbackTestFrames;
        // The original's synthetic pad stream can otherwise open a local Challenger screen.
        var challenger = ScreenpackChallenger.Load(startup);
        bool challengerDisabled = challenger.ExplicitlyDisabled;
        usesOfflineQuickTurns = quickMatch && !commandLineNetplay && def.HasTurnsReserves &&
            def.ActivePlayerSlots.Count == 2;
        usesOfflineTurnsHandoff = usesOfflineQuickTurns ||
            (def.HasTurnsReserves && def.ActivePlayerSlots.Count == 2 &&
                (training || ModeName == "survival" ||
                    ModeName == "arcade" && offlineCampaignMotif && challengerDisabled));
        bool considersOfflineAudit = (training || UsesOfflineMotif || quickMatch && (acceptance is null || usesOfflineQuickTurns)) &&
            demo is null && rollbackSession is null &&
            replayInput is null && this.synchronizedInput is null && tape is null && !UsesSynchronizedControllers;
        if (considersOfflineAudit && offlineFrames > 0 && options.OfflineRollbackTestAi && offlineCampaignMotif &&
            ModeName is ("arcade" or "challenger"))
        {
            TeamMode? format = def.HasOfflineCpuSimulPartner ? TeamMode.Simul
                : (ModeName == "arcade" ? def.HasOfflineSharedTagPartner : def.HasOfflineTagChallengerPartners)
                    ? TeamMode.Tag : null;
            if (format is { } team && VersusMode.SupportsTeamChallengerDiagnostics(startup, challenger, devices.PlayerCount,
                team, def.OfflineTeamSizes.Second == 1 ? TeamMode.Single : team, def.OfflineTeamSizes))
                supportedTeamChallengerFormat = team;
        }
        bool auditLineup = def.ActivePlayerSlots.Count == 2 || supportedTeamChallengerFormat.HasValue ||
            ModeName == "arcade" && offlineCampaignMotif && challengerDisabled &&
            (def.HasOfflineCpuSimulPartner || def.HasOfflineSharedTagPartner);
        bool useOfflineAudit = considersOfflineAudit && offlineFrames is >= 1 and <= RollbackPeer.PredictionLimit &&
            options.OfflineRollbackTestAi && auditLineup && (!def.HasTurnsReserves || usesOfflineTurnsHandoff) && !def.DialogueEnabled;
        if (considersOfflineAudit && offlineFrames > 0 && !useOfflineAudit)
        {
            if (!options.OfflineRollbackTestAi)
                GD.PushWarning("Offline rollback audit requires synthetic AI input. Manual input stays in the normal local match, without rollback checks.");
            else if (def.DialogueEnabled)
                GD.PushWarning("Offline rollback audit is unavailable with motif dialogue enabled. This match uses normal local play without rollback checks.");
            else
                GD.PushWarning("Offline rollback audit requires an eligible local lineup, including two-slot Turns in Quick Match, Training or Survival, or an eligible CPU Simul or shared-input Tag Arcade lineup with a compatible Challenger layout, and a window of 1–8 passes.");
        }
        renderFramerate = options.MatchRenderFramerate(publicReplay: replayInput is not null, rollback: rollbackSession is not null || useOfflineAudit);
        clock = new(logicRate, renderFramerate);
        // Start with offline quick matches; the netplay and recorded input clocks have separate contracts.
        quickMatchPresentationRoundClock = quickMatch && !training && renderFramerate > logicRate &&
            rollbackSession is null && replayInput is null && this.synchronizedInput is null && tape is null;
        var musicSetup = music?.CaptureMatchSetup() ?? default;
        bool synchronizedMatchInput = replayInput is not null || this.synchronizedInput is not null || UsesSynchronizedControllers;
        if (rollbackSession is not null)
        {
            var (peer, connectionTime) = rollbackSession.OpenRollbackPeer();
            match = def.StartRollback(seed, offset, connectionTime, first.AiLevel, second.AiLevel, player1WinsRequired, musicSetup);
            rollbackBattle = new(peer, new RollbackMatch(match, logicRate), rollbackSession.RecordRollbackInput);
            string? path = startup.CommandLine.GetValueOrDefault("-ikemen-rollback-trace")
                ?? System.Environment.GetEnvironmentVariable("IKEMEN_ROLLBACK_TRACE");
            if (!string.IsNullOrWhiteSpace(path))
                rollbackTrace = new StreamWriter(Path.GetFullPath(path, startup.ContentRoot), append: true) { AutoFlush = true };
        }
        else if (useOfflineAudit)
        {
            // Local diagnostics open no transport; the two fighters' configured CPU levels drive the simulation.
            match = training
                ? def.StartTraining(seed, options.Get(DesktopGameplayOption.Difficulty), offset, musicSetup)
                : UsesOfflineMotif
                    ? def.StartLive(seed, first.AiLevel, second.AiLevel, player1WinsRequired, offset, musicSetup)
                    : def.StartRollback(seed, offset, connectionTime: 0, first.AiLevel, second.AiLevel,
                        player1WinsRequired, musicSetup);
            if (ModeName == "arcade" && offlineCampaignMotif && first.Input == 2 && first.AiLevel == 0 &&
                second.AiLevel > 0 && (supportedTeamChallengerFormat.HasValue ||
                    def.ActivePlayerSlots.Count == 2 && !def.HasTurnsReserves))
                match.UseSecondOfflinePadForFirst();
            offlineRollback = new(new RollbackMatch(match, logicRate), (int)offlineFrames, options.OfflineRollbackTestDetailed);
            if (quickMatch && offlineRollback.Detailed && !usesOfflineQuickTurns && !synchronizedMatchInput &&
                tape is null && def.ActivePlayerSlots.Count == 2)
                offlineEvidence = OfflineRollbackEvidence.Open(startup.ContentRoot, offlineRollback);
        }
        else
        {
            // F4 also applies to ordinary characters whose programs never issue MatchRestart.
            // Allocate the pre-introduction backup only for sessions that accept local debug input.
            if (tape is null && !synchronizedMatchInput && options.Get(DesktopGameplayOption.DebugKeys) != 0)
                def = def.WithDebugRoundReset();
            match = training
                ? def.StartTraining(seed, options.Get(DesktopGameplayOption.Difficulty), offset, musicSetup)
                : tape is null || def.DialogueEnabled || openingFeedback
                    ? def.StartLive(seed, first.AiLevel, second.AiLevel, player1WinsRequired, offset, musicSetup)
                    : def.Start(seed, first.AiLevel, second.AiLevel, player1WinsRequired, offset, musicSetup, synchronizedMatchInput,
                        path => ScreenpackStoryboard.LoadFightScript(startup, path));
        }
        if (synchronizedMatchInput) match.UseSynchronizedMatchInput();
        bool liveLocal = offlineRollback is null && rollbackSession is null && !synchronizedMatchInput &&
            tape is null && demo is null && !training;
        // Team Arcade also reports "arcade" to scripts, even with two Single selections.
        bool localArcade = liveLocal && campaignMode == ArcadeFlow.Mode.Arcade &&
            offlineCampaignMotif && match.AllowsSplitArcadeActions;
        // A default match enters QuickVS through Menu without the CLI startup or settlement contract.
        bool localQuick = liveLocal && ModeName == "quickvs" &&
            (quickMatch || host is VersusMode { DefaultMatch: not null });
        splitLocalActions = localArcade || localQuick && match.AllowsSplitQuickVersusActions(logicRate, renderFramerate);
        if (localArcade && acceptance is { CaptureOpening: true, UsesRollbackInput: false } && host is VersusMode desktop)
            collisionEvidence = desktop.OpenArcadeCollisionEvidence();
        else if (demo is not null && startup.LaunchMode == DesktopLaunchMode.Menu &&
                 acceptance is { CaptureOpening: true, UsesRollbackInput: false, UsesDelayInput: false } &&
                 offlineRollback is null && rollbackSession is null && !synchronizedMatchInput && tape is null &&
                 DisplayServer.GetName() == "headless" && (!OperatingSystem.IsWindows() || !System.Environment.UserInteractive) &&
                 host is VersusMode attractDesktop)
            collisionEvidence = attractDesktop.OpenDemoCollisionEvidence();
        if (selection.LogPath is not null) log = new QuickMatchLog(def, first.AiLevel, second.AiLevel, first.Palette, second.Palette);
        bool synchronized = this.synchronizedInput is not null || UsesSynchronizedControllers;
        allowDebugDisplay = !synchronized && rollbackSession is null && options.Get(DesktopGameplayOption.DebugMode) != 0;
        commandDebugShortcuts = OperatingSystem.IsMacOS() && startup.Configuration.MacOSUseCommandKey;
        if (!allowDebugDisplay) debug.DisableDisplay();
        createView = (assets, active) => new SpriteDuelPresentation(host, startup.ContentRoot, assets, active,
            assets.Setup.Player1Palette ?? first.Palette, assets.Setup.Player2Palette ?? second.Palette, displayHud,
            dialogueStartup: assets.DialogueEnabled ? startup : null, wavGain: startup.Configuration.SoundEffectGain,
            stageStartup: startup, screenpackAssets: screenpackAssets, audioStarts: audioStarts,
            debugSelection: debug.Clipboard, allowDebugClipboard: allowDebugDisplay,
            ownershipObserver: (host as VersusMode)?.ReplayOwnershipObserver,
            debugEngineInfo: allowDebugDisplay ? FormatEngineInfo : null);
        view = createView(def, match);
        debug.ApplyDisplay(view);
        // The original resets the display flag when debug mode is disallowed at fight entry.
        if (synchronized || options.Get(DesktopGameplayOption.DebugMode) == 0) debug.ShowHud();
        view.SetDebugHudHidden(debug.HideHud);
        // runMatch resets acceleration on entry when debug mode is unavailable.
        // The local shortcuts themselves are gated separately by AllowDebugKeys.
        if (!allowDebugDisplay || offlineRollback is not null) debug.ResetAcceleration();
        if (tape is null && replayInput is null && !synchronized && offlineRollback is null)
        {
            createDebugKeys = active =>
            {
                bool localSpeed = rollbackSession is null && demo is null && acceptance is null;
                if (localSpeed) debug.ApplyAcceleration(active, clock, options.BaseMatchTicksPerSecond);
                playback = localSpeed && !synchronizedMatchInput && !commandLineNetplay
                    ? new DesktopFightPlayback(active, clock) : null;
                return new(options, active, host.GetWindow(), () => view.SetDebugHudHidden(debug.ToggleHud()),
                    () => debug.ToggleMaximumPower(active))
                {
                    CloseMenu = () => ClosePauseMenu?.Invoke(),
                    Playback = playback is { } controls ? controls.Request : null,
                    TogglePlayer = playback is { } players ? players.RequestPlayerToggle : null,
                    ChangeSpeed = localSpeed
                        ? delta => debug.ChangeSpeed(active, clock, options.BaseMatchTicksPerSecond, delta)
                        : null
                };
            };
            debugKeys = createDebugKeys(match);
        }
        menuFramerate = Engine.MaxFps;
        menuPhysicsBudget = Engine.MaxPhysicsStepsPerFrame;
        SetMenuPaused(false);
        loadedTurnsLineup = match.ActiveLineup;
        StartTurnsPreload();
        if (def.Setup.ModeContext is not { KeepsRoundMusicAtStart: true })
            music?.Stop();
        // DefaultMatch can drive an engine tape. Its opening still executes, but
        // the main observation cursor stays at zero until the first playable input.
        if (localQuick && acceptance is { UsesRollbackInput: false, UsesDelayInput: false } &&
            (acceptance.CaptureOpening || host is VersusMode { DefaultMatch: not null }))
            quickEvidence = QuickVersusPhaseEvidence.Open();
    }

    private int DeviceForPartner(int slot)
    {
        if (selection.GetQuickPartnerInput(slot) is { } quickInput) return quickInput;
        var setup = selection.Definition.Setup;
        int side = (slot - 1) % 2 + 1;
        if (IsVersusCoop) return slot;
        if (IsCooperativeCampaign) return side == 1 ? (slot + 1) / 2 : 0;
        var tag = side == 1 ? setup.Player1TagPartners : setup.Player2TagPartners;
        // start.f_remapAI assigns Simul partners to the physical side and human Tag partners to the remapped input.
        if (tag is null) return side;
        if (ModeName == "watch") return 0;
        if (side == 1) return selection.Player1.Input;
        return setup.ModeContext?.Name == "freebattle" ? 0 : selection.Player2.Input;
    }

    private TwoPlayerInputFrame RouteSynchronizedInput(TwoPlayerInputFrame input)
    {
        if (!UsesSynchronizedControllers) return input;
        // Use the logical controller chosen by f_remapAI, including the second cooperative controller in fighter slot 3.
        for (int index = 0; index < partnerInputs.Length; index++)
        {
            int slot = partnerInputs[index].Slot;
            partnerInputs[index] = partnerDevices[index] switch
            {
                1 => new(slot, input.Player1, input.Analog1),
                2 => new(slot, input.Player2, input.Analog2),
                _ => new(slot, InputBits.None),
            };
        }
        return IsNetworkCooperative ? input with { Player2 = InputBits.None, Analog2 = default } : input;
    }

    public void SetMenuPaused(bool paused)
    {
        int framerate = paused ? DesktopGameplayOptions.InterfaceRenderFramerate : renderFramerate;
        // Low authored render rates must still let the input host deliver its full 60 Hz clock.
        int physicsSteps = 1 + (Engine.PhysicsTicksPerSecond - 1) / framerate;
        Engine.MaxPhysicsStepsPerFrame = Math.Max(menuPhysicsBudget, physicsSteps);
        Engine.MaxFps = framerate;
    }

    public void SynchronizeTurnsRound(int seed, int preMatchTime)
    {
        match.SynchronizeNextTurnsRound(seed, preMatchTime);
        turnsRoundSynchronized = true;
        turnsHandoffRead = false;
    }

    public void ResumeRollbackTurnsRound()
    {
        var session = rollbackSession!;
        var (peer, connectionTime) = session.OpenRollbackPeer();
        rollbackBattle = rollbackBattle!.ResumeTurnsSegment(peer, session.Timing.Seed, session.Timing.PreMatchTime, connectionTime);
        match = rollbackBattle.Match;
        view.FollowRollbackMatch(match);
        resumedRollbackTurns = true;
        rollbackHeld = default;
        StartTurnsPreload();
    }

    public bool TryFinishTurnsHandoff(Func<bool> readOldPhase)
    {
        // The last input belongs to the outgoing round even if loading spans several updates.
        if (!turnsHandoffRead)
        {
            if (!readOldPhase()) return false;
            turnsHandoffRead = true;
        }
        return TryPrepareTurnsReplacement();
    }

    public bool TryPrepareTurnsReplacement()
    {
        if (turnsPreload is { } load)
        {
            if (!load.IsCompleted) return false;
            load.GetAwaiter().GetResult();
        }
        match.PrepareTurnsReplacement();
        return true;
    }

    // A null overlay result ends the match. A Turns replacement ends this UDP segment before opening another.
    public bool AdvanceRollback(out int completedPresentations, Func<bool?> openPostMatch,
        Func<InputBits, InputBits, bool?> stepPostMatch)
    {
        var driver = rollbackBattle!;
        var session = rollbackSession!;
        if (driver.Settled(session.PeerReturningFromRollback))
        {
            completedPresentations = 0;
            return true;
        }
        completedPresentations = driver.Advance(() => session.SampleRollbackLocal(driver.NextInputSampleTick,
            !driver.Match.Complete && !matchMenuOpen),
            Simulate, Publish, view.PresentRollbackWorld);
        match = driver.Match;
        view.FollowRollbackMatch(match);
        return driver.Settled(session.PeerReturningFromRollback);

        (RollbackMatchFrame Outcome, bool Ended) Simulate(RollbackMatch active, NetplayInputFrame sample, bool postMatch)
        {
            var controllers = DesktopNetplaySession.ToCombatInput(sample, -1);
            var input = RouteSynchronizedInput(controllers);
            if (!postMatch)
                return active.FinishTurnsSegment() is { } boundary ? (boundary, true) : (active.Advance(input, partnerInputs), false);

            if (!rollbackPostMatchStarted)
            {
                rollbackPostMatchStarted = true;
                var settling = active.Settle(input, partnerInputs, () =>
                {
                    match = active.Match;
                    view.FollowRollbackMatch(match);
                    rollbackPostMatchSounds = openPostMatch();
                });
                return (settling, !rollbackPostMatchSounds.HasValue);
            }

            // The guest controls P3 in co-op. Menu actions still use the original two controller slots.
            InputBits pressed1 = controllers.Player1 & ~rollbackHeld.First;
            InputBits pressed2 = controllers.Player2 & ~rollbackHeld.Second;
            SynchronizePostMatchMusic(active.Match);
            var result = active.AdvanceResults(input, partnerInputs, rollbackPostMatchSounds!.Value,
                () => rollbackPostMatchSounds = stepPostMatch(pressed1, pressed2));
            return (result, !rollbackPostMatchSounds.HasValue);
        }

        void Publish(ConfirmedRollbackFrame frame)
        {
            session.RecordRollbackInput(frame.Input);
            view.CommitRollback(frame.Outcome.Combat, frame.Outcome.Announcements, frame.Opening, frame.PostMatch);
            ApplyCombatMusic(frame.Outcome.Combat, frame.Music, followStage: !frame.PostMatch);
            if (frame.Outcome.Combat is { } combat)
            {
                OpponentRoundsWon = combat.Round.SecondWins;
                if (commandLineNetplay && !frame.Opening && !frame.PostMatch) log?.Observe(combat);
                feedback?.Present(combat);
            }
            var first = frame.Input.ForSlot(1);
            var second = frame.Input.ForSlot(2);
            acceptance?.ObserveRollbackFrame(session.NetworkPhase, frame.Input.Tick, frame.Outcome.Checksum,
                first.Buttons, second.Buttons);
            rollbackHeld = (first.Buttons, second.Buttons);
            if (rollbackTrace is null) return;
            rollbackTrace.WriteLine(JsonSerializer.Serialize(new
            {
                frame = frame.Input.Tick,
                checksum = frame.Outcome.Checksum,
                input = new[] { (int)first.Buttons, (int)second.Buttons },
                ended = frame.Ended,
            }));
        }
    }

    private bool AdvanceOfflineRollback(int hostRate, out int completedPresentations, int? sessionClock)
    {
        var driver = offlineRollback!;
        int presentations = clock.BeginHostTick(hostRate);
        completedPresentations = 0;
        for (; completedPresentations < presentations; completedPresentations++)
        {
            if (matchMenuOpen || InterruptionRequested || acceptance?.Finished == true) return false;
            if (match.Complete)
            {
                var settlementInput = quickMatch
                    ? new TwoPlayerInputFrame(-1, InputBits.None, InputBits.None)
                    : (ObservesLocalMotifReturn || CaptureSurvivalResults ? ReadInput(-1) : null) ?? SampleDevices(-1);
                var settled = usesOfflineQuickTurns
                    ? view.PresentPostMatch(driver.BeginPostMatchPass(settlementInput, settlement: true,
                        characterSounds: true, musicOpened: false))
                    : StepSettlement(settlementInput);
                if (usesOfflineQuickTurns)
                {
                    ApplyCombatMusic(settled, match.StageMusic);
                    if (driver.CompletePostMatchPass().HasValue) offlineRollbackWindows++;
                }
                int? presentationClock = unchecked(sessionClock + completedPresentations);
                if (quickMatch)
                {
                    offlineEvidence?.Publish(settled, presentationClock, settlement: true);
                    WriteResult();
                    acceptance?.ObserveBattleSettlement(settled, match.WinnerTeam!.Value, ModeName,
                        presentationClock, match.ReadMatchTime(collisionTickPending: false));
                }
                else if (CaptureSurvivalResults) survivalHandoff = (settled, presentationClock);
                else if (ObservesLocalMotifReturn) pendingLocalMotifObservation = (settled, presentationClock);
                completedPresentations++;
                RecordDebugFps();
                return true;
            }
            RollbackMatchFrame pass;
            CombatFrame? visible = null;
            do
            {
                bool opening = match.IntroPending;
                var input = new TwoPlayerInputFrame(opening ? -1 : match.NextFrame, InputBits.None, InputBits.None);
                if (usesOfflineTurnsHandoff && driver.TryFinishTurnsSegment(out var handoffWindow) && handoffWindow.HasValue)
                    offlineRollbackWindows++;
                pass = driver.Advance(input, out var window);
                if (window.HasValue) offlineRollbackWindows++;
                if (match.AssetRestartPending)
                {
                    if (!UsesOfflineMotif)
                        throw new InvalidOperationException("Offline rollback diagnostics do not support scripted asset replacement.");
                    // A script can replace the live battle resources mid-fight. Stop auditing this fight
                    // before the original local host replaces them; the saved pass owns the old resources.
                    GD.PushWarning("Offline rollback audit stopped at a scripted asset replacement.");
                    offlineRollback = null;
                    return false;
                }
                view.CommitRollback(pass.Combat, pass.Announcements, opening, settling: false);
                offlineEvidence?.Publish(pass.Combat, unchecked(sessionClock + completedPresentations), settlement: false);
                ApplyCombatMusic(pass.Combat, match.StageMusic);
                if (pass.Combat is not { } frame) continue;
                visible = frame;
                // The original sync-test backend samples the previously generated AI pad
                // state before processing the next pass. Read only published live samples;
                // a replayed pass must not mutate the desk's motif or campaign.
                var auditedMotifInput = previousAuditedActorInput;
                previousAuditedActorInput = frame.Input;
                feedback?.Present(frame);
                int? presentationClock = unchecked(sessionClock + completedPresentations);
                if (opening)
                {
                    if (acceptance?.CaptureOpening == true) acceptance.ObserveBattle(frame, null, ModeName, presentationClock);
                    continue;
                }
                if (acceptance is not null && frame.Frame == 0 && !matchLineupObserved)
                {
                    matchLineupObserved = true;
                    acceptance.ObserveMatchLineup(selection, frame);
                }
                if (match.Complete && (CaptureSettlementTick || ObservesLocalMotifReturn || CaptureSurvivalResults))
                    acceptance?.ObserveBattleResolution(frame, match.WinnerTeam!.Value, ModeName, presentationClock);
                else
                    acceptance?.ObserveBattle(frame, match.WinnerTeam, ModeName, presentationClock);
                // Offline diagnostics use AI inputs, but the headless driver can still exercise the host pause menu.
                if (acceptance is { CapturePause: true, Finished: false } && acceptance.TryReadBattle(frame.Frame, out var menuInput))
                    DeliverAcceptanceMenuInput(menuInput);
                trace?.Add(frame);
                log?.Observe(frame);
                if (!match.Complete && TryAuditedChallenger?.Invoke(this, auditedMotifInput) == true)
                {
                    driver.DiscardPartialWindow();
                    view.PresentRollbackWorld(frame);
                    completedPresentations++;
                    RecordDebugFps();
                    return false;
                }
                if (match.Complete)
                {
                    OpponentRoundsWon = frame.Round.SecondWins;
                    resolvedRoundWins = new(frame.Round.FirstWins, frame.Round.SecondWins);
                    feedback?.Dispose();
                    if (!quickMatch) WriteResult();
                    break;
                }
            } while (!pass.AtPresentationBoundary && acceptance?.Finished != true);
            if (visible is not null) view.PresentRollbackWorld(visible);
            RecordDebugFps();
        }
        return false;
    }

    public bool Advance(int hostRate, out int completedPresentations, bool liveSettlement = false, int? sessionClock = null) =>
        Advance(hostRate, out completedPresentations, liveSettlement, sessionClock, challengerPass: false);

    private bool Advance(int hostRate, out int completedPresentations, bool liveSettlement, int? sessionClock, bool challengerPass)
    {
        SessionClockAdjustment = 0;
        if (offlineRollback is not null) return AdvanceOfflineRollback(hostRate, out completedPresentations, sessionClock);
        // Quick Versus returns to the launcher after the original final gameplay pass.
        liveSettlement |= quickMatch;
        int presentations = challengerPass ? 1 : pendingPresentations > 0 ? pendingPresentations : clock.BeginHostTick(hostRate);
        pendingPresentations = 0;
        completedPresentations = 0;
        for (int presentation = 0; presentation < presentations; presentation++)
        {
            do
            {
                if (acceptance?.Finished == true ||
                    splitLocalActions && (matchMenuOpen || InterruptionRequested)) return false;
                ApplyAssetRestart();
                int? presentationClock = unchecked(sessionClock + completedPresentations + SessionClockAdjustment);
                if (playback is not null)
                {
                    playbackPass = playback.BeginPass(presentationClock);
                    if (playbackPass.Saved)
                    {
                        savedNextRound = nextRound;
                        view.SavePlaybackPose();
                    }
                    if (playbackPass.Loaded)
                    {
                        nextRound = savedNextRound;
                        SessionClockAdjustment = unchecked(SessionClockAdjustment + playbackPass.SessionAdjustment);
                        presentationClock = unchecked(presentationClock + playbackPass.SessionAdjustment);
                        view.RestorePlaybackPose();
                    }
                    if (playbackPass.Frozen)
                    {
                        // Still count the physical presentation. Do not poll the actors,
                        // advance the round announcement, or schedule another game tick.
                        view.PauseStageVideos();
                        break;
                    }
                }
                bool settling = liveSettlement && match.Complete;
                TwoPlayerInputFrame? confirmed = null;
                if (clock.LogicPending && match.TurnsMemberChangePending && !turnsRoundSynchronized &&
                    !TryPrepareTurnsReplacement())
                {
                    pendingPresentations = presentations - presentation;
                    return false;
                }
                if (clock.LogicPending && synchronizedInput is not null)
                {
                    long tick = settling || match.IntroPending ? -1 : match.NextFrame;
                    confirmed = synchronizedInput(tick, !settling && !matchMenuOpen);
                    if (!confirmed.HasValue)
                    {
                        // Keep this pass due, without advancing the clock or treating a delay as replay EOF.
                        pendingPresentations = presentations - presentation;
                        return false;
                    }
                }
                if (nextRound && clock.LogicPending)
                {
                    clock.ResetRound();
                    nextRound = false;
                    turnsRoundSynchronized = false;
                }
                quickEvidence?.BeginPass(clock, match, view, presentationClock, acceptance!.NextBattleObservationTick, settling);
                collisionEvidence?.BeginPass(clock, match, presentationClock,
                    acceptance!.NextBattleObservationTick, settling, pendingLocalInput.HasValue);
                view.AdvanceRoundPresentation(clock.RoundAnnouncementStep, clock.LogicPending);
                bool finished;
                if (pendingLocalInput is { } pending)
                {
                    var fraction = clock.PositionInterpolation;
                    var frame = match.AdvancePendingLocalAction(fraction, clock.CompletesLogicTick, collisionEvidence?.Observer);
                    if (!clock.CompletesLogicTick)
                    {
                        view.PresentArcadeInterpolation(frame, fraction);
                        continue;
                    }
                    pendingLocalInput = null;
                    quickEvidence?.Frame(frame);
                    view.PresentArcadeCompletion(frame, pending.SoundEventCount);
                    var media = frame with
                    {
                        MusicCommands = frame.MusicCommands.Skip(pending.MusicCommandCount).ToArray(),
                        Storyboard = null,
                    };
                    finished = frame.Frame < 0
                        ? CommitIntroFrame(frame, pending.Input, pending.SessionClock, motifAlreadyRan: true, media: media)
                        : CommitCombatFrame(frame, pending.Input, pending.SessionClock, motifAlreadyRan: true, media: media);
                }
                else
                {
                    match.AdvanceWorldPresentation(clock);
                    if (quickMatchPresentationRoundClock)
                        view.AdvanceRootSpritePresentation(settling ? 1 : clock.PositionInterpolation, clock.LogicPending);
                    if (!clock.LogicPending) continue;
                    if (settling)
                    {
                        var input = confirmed ?? (CaptureSettlementTick || CaptureSurvivalResults || ObservesLocalMotifReturn
                            ? ReadInput(-1) : null) ?? SampleDevices(-1);
                        var frame = StepSettlement(input, partnerInputs);
                        quickEvidence?.Frame(frame);
                        if (quickMatch && !commandLineNetplay) WriteResult();
                        if (CaptureSettlementTick)
                            acceptance?.ObserveBattleSettlement(frame, match.WinnerTeam!.Value, ModeName, presentationClock,
                                match.ReadMatchTime(collisionTickPending: false));
                        else if (CaptureSurvivalResults)
                            survivalHandoff = (frame, presentationClock);
                        else if (ObservesLocalMotifReturn)
                            pendingLocalMotifObservation = (frame, presentationClock);
                        // QuickVS advances the final clock before leaving the loop without another draw.
                        if (quickMatch && splitLocalActions) EndClockPass();
                        completedPresentations++;
                        RecordDebugFps();
                        quickEvidence?.FinishSettlement();
                        return true;
                    }

                    collisionEvidence?.MarkActorPass();
                    finished = splitLocalActions && match.ShouldSplitLocalAction(clock)
                        ? BeginLocalAction(presentationClock)
                        : Step(confirmed, presentationClock,
                            quickMatchPresentationRoundClock ? clock.RoundClockOrder : MatchRoundClockOrder.Direct);
                }

                if (finished)
                {
                    // Live mode waits for the next logic tick. The public match tape ends here.
                    if (liveSettlement && !EndedAtReplayEof) continue;
                }
                else if (matchMenuOpen || InterruptionRequested || MotifActivity.Challenger)
                {
                    EndClockPass();
                    completedPresentations++;
                    RecordDebugFps();
                    return false;
                }
                else if (NeedsTurnsSynchronization)
                {
                    // Stop additional presentation passes before they can sample the next fighter's input.
                    completedPresentations++;
                    RecordDebugFps();
                    return false;
                }
                else if (!AdvanceDemoPresentation()) continue;

                completedPresentations++;
                RecordDebugFps();
                return true;
            } while (!EndClockPass() && !challengerPass);
            completedPresentations++;
            RecordDebugFps();
            quickEvidence?.PresentationAccounted();
        }
        return false;
    }

    private bool EndClockPass()
    {
        bool due = playbackPass.SingleStep ? clock.EndSingleStep() : clock.EndPass(match.PresentationSpeedMultiplier);
        quickEvidence?.ClockAdvanced(clock, due);
        return due;
    }

    private bool AdvanceDemoPresentation()
    {
        if (demo is null) return false;
        bool ended = demo.Advance();
        match.SetDemoScriptState(demo.Active);
        return ended;
    }

    private void ApplyAssetRestart()
    {
        if (!match.AssetRestartPending) return;
        InvalidateArcadeUiClock();
        // Load and validate the next content before detaching the live battle resources.
        var (assets, replacement) = match.RestartAssets();
        view.Dispose();
        feedback?.Dispose();
        view = createView(assets, replacement);
        debugState.ApplyDisplay(view);
        view.SetDebugHudHidden(debugState.HideHud);
        feedback = createFeedback(assets);
        bool challenger = MotifActivity.Challenger;
        match = replacement;
        if (challenger)
        {
            BeginChallengerLeadIn();
            SetPauseHudHidden(true);
        }
        match.SetDemoScriptState(demo?.Active == true);
        debugKeys = createDebugKeys?.Invoke(match);
        if (log is not null)
            log = new QuickMatchLog(assets, selection.Player1.AiLevel, selection.Player2.AiLevel,
                assets.Setup.Player1Palette ?? selection.Player1.Palette,
                assets.Setup.Player2Palette ?? selection.Player2.Palette, replacement.NextFrame);
        loadedTurnsLineup = replacement.ActiveLineup;
        turnsPreload = null;
        turnsHandoffRead = turnsRoundSynchronized = false;
        StartTurnsPreload();
        nextRound = true;
    }

    private bool BeginLocalAction(int? sessionClock)
    {
        bool opening = match.IntroPending;
        if (ReadInput(opening ? -1 : match.NextFrame, battleInput: true) is not { } input) return EndAtReplayEof();
        ObserveLiveMusic();
        var frame = match.BeginLocalAction(input, collisionEvidence?.Observer);
        ObserveArcadeFightUiAction();
        pendingLocalInput = new(input, sessionClock, frame.SoundEvents.Count, frame.MusicCommands.Count);
        view.PresentArcadeAction(frame, clock.PositionInterpolation);
        ApplyCombatMusic(frame, match.StageMusic);
        RunLocalBattleMotif(input, opening);
        return false;
    }

    private bool Step(TwoPlayerInputFrame? confirmed, int? sessionClock, MatchRoundClockOrder order)
    {
        if (match.IntroPending)
        {
            if (tape is not null && match.IntroAwaitingCancel)
                throw new InvalidDataException("The opening dialogue requires live input before this battle tape can play.");
            if ((confirmed ?? ReadInput(-1, battleInput: true)) is not { } opening) return EndAtReplayEof();
            ObserveLiveMusic();
            var introFrame = view.StepIntro(RouteSynchronizedInput(opening), partnerInputs, order);
            quickEvidence?.Frame(introFrame);
            ObserveArcadeFightUiAction();
            return CommitIntroFrame(introFrame, opening, sessionClock);
        }
        if ((confirmed ?? ReadInput(match.NextFrame, battleInput: true)) is not { } input) return EndAtReplayEof();
        ObserveLiveMusic();
        var frame = view.Step(RouteSynchronizedInput(input), partnerInputs, order, collisionEvidence?.Observer);
        quickEvidence?.Frame(frame);
        ObserveArcadeFightUiAction();
        return CommitCombatFrame(frame, input, sessionClock);
    }

    private bool CommitIntroFrame(CombatFrame frame, TwoPlayerInputFrame input, int? sessionClock,
        bool motifAlreadyRan = false, CombatFrame? media = null)
    {
        nextRound = frame.RoundRestarted;
        ApplyCombatMusic(media ?? frame, match.StageMusic);
        if (match.AssetRestartPending)
        {
            if (acceptance?.CaptureOpening == true) acceptance.ObserveBattle(frame, winnerTeam: null, ModeName, sessionClock);
            return false;
        }
        feedback?.Present(frame);
        if (acceptance?.CaptureOpening == true) acceptance.ObserveBattle(frame, winnerTeam: null, ModeName, sessionClock);
        if (!motifAlreadyRan) RunLocalBattleMotif(input, opening: true);
        return false;
    }

    private bool CommitCombatFrame(CombatFrame frame, TwoPlayerInputFrame input, int? sessionClock,
        bool motifAlreadyRan = false, CombatFrame? media = null)
    {
        if (acceptance is not null && frame.Frame == 0 && !matchLineupObserved)
        {
            matchLineupObserved = true;
            acceptance.ObserveMatchLineup(selection, frame);
        }
        var lineup = match.ActiveLineup;
        if (lineup != loadedTurnsLineup)
        {
            loadedTurnsLineup = lineup;
            StartTurnsPreload();
        }
        ApplyCombatMusic(media ?? frame, match.StageMusic);
        feedback?.Present(frame);
        trace?.Add(frame);
        if (match.AssetRestartPending)
        {
            // The actor pass already consumed this input before requesting new assets.
            // Advance the acceptance tape without settling the abandoned attempt.
            acceptance?.ObserveBattle(frame, winnerTeam: null, ModeName, sessionClock);
            return false;
        }
        log?.Observe(frame);
        nextRound = frame.RoundRestarted || frame.Round.Over && !frame.Round.MatchOver;
        if (tape is not null && match.Complete != (match.NextFrame == tape.Frames.Count))
            throw new InvalidDataException($"The replay and the match end on different frames (frame {frame.Frame}).");
        if (!match.Complete || MotifActivity.Challenger)
        {
            acceptance?.ObserveBattle(frame, winnerTeam: null, ModeName, sessionClock);
            collisionEvidence?.ObserveCommit(frame, acceptance!.NextBattleObservationTick, match.PresentationSpeedMultiplier);
            if (!motifAlreadyRan) RunLocalBattleMotif(input, opening: false);
            return false;
        }
        OpponentRoundsWon = frame.Round.SecondWins;
        resolvedRoundWins = new(frame.Round.FirstWins, frame.Round.SecondWins);
        feedback?.Dispose();
        if (!quickMatch && !commandLineNetplay) WriteResult();
        if (CaptureSettlementTick || CaptureSurvivalResults || ObservesLocalMotifReturn || ObservesReplayReturn || demo is not null)
            acceptance?.ObserveBattleResolution(frame, match.WinnerTeam!.Value, ModeName, sessionClock);
        else
            acceptance?.ObserveBattle(frame, match.WinnerTeam, ModeName, sessionClock);
        collisionEvidence?.ObserveCommit(frame, acceptance!.NextBattleObservationTick, match.PresentationSpeedMultiplier);
        return true;
    }

    private void RunLocalBattleMotif(TwoPlayerInputFrame input, bool opening)
    {
        if (!opening && (MotifActivity.Challenger || TryLocalChallenger?.Invoke(this, sampledPhysicalInput) == true))
            return;
        DeliverAcceptanceMenuInput(input);
    }

    private void DeliverAcceptanceMenuInput(TwoPlayerInputFrame input)
    {
        // RandomTest uses the same controller input to interrupt the match without opening pause.
        if (acceptance is { Finished: false } run && (run.CapturePause || ModeName == "randomtest") &&
            replayInput is null && synchronizedInput is null)
            devices.ApplyVirtualKeyboard(input.Player1, input.Player2);
    }

    private void WriteResult()
    {
        // Both ordinary and rollback-audited Quick VS arrive here on the settlement pass.
        // The original module wrapper returns before main.f_commandLine writes -log.
        if (quickMatch && !commandLineNetplay) selection.NotifyCommandLineCompleted(match);
        if (tracePath is not null) CombatTrace.Write(tracePath, seed, trace!);
        if (roundsPath is not null) CombatTrace.WriteRounds(roundsPath, trace!);
        if (log is not null) log.Write(selection.LogPath!);
    }

    internal void WriteQuickNetplayResult()
    {
        WriteResult();
        if (UsesRollback && match.Complete && acceptance is { UsesRollbackInput: true })
        {
            // Quick VS reports the returned match, including both round wins on a draw.
            var (winner, wins) = match.ReadRoundResult();
            acceptance.ObserveBattleReturn(winner, wins, ModeName, match.ReadMatchTime(collisionTickPending: false));
        }
    }

    private TwoPlayerInputFrame? ReadInput(long tick, bool battleInput = false)
    {
        if (replayInput is not null) return replayInput(tick);
        if (tape is null)
        {
            if (acceptance is null || !acceptance.TryReadBattle(tick, out var input))
                return SampleDevices(tick, battleInput: battleInput);
            return SampleDevices(tick, input);
        }
        return tick < 0 ? new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None) : tape.Frames[checked((int)tick)];
    }

    private bool EndAtReplayEof()
    {
        EndedAtReplayEof = true;
        return true;
    }

    private void StartTurnsPreload()
    {
        if (match.CaptureTurnsPreload() is not { } prepare)
        {
            turnsPreload = null;
            return;
        }
        turnsPreload = Task.Run(prepare);
        // The match can finish or return to selection without promoting these reserves.
        _ = turnsPreload.ContinueWith(completed => _ = completed.Exception,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    private void ApplyCombatMusic(CombatFrame? frame, BackgroundMusicTrack? track, bool followStage = true)
    {
        if (music is null)
        {
            audioStarts.Commit();
            return;
        }
        BackgroundMusicTrack? newTrack = null;
        if (followStage && !ReferenceEquals(playedStageMusic, track))
        {
            playedStageMusic = track;
            newTrack = track;
        }
        music.PresentCombatMusic(frame, newTrack, audioStarts);
    }

    private TwoPlayerInputFrame SampleDevices(long tick, TwoPlayerInputFrame? scripted = null, bool battleInput = false)
    {
        bool applyAssist = deviceAssist is not null && scripted is null && battleInput && !matchMenuOpen;
        if (applyAssist) Array.Clear(assistedSamples!);
        else if (!battleInput && deviceAssist is not null) Array.Clear(deviceAssist);
        var frame = scripted ?? devices.Sample(tick);
        sampledPhysicalInput = frame;

        (InputBits Buttons, PlayerAnalogInput Analog) Input(int slot)
        {
            bool useProfile = slot > 0 && slot <= devices.PlayerCount;
            var samples = applyAssist && useProfile ? assistedSamples : null;
            var cached = samples?[slot - 1];
            var (raw, analog) = cached.HasValue ? (cached.Value.Raw, cached.Value.Analog) : slot switch
            {
                1 => (frame.Player1, frame.Analog1),
                2 => (frame.Player2, frame.Analog2),
                > 2 when scripted is null && (IsCooperative || ModeName == "quickvs") => devices.SamplePlayer(slot),
                _ => default
            };
            InputBits buttons = cached?.Filtered ?? raw;
            if (samples is not null && !cached.HasValue)
            {
                buttons = deviceAssist![slot - 1].Filter(raw, active: true);
                samples[slot - 1] = (raw, buttons, analog);
            }
            if (cooperativeHeldButtons is { } held && useProfile)
            {
                InputBits previous = held[slot - 1];
                held[slot - 1] &= raw;
                // Don't resurrect the key that dismissed the menu on its release frame.
                buttons &= ~(applyAssist ? previous : held[slot - 1]);
            }
            return (buttons, analog);
        }
        InputBits cooperativeButtons = InputBits.None;
        for (int index = 0; index < partnerInputs.Length; index++)
        {
            int slot = partnerInputs[index].Slot;
            var (buttons, analog) = Input(partnerDevices[index]);
            if (IsCooperative) cooperativeButtons |= buttons;
            partnerInputs[index] = new(slot, buttons, analog);
        }
        // Non-cooperative tapes supply the primary slots directly. Partners still read their assigned controllers.
        if (scripted is not null && !IsCooperative) return frame;
        if (IsVersusCoop)
            for (int controller = 3; controller <= devices.PlayerCount; controller++)
                if (!partnerDevices.Contains(controller)) cooperativeButtons |= Input(controller).Buttons;
        var (player, playerAnalog) = Input(selection.Player1.Input);
        // The press that dismissed selection or the VS screen belongs to that screen.
        // A release re-arms the same button for the battle.
        InputBits previousMenu = heldMenuButtons;
        int firstProfile = selection.Player1.Input - 1;
        if (applyAssist && firstProfile >= 0 && firstProfile < assistedSamples!.Length &&
            assistedSamples[firstProfile] is { } sample)
            heldMenuButtons &= sample.Raw;
        else
            heldMenuButtons &= player;
        player &= ~(applyAssist ? previousMenu : heldMenuButtons);
        var (opponent, opponentAnalog) = allowOpponentInput ? Input(selection.Player2.Input) : default;
        const InputBits skipButtons = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z;
        return new(tick, player, opponent)
        {
            RoundSkipRequested = ((player | opponent | cooperativeButtons) & skipButtons) != 0,
            Analog1 = playerAnalog,
            Analog2 = opponentAnalog
        };
    }

    internal void StopAudio() => view.StopAudio();

    public void Dispose()
    {
        quickEvidence?.Dispose();
        offlineEvidence?.Dispose();
        CompleteOfflineMotifPass();
        MotifActivity.Menu = MotifActivity.Challenger = false;
        if (offlineRollback is { } audit)
            GD.Print($"Offline rollback audit: {audit.LivePasses} live passes, {offlineRollbackWindows} replayed windows, detailed={audit.Detailed}.");
        if (demo is not null)
        {
            match.SetDemoScriptState(active: false);
            demo.Dispose();
        }
        rollbackTrace?.Dispose();
        feedback?.Dispose();
        view.Dispose();
        music?.SetCombatMusicPaused(false);
        Engine.MaxPhysicsStepsPerFrame = menuPhysicsBudget;
        Engine.MaxFps = menuFramerate;
    }
}
