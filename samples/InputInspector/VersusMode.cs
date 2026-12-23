using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>The sample game's native menu actions and match flow.</summary>
public partial class VersusMode : Node
{
    public DesktopStartupPlan Startup { get; init; } = null!;
    internal BehaviorAcceptanceRun? Acceptance { get; private set; }
    private bool acceptanceRequested;
    private bool observeRosterReference;
    private int trainingChoiceSample = -1;
    private bool observeEmptyPrompt;
    private DesktopContentReadEvidence? contentReadEvidence;
    private TitleEvidence? titleEvidence;
    private ArcadeCollisionEvidence? arcadeCollisionEvidence;
    private ArcadeCollisionEvidence? demoCollisionEvidence;
    internal ArcadeCollisionEvidence? OpenArcadeCollisionEvidence() =>
        arcadeCollisionEvidence ??= ArcadeCollisionEvidence.FromEnvironment();
    // Sequential demos share the session clock and the same observation file.
    internal ArcadeCollisionEvidence? OpenDemoCollisionEvidence() =>
        demoCollisionEvidence ??= ArcadeCollisionEvidence.FromEnvironment(demo: true);
    internal CombatParameters? LocalCombatParameters { get; init; }
    public IReadOnlyDictionary<string, string>? DefaultMatch { get; init; }
    internal StartupClockTape? StartupClock { get; init; }
    internal Action<bool> SetWindowScaleFilter { get; init; } = null!;
    private Control? menu;
    private GodotDesktopScreenshots screenshots = null!;
    private GodotDesktopMusic music = null!;
    private ScreenpackMenus menus = null!;
    private GodotScreenpackMenu? screenpackMenu;
    private GodotScreenpackKeyboardMenu? keyboard;
    private GodotScreenpackBackdrop? backdrop;
    private ScreenpackAssets? screenpackAssets;
    private DesktopGameplayOptions gameplayOptions = null!;
    private ScreenpackLanguageOption languageOption = null!;
    private DesktopOptionDialogs optionDialogs = null!;
    private NetworkAddressMenu? networkAddresses;
    private GodotDesktopFullscreen fullscreen = null!;
    private ScreenpackMenuKeys titleKeys = null!, optionKeys = null!;
    private ScreenpackInfoBox? infoBox;
    private (Key Physical, Key Logical, bool Cancel)? infoBoxKey;
    private bool? infoBoxButtonCancel;
    private readonly record struct WelcomePress(string Source, int? Controller = null, string? Token = null);
    private WelcomePress? welcomeKey, welcomeButton;
    private (DesktopStoryboardSequence Sequence, Action ShowTitle, bool InTitleLoop, bool FromDemoRanking)? opening;
    private ScreenpackTitleFades titleFades = null!, optionFades = null!;
    private ScreenpackColorFade? menuFade;
    private int? titleFadeConfirmationPlayer;
    private ScreenpackFadeStyle activeFade;
    private readonly record struct MenuTransition(Action Run, ArcadeFlow.Mode? CampaignMode = null,
        bool StartsLocalVersus = false, bool StartsIdleDemo = false,
        string? LocalSelectionMode = null, bool CancelOnOpening = false)
    {
        public string? OpeningSelection => CampaignMode == ArcadeFlow.Mode.Arcade ? "arcade" : LocalSelectionMode;
    }
    private MenuTransition? afterMenuFade;
    private bool settingsModified, settingsNeedRestart;
    private VersusRoster? roster;
    private VersusBattle? battle;
    internal (int First, int Second)? ActiveLineup => battle?.ActiveLineup;
    internal (string Player1, string Player2, string Stage)? ActiveMatchPaths => battle?.ActiveMatchPaths;
    private DesktopFightDebugState fightDebugState = null!;
    private ArcadeFlow? arcade;
    private RosterCharacterPreview? localArcadePreview;
    private LocalVersusFlow? localVersus;
    private bool pendingLocalVersusSelection;
    private (LocalVersusFlow Selection, string Mode)? localVersusReturn;
    private (LocalVersusFlow.Selection Choice, QuickVersusMatch? Loaded)? pendingLocalVersus;
    private LocalVersusFlow.Selection? localVersusRound, watchRound, freeBattleRound, trainingRound;
    private GodotInputSource devices = null!;
    private bool exitAfterMatch, demo, selecting, demoEnabled;
    private bool demoAfterTitleRefresh;
    private bool resetIdleAfterTitleRefresh;
    private bool loadingDesktop;
    private SelectRoster? startupRoster;
    private TitleDemoSelection? demoSelection;
    private ScreenpackDemoSettings demoSettings = null!;
    private InputBits demoCancelKeys;
    private int idleTicks, demosSinceIntermission;
    private int completedSessionFrames;
    private bool advancingDesktopRefresh;
    private bool steppingCampaignUi;
    private int? quickStartPreviousPhysicsBudget;
    private ulong quickStartRenderDeadline;
    private int menuPlayer = 1;
    private int screenpackMatchNumber = 1;
    private MatchWinCounts modeWinCounts;
    private int menuHoldTicks;
    private InputBits[] titleCancelOrder = [];
    private int[,]? titleCancelTimes;
    private bool titleHelpReached;

    public VersusMode() { }

    internal VersusMode(TitleDemoSelection demoSelection) => this.demoSelection = demoSelection;

    public override async void _Ready()
    {
        try
        {
            string? scenario = System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_SCENARIO");
            string? trace = System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_TRACE");
            acceptanceRequested = scenario is not null || trace is not null;
            using var lockedScenario = StartupClock?.LockScenario(scenario, trace);
            if (acceptanceRequested)
            {
                Acceptance = BehaviorAcceptanceRun.Open(scenario ?? "", trace ?? "", StartupClock?.Sha256);
                if (System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_DEMO_REFRESH") == "1")
                    Acceptance.EnableDemoRefreshCapture();
            }
            if (StartupClock is not null && (DefaultMatch is not null || Startup.LaunchMode != DesktopLaunchMode.Menu ||
                Acceptance is not { CaptureOpening: true, UsesDelayInput: false, UsesRollbackInput: false }))
                throw new InvalidOperationException("An offline menu acceptance run is required for the startup clock.");
            if (Acceptance is { CaptureOpening: true, UsesDelayInput: false, UsesRollbackInput: false } &&
                Startup.LaunchMode == DesktopLaunchMode.Menu && OperatingSystem.IsWindows() &&
                !System.Environment.UserInteractive && DisplayServer.GetName() == "headless")
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                if (process.SessionId == 0)
                {
                    replayEdgeEvidence = ReplayEdgeEvidence.Open();
                    if (StartupClock is null && DefaultMatch is null && scenario is not null && trace is not null &&
                        !Startup.JoystickEnabled && Startup.CommandLine.Count == 3 &&
                        Startup.CommandLine.TryGetValue("-stats", out var stats) && stats == Path.Combine("save", "stats.json") &&
                        Startup.CommandLine.ContainsKey("-nojoy") && Startup.CommandLine.ContainsKey("-nosound") &&
                        System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_ROLLBACK_LOOPBACK") == "1")
                    {
                        if (System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_REPLAY_LIFETIME") == "1")
                            replayLifetime = new();
                        observeEmptyPrompt = !Acceptance.CapturePause &&
                            System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_EMPTY_PROMPT") == "1";
                        if (Acceptance.CapturePause && Startup.Configuration.GetValue("Config", "TrainingChar") == "kfm_zss" &&
                            Startup.Configuration.GetValue("Config", "TrainingStage") == "stages/kfm.def" &&
                            System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_TRAINING_READS") == "1")
                            trainingChoiceSample = 0;
                    }
                    observeRosterReference = StartupClock is null &&
                        System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_ROSTER_REFERENCE") == "1";
                    if (StartupClock is null && scenario is not null && trace is not null &&
                        System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_RESOURCE_READS") == "1")
                        contentReadEvidence = new(Startup, scenario, trace);
                }
            }
            if (Acceptance is { CaptureOpening: true, UsesDelayInput: false, UsesRollbackInput: false } &&
                Startup.LaunchMode == DesktopLaunchMode.Menu && OperatingSystem.IsWindows() &&
                DisplayServer.GetName() == "headless" && StartupClock is null && DefaultMatch is null &&
                scenario is not null && trace is not null && !Startup.JoystickEnabled &&
                Startup.CommandLine.ContainsKey("-nojoy") && Startup.CommandLine.ContainsKey("-nosound") &&
                System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_ROLLBACK_LOOPBACK") == "1" &&
                System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_REPLAY_DIAG") == "1")
            {
                if (System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_REPLAY_LIFETIME") == "1")
                    replayLifetime ??= new();
                if (System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_REPLAY_OWNERSHIP") == "1")
                    replayOwnership = new(() => Acceptance?.PendingUiObservationTick ?? -1);
            }
            titleEvidence = TitleEvidence.Open(Acceptance, StartupClock?.Sha256, scenario, trace, () => completedSessionFrames);
            fightDebugState = new(Startup);
            screenshots = new(Startup);
            music = new(this, Startup);
            devices = DefaultInputBindings.CreateSource(Startup);
            exitAfterMatch = Startup.LaunchMode == DesktopLaunchMode.QuickVersus || DefaultMatch is not null;
            if (exitAfterMatch)
            {
                var options = new Dictionary<string, string>(DefaultMatch ?? Startup.CommandLine);
                foreach (var option in Startup.CommandLine) options[option.Key] = option.Value;
                bool quickLaunch = Startup.LaunchMode == DesktopLaunchMode.QuickVersus;
                // Stock main.lua decodes stats before starting full-theme Quick VS; plain Quick VS
                // and the explicit storyboard branch terminate before reaching that frontend call.
                bool fullQuick = quickLaunch && Startup.CommandLine.ContainsKey("-loadmotif");
                if (fullQuick && !options.ContainsKey("-ip"))
                {
                    // Peer launches keep their synchronized pre-match timer.
                    loadingDesktop = true;
                    using var quickLoading = new GodotStartupLoading(this, Startup);
                    await PrepareScreenpack(quickLoading);
                    // f_commandLine exits before the ordinary title menu-start checkpoint.
                    Acceptance?.ObserveStartupLoading(completedSessionFrames, quickLoading.Refreshes);
                    completedSessionFrames = unchecked(completedSessionFrames + quickLoading.Refreshes);
                    quickLoading.WriteProbe();
                    if (Acceptance is { Finished: true } loadingRun)
                    {
                        QuitAcceptance(loadingRun.Passed ? 0 : 2);
                        return;
                    }
                    loadingDesktop = false;
                }
                if (fullQuick) Startup.ValidateStartupStatsJson();
                if (quickLaunch && options.Remove("-ip", out var address))
                {
                    BeginQuickNetplay(options, address.Length == 0 ? null : address);
                    return;
                }
                StartBattle(options, isDemo: false);
                if (quickLaunch && !acceptanceRequested && battle is not null && OperatingSystem.IsWindows() &&
                    !System.Environment.UserInteractive && DisplayServer.GetName() == "headless" &&
                    System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_DEBUG_CHECK") == "local-rate-v1")
                {
                    using var inspected = battle;
                    battle = null;
                    DebugAccelerationCheck.Run(this, Startup, devices, fightDebugState, inspected);
                    GetTree().Quit();
                    return;
                }
                if (quickLaunch && DisplayServer.GetName() != "headless")
                {
                    // The first draw and the following frame account for window setup and the first combat step.
                    // Limit their catch-up to the authored cadence so startup work cannot batch opening events.
                    int target = new DesktopGameplayOptions(Startup).MatchRenderFramerate();
                    quickStartPreviousPhysicsBudget = Engine.MaxPhysicsStepsPerFrame;
                    quickStartRenderDeadline = Engine.GetProcessFrames() + 2;
                    Engine.MaxPhysicsStepsPerFrame = 1 + (Engine.PhysicsTicksPerSecond - 1) / target;
                }
                return;
            }
            loadingDesktop = true;
            using var loading = new GodotStartupLoading(this, Startup, StartupClock);
            await PrepareScreenpack(loading);
            if (startupRoster is not null && Startup.BootLoadingMode > 0)
                StartSelectionPreload(startupRoster);

            Startup.ValidateStartupStatsJson();
            Startup.LoadNativeModules();

            demoSettings = ScreenpackDemoSettings.Load(Startup);
            demoEnabled = demoSettings.Enabled;
            demoCancelKeys = ScreenpackMenuKeys.ParseMask(demoSettings.CancelKeys);
            menus = ScreenpackMenus.Load(Startup);
            gameplayOptions = new DesktopGameplayOptions(Startup);
            languageOption = new(Startup);
            optionDialogs = new(Startup, gameplayOptions, MarkSettingsChanged);
            fullscreen = new(GetWindow(), Startup.Video);
            titleKeys = ScreenpackMenuKeys.Load(Startup, "Title Info");
            LoadTitleRepeat();
            // Keep the original token order without adding bindings to the title's normal mask.
            var cancelOrder = new List<InputBits>();
            var remainingCancel = titleKeys.Cancel;
            foreach (var token in ScreenpackMenuKeys.ReadValue(Startup, "Title Info", "menu.cancel.key")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var bit = ScreenpackMenuKeys.ParseMask(token) & remainingCancel;
                if (bit == InputBits.None) continue;
                cancelOrder.Add(bit);
                remainingCancel &= ~bit;
            }
            if (remainingCancel != InputBits.None) cancelOrder.Add(remainingCancel); // Default single token.
            titleCancelOrder = cancelOrder.ToArray();
            optionKeys = ScreenpackMenuKeys.Load(Startup, "Option Info");
            infoBox = ScreenpackInfoBox.Load(Startup);
            titleFades = ScreenpackTitleFades.Load(Startup);
            optionFades = ScreenpackTitleFades.Load(Startup, "Option Info");
            var title = !menus.Title.IsDeclared
                ? new ScreenpackMenu(Startup.MotifName, [new("versus", "versus", "VS Mode", null, false)])
                : menus.Title;
            screenpackMenu = new GodotScreenpackMenu(this, title, ActivateMenuItem, OptionValue, backdrop, Startup,
                isTitleAction: item => item.Id == "serverhost" || TitleAction(item) is not null,
                isConfiguredChoice: optionDialogs.IsConfiguredChoice,
                openSubmenu: OpenDesktopSubmenu);
            int resourceRefreshes = loading.Refreshes;
            Acceptance?.ObserveStartupLoading(completedSessionFrames, resourceRefreshes);
            await loading.RefreshAtCheckpoint("menu-start");
            Acceptance?.ObserveStartupLoading(unchecked(completedSessionFrames + resourceRefreshes),
                loading.Refreshes - resourceRefreshes, screenpackMenu.SectionGroup);
            completedSessionFrames = unchecked(completedSessionFrames + loading.Refreshes);
            loading.WriteProbe();
            if (Acceptance is { Finished: true } startupRun)
            {
                QuitAcceptance(startupRun.Passed ? 0 : 2);
                return;
            }
            // The original picks the first title track on the stream later used by the idle demo.
            int desktopSeed = Acceptance?.Seed ?? (Startup.CommandLine.TryGetValue("-ikemen-seed", out var seedText)
                ? int.Parse(seedText, CultureInfo.InvariantCulture) : Random.Shared.Next(1, int.MaxValue));
            demoSelection ??= new(Startup, desktopSeed, startupRoster,
                Startup.BootLoadingMode == 0 ? selectionPreload : null);
            StartOpening(ScreenpackStoryboard.OpeningPaths(Startup), () => ShowTitle(PlayDemoTitleMusic), inTitleLoop: true);
            loadingDesktop = false;
        }
        catch (Exception error) { Fail(error); }
    }

    // main.lua loads motif/fight and registers the roster before dispatching -loadmotif.
    // The initial caption is a presentation, not a session tick. Each timed checkpoint
    // can add at most one tick, independent of how many 20 ms deadlines elapsed.
    private async System.Threading.Tasks.ValueTask PrepareScreenpack(GodotStartupLoading loading)
    {
        await loading.PresentInitial();
        screenpackAssets = new ScreenpackAssets(Startup);
        backdrop = new GodotScreenpackBackdrop(screenpackAssets);
        backdrop.Preload("titlebg");
        ScreenpackMenuSounds.PrepareBank(Startup, message => GD.PushWarning(message));
        ScreenpackFont.PreloadDeclared(Startup, message => GD.PushWarning(message));
        screenpackAssets.ReadStartupFightDefinition();
        await loading.RefreshAtCheckpoint("motif-fight");
        int rosterOrdinal = 0;
        if (Startup.BootLoadingMode == 0)
            selectionPreload = new ScreenpackSelectionAssets(Startup);
        startupRoster = await SelectRoster.LoadAtStartup(Startup,
            () => loading.RefreshAtCheckpoint("roster", ++rosterOrdinal), selectionPreload);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (loadingDesktop) return;
        int presentations = 1;
        string? arcadeTitleFocus = null;
        (string Group, string Mode)? titleModeAtRefreshStart = null;
        bool localTitleTransition = false;
        (string Group, string Mode)? replayUiAtRefreshStart = null;
        string? stageAtRefreshStart = null;
        bool replayVersusServerRefresh = false;
        bool replayVersusStartedBattle = false;
        bool observeArcadeVersusRefreshInput = false;
        bool demoIntermissionHandoff = false;
        bool advancedArcadeSelection = false;
        bool startedArcadeIntro = false;
        string? arcadeRefreshEndStage = null;
        (string Group, string Mode, int[][][] Selected, int SelectedStage)? arcadeRefreshEndSelection = null;
        bool polledGuardedReplayList = false;
        advancingDesktopRefresh = true;
        try
        {
            bool openLocalVersusSelection = pendingLocalVersusSelection;
            if (pendingLocalVersus is { } openingMatch)
            {
                pendingLocalVersus = null;
                StartLocalVersus(openingMatch.Choice, openingMatch.Loaded);
            }
            // The title warning reads input between refreshes. Leave the warning on
            // the refresh that supplied the key, then close it before the next one.
            if (screenpackMenu is { IsVisible: true, IsTitleInfoBoxOpen: true } warning)
                ResolveInfoBoxInput(warning);
            // Return from expired fades before polling the destination's first input.
            if (battle is null && challengerBout is { Selection: null } && localVersus is { } challenger)
                challenger.FinishExpiredChallengerLaunch();
            else if (battle is null && arcade is { } campaign &&
                     (campaign.UsesLocalArcadeSelection || netplay is null && playingReplay is null))
            {
                campaign.FinishExpiredTeamCancel();
                if (arcade == campaign && campaign.UsesLocalArcadeSelection &&
                    !campaign.TryFinishExpiredRosterCancel()) campaign.TryFinishExpiredVersus();
            }
            else if (battle is null)
            {
                localVersus?.FinishExpiredTitleSelectionCancel();
                localVersus?.FinishExpiredFixedStageTraining();
                localVersus?.FinishExpiredLocalSurvivalSelect();
            }
            if (demoAfterTitleRefresh)
            {
                demoAfterTitleRefresh = false;
                StartDemo();
            }
            CommitReplayReturn();
            FinishReplayVersusBeforeRefresh();
            // f_demo may already have armed the outgoing fade on the first eligible title
            // tick. The welcome owns refreshes and input until f_warning returns.
            if ((menuFade is { IsEntering: true, IsFading: false } || afterMenuFade is { StartsIdleDemo: true }) &&
                screenpackMenu is { IsVisible: true, IsAtRoot: true, IsTitleSection: true } enteredTitle)
                OpenFirstRunInfoBox(enteredTitle);
            if (AdvanceChallengerPresentation()) return;
            polledGuardedReplayList = replayListInputGuard;
            // The original observes the title refresh before dispatching its confirmation.
            titleModeAtRefreshStart = randomTestReturning && randomTestReturnGroup is { } returnGroup
                ? (returnGroup, "randomtest") : CommittedTitleMode();
            replayUiAtRefreshStart = ReplayVersusUiContext();
            stageAtRefreshStart = AcceptanceUiStage;
            localTitleTransition = randomTestReturning || stageAtRefreshStart == "title" && afterMenuFade?.LocalSelectionMode is not null;
            replayVersusServerRefresh = IsReplayVersusServerRefresh(stageAtRefreshStart, replayUiAtRefreshStart);
            bool sampleAfterLocalVersusSettlement = localVersusRound is not null && !exitAfterMatch &&
                matchPause is null && victoryScreen is null &&
                battle is { ModeName: "versus", IsComplete: true, WinnerTeam: not null,
                    InterruptionRequested: false, EndedAtReplayEof: false };
            if (!sampleAfterLocalVersusSettlement && AdvanceAcceptanceUi())
            {
                presentations = 0;
                return;
            }
            if (randomTestReturning)
            {
                completingRandomTestReturn = true;
                return;
            }
            if (openLocalVersusSelection && pendingLocalVersusSelection)
            {
                pendingLocalVersusSelection = false;
                ShowSelection();
                return;
            }
            AdvanceTitleNavigation();
            AdvanceReplayListHold();
            if (quickStartPreviousPhysicsBudget is { } budget && Engine.GetProcessFrames() >= quickStartRenderDeadline)
            {
                Engine.MaxPhysicsStepsPerFrame = budget;
                quickStartPreviousPhysicsBudget = null;
            }
            if (AdvanceSelectionPreload()) return;
            bool advancingDemoRanking = menuRanking is { FromDemo: true };
            if (AdvanceMenuRanking()) return;
            demoIntermissionHandoff = advancingDemoRanking;
            if (advancingDemoRanking && Acceptance is { CaptureDemoRefresh: true } &&
                screenpackMenu is { IsVisible: true, IsTitleSection: true } demoTitle)
                Acceptance.ObserveDemoTitleHandoff(demoTitle.SelectedItem?.Id);
            if (opening is { } activeOpening)
            {
                // The storyboard loop refreshes only while active. Its terminal step
                // lets the restored title use the same UI tick.
                if (activeOpening.Sequence.Advance(SelectionPreloadReady)) return;
                demoIntermissionHandoff |= activeOpening.FromDemoRanking;
                FinishOpening(activeOpening.ShowTitle);
            }
            if (AdvanceQuickNetplay(ref presentations) || AdvanceNetplay(ref presentations)) return;
            backdrop?.Advance();
            if (playingReplay is { } replaySession)
            {
                bool inRecordedFight = battle?.ModeName == "netplayversus";
                bool inRecordedSelection = localVersus is not null;
                AdvanceReplay(ref presentations);
                replayVersusStartedBattle = inRecordedSelection && battle?.ModeName == "netplayversus";
                // System.runMatch exits before update on the terminal logic pass.
                // The reopened selection owns that refresh, including when a failed
                // continuation sync makes selection open on the closed replay.
                bool selectionOwnsRefresh = !replaySession.ReachedEnd &&
                    interruptedReplayReturn == InterruptedReplayReturn.None || replaySession.MissingContinuationSync &&
                    interruptedReplayReturn == InterruptedReplayReturn.OpenSelection;
                if (inRecordedFight && battle is null && localVersus is not null &&
                    playingReplay == replaySession && selectionOwnsRefresh)
                {
                    if (AdvanceAcceptanceUi()) presentations = 0;
                    else if (playingReplay == replaySession) AdvanceReplay(ref presentations);
                }
                return;
            }
            if (victoryScreen is not null)
            {
                AdvanceVictory();
                return;
            }
            if (AdvanceMenuFade())
            {
                if (demoAfterTitleRefresh)
                {
                    // The title loop refreshes once after the fade, before invoking the demo.
                    screenpackMenu!.Advance();
                    return;
                }
                // An incoming title fade can finish on the first idle tick.
                if (menuFade is not { IsEntering: true, IsFading: false } || screenpackMenu is not { IsAtRoot: true })
                    return;
            }
            if (keyboard is { } editor)
            {
                editor.Advance();
                return;
            }
            if (screenpackMenu is { IsVisible: true } view && AdvanceInfoBox(view)) return;
            screenpackMenu?.Advance();
            if (survivalResults is not null)
            {
                bool localResults = netplay is null && playingReplay is null && survival?.ModeName is ("survival" or "survivalcoop");
                AdvanceSurvivalResults();
                // runMatch returns before presenting the terminal motif step.
                // The next menu owns this session clock.
                if (localResults && survivalResults is null) presentations = 0;
                return;
            }
            if (battle is not null)
            {
                if (matchPause is { } paused)
                {
                    paused.Advance();
                    // The last pause refresh also belongs to the restored title or selection.
                    if (battle is null && !AdvanceAcceptanceUi(refreshCommitted: true))
                    {
                        if (localVersus is { } restoredSelection) restoredSelection.Advance();
                        else screenpackMenu?.Advance();
                    }
                    return;
                }
                AdvanceDesktopBattle(ref presentations, ref sampleAfterLocalVersusSettlement);
                if (sampleAfterLocalVersusSettlement)
                {
                    // A settled fight returns before the restored select loop samples this refresh.
                    if (AdvanceAcceptanceUi()) presentations = 0;
                    else if (battle is null && localVersus is { } restoredSelection)
                        restoredSelection.Advance();
                }
            }
            else if (challengerBout is { Selection: null } && localVersus is { } challengerSelect)
                challengerSelect.Advance();
            else if (arcade is { } mode)
            {
                bool captureOverlay = mode.UsesLocalArcadeSelection && mode.IsInBattleOverlay &&
                    (Acceptance is { CapturePostmatch: true } ||
                     mode.UsesLocalSingleArcade && Acceptance is { CaptureOpening: true });
                advancedArcadeSelection = mode.UsesLocalSingleArcade && Acceptance is { CaptureOpening: true } &&
                    mode.AcceptanceStage == "select";
                string? outgoingStage = mode.UsesLocalSingleArcade && Acceptance is { CaptureOpening: true }
                    ? mode.AcceptanceStage : null;
                bool outgoingVersus = outgoingStage == "versus" && mode.IsPresentingVersus;
                var outgoingSelection = outgoingStage == "intro" || outgoingVersus ? mode.ObserveAcceptanceSelection() : null;
                steppingCampaignUi = true;
                try { mode.Tick(completedSessionFrames); }
                finally { steppingCampaignUi = false; }
                startedArcadeIntro = advancedArcadeSelection && arcade == mode && mode.AcceptanceStage == "intro";
                observeArcadeVersusRefreshInput = mode.EnteredVersusOnNaturalIntroRefresh;
                if (arcade == mode && (outgoingStage == "intro" && mode.InterruptedIntroOnRefresh ||
                    outgoingVersus && battle is not null))
                {
                    // The refresh that supplied an intro-ending command and the last VS
                    // refresh both still present the outgoing screen.
                    arcadeRefreshEndStage = outgoingStage;
                    arcadeRefreshEndSelection = outgoingSelection;
                }
                // A terminal in-fight overlay step hands the same refresh to the campaign UI.
                if (captureOverlay && (arcade != mode || !mode.IsInBattleOverlay))
                    AdvanceAcceptanceUi(refreshCommitted: true);
                else if (mode.UsesLocalArcadeSelection && arcade is null &&
                    screenpackMenu is { IsVisible: true, IsTitleSection: true } restoredTitle)
                    arcadeTitleFocus = restoredTitle.SelectedItem?.Id;
            }
            else if (localVersus is { } versus) versus.Advance();
            else if (screenpackMenu is { IsAtRoot: true, IsVisible: true } && demoEnabled && AdvanceIdleTimer())
            {
                if (demoSelection!.CanStart)
                {
                    // The title loop dispatches the pending demo on its next refresh
                    // even when the Screenpack has no exit fade.
                    StartMenuFade(titleFades.Leave, entering: false);
                    afterMenuFade = new(() => demoAfterTitleRefresh = true, StartsIdleDemo: true);
                    ObserveTitleWait("demo-armed");
                    // The first title refresh after f_demo starts its fade draws and spends the initial sample.
                    if (menuFade is not null) AdvanceMenuFade();
                }
                else
                    demoEnabled = false;
            }
        }
        catch (Exception error) { Fail(error); }
        finally
        {
            advancingDesktopRefresh = false;
            if (resetIdleAfterTitleRefresh)
            {
                ObserveTitleWait("reset-before");
                idleTicks = 0;
                resetIdleAfterTitleRefresh = false;
                ObserveTitleWait("reset-after");
            }
            if (polledGuardedReplayList && presentations > 0) replayListInputGuard = false;
            int sessionClock = completedSessionFrames;
            completedSessionFrames = unchecked(sessionClock + presentations);
            if (Acceptance is { } scenario)
            {
                try
                {
                    bool wasFinished = scenario.Finished;
                    string? group = opening is { InTitleLoop: true } ? screenpackMenu?.SectionGroup : ObservedTitleGroup;
                    string stage = arcadeRefreshEndStage ?? AcceptanceUiStage;
                    // Both menu loops finish drawing before they open the next page.
                    if (stageAtRefreshStart == "title" && stage == "replay-select" && replayUiAtRefreshStart is null)
                        stage = "title";
                    else if (stageAtRefreshStart == "replay-select" && stage == "title" && playingReplay is not null)
                        stage = "replay-select";
                    if (demoIntermissionHandoff && presentations > 0)
                    {
                        var titleFocus = screenpackMenu is { IsVisible: true, IsTitleSection: true } title
                            ? title.SelectedItem?.Id : null;
                        scenario.ObserveDemoIntermissionHandoffInput(stage, titleFocus);
                    }
                    bool arcadeTitleTransition = titleModeAtRefreshStart is { Mode: "arcade" } &&
                        netplay is null && playingReplay is null && !advancedArcadeSelection;
                    // f_selectScreen exits before refresh, so the first VS sample also has no stage.
                    bool replayVersusScreenRefresh = IsReplayVersusScreen || replayVersusStartedBattle;
                    if (arcadeTitleTransition) scenario.ObserveArcadeTransitionInput("title");
                    else if (startedArcadeIntro || replayVersusScreenRefresh) scenario.ObserveArcadeTransitionInput("select");
                    var replayContext = ReplayVersusUiContext();
                    // Keep the server refresh's committed mode when its sampled button starts a fade.
                    if (replayContext is null or { Mode: "netplayversus" })
                        replayContext = replayUiAtRefreshStart ?? replayContext;
                    var returnedReplay = replayVersusReturn is not null && replayVersusReturn == localVersus &&
                        replayContext is { Mode: "netplayversus" } ? replayContext : null;
                    (string Group, string Mode)? returnedVersus = returnedReplay ??
                        (localVersusReturn is { } returned && returned.Selection == localVersus &&
                         screenpackMenu is { } returnMenu ? (returnMenu.SectionGroup, returned.Mode) : null);
                    bool omitStage = localTitleTransition || replayVersusScreenRefresh || arcadeTitleTransition && (stage is "title" or "select") ||
                        replayVersusServerRefresh && replayContext is { Mode: "netplayversus" };
                    int? sampledTick = scenario.PendingUiObservationTick;
                    // Observe the first overlay only. Do not read the prompt, input text or clipboard.
                    if (observeEmptyPrompt && sampledTick is int promptTick && netplay is null && playingReplay is null &&
                        screenpackMenu is { IsVisible: true, IsInfoBoxOpen: true, IsTitleInfoBoxOpen: false } promptMenu &&
                        promptMenu.SelectedItem?.Id is string promptItem &&
                        promptItem is "customres" or "customaspect" or "portchange" or "joinadd")
                    {
                        observeEmptyPrompt = false;
                        GD.Print(FormattableString.Invariant($"Menu prompt opened tick={promptTick} item={promptItem}"));
                    }
                    var selectionRoster = observeRosterReference && !omitStage && stage == "select" &&
                        playingReplay is null && netplay is null && challengerBout is null
                        ? arcade?.ActiveSelectionRoster ?? localVersus?.ActiveSelectionRoster : null;
                    if (scenario.ObserveUiRefresh(selectionRoster, omitStage ? null : stage, sessionClock, presentations,
                        menuRanking?.Screen.Observe() ?? arcade?.AcceptanceRanking, arcadeTitleFocus, group,
                        selection: arcadeRefreshEndStage is not null ? arcadeRefreshEndSelection : arcade?.ObserveAcceptanceSelection(),
                        arcadeReturnContext: ArcadeReturnUiContext(),
                        menuContext: ChallengerUiContext() ?? replayContext ?? titleModeAtRefreshStart ?? LocalVersusSelectionUiContext(stage),
                        arcadeIntroVersusRefresh: observeArcadeVersusRefreshInput,
                        demoReturnContext: DemoReturnUiContext(stage), localVersusReturnContext: returnedVersus))
                    {
                        if (returnedReplay is not null) replayVersusReturn = null;
                        else localVersusReturn = null;
                    }
                    if (completingRandomTestReturn) FinishRandomTestReturn();
                    if (sampledTick is not null && presentations > 0 && !wasFinished)
                        titleEvidence?.Record("ui-end", new { tick = sampledTick, clock = sessionClock,
                            presentations, stage = omitStage ? null : stage, idleTicks, demosSinceIntermission,
                            arcadeSelection = !omitStage && stage is ("select" or "versus")
                                ? arcade?.ReadSelectionEvidence() : null });
                    replayEdgeEvidence?.Commit(sessionClock, presentations, omitStage ? null : stage);
                    if (!wasFinished && scenario.Finished) QuitAcceptance(scenario.Passed ? 0 : 2);
                }
                catch (Exception error) { Fail(error); }
            }
            else if (completingRandomTestReturn) FinishRandomTestReturn();
        }
    }

    private void AdvanceDesktopBattle(ref int presentations, ref bool sampleAfterLocalVersusSettlement)
    {
        presentations = 0;
        while (battle is { } activeBattle)
        {
            bool settled = activeBattle.Advance(Engine.PhysicsTicksPerSecond, out int presented,
                liveSettlement: !exitAfterMatch && !demo, sessionClock: unchecked(completedSessionFrames + presentations));
            completedSessionFrames = unchecked(completedSessionFrames + activeBattle.SessionClockAdjustment);
            presentations += presented;
            if (activeBattle != battle) return;
            if (activeBattle.InterruptionRequested)
            {
                Acceptance?.ObserveBattleInterruption(activeBattle.ModeName, activeBattle.InterruptionMatchTime);
                if (randomTesting)
                {
                    // Upstream main.lua:3562 runs one refresh after game() returns before returning to title.
                    randomTestReturning = true;
                    randomTestReturnGroup = screenpackMenu?.SectionGroup;
                    demoSelection!.ResumeFromMatch(activeBattle.RngState);
                    activeBattle.Dispose();
                    battle = null;
                    presentations--;
                    return;
                }
                ShowTitle();
                return;
            }
            if (!settled) return;
            if (demo)
            {
                bool matchReturned = !activeBattle.EndedAtReplayEof;
                // The terminal logic pass returns before System.update. The next
                // title, ranking or storyboard refresh owns this session clock.
                if (matchReturned) presentations--;
                FinishDemo(matchReturned);
                return;
            }
            bool stopBeforeVictory = false;
            if (!exitAfterMatch && TryShowVictory(activeBattle, CompleteDesktopBattle, UsesVictoryScreen(activeBattle.ModeName),
                sampleAfterLocalVersusSettlement ? () => stopBeforeVictory = AdvanceAcceptanceUi() : null))
            {
                sampleAfterLocalVersusSettlement = false;
                if (stopBeforeVictory)
                {
                    presentations = 0;
                    return;
                }
                activeBattle.CommitLocalMotifObservation();
                return;
            }

            CompleteDesktopBattle();
            activeBattle.CommitLocalMotifObservation();
            if (arcade is { IsPreparingNextTimeAttackFight: true })
            {
                // The next VS screen owns the refresh on which the settled fight returns.
                presentations--;
                return;
            }
            if (survival is null || battle is null || battle == activeBattle) return;
            // The next local Survival fight takes over before the settled fight refreshes.
            presentations--;
        }
    }

    // options.lua runs inside main.menu.loop. Its own style and focus remain active.
    private string? ObservedTitleGroup => screenpackMenu is not { IsVisible: true } view ? null
        : view.IsTitleSection ? view.SectionGroup
        : matchPause is null && battle is null && netplay is null && playingReplay is null
            ? view.TitleGroupForPage(menus.Title, menus.Options) : null;

    private string AcceptanceUiStage => opening is not null ? "opening"
        : afterSelectionPreload is not null ? "loading"
        : matchPause is not null ? "pause"
        : victoryScreen is not null ? "victory"
        : menuRanking is not null ? "ranking"
        : survivalResults is not null ? "results"
        : battle is not null ? "battle"
        : challengerBout is { Selection: null } ? "select"
        : arcade is not null ? arcade.AcceptanceStage
        : localVersus is { IsPlayingLoadingStoryboard: true } ? "opening"
        : localVersus is not null || pendingLocalVersus is not null || selecting ? "select"
        : replayMenu is { } replay && screenpackMenu is { IsVisible: true } menu && menu.IsCurrentPage(replay.Page)
            ? "replay-select"
        : screenpackMenu is { IsVisible: true, IsTitleInfoBoxOpen: true } ? "info-box"
        : ObservedTitleGroup is not null ? "title" : "menu";

    private (string Group, string Mode)? DemoReturnUiContext(string stage)
    {
        if (battle is not null || arcade is not null || playingReplay is not null || netplay is not null ||
            screenpackMenu is not { IsTitleSection: true } title) return null;
        return stage switch
        {
            "ranking" when menuRanking is { FromDemo: true } => (title.SectionGroup, "demo"),
            "title" or "opening" => (title.SectionGroup, ""),
            _ => null,
        };
    }

    private (string Group, string Mode)? ArcadeReturnUiContext()
    {
        if (screenpackMenu is null || battle is not null || victoryScreen is not null ||
            demo || playingReplay is not null || netplay is not null) return null;
        if (arcade is { UsesLocalSingleArcade: true, IsInBattleOverlay: false })
            return (screenpackMenu.SectionGroup, "arcade");
        return arcade is null && screenpackMenu is { IsVisible: true, IsTitleSection: true }
            ? (screenpackMenu.SectionGroup, "") : null;
    }

    private bool IsEnteringLocalArcade =>
        (afterMenuFade ?? afterSelectionPreload) is { CampaignMode: ArcadeFlow.Mode.Arcade };

    // The title commits the mode before its fade and preload hand off to selection.
    private (string Group, string Mode)? CommittedTitleMode()
    {
        if (screenpackMenu is not { } view) return null;
        if (IsEnteringLocalArcade) return (view.SectionGroup, "arcade");
        if ((afterMenuFade ?? afterSelectionPreload)?.LocalSelectionMode is { } mode)
            return (view.SectionGroup, mode);
        if (pendingLocalVersusSelection || (afterMenuFade ?? afterSelectionPreload) is { StartsLocalVersus: true })
            return (view.SectionGroup, "versus");
        return null;
    }

    private (string Group, string Mode)? LocalVersusSelectionUiContext(string stage)
    {
        if (screenpackMenu is not { } view) return null;
        if (stage == "ranking" && survival is { } run && netplay is null && playingReplay is null)
            return (view.SectionGroup, run.ModeName);
        if (stage == "select" && arcade?.LocalSelectionMode is { } campaignMode)
            return (view.SectionGroup, campaignMode);
        if (localVersus is { IsLocalVersus: true } || pendingLocalVersus is not null || selecting)
            return (view.SectionGroup, "versus");
        if (localVersus?.TitleSelectionMode is { } mode) return (view.SectionGroup, mode);
        // The title remains the active menu on every refresh after returning
        // from selection, including submenus before the next confirmation.
        if (stage == "title" && ObservedTitleGroup is { } titleGroup && netplay is null &&
            playingReplay is null && arcade is null && localVersus is null && opening is null)
            return (titleGroup, "");
        return null;
    }

    private bool AdvanceAcceptanceUi(bool refreshCommitted = false)
    {
        if (Acceptance is not { } scenario) return false;
        try
        {
            // The match owns results input until return, unless a separate postmatch tape is active.
            bool survivalHandoff = battle is not null && survival is not null &&
                (survivalResults is null || !scenario.CapturePostmatch) &&
                netplay is null && playingReplay is null;
            // Arcade spends one last battle pass before the victory or results overlay owns its input.
            bool arcadeHandoff = battle is not null && victoryScreen is null &&
                arcade is { UsesLocalArcadeSelection: true };
            if (!scenario.Finished && playingReplay is not null &&
                battle?.ModeName == "netplayversus" && matchPause is null)
                return false; // The published tape owns battle, settlement and victory inputs.
            if (!scenario.Finished &&
                ((battle is { IsComplete: false } || exitAfterMatch && battle is not null || survivalHandoff || arcadeHandoff) && matchPause is null ||
                 scenario.CapturePostmatch && victoryScreen is not null &&
                 (playingReplay is not null || netplay is { UsesRollback: false } ||
                  scenario.UsesRollbackInput && netplay is { UsesRollback: true })))
                return false;
            if (!scenario.Finished && !scenario.CapturePostmatch && scenario.CaptureOpening &&
                (arcade is { UsesLocalSingleArcade: true, IsInBattleOverlay: true } ||
                 victoryScreen is { Battle.ObservesArcadeReturn: true }))
            {
                // With no post-match tape the reference keeps the menu input clock
                // suspended while the battle owns the overlay.
                devices.ApplyVirtualKeyboard(InputBits.None, InputBits.None);
                return false;
            }
            if (scenario.CapturePause && matchPause is { } paused)
            {
                if (trainingChoiceSample is >= 0 and < 512 && netplay is null && playingReplay is null)
                    paused.ObserveTrainingChoices(trainingChoiceSample++);
                scenario.StepPause(paused.SelectedItem, completedSessionFrames, battle!.GameTime, devices.ApplyVirtualKeyboard);
            }
            else
            {
                bool titleOpening = opening is { InTitleLoop: true };
                string stage = titleOpening ? "title" : AcceptanceUiStage;
                bool omitReplayStage = IsReplayVersusScreen || IsReplayVersusServerRefresh(stage, ReplayVersusUiContext());
                bool omitStage = omitReplayStage || randomTestReturning || stage == "title" && afterMenuFade?.LocalSelectionMode is not null;
                string? focus = !omitStage && (titleOpening || screenpackMenu is { IsVisible: true })
                    ? screenpackMenu?.SelectedItem?.Id : null;
                // The final Continue update can hand its refresh directly to the
                // ranking. Capture the submitted fight before StepUi commits it.
                if (stage == "ranking" && arcade is { UsesLocalSingleArcade: true, LastSubmittedAcceptanceSelection: { } submitted })
                    scenario.ObserveArcadeTitleReturnSelection(submitted.Selected, submitted.SelectedStage);
                scenario.StepUi(omitStage ? null : stage, focus, completedSessionFrames, devices.ApplyVirtualKeyboard,
                    inTitleSection: screenpackMenu is { IsVisible: true, IsTitleSection: true }, replayEnded: replayEnded,
                    refreshCommitted: refreshCommitted, ranking: refreshCommitted ? arcade?.AcceptanceRanking : null,
                    arcadeReturnContext: refreshCommitted ? ArcadeReturnUiContext() : null,
                    menuContext: refreshCommitted ? LocalVersusSelectionUiContext(stage) : null);
            }
            replayEnded = false;
            if (!scenario.Finished) return false;
            QuitAcceptance(scenario.Passed ? 0 : 2);
        }
        catch (Exception error) { Fail(error); }
        return true;
    }

    private void CompleteDesktopBattle()
    {
        if (CompleteChallengerBout()) return;
        if (battle is { WinnerTeam: not null } settled) modeWinCounts = settled.WinCounts;
        if (exitAfterMatch) QuitAfterQuickMatch();
        else if (arcade is { } mode)
        {
            var finished = battle!;
            battle = null;
            mode.Settle(finished);
        }
        else if (randomTesting) LaunchRandomTestMatch();
        else if (survival is not null) SettleSurvival();
        else if (bonus is not null) SettleBonus(battle!);
        else if (watchRound is { } previous)
        {
            CompleteLocalBattleResult(previous, "watch");
            OpenWatch(previous);
        }
        else if (freeBattleRound is { } rematch)
        {
            CompleteLocalBattleResult(rematch, "freebattle");
            OpenFreeBattle(rematch);
        }
        else if (teamVersusRound is { } teamVersus)
        {
            // Team Versus uses the same "versus" statistics as Local VS.
            // Capture the completed battle before opening selection disposes it.
            if (teamVersus.Mode == LocalVersusFlow.Mode.TeamVersus)
                CompleteLocalBattleResult(teamVersus.Selection, "versus");
            else if (teamVersus.Mode == LocalVersusFlow.Mode.VersusCoop)
                CompleteLocalBattleResult(teamVersus.Selection, "versuscoop");
            OpenTeamVersus(teamVersus.Mode, teamVersus.Selection);
        }
        else if (localVersusRound is { } selection)
        {
            var returnObserver = battle is { ModeName: "versus", WinnerTeam: not null } ? Acceptance : null;
            CompleteLocalBattleResult(selection, "versus");
            ShowSelection(selection);
            if (returnObserver is not null && localVersus is { } restoredSelection)
            {
                returnObserver.ObserveSelectionReopened();
                localVersusReturn = (restoredSelection, "versus");
            }
        }
        else ShowTitle();
    }

    private void CompleteLocalBattleResult(LocalVersusFlow.Selection selection, string mode)
    {
        if (battle is not { WinnerTeam: { } winner } completed) return;
        completed.ObserveLocalMotifReturn();
        SaveVersusStatistics(Startup, selection, completed, winner, completed.ElapsedMatchTicks, mode);
    }

    private void QuitAfterQuickMatch()
    {
        music.Stop();
        Quit(drainPlayback: true);
    }

    internal void QuitGracefully(int status = 0) => Quit(status, drainPlayback: true);

    private void Quit(int status = 0, bool drainPlayback = false)
    {
        Acceptance?.OnExit(status == 0);
        SetPhysicsProcess(false);
        SetProcessInput(false);
        FinishDesktopExit(status, drainPlayback);
    }

    private void FinishDesktopExit(int status, bool drainPlayback = false)
    {
        // Only a final process exit reaches this point. Stop menu and battle voices before
        // the mix that retires the clock, while the scene still owns the streams.
        screenpackMenu?.StopCues();
        battle?.StopAudio();
        DesktopExit.Quit(this, status, drainPlayback || screenpackMenu is not null || battle is not null);
    }

    private bool ReachedTitleHelpThreshold()
    {
        if (titleCancelTimes is not { } times || times.GetLength(0) != devices.PlayerCount)
        {
            times = titleCancelTimes = new int[devices.PlayerCount, titleCancelOrder.Length];
            titleHelpReached = false;
        }
        // getInputTime(-1, keys) returns the first positive hold in player/key order.
        // Keep advancing masked holds: one may already be past 30 when first exposed.
        int first = 0;
        for (int player = 0; player < devices.PlayerCount; player++)
        {
            var held = devices.SampleMenuPlayer(player + 1).Buttons;
            for (int key = 0; key < titleCancelOrder.Length; key++)
            {
                ref int ticks = ref times[player, key];
                ticks = (held & titleCancelOrder[key]) == 0 ? 0 : Math.Min(ticks + 1, 31);
                if (first == 0) first = ticks;
            }
        }
        bool reached = !titleHelpReached && first > 30;
        titleHelpReached = first > 30;
        return reached;
    }

    private bool AdvanceInfoBox(GodotScreenpackMenu view)
    {
        bool rootTitle = replayMenu is null && view.IsVisible && view.IsAtRoot && view.IsTitleSection &&
            !view.ContainsPage(menus.Options);
        if (!rootTitle || replayListInputGuard) titleCancelTimes = null;
        if (view.IsInfoBoxOpen)
        {
            if (!view.IsTitleInfoBoxOpen) ResolveInfoBoxInput(view);
            return true;
        }
        if (!view.IsAtRoot || infoBox is null) return false;
        if (rootTitle)
        {
            if (!replayListInputGuard && ReachedTitleHelpThreshold()) view.ShowInfoBox(infoBox);
            return view.IsInfoBoxOpen;
        }
        var held = devices.SampleMenu(0);
        if (((held.Player1 | held.Player2) & titleKeys.Cancel) == 0)
            menuHoldTicks = 0;
        else if (menuHoldTicks <= 30 && ++menuHoldTicks == 31)
            view.ShowInfoBox(infoBox);
        return view.IsInfoBoxOpen;
    }

    private WelcomePress? ReadWelcomePress(InputEvent input, InputBits mask)
    {
        if (Acceptance is not { ObservingWelcome: true }) return null;
        string source = input is InputEventKey ? "keyboard" : "held-binding";
        WelcomePress? result = null;
        for (int player = 1; player <= 2; player++)
        foreach (var bit in Enum.GetValues<InputBits>())
        {
            if ((mask & bit) == 0 || !devices.MatchesPress(player, input, bit)) continue;
            if (result.HasValue) return new WelcomePress(source);
            result = new WelcomePress(source, player, bit.ToString().ToLowerInvariant());
        }
        return result ?? new WelcomePress(input is InputEventKey ? "keyboard" : "unknown");
    }

    private void ResolveInfoBoxInput(GodotScreenpackMenu view)
    {
        // f_warning sees only keys still held at the end of the event pump.
        bool? keyCancel = null;
        if (infoBoxKey is { } key && (key.Physical != Key.None
            ? Input.IsPhysicalKeyPressed(key.Physical) : Input.IsKeyPressed(key.Logical)))
            keyCancel = key.Cancel;
        if (infoBox is { } layout && (keyCancel.HasValue || infoBoxButtonCancel.HasValue))
        {
            bool cancel = keyCancel == true || infoBoxButtonCancel == true;
            view.PlayCue(cancel ? layout.CancelSound : layout.ConfirmSound);
            view.CloseInfoBox();
            if (Acceptance is { ObservingWelcome: true } observer)
            {
                var press = keyCancel == cancel && infoBoxButtonCancel == cancel ? null
                    : keyCancel == cancel ? welcomeKey : welcomeButton;
                observer.ObserveWelcomeClose(cancel, view.IsTitleInfoBoxOpen,
                    press?.Source ?? "unknown", press?.Controller, press?.Token);
            }
        }
        infoBoxKey = null;
        infoBoxButtonCancel = null;
        welcomeKey = welcomeButton = null;
    }

    private bool OpenFirstRunInfoBox(GodotScreenpackMenu view)
    {
        if (!view.IsAtRoot || !Startup.IsFirstRun || infoBox is not { } information) return false;
        bool before = Startup.IsFirstRun;
        Startup.AcknowledgeFirstRun();
        view.ShowInfoBox(information);
        Acceptance?.ObserveWelcomeOpen(before, Startup.IsFirstRun, view.IsTitleInfoBoxOpen);
        return true;
    }

    private void ObserveTitleWait(string phase) =>
        titleEvidence?.Record(phase, new { idleTicks, resetIdleAfterTitleRefresh, demosSinceIntermission,
            limit = demoSettings.TitleWait, focus = screenpackMenu?.SelectedItem?.Id,
            fadePending = afterMenuFade is { StartsIdleDemo: true }, demoAfterTitleRefresh });

    private bool AdvanceIdleTimer()
    {
        int before = idleTicks;
        bool due = ++idleTicks >= demoSettings.TitleWait;
        titleEvidence?.Record("wait", new { before, idleTicks, due, limit = demoSettings.TitleWait,
            resetIdleAfterTitleRefresh, demosSinceIntermission, focus = screenpackMenu?.SelectedItem?.Id });
        return due;
    }

    private void StartDemo()
    {
        ObserveTitleWait("demo-start");
        var selection = demoSelection!.Next();
        var flags = Selected(selection.Player1, selection.Player2, selection.Stage, 8);
        flags["-p1.pal"] = selection.Palette1.ToString(CultureInfo.InvariantCulture);
        flags["-p2.pal"] = selection.Palette2.ToString(CultureInfo.InvariantCulture);
        if (demoSettings.StopTitleMusic) music.Stop();
        StartBattle(flags, isDemo: true);
    }

    private void FinishDemo(bool matchReturned = false)
    {
        var finishedBattle = battle!;
        if (matchReturned) finishedBattle.ObserveDemoReturn();
        else Acceptance?.ObserveDemoEnd();
        demoSelection!.ResumeFromMatch(finishedBattle.RngState);
        ObserveTitleWait("demo-finished");
        if (demosSinceIntermission < demoSettings.IntroWaitCycles)
        {
            demosSinceIntermission++;
            ReturnToTitleAfterDemo();
            return;
        }
        demosSinceIntermission = 0;
        finishedBattle.Dispose();
        battle = null;
        demo = false;
        if (!OpenDemoRanking(() => PlayDemoIntro(fromRanking: true))) PlayDemoIntro();
    }

    private void PlayDemoIntro(bool fromRanking = false)
    {
        if (ScreenpackStoryboard.TitleIntroPath(Startup) is not { } intro)
        {
            ReturnToTitleAfterDemo();
            return;
        }
        // Even when the demo leaves music alone, the intro leads to a title BGM draw on the demo stream.
        StartOpening([intro], () => ShowTitle(PlayDemoTitleMusic), fromDemoRanking: fromRanking);
    }

    private void ReturnToTitleAfterDemo() =>
        ShowTitle(demoSettings.StopTitleMusic || demoSettings.PlayFightMusic ? PlayDemoTitleMusic : null);

    private void PlayDemoTitleMusic() => music.PlayMotif("title", demoSelection!, clearWhenUndefined: true);

    private void StartOpening(IEnumerable<string> paths, Action showTitle, bool inTitleLoop = false, bool fromDemoRanking = false)
    {
        var sequence = new DesktopStoryboardSequence(this, Startup, music, devices, paths,
            usePreviousRefreshInput: true, stepFollowingFilesOnEnd: inTitleLoop, evidence: titleEvidence);
        titleEvidence?.Record("opening-start", new { inTitleLoop, fromDemoRanking });
        opening = (sequence, showTitle, inTitleLoop, fromDemoRanking);
        if (!sequence.Advance(SelectionPreloadReady)) FinishOpening(showTitle);
    }

    private void FinishOpening(Action showTitle)
    {
        opening = null;
        titleEvidence?.Record("opening-finished", new { idleTicks, demosSinceIntermission });
        showTitle();
        if (menuFade is null) OpenFirstRunInfoBox(screenpackMenu!);
    }

    private void ShowTitle() => ShowTitle(LocalBattleUsesTitleRandom || randomTesting
        ? PlayDemoTitleMusic : () => music.PlayMotif("title", clearWhenUndefined: true));

    private void ShowTitle(Action? startTitleMusic)
    {
        titleCancelTimes = null;
        ClearChallenger();
        afterMenuFade = null;
        demoAfterTitleRefresh = false;
        CloseSelectionWait();
        modeWinCounts = default;
        if (randomTesting && battle is { } randomTestBattle)
            demoSelection!.ResumeFromMatch(randomTestBattle.RngState);
        randomTesting = false;
        randomTestReturning = false;
        completingRandomTestReturn = false;
        randomTestReturnGroup = null;
        if (trainingRound is { } trainingChoice && battle is not null)
            SaveVersusStatistics(Startup, trainingChoice, finished: null, winner: 0, elapsedTicks: 0, mode: "training");
        victoryScreen = null;
        if (matchPause is not null) Acceptance?.ObservePauseTitleReturn();
        CloseMatchPause();
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        if (arcade is { } campaign) screenpackMatchNumber = campaign.MatchNumber;
        arcade?.Dispose();
        arcade = null;
        survival = null;
        survivalObservationRoster = null;
        survivalResults = null;
        survivalStatistics = null;
        localVersus?.Dispose();
        localVersus = null;
        pendingLocalVersusSelection = false;
        localVersusReturn = null;
        pendingLocalVersus = null;
        localVersusRound = watchRound = freeBattleRound = trainingRound = null;
        bonus = null;
        bonusRound = null;
        teamVersusRound = null;
        demo = selecting = false;
        idleTicks = 0;
        Engine.MaxFps = DesktopGameplayOptions.InterfaceRenderFramerate;
        HideMenu();
        screenpackMenu!.Show();
        startTitleMusic?.Invoke();
        StartMenuFade(titleFades.Enter, entering: true);
    }

    private void LeaveTitle(Action action, string? item = null) =>
        LeaveTitle(new MenuTransition(action), item);

    private void LeaveTitle(MenuTransition transition, string? item)
    {
        if (item is not null) screenpackMenu!.PlayConfirm(item);
        LeaveMenu(titleFades.Leave, transition);
    }

    private void LeaveMenu(ScreenpackFadeStyle style, Action action) =>
        LeaveMenu(style, new MenuTransition(action));

    private void LeaveMenu(ScreenpackFadeStyle style, MenuTransition transition)
    {
        StartMenuFade(style, entering: false);
        if (menuFade is null) transition.Run();
        else afterMenuFade = transition;
    }

    private void StartMenuFade(ScreenpackFadeStyle style, bool entering)
    {
        ClearMenuFade();
        var view = screenpackMenu!;
        var fade = new ScreenpackColorFade(style, entering, view.FadeAnimationLength(style.Animation));
        if (!fade.IsActive) return;
        activeFade = style;
        menuFade = fade;
        view.DrawFade(style, fade.Alpha, blocksInput: true, fade.AnimationTick);
    }

    private void ClearMenuFade()
    {
        menuFade = null;
        titleFadeConfirmationPlayer = null;
        screenpackMenu?.ClearFade();
    }

    private bool AdvanceMenuFade()
    {
        if (screenpackMenu is not { IsVisible: true } view) return false;
        bool wasFading = menuFade is { IsFading: true };
        if (!wasFading && afterMenuFade is { } transition)
        {
            if (transition.StartsIdleDemo && view.IsTitleInfoBoxOpen) return true;
            afterMenuFade = null;
            ClearMenuFade();
            transition.Run();
            // The last fading refresh has already been polled. The next input belongs
            // to the roster. Keep the separate deferred opening for a zero-length fade.
            if (transition.StartsLocalVersus && pendingLocalVersusSelection)
            {
                pendingLocalVersusSelection = false;
                ShowSelection();
            }
            if (transition.CancelOnOpening && transition.OpeningSelection is { } mode)
            {
                if (localVersus is { } selection && selection.TitleSelectionMode == mode)
                    selection.CancelOnOpeningRefresh();
                else if (arcade is { } campaign && campaign.LocalSelectionMode == mode)
                    campaign.CancelOnOpeningRefresh();
            }
            return true;
        }
        if (menuFade is { IsActive: true } fade)
        {
            byte opacity = fade.Alpha;
            int? animationTick = fade.AnimationTick;
            if (fade.IsFirstFrame) view.PlayCue(activeFade.Sound);
            fade.Advance();
            view.DrawFade(activeFade, opacity, fade.IsFading || afterMenuFade is not null, animationTick);
            if (!fade.IsFading && titleFadeConfirmationPlayer is { } player)
            {
                titleFadeConfirmationPlayer = null;
                ConsumeTitleFadeConfirmation(view, player);
            }
        }
        else if (menuFade is not null)
            ClearMenuFade();
        if (!wasFading && !view.ContainsPage(menus.Options)) OpenFirstRunInfoBox(view);
        return wasFading;
    }

    private void ConsumeTitleFadeConfirmation(GodotScreenpackMenu view, int player)
    {
        var held = devices.SampleMenu(0);
        var buttons = player == 1 ? held.Player1 : held.Player2;
        if ((buttons & titleKeys.Done) == 0) return;
        if (OpenFirstRunInfoBox(view))
        {
            // The welcome reads the preceding command after the title refresh and before drawing.
            view.PlayCue(infoBox!.ConfirmSound);
            view.CloseInfoBox();
        }
        else ConfirmMenu(view, player);
    }

    private void ActivateMenuItem(ScreenpackMenuItem item)
    {
        if (IsEnteringLocalArcade) return;
        var view = screenpackMenu!;
        if (netplayServer is { } server && view.IsCurrentPage(server))
        {
            ActivateNetplayServer(view, item);
            return;
        }
        if (playingReplay is not null)
        {
            ActivateSyncedReplayItem(view, item);
            return;
        }
        if (replayMenu is not null)
        {
            ActivateReplayItem(view, item);
            return;
        }
        if (view.ContainsPage(menus.Options))
        {
            if (optionDialogs.Activate(view, item)) return;
            switch (item.Id)
            {
                case "savesettings" or "savereturn":
                    bool restart = settingsModified && settingsNeedRestart;
                    try
                    {
                        if (settingsModified)
                        {
                            gameplayOptions.Save();
                            settingsModified = false;
                        }
                    }
                    catch (Exception error) when (error is (IOException or UnauthorizedAccessException)
                        and not StartupConfigurationSaveException)
                    {
                        view.Report(error.Message);
                        return;
                    }
                    view.PlayConfirm(item.Id);
                    if (restart) optionDialogs.ShowWarning(view, saved: true, () => Quit());
                    else if (item.Id == "savereturn") ReturnFromOptions();
                    return;
                case "return":
                    ReturnFromOptionsWithoutSaving(view);
                    return;
                case "default":
                    RestoreOptionDefaults(view);
                    return;
                case "back":
                    CancelMenu(view, escape: false);
                    return;
                case "keyboard" or "gamepad":
                    if (item.Id == "gamepad" && !Startup.JoystickEnabled) view.PlayConfirm(item.Id);
                    else OpenKeyboard(view, item);
                    return;
                case "inputdefault":
                    view.PlayConfirm(item.Id);
                    DesktopInputDefaults.Apply(Startup);
                    DefaultInputBindings.RefreshDesktop(devices, Startup);
                    MarkSettingsChanged(restart: false);
                    return;
                case "fullscreen":
                    AdjustOption(view, DesktopGameplayOption.Fullscreen, 1);
                    return;
                case "vsync":
                    AdjustOption(view, DesktopGameplayOption.VSync, 1);
                    return;
                case "keepaspect":
                    AdjustOption(view, DesktopGameplayOption.KeepAspect, 1);
                    return;
                case "windowscalemode":
                    AdjustOption(view, DesktopGameplayOption.WindowScaleMode, 1);
                    return;
                case "quickcontinue":
                    AdjustOption(view, DesktopGameplayOption.QuickContinue, 1);
                    return;
                case "autoguard":
                    AdjustOption(view, DesktopGameplayOption.AutoGuard, 1);
                    return;
                case "dizzy":
                    AdjustOption(view, DesktopGameplayOption.Dizzy, 1);
                    return;
                case "guardbreak":
                    AdjustOption(view, DesktopGameplayOption.GuardBreak, 1);
                    return;
                case "redlife":
                    AdjustOption(view, DesktopGameplayOption.RedLife, 1);
                    return;
                case "debugmode":
                case "debugkeys":
                case "vsscreenloading":
                case "turnsloading":
                case "teamduplicates":
                case "teamlifeshare":
                case "teampowershare":
                case "losekosimul":
                case "losekotag":
                case "aipalette":
                case "aisurvivalpalette":
                case "audioducking":
                case "stereoeffects":
                case "enablemodel":
                case "enablemodelshadow":
                case "netcode":
                    AdjustOption(view, GetOption(item)!.Value, 1);
                    return;
                case "airamping":
                    AdjustOption(view, DesktopGameplayOption.AiRamping, 1);
                    return;
            }
            if (item.Id == "language" || GetOption(item) is not null) return;
        }
        else
        {
            switch (item.Id)
            {
                case "serverhost":
                    BeginNetplay(item, address: null);
                    return;
                case "joinadd" when networkAddresses is { } addresses && view.IsCurrentPage(addresses.Page):
                    addresses.OpenEditor(view);
                    return;
                case "back":
                    view.Back(playCancel: true);
                    return;
                case "exit":
                    Quit();
                    return;
            }
            if (networkAddresses is { } book && view.IsCurrentPage(book.Page) && book.AddressFor(item) is { } address)
            {
                BeginNetplay(item, address);
                return;
            }
            if (TitleAction(item) is { } transition)
            {
                LeaveTitle(item.Id is "options" or "replay" or "randomtest"
                    ? transition : transition with { Run = () => WaitForSelectionPreload(transition) }, item.Id);
                return;
            }
        }
        view.Report($"Unavailable action: {item.Label}");
    }

    private bool OpenDesktopSubmenu(ScreenpackMenuItem item)
    {
        var view = screenpackMenu!;
        if (view.ContainsPage(menus.Options)) return optionDialogs.Open(view, item);
        if (item is not { Id: "serverjoin", Submenu: { } page }) return false;
        if (networkAddresses is null || !ReferenceEquals(networkAddresses.AuthoredPage, page))
            networkAddresses = new(Startup, page);
        view.PlayConfirm(item.Id);
        view.Open(networkAddresses.Page);
        return true;
    }

    private MenuTransition? TitleAction(ScreenpackMenuItem item)
    {
        if (item.BonusOpponent is { } opponent) return new MenuTransition(() => OpenBonus(opponent));
        if (item.Id == "arcade")
        {
            const ArcadeFlow.Mode mode = ArcadeFlow.Mode.Arcade;
            return new MenuTransition(() => OpenArcade(mode), mode);
        }
        // The first refresh after closing the title still belongs to the transition.
        if (item.Id == "versus")
            return new MenuTransition(() => pendingLocalVersusSelection = true, StartsLocalVersus: true,
                LocalSelectionMode: "versus");
        Action? action = item.Id switch
        {
            "teamarcade" => () => OpenArcade(ArcadeFlow.Mode.TeamArcade),
            "teamcoop" => () => OpenArcade(ArcadeFlow.Mode.TeamCoop),
            "timeattack" => () => OpenArcade(ArcadeFlow.Mode.TimeAttack),
            "teamversus" => () => OpenTeamVersus(LocalVersusFlow.Mode.TeamVersus),
            "versuscoop" => () => OpenTeamVersus(LocalVersusFlow.Mode.VersusCoop),
            "freebattle" => () => OpenFreeBattle(),
            "watch" => () => OpenWatch(),
            "randomtest" => OpenRandomTest,
            "replay" => OpenReplayMenu,
            "training" => () => OpenTraining(),
            "survival" => () => OpenSurvival(cooperative: false),
            "survivalcoop" => () => OpenSurvival(cooperative: true),
            "options" when menus.Options.Items.Count > 0 => ShowOptions,
            _ => null
        };
        // main.t_itemname aliases the two team entries to the single-mode handlers.
        return action is null ? null : new MenuTransition(action, LocalSelectionMode: item.Id switch
        {
            "teamarcade" => "arcade",
            "teamversus" => "versus",
            "teamcoop" or "timeattack" or "versuscoop" or "freebattle" or "watch" or
                "training" or "survival" or "survivalcoop" or "randomtest" => item.Id,
            _ => null
        });
    }

    private void ShowOptions()
    {
        screenpackMenu!.Open(menus.Options, "optionbg", "Option Info");
        // options.lua reads both cues on the same stream as the surrounding title.
        music.PlayMotif("option", demoSelection!);
        StartMenuFade(optionFades.Enter, entering: true);
    }

    private void OpenKeyboard(GodotScreenpackMenu view, ScreenpackMenuItem item) =>
        keyboard = ScreenpackMenuKeys.OpenKeyboard(view, Startup, devices, item,
            () => MarkSettingsChanged(restart: false), () => keyboard = null);

    private void OpenArcade(ArcadeFlow.Mode mode)
    {
        var session = netplay;
        var replay = playingReplay;
        var plan = replay?.Startup ?? session?.Startup ?? Startup;
        bool synchronized = replay is not null || session is not null;
        bool sharesTitleSelection = !synchronized && mode is (ArcadeFlow.Mode.Arcade or ArcadeFlow.Mode.TeamArcade or ArcadeFlow.Mode.TimeAttack or ArcadeFlow.Mode.TeamCoop);
        Action close = synchronized ? ReturnToSynchronizedServer
            : sharesTitleSelection ? ReturnFromLocalCampaign : ShowTitle;
        try
        {
            int seed = replay?.Sync.Seed ?? session?.Timing.Seed ?? (plan.CommandLine.TryGetValue("-ikemen-seed", out var text)
                ? int.Parse(text, CultureInfo.InvariantCulture) : Random.Shared.Next(1, int.MaxValue));
            if (seed <= 0 || seed == int.MaxValue) throw new ArgumentOutOfRangeException("-ikemen-seed");
            seed = !synchronized ? Acceptance?.Seed ?? seed : seed;
            var preview = synchronized || sharesTitleSelection || mode == ArcadeFlow.Mode.TeamCoop
                ? null : (localArcadePreview ??= new(seed));
            arcade = new ArcadeFlow(plan, devices, synchronized ? 1 : menuPlayer, seed, MenuPanel, MenuSurface,
                screenpackAssets!, screenpackMenu!.PlayCue,
                music, close,
                (encounter, palette, slot, battleSeed, loaded) => LaunchArcadeFight(encounter, palette, slot, battleSeed, mode, loaded), mode,
                synchronizeAfterBattle: synchronized ? SynchronizeCampaignAfterMatch : null,
                cooperativeRandom: replay?.VersusSelection ?? session?.VersusSelection,
                prepareMatch: synchronized ? null : (encounter, palette, slot) => PrepareArcadeFight(plan, encounter,
                    palette, slot, mode, synchronized: false),
                localCharacterPreview: preview,
                restartThemeCue: screenpackMenu!.RestartCue,
                selectionAssets: SelectionAssets(plan), localArcadeSelection: sharesTitleSelection
                    ? demoSelection!.LocalSelection : null);
            screenpackMenu!.Hide();
            arcade.Open();
        }
        catch (Exception error) when (!synchronized &&
            error is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            GD.PushWarning(error.Message);
            ShowTitle();
            screenpackMenu!.Report(error.Message);
        }
    }

    private void ReturnFromLocalCampaign()
    {
        if (arcade is { LastSubmittedAcceptanceSelection: { } selection })
            Acceptance?.ObserveArcadeTitleReturnSelection(selection.Selected, selection.SelectedStage);
        ShowTitle(PlayDemoTitleMusic);
    }

    private Func<CancellationToken, QuickVersusMatch> PrepareArcadeFight(DesktopStartupPlan plan, ArcadeEncounter encounter,
        int palette, int inputSlot, ArcadeFlow.Mode mode, bool synchronized)
    {
        var snapshot = plan.SnapshotForMatchLoad();
        var options = new DesktopGameplayOptions(snapshot);
        var flags = Selected(encounter.Player, encounter.Opponent, encounter.Stage, 0);
        flags["-p1.pal"] = palette.ToString(CultureInfo.InvariantCulture);
        flags["-p2.pal"] = encounter.OpponentPalette.ToString(CultureInfo.InvariantCulture);
        flags["-p1.input"] = inputSlot.ToString(CultureInfo.InvariantCulture);
        flags["-p2.ai"] = (encounter.Ai ?? options.Get(DesktopGameplayOption.Difficulty)).ToString(CultureInfo.InvariantCulture);
        if (encounter.Time is { } time) flags["-time"] = time.ToString(CultureInfo.InvariantCulture);
        // start.lua numbers encounters, while main.f_default makes the CPU side the home team.
        var context = new MatchModeContext(encounter.Number, 2)
        {
            Name = mode switch
            {
                ArcadeFlow.Mode.TeamCoop => synchronized ? "netplayteamcoop" : "teamcoop",
                ArcadeFlow.Mode.TimeAttack => "timeattack",
                _ => "arcade",
            },
            InitialScores = encounter.InitialScores,
            InitialWinCounts = modeWinCounts,
            InitialTimeTicks = encounter.InitialTimeTicks,
        };
        var timing = synchronized ? null : LocalCombatParameters;
        return token => encounter.LoadBattle(snapshot, flags, context, timing, token);
    }

    private void LaunchArcadeFight(ArcadeEncounter encounter, int palette, int inputSlot, int seed, ArcadeFlow.Mode mode,
        QuickVersusMatch? loaded)
    {
        var session = netplay;
        var replay = playingReplay;
        var plan = replay?.Startup ?? session?.Startup ?? Startup;
        bool synchronized = replay is not null || session is not null;
        var options = synchronized ? new DesktopGameplayOptions(plan) : gameplayOptions;
        try
        {
            var match = loaded ?? PrepareArcadeFight(plan, encounter, palette, inputSlot, mode, synchronized)(default);
            int? playerWins = encounter.Rounds ?? (encounter.OpponentTeam is { Members.Count: 1 } team
                ? team.Mode switch
                {
                    TeamMode.Simul => options.Get(DesktopGameplayOption.SimulMatchWins),
                    TeamMode.Tag => options.Get(DesktopGameplayOption.TagMatchWins),
                    _ => null
                }
                : null);
            if (replay is not null)
            {
                StartReplayBattle(match, playerWins);
                return;
            }
            if (session is not null)
            {
                StartNetplayBattle(match, encounter.ShowVersus && options.LoadDuringVersus, playerWins);
                return;
            }
            HideMenu();
            // A launch reached inside a campaign UI step still belongs to that screen's
            // refresh. A natural VS handoff reached by the host starts the fight now.
            int fightClock = unchecked(completedSessionFrames +
                (steppingCampaignUi && arcade is { UsesLocalArcadeSelection: true } ? 1 : 0));
            battle = new VersusBattle(this, plan, match, devices, displayHud: true,
                player1WinsRequired: playerWins, battleSeed: seed, allowOpponentInput: false,
                menuButtons: InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S,
                preMatchTime: fightClock, music: music, screenpackAssets: screenpackAssets, debugState: fightDebugState,
                observeArcadeReturn: mode is ArcadeFlow.Mode.Arcade or ArcadeFlow.Mode.TeamArcade or ArcadeFlow.Mode.TimeAttack or ArcadeFlow.Mode.TeamCoop,
                offlineCampaignMotif: mode is ArcadeFlow.Mode.Arcade or ArcadeFlow.Mode.TeamArcade or ArcadeFlow.Mode.TimeAttack or ArcadeFlow.Mode.TeamCoop,
                campaignMode: mode);
            if (arcade is { UsesLocalSingleArcade: true })
                battle.BeginArcadeUiClock(fightClock);
            bool singleChallenger = mode == ArcadeFlow.Mode.Arcade && ChallengerEnabledFor(battle);
            bool teamChallenger = mode == ArcadeFlow.Mode.TeamArcade &&
                battle.TeamChallengerDiagnosticFormat is { } teamFormat &&
                arcade?.CanOpenTeamChallenger(teamFormat) == true;
            if (singleChallenger || teamChallenger)
            {
                if (singleChallenger) battle.TryLocalChallenger = TryBeginChallenger;
                battle.TryAuditedChallenger = TryBeginAuditedChallenger;
                Acceptance?.ObserveExperimentalChallengerArcadeLaunch(encounter.Number, match.Player1.Input,
                    encounter.Stage, encounter.Opponent);
            }
        }
        catch (Exception error) when (!synchronized) { Fail(error); }
    }

    private void ReturnFromOptions() => LeaveMenu(optionFades.Leave, ShowTitleAfterOptions);

    private void ShowTitleAfterOptions()
    {
        while (screenpackMenu!.ContainsPage(menus.Options) && screenpackMenu.Back()) { }
        PlayDemoTitleMusic();
        StartMenuFade(titleFades.Enter, entering: true);
    }

    private void ReturnFromOptionsWithoutSaving(GodotScreenpackMenu view)
    {
        view.PlayCancel();
        if (settingsNeedRestart) optionDialogs.ShowWarning(view, saved: false, ReturnFromOptions);
        else ReturnFromOptions();
    }

    private string? OptionValue(ScreenpackMenuItem item)
    {
        if (screenpackMenu?.ContainsPage(menus.Options) != true) return null;
        if (item.Id == "language") return languageOption.Display;
        if (item.Id == "shaders") return MenuValue(gameplayOptions.ExternalShaders.Count > 0 ? "Enabled" : "Disabled");
        if (optionDialogs.Display(item) is { } value) return value;
        if (GetOption(item) is not { } option) return null;
        if (option == DesktopGameplayOption.RollbackNetcode)
            return gameplayOptions.Get(option) == 1
                ? MenuValue("rollbacknetcode", "Rollback")
                : MenuValue("delaynetcode", "Delay-based");
        if (option == DesktopGameplayOption.GameSpeed)
        {
            long speed = gameplayOptions.GameSpeedLevel;
            if (speed == 0) return MenuValue("Normal");
            string magnitude = Math.Abs((decimal)speed).ToString(CultureInfo.InvariantCulture);
            return MenuValue(speed < 0 ? "Slow" : "Fast", speed < 0 ? "Slow %i" : "Fast %i")
                .Replace("%i", magnitude, StringComparison.Ordinal).Replace("%d", magnitude, StringComparison.Ordinal);
        }
        string? label = option switch
        {
            DesktopGameplayOption.Fullscreen or DesktopGameplayOption.QuickContinue or DesktopGameplayOption.AutoGuard
                or DesktopGameplayOption.AiRamping or DesktopGameplayOption.Dizzy or DesktopGameplayOption.GuardBreak
                or DesktopGameplayOption.RedLife or DesktopGameplayOption.TeamDuplicates
                or DesktopGameplayOption.TeamLifeShare or DesktopGameplayOption.TeamPowerShare
                or DesktopGameplayOption.SimulLoseOnKo or DesktopGameplayOption.TagLoseOnKo =>
                gameplayOptions.Get(option) == 1 ? "Yes" : "No",
            DesktopGameplayOption.Credits when gameplayOptions.Get(option) == 0 => "Disabled",
            DesktopGameplayOption.RoundTime when gameplayOptions.Get(option) == -1 => "None",
            DesktopGameplayOption.Msaa when gameplayOptions.Get(option) == 0 => "Disabled",
            DesktopGameplayOption.VSync or DesktopGameplayOption.KeepAspect or DesktopGameplayOption.DebugMode
                or DesktopGameplayOption.DebugKeys or DesktopGameplayOption.VsScreenLoading or DesktopGameplayOption.TurnsLoading
                or DesktopGameplayOption.EnableModel or DesktopGameplayOption.EnableModelShadow
                or DesktopGameplayOption.StereoEffects or DesktopGameplayOption.AudioDucking =>
                gameplayOptions.Get(option) == 1 ? "Enabled" : "Disabled",
            DesktopGameplayOption.WindowScaleMode => gameplayOptions.Get(option) == 1 ? "Bilinear" : "Nearest",
            DesktopGameplayOption.ArcadePalette or DesktopGameplayOption.SurvivalPalette =>
                gameplayOptions.Get(option) == 1 ? "Random" : "Default",
            _ => null,
        };
        return label is null ? gameplayOptions.Display(option) : MenuValue(label);
    }

    private string MenuValue(string label, string? fallback = null)
    {
        string key = $"menu.valuename.{label.ToLowerInvariant()}";
        if (Startup.Motif.TryGetValue($"{Startup.Language}.Option Info", key, out var authored)
            || Startup.Motif.TryGetValue("Option Info", key, out authored))
            return authored;
        return fallback ?? label;
    }

    private DesktopGameplayOption? GetOption(ScreenpackMenuItem item)
    {
        if (screenpackMenu?.ContainsPage(menus.Options) != true) return null;
        return item.Id switch
        {
            "difficulty" => DesktopGameplayOption.Difficulty,
            "roundtime" => DesktopGameplayOption.RoundTime,
            "roundsnumsingle" => DesktopGameplayOption.MatchWins,
            "roundsnumsimul" => DesktopGameplayOption.SimulMatchWins,
            "losekosimul" => DesktopGameplayOption.SimulLoseOnKo,
            "minsimul" => DesktopGameplayOption.SimulMinimum,
            "maxsimul" => DesktopGameplayOption.SimulMaximum,
            "roundsnumtag" => DesktopGameplayOption.TagMatchWins,
            "losekotag" => DesktopGameplayOption.TagLoseOnKo,
            "mintag" => DesktopGameplayOption.TagMinimum,
            "maxtag" => DesktopGameplayOption.TagMaximum,
            "minturns" => DesktopGameplayOption.TurnsMinimum,
            "maxturns" => DesktopGameplayOption.TurnsMaximum,
            "maxdrawgames" => DesktopGameplayOption.MaxDrawGames,
            "lifemul" => DesktopGameplayOption.Life,
            "singlevsteamlife" => DesktopGameplayOption.SingleVsTeamLife,
            "gamespeed" => DesktopGameplayOption.GameSpeed,
            "credits" => DesktopGameplayOption.Credits,
            "quickcontinue" => DesktopGameplayOption.QuickContinue,
            "autoguard" => DesktopGameplayOption.AutoGuard,
            "dizzy" => DesktopGameplayOption.Dizzy,
            "guardbreak" => DesktopGameplayOption.GuardBreak,
            "redlife" => DesktopGameplayOption.RedLife,
            "teamduplicates" => DesktopGameplayOption.TeamDuplicates,
            "teamlifeshare" => DesktopGameplayOption.TeamLifeShare,
            "teampowershare" => DesktopGameplayOption.TeamPowerShare,
            "debugmode" => DesktopGameplayOption.DebugMode,
            "debugkeys" => DesktopGameplayOption.DebugKeys,
            "vsscreenloading" => DesktopGameplayOption.VsScreenLoading,
            "turnsloading" => DesktopGameplayOption.TurnsLoading,
            "players" => DesktopGameplayOption.Players,
            "aipalette" => DesktopGameplayOption.ArcadePalette,
            "aisurvivalpalette" => DesktopGameplayOption.SurvivalPalette,
            "airamping" => DesktopGameplayOption.AiRamping,
            "turnsrecoverybase" => DesktopGameplayOption.TurnsRecoveryBase,
            "turnsrecoverybonus" => DesktopGameplayOption.TurnsRecoveryBonus,
            "mastervolume" => DesktopGameplayOption.MasterVolume,
            "bgmvolume" => DesktopGameplayOption.BgmVolume,
            "sfxvolume" => DesktopGameplayOption.SfxVolume,
            "audioducking" => DesktopGameplayOption.AudioDucking,
            "stereoeffects" => DesktopGameplayOption.StereoEffects,
            "panningrange" => DesktopGameplayOption.PanningRange,
            "fullscreen" => DesktopGameplayOption.Fullscreen,
            "vsync" => DesktopGameplayOption.VSync,
            "keepaspect" => DesktopGameplayOption.KeepAspect,
            "windowscalemode" => DesktopGameplayOption.WindowScaleMode,
            "msaa" => DesktopGameplayOption.Msaa,
            "enablemodel" => DesktopGameplayOption.EnableModel,
            "enablemodelshadow" => DesktopGameplayOption.EnableModelShadow,
            "netcode" => DesktopGameplayOption.RollbackNetcode,
            "framedelay" => DesktopGameplayOption.RollbackFrameDelay,
            _ => null
        };
    }

    private DesktopStoryboardSequence OpenSkippedVersusLoadingStoryboard(Control surface, string path) =>
        // The local selection host has already sampled input for this refresh.
        new(surface, Startup, music, devices, [path], stepOnLoad: true, useAllControllers: true, stopOnCancel: true,
            usePreviousRefreshInput: false);

    private void ShowSelection() => ShowSelection(previous: null);

    private void ShowSelection(LocalVersusFlow.Selection? previous)
    {
        localVersusReturn = null;
        // A completed Local VS returns to character select with its last cursors,
        // but the next fight is a fresh match. Keep the desktop session clock.
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        localVersusRound = null;
        screenpackMatchNumber = 1;
        var selectionRandom = demoSelection!.LocalSelection;
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        try
        {
            var layout = ScreenpackSelectLayout.Load(Startup);
            if (layout.IsDeclared)
            {
                screenpackMenu!.Hide();
                localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
                    MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic), LaunchLocalVersus, selectionRandom.RandomState,
                    previous: previous, synchronizedVersus: selectionRandom,
                    returnFromVersus: ShowSelection, playVersusMusic: () => music.PlayMotif("vs", selectionRandom),
                    prepareMatch: choice => PrepareLocalVersus(choice, LocalVersusFlow.Mode.Versus),
                    selectionAssets: SelectionAssets(Startup),
                    openLoadingStoryboard: OpenSkippedVersusLoadingStoryboard)
                {
                    PlayCharacterWave = screenpackMenu.PlayCharacterWave
                };
                return;
            }
            roster ??= VersusRoster.Load(Startup);
            selecting = true;
            screenpackMenu!.Hide();
            var box = MenuPanel("selectbg");
            var p1 = Choice(box, "Player 1", roster.Characters);
            var p2 = Choice(box, "Player 2", roster.Characters);
            var stage = Choice(box, "Stage", roster.Stages);
            var start = new Button { Text = "Fight" };
            box.AddChild(start);
            start.Pressed += () =>
            {
                try { StartBattle(Selected(p1.Text, p2.Text, stage.Text, 0), isDemo: false); }
                catch (Exception error) { Fail(error); }
            };
            start.GrabFocus();
        }
        catch (Exception error) { Fail(error); }
    }

    private void OpenTraining(LocalVersusFlow.Selection? previous = null)
    {
        screenpackMatchNumber = 1;
        var selectionRandom = demoSelection!.LocalSelection;
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        CloseMatchPause();
        battle?.Dispose();
        battle = null;
        var layout = ScreenpackSelectLayout.Load(Startup);
        screenpackMenu!.Hide();
        localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic),
            (choice, _) => LaunchTraining(choice), demoSelection.RngState, LocalVersusFlow.Mode.Training, menuPlayer,
            previous: previous, synchronizedVersus: selectionRandom, selectionAssets: SelectionAssets(Startup));
    }

    private bool LocalBattleUsesTitleRandom => trainingRound is not null || watchRound is not null ||
        arcade is { UsesLocalArcadeSelection: true } || (!exitAfterMatch && playingReplay is null && netplay is null &&
        battle?.ModeName is ("versus" or "versuscoop" or "freebattle" or "bonus"));

    private void PreserveLocalSelectionRandomState()
    {
        if (LocalBattleUsesTitleRandom && battle is { } current)
            demoSelection!.ResumeFromMatch(current.RngState);
    }

    private void OpenWatch(LocalVersusFlow.Selection? previous = null)
    {
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        watchRound = null;
        screenpackMatchNumber = 1;
        var layout = ScreenpackSelectLayout.Load(Startup);
        screenpackMenu!.Hide();
        // Longer title fades consume the first remapped tick before the select screen opens.
        bool remappedInput = previous is null && menuPlayer == 2 && titleFades.Leave is { Time: <= 1, Animation: < 0 };
        var selectionRandom = demoSelection!.LocalSelection;
        localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic), LaunchWatch, demoSelection.RngState,
            LocalVersusFlow.Mode.Watch, menuPlayer, previous: previous, remappedMenuInput: remappedInput,
            returnFromVersus: OpenWatch, playVersusMusic: () => music.PlayMotif("vs", selectionRandom),
            synchronizedVersus: selectionRandom,
            prepareMatch: choice => PrepareLocalVersus(choice, LocalVersusFlow.Mode.Watch), selectionAssets: SelectionAssets(Startup));
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
    }

    private void LaunchWatch(LocalVersusFlow.Selection choice, QuickVersusMatch? loaded)
    {
        localVersus?.Dispose();
        localVersus = null;
        watchRound = choice;
        StartLoadedBattle(loaded ?? PrepareLocalVersus(choice, LocalVersusFlow.Mode.Watch)(default),
            isDemo: false, modeName: "watch", teams: choice);
    }

    private void OpenFreeBattle(LocalVersusFlow.Selection? previous = null)
    {
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        freeBattleRound = null;
        screenpackMatchNumber = 1;
        var layout = ScreenpackSelectLayout.Load(Startup);
        screenpackMenu!.Hide();
        bool remappedInput = previous is null && menuPlayer == 2 && titleFades.Leave is { Time: <= 1, Animation: < 0 };
        var selectionRandom = demoSelection!.LocalSelection;
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic), LaunchFreeBattle, selectionRandom.RandomState,
            LocalVersusFlow.Mode.FreeBattle, menuPlayer,
            label => screenpackMenu.Report($"Quick Match team mode '{label}' is not available."),
            previous, remappedMenuInput: remappedInput, returnFromVersus: OpenFreeBattle, synchronizedVersus: selectionRandom,
            playVersusMusic: () => music.PlayMotif("vs", selectionRandom),
            prepareMatch: choice => PrepareLocalVersus(choice, LocalVersusFlow.Mode.FreeBattle), selectionAssets: SelectionAssets(Startup));
    }

    private void LaunchFreeBattle(LocalVersusFlow.Selection choice, QuickVersusMatch? loaded)
    {
        localVersus?.Dispose();
        localVersus = null;
        freeBattleRound = choice;
        StartLoadedBattle(loaded ?? PrepareLocalVersus(choice, LocalVersusFlow.Mode.FreeBattle)(default),
            isDemo: false, modeName: "freebattle", teams: choice);
    }

    private static IReadOnlyList<TurnsReserve>? TurnsReserves(LocalVersusFlow.Team? team) =>
        team?.Mode == TeamMode.Turns ? team.Members.Skip(1)
            .Select(pick => new TurnsReserve(pick.Fighter.DefinitionPath!, pick.Palette)).ToArray() : null;

    private IReadOnlyList<SimulPartner>? SimulPartners(LocalVersusFlow.Team? team, bool human, int? cpuDifficulty = null)
    {
        if (team?.Mode != TeamMode.Simul) return null;
        int difficulty = cpuDifficulty ?? gameplayOptions.Get(DesktopGameplayOption.Difficulty);
        return team.Members.Skip(1).Select((pick, index) => new SimulPartner(
            pick.Fighter.DefinitionPath!, pick.Palette, human ? 0 : Math.Clamp(team.SelectionOrder[index + 1].Fighter.Ai ?? difficulty, 0, 8)))
            .ToArray();
    }

    private IReadOnlyList<TagPartner>? TagPartners(LocalVersusFlow.Team? team, bool human)
    {
        if (team?.Mode != TeamMode.Tag) return null;
        int difficulty = gameplayOptions.Get(DesktopGameplayOption.Difficulty);
        return team.Members.Skip(1).Select((pick, index) => new TagPartner(pick.Fighter.DefinitionPath!, pick.Palette,
            human ? 0 : Math.Clamp(team.SelectionOrder[index + 1].Fighter.Ai ?? difficulty, 0, 8))).ToArray();
    }

    private void LaunchTraining(LocalVersusFlow.Selection choice)
    {
        localVersus?.Dispose();
        localVersus = null;
        trainingRound = choice;
        var options = Selected(choice);
        options["-p1.input"] = menuPlayer.ToString(CultureInfo.InvariantCulture);
        options["-p2.input"] = (3 - menuPlayer).ToString(CultureInfo.InvariantCulture);
        options["-time"] = "-1";
        options["-rounds"] = "0";
        options["-draws"] = "0";
        // Training keeps P2 Single. P1's Simul partners are CPU controlled,
        // while Tag shares the initiating controller as in start.f_remapAI.
        var selection = QuickVersusMatch.LoadSelected(Startup, options, default, new MatchModeContext(1, 1) { Name = "training" },
            firstTurnsReserves: TurnsReserves(choice.FirstTeam), secondTurnsReserves: null,
            firstSimulPartners: SimulPartners(choice.FirstTeam, human: false), secondSimulPartners: null,
            firstTagPartners: TagPartners(choice.FirstTeam, human: true), secondTagPartners: null,
            combatParameters: LocalCombatParameters, musicOverrides: choice.MusicOverrides);
        HideMenu();
        battle = new VersusBattle(this, Startup, selection, devices, displayHud: true,
            menuButtons: InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S,
            battleSeed: demoSelection!.RngState, training: true, preMatchTime: completedSessionFrames, music: music, screenpackAssets: screenpackAssets,
            debugState: fightDebugState);
    }

    private void LaunchLocalVersus(LocalVersusFlow.Selection choice, QuickVersusMatch? loaded)
    {
        localVersus?.Dispose();
        localVersus = null;
        if (advancingDesktopRefresh)
        {
            // The VS screen owns the refresh that supplied the confirmation.
            // Start the battle after that refresh has committed its session clock.
            pendingLocalVersus = (choice, loaded);
            return;
        }
        StartLocalVersus(choice, loaded);
    }

    private void StartLocalVersus(LocalVersusFlow.Selection choice, QuickVersusMatch? loaded)
    {
        localVersusRound = choice;
        screenpackMenu?.StopCues();
        StartLoadedBattle(loaded ?? PrepareLocalVersus(choice, LocalVersusFlow.Mode.Versus)(default), isDemo: false);
    }

    private static OptionButton Choice(VBoxContainer parent, string name, List<string> items)
    {
        var row = new HBoxContainer();
        parent.AddChild(row);
        row.AddChild(new Label { Text = name });
        var choices = new OptionButton();
        row.AddChild(choices);
        foreach (var item in items) choices.AddItem(item);
        choices.Select(0);
        return choices;
    }

    private VBoxContainer MenuPanel(string? background)
    {
        var surface = MenuSurface(background);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var box = new VBoxContainer();
        center.AddChild(box);
        return box;
    }

    private Control MenuSurface(string? background)
    {
        HideMenu();
        menu = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(menu);
        menu.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (background is not null) backdrop?.Attach(menu, background);
        return menu;
    }

    private void HideMenu()
    {
        menu?.Hide();
        menu?.QueueFree();
        menu = null;
    }

    private static Dictionary<string, string> Selected(string p1, string p2, string stage, int ai) => new()
    {
        ["-p1"] = p1, ["-p2"] = p2, ["-s"] = stage,
        ["-p1.ai"] = ai.ToString(CultureInfo.InvariantCulture), ["-p2.ai"] = ai.ToString(CultureInfo.InvariantCulture)
    };

    private static Dictionary<string, string> Selected(LocalVersusFlow.Selection choice)
    {
        var options = Selected(choice.First.Fighter.DefinitionPath!, choice.Second.Fighter.DefinitionPath!, choice.Stage.Path, 0);
        options["-p1.pal"] = choice.First.Palette.ToString(CultureInfo.InvariantCulture);
        options["-p2.pal"] = choice.Second.Palette.ToString(CultureInfo.InvariantCulture);
        return options;
    }

    private Func<CancellationToken, QuickVersusMatch> PrepareLocalVersus(LocalVersusFlow.Selection choice, LocalVersusFlow.Mode mode)
    {
        bool freeBattle = mode == LocalVersusFlow.Mode.FreeBattle;
        bool watch = mode == LocalVersusFlow.Mode.Watch;
        bool versusCoop = mode == LocalVersusFlow.Mode.VersusCoop;
        var snapshot = Startup.SnapshotForMatchLoad();
        var options = Selected(choice);
        if (watch || freeBattle)
        {
            int difficulty = gameplayOptions.Get(DesktopGameplayOption.Difficulty);
            if (watch) options["-p1.ai"] = (choice.First.Fighter.Ai ?? difficulty).ToString(CultureInfo.InvariantCulture);
            // For Quick Match the AI levels belong to the slots picked before VS order selection.
            var cpuLead = freeBattle && choice.SecondTeam.Mode is TeamMode.Simul or TeamMode.Tag
                ? choice.SecondTeam.SelectionOrder[0] : choice.Second;
            options["-p2.ai"] = (cpuLead.Fighter.Ai ?? difficulty).ToString(CultureInfo.InvariantCulture);
            options["-p1.input"] = menuPlayer.ToString(CultureInfo.InvariantCulture);
            options["-p2.input"] = (3 - menuPlayer).ToString(CultureInfo.InvariantCulture);
        }
        string name = freeBattle ? "freebattle" : watch ? "watch" : versusCoop ? "versuscoop" : "versus";
        var context = new MatchModeContext(1, freeBattle ? 2 : 1) { Name = name, InitialWinCounts = modeWinCounts };
        var firstTeam = mode == LocalVersusFlow.Mode.Versus ? null : choice.FirstTeam;
        var secondTeam = mode == LocalVersusFlow.Mode.Versus ? null : choice.SecondTeam;
        var firstTurns = TurnsReserves(firstTeam);
        var secondTurns = TurnsReserves(secondTeam);
        var firstSimul = SimulPartners(firstTeam, human: versusCoop);
        var secondSimul = SimulPartners(secondTeam, human: versusCoop);
        var firstTag = TagPartners(firstTeam, human: !watch);
        var secondTag = TagPartners(secondTeam, human: !freeBattle && !watch);
        return token => QuickVersusMatch.LoadSelected(snapshot, options, default, context, firstTurns, secondTurns,
            firstSimul, secondSimul, firstTag, secondTag, combatParameters: LocalCombatParameters,
            musicOverrides: choice.MusicOverrides, cancellationToken: token);
    }

    private void StartBattle(IReadOnlyDictionary<string, string> options, bool isDemo)
    {
        // f_demoStart resets the home side via f_default and leaves the previous match number intact.
        MatchModeContext? mode = isDemo ? new MatchModeContext(screenpackMatchNumber, 2) { Name = "demo" }
            : exitAfterMatch ? null : new MatchModeContext(1, 1) { Name = "versus", InitialWinCounts = modeWinCounts };
        // The registered duel loads its motif before it starts the fight. The stock CLI
        // without -loadmotif instead enters Quick VS before any motif fields exist.
        QuickVersusMatch selection;
        if (mode is null && startupRoster is not null && options.ContainsKey("-loadmotif"))
            selection = QuickVersusMatch.LoadAfterScreenpack(Startup, options, startupRoster, LocalCombatParameters);
        else if (mode is null && DefaultMatch is not null && Startup.LaunchMode != DesktopLaunchMode.QuickVersus)
            selection = QuickVersusMatch.LoadAfterMotif(Startup, options, LocalCombatParameters);
        else
            selection = QuickVersusMatch.Load(Startup, options, default, mode, isDemo ? null : LocalCombatParameters);
        if (Startup.LaunchMode == DesktopLaunchMode.QuickVersus)
        {
            Acceptance?.ObserveQuickStartup(selection.StartupRefreshes, completedSessionFrames,
                selection.UsesFullScreenpack ? "title_info" : "");
            completedSessionFrames = unchecked(completedSessionFrames + selection.StartupRefreshes);
            if (Acceptance is { Finished: true } startupRun)
            {
                QuitAcceptance(startupRun.Passed ? 0 : 2);
                return;
            }
        }
        StartLoadedBattle(selection, isDemo);
    }

    private void StartLoadedBattle(QuickVersusMatch selection, bool isDemo, string? modeName = null,
        LocalVersusFlow.Selection? teams = null, bool auditChallenger = false, int? preMatchTimeOverride = null)
    {
        bool freeBattle = modeName == "freebattle";
        bool versusCoop = modeName == "versuscoop";
        HideMenu();
        screenpackMenu?.Hide();
        demo = isDemo;
        bool playMusic = !isDemo || demoSettings.PlayFightMusic;
        var presentation = isDemo ? new DemoMatchPresentation(this, demoSettings, screenpackMenu!,
            Acceptance is { CaptureDemoRefresh: true } ? Acceptance : null) : null;
        bool showBars = !isDemo || demoSettings.ShowBars;
        battle = new VersusBattle(this, Startup, selection, devices, displayHud: showBars,
            diagnosticOptions: exitAfterMatch, battleSeed: exitAfterMatch ? null : demoSelection!.RngState,
            allowOpponentInput: !freeBattle ||
                teams?.FirstTeam.Mode == TeamMode.Simul || teams?.SecondTeam.Mode is TeamMode.Simul or TeamMode.Tag,
            menuButtons: versusCoop ? InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S : InputBits.None,
            preMatchTime: preMatchTimeOverride ?? completedSessionFrames,
            music: playMusic ? music : null,
            demo: presentation, screenpackAssets: screenpackAssets, debugState: fightDebugState,
            observeLocalBattleReturn: modeName == "challenger" || localVersusRound is not null || watchRound is not null || freeBattleRound is not null,
            offlineCampaignMotif: auditChallenger);
        if (isDemo) Acceptance?.ObserveDemoStart(selection, showBars, startupRoster);
    }

    public override void _Input(InputEvent input)
    {
        if (loadingDesktop) return;
        screenshots?.ObserveInput(input, GetWindow());
        GodotInputSource.ObserveKeyboard(input);
        if (!Startup.JoystickEnabled && input is InputEventJoypadButton or InputEventJoypadMotion)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (input is InputEventJoypadMotion) devices.ObserveController(input);
        else if (!input.IsPressed()) return;
        if (afterSelectionPreload is not null)
        {
            selectionWaitStoryboard?.HandleInput(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (pendingLocalVersusSelection)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (HandlePlaybackInput(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (HandleNetplayInput(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (opening is { } activeOpening)
        {
            activeOpening.Sequence.HandleInput(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (keyboard is { } editor)
        {
            editor.HandlePress(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (challengerPresentation is not null)
        {
            if (input is InputEventKey { Keycode: Key.Escape, Echo: false, Pressed: true }) ShowTitle();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (matchPause is null && battle is { IsComplete: false } live && live.HandleDebugInput(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (victoryScreen is not null)
        {
            HandleVictoryInput(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (menuRanking is { } ranking)
        {
            ranking.Screen.HandlePress(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (survivalResults is not null)
        {
            HandleSurvivalResultsInput(input);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (HandleMatchPause(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (exitAfterMatch) return;
        if (demo)
        {
            if (input is InputEventKey { Keycode: Key.Escape, Echo: false }) FinishDemo();
            else if (devices.MatchesPress(input, demoCancelKeys)) battle!.CancelDemo();
            else return;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!input.IsEcho() && input.IsActionPressed("ui_cancel") && (selecting || battle is not null))
        {
            if (exitAfterMatch) QuitAfterQuickMatch();
            else if (teamVersusRound is { } teamVersus) OpenTeamVersus(teamVersus.Mode, teamVersus.Selection);
            else ShowTitle();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (challengerBout is { Selection: null } && localVersus is { } challengerSelect && challengerSelect.HandlePress(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (arcade is { } mode && mode.HandlePress(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (localVersus is { } versus && versus.HandlePress(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (screenpackMenu is { IsVisible: true } view)
        {
            try
            {
                if (HandleMenuInput(input, view)) GetViewport().SetInputAsHandled();
            }
            catch (StartupConfigurationSaveException error)
            {
                GetViewport().SetInputAsHandled();
                Fail(error);
            }
        }
    }

    private bool HandleMenuInput(InputEvent input, GodotScreenpackMenu view)
    {
        bool isOptions = view.ContainsPage(menus.Options);
        var keys = isOptions ? optionKeys : titleKeys;
        var movementKeys = replayMenu is not null ? replayKeys! : keys;
        bool Pressed(InputBits bindings, bool allowEcho = false) =>
            !replayListInputGuard && devices.MatchesPress(input, bindings, allowEcho);
        bool escape = input is InputEventKey { Keycode: Key.Escape, Echo: false };

        if (demoAfterTitleRefresh) return true;
        if ((menuFade is { IsFading: true } || afterMenuFade is not null) &&
            !(afterMenuFade is { StartsIdleDemo: true } && view.IsTitleInfoBoxOpen))
        {
            // f_createMenu dispatches the chosen action before the next refresh.
            // At that boundary only the incoming selection may use this press.
            if (menuFade is { IsFading: false } && afterMenuFade is { OpeningSelection: { } mode } entering &&
                (Startup.BootLoadingMode != 1 || SelectionPreloadReady) && !input.IsEcho())
            {
                var cancel = ScreenpackMenuKeys.ReadMask(Startup, "Select Info", "cancel.key");
                if (cancel == InputBits.None) cancel = InputBits.M;
                bool cancelled = mode switch
                {
                    "teamcoop" or "survivalcoop" or "versuscoop" => devices.MatchesAnyPress(input, cancel),
                    "versus" or "timeattack" => devices.MatchesPress(input, cancel),
                    "arcade" when entering.CampaignMode is null => devices.MatchesPress(input, cancel),
                    _ => devices.MatchesPress(menuPlayer, input, cancel)
                };
                if (escape || cancelled)
                {
                    afterMenuFade = entering with { CancelOnOpening = true };
                    return true;
                }
            }
            if (escape || Pressed(keys.Cancel)) ClearMenuFade();
            // main.f_replay accepts Done while entering the list. Keep the normal
            // guarded press, edit/navigation precedence and single activation cue.
            else if (afterMenuFade is null && menuFade is { IsEntering: true } &&
                replayMenu is { } replay && view.IsCurrentPage(replay.Page) && !view.IsInfoBoxOpen &&
                view.SelectedItem is { Id: not "back" } && renamingReplay is null && replayWarning is null &&
                playingReplay is null && afterSelectionPreload is null && !input.IsEcho() && Pressed(keys.Done) &&
                !Pressed(movementKeys.Next | movementKeys.Previous) &&
                !(input is InputEventKey shortcut && (GodotScreenpackMenu.MatchesAuthoredKey(shortcut, replay.DeleteKey) ||
                    GodotScreenpackMenu.MatchesAuthoredKey(shortcut, replay.RenameKey))))
                ConfirmMenu(view, ConfirmingPlayer(input, keys.Done));
            else if (afterMenuFade is null && menuFade is { IsEntering: true, IsLastFadingFrame: true } &&
                view.IsAtRoot && view.IsTitleSection && Pressed(titleKeys.Done))
                titleFadeConfirmationPlayer = ConfirmingPlayer(input, titleKeys.Done);
            return true;
        }

        // In the original f_createMenu, the title and its submenus share the help key.
        if (replayMenu is not null)
        {
            if (renamingReplay is not null) return HandleReplayEditing(view, input, escape);
            if (escape || Pressed(keys.Cancel)) return CancelMenu(view, escape);
            if (HandleReplayEditing(view, input, escape)) return true;
            if (input.IsEcho()) return true; // Replay Select repeats on UI ticks, not OS key repeat.
        }
        if (networkAddresses?.HandleEditorInput(view, input, escape) == true) return true;
        if (!isOptions && replayMenu is null && infoBox is { } information)
        {
            OpenFirstRunInfoBox(view);
            if (view.IsInfoBoxOpen)
            {
                if (escape)
                {
                    infoBoxButtonCancel = true;
                    welcomeButton = new WelcomePress("keyboard", Token: "escape");
                }
                else if (input is InputEventKey { Echo: false } key)
                {
                    bool cancelled = Pressed(keys.Cancel);
                    infoBoxKey = (key.PhysicalKeycode, key.Keycode, cancelled);
                    welcomeKey = ReadWelcomePress(input, cancelled ? keys.Cancel : keys.Done);
                }
                else if (Pressed(keys.Cancel))
                {
                    infoBoxButtonCancel = true;
                    welcomeButton = ReadWelcomePress(input, keys.Cancel);
                }
                else if (Pressed(keys.Done) && infoBoxButtonCancel is null)
                {
                    infoBoxButtonCancel = false;
                    welcomeButton = ReadWelcomePress(input, keys.Done);
                }
                return true;
            }
            if (GodotScreenpackMenu.IsInfoBoxKey(input, information))
            {
                view.ShowInfoBox(information);
                return true;
            }
        }

        if (isOptions && optionDialogs.HandleDialogInput(view, input, escape, escape || Pressed(keys.Cancel), Pressed(keys.Done)))
            return true;
        if (escape) return CancelMenu(view, escape: true);
        // The original root title menu accepts its authored cancel button from every profile.
        // Keep the existing two-profile routing for submenus, options and replay controls.
        bool rootTitle = !isOptions && replayMenu is null && view.IsVisible && view.IsAtRoot && view.IsTitleSection;
        bool cancelPressed = rootTitle
            ? !replayListInputGuard && devices.MatchesAnyPress(input, keys.Cancel)
            : Pressed(keys.Cancel);
        if (!cancelPressed && networkAddresses?.HandleDelete(view, input) == true) return true;
        if (UsesTitleNavigation(view))
            return QueueTitlePress(view, input, cancelPressed) || IsBuiltinMenuInput(input);
        int navigation = Pressed(movementKeys.Next, allowEcho: true) ? 1
            : Pressed(movementKeys.Previous, allowEcho: true) ? -1 : 0;
        if (navigation != 0)
        {
            if (replayMenu is not null) replayNavigationPressed = true;
            MoveMenuFocus(view, navigation, isOptions, deferIdleReset: rootTitle && demoEnabled);
        }
        else if (!isOptions && replayMenu is null && !cancelPressed &&
            Pressed(keys.Hiscore) && OpenMenuRanking(view))
            return true;
        // main.f_createMenu: a shared root-title key focuses Exit instead of activating an item.
        else if ((!rootTitle || !cancelPressed) && Pressed(keys.Done))
            ConfirmMenu(view, ConfirmingPlayer(input, keys.Done));
        else if (cancelPressed) return CancelMenu(view, escape: false);
        else if (isOptions && view.SelectedItem is { } item)
        {
            int direction = Pressed(keys.Add, allowEcho: true) ? 1 : Pressed(keys.Subtract, allowEcho: true) ? -1 : 0;
            if (direction == 0) return IsBuiltinMenuInput(input);
            if (optionDialogs.Open(view, item)) return true;
            if (item.Id == "language")
            {
                if (languageOption.Adjust(direction))
                {
                    MarkSettingsChanged(restart: true);
                    view.PlayMove();
                    view.RefreshValue();
                }
                return true;
            }
            if (GetOption(item) is not { } option) return IsBuiltinMenuInput(input);
            AdjustOption(view, option, direction);
        }
        else return IsBuiltinMenuInput(input);
        return true;
    }

    private void MoveMenuFocus(GodotScreenpackMenu view, int direction, bool isOptions, bool deferIdleReset = false)
    {
        var previous = view.SelectedItem;
        view.Move(direction);
        if (ReferenceEquals(previous, view.SelectedItem)) return;
        // The root title evaluates f_demo before applying movement. A moved cursor
        // clears the next idle interval, not an already-due transition on this refresh.
        if (deferIdleReset) resetIdleAfterTitleRefresh = true;
        else idleTicks = 0;
        if (!isOptions) demosSinceIntermission = 0;
        titleEvidence?.Record("move", new { previous = previous?.Id, focus = view.SelectedItem?.Id, direction,
            idleTicks, resetIdleAfterTitleRefresh, demosSinceIntermission });
    }

    private int ConfirmingPlayer(InputEvent input, InputBits done) =>
        !devices.MatchesPress(1, input, done) && devices.MatchesPress(2, input, done) ? 2 : 1;

    private void ConfirmMenu(GodotScreenpackMenu view, int player)
    {
        idleTicks = 0;
        menuPlayer = player;
        view.Confirm();
    }

    private void AdjustOption(GodotScreenpackMenu view, DesktopGameplayOption option, int direction)
    {
        if (!gameplayOptions.Adjust(option, direction)) return;
        MarkSettingsChanged(restart: option is DesktopGameplayOption.EnableModel or DesktopGameplayOption.EnableModelShadow
            or DesktopGameplayOption.Msaa);
        if (option is DesktopGameplayOption.MasterVolume or DesktopGameplayOption.SfxVolume or DesktopGameplayOption.AudioDucking)
            GodotDesktopSfx.Refresh(this, Startup.Configuration);
        view.PlayMove();
        ApplyLiveOption(option);
        view.RefreshValue();
    }

    private void RestoreOptionDefaults(GodotScreenpackMenu view)
    {
        view.PlayConfirm("default");
        gameplayOptions.RestoreDefaults();
        GodotDesktopSfx.Refresh(this, Startup.Configuration);
        devices.ReloadDesktopProfiles(Startup);
        ApplyLiveOption(DesktopGameplayOption.Fullscreen);
        ApplyLiveOption(DesktopGameplayOption.VSync);
        ApplyLiveOption(DesktopGameplayOption.KeepAspect);
        ApplyLiveOption(DesktopGameplayOption.WindowScaleMode);
        ApplyLiveOption(DesktopGameplayOption.MasterVolume);
        view.RefreshSoundGain();
        view.RefreshValues();
        MarkSettingsChanged(restart: true);
    }

    private void ApplyLiveOption(DesktopGameplayOption option)
    {
        switch (option)
        {
            case DesktopGameplayOption.Players:
                devices.ReloadDesktopProfiles(Startup);
                break;
            case DesktopGameplayOption.MasterVolume or DesktopGameplayOption.BgmVolume:
                music.RefreshVolume();
                break;
            case DesktopGameplayOption.Fullscreen:
                fullscreen.Set(gameplayOptions.Get(option) == 1);
                break;
            case DesktopGameplayOption.VSync:
                GodotDesktopBootstrap.SetVSync(GetWindow(), gameplayOptions.Get(option) == 1);
                break;
            case DesktopGameplayOption.KeepAspect:
                GodotDesktopBootstrap.SetKeepAspect(GetWindow(), gameplayOptions.Get(option) == 1);
                break;
            case DesktopGameplayOption.WindowScaleMode:
                SetWindowScaleFilter(gameplayOptions.Get(option) == 1);
                break;
        }
    }

    private void MarkSettingsChanged(bool restart)
    {
        settingsModified = true;
        settingsNeedRestart |= restart;
    }

    // A focused Godot button would also accept the built-in actions unless they are consumed here.
    private static bool IsBuiltinMenuInput(InputEvent input) =>
        input.IsActionPressed("ui_accept", allowEcho: true) || input.IsActionPressed("ui_cancel", allowEcho: true) ||
        input.IsActionPressed("ui_up", allowEcho: true) || input.IsActionPressed("ui_down", allowEcho: true) ||
        input.IsActionPressed("ui_left", allowEcho: true) || input.IsActionPressed("ui_right", allowEcho: true);

    private bool CancelMenu(GodotScreenpackMenu view, bool escape)
    {
        if (replayMenu is not null)
        {
            CloseReplayMenu(view);
            return true;
        }
        if (view.IsCurrentPage(menus.Options))
        {
            ReturnFromOptionsWithoutSaving(view);
            return true;
        }
        if (optionDialogs.CancelSubmenu(view)) return true;
        if (view.Back(playCancel: true)) return true;
        if (escape) Quit();
        else if (view.SelectedItem?.Id != "exit" && view.FocusItem("exit")) view.PlayCancel();
        return true;
    }

    private void Fail(Exception error)
    {
        GD.PushError(error.ToString());
        int status = error switch
        {
            StartupStatsDecodeException => StartupStatsDecodeException.ExitStatus,
            UnknownDesktopModuleException => UnknownDesktopModuleException.ExitStatus,
            StartupConfigurationSaveException => StartupConfigurationSaveException.ExitStatus,
            _ => 1,
        };
        if (acceptanceRequested)
        {
            try { Acceptance?.OnExit(); }
            catch (Exception captureError) { GD.PushError(captureError.ToString()); }
            QuitAcceptance(status);
            return;
        }
        Quit(status);
    }

    private void QuitAcceptance(int status)
    {
        if (status == 0 && battle is not null && trainingRound is { } trainingChoice)
            SaveVersusStatistics(Startup, trainingChoice, finished: null, winner: 0, elapsedTicks: 0, mode: "training");
        SetPhysicsProcess(false);
        SetProcessInput(false);
        if (contentReadEvidence is { } reads)
        {
            contentReadEvidence = null;
            try
            {
                using (reads)
                    if (status == 0) reads.Complete();
            }
            catch (Exception error)
            {
                GD.PushError(error.ToString());
                status = 2;
            }
        }
        if (titleEvidence is { } evidence)
        {
            titleEvidence = null;
            try
            {
                using (evidence)
                    if (status == 0) evidence.Complete();
            }
            catch (Exception error)
            {
                GD.PushError(error.ToString());
                status = 2;
            }
        }
        FinishDesktopExit(status);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut) GodotInputSource.ReleaseKeyboardModifiers();
    }

    public override void _ExitTree()
    {
        selectionPreloadCancellation?.Cancel();
        selectionPreloadCancellation?.Dispose();
        localVersus?.CancelLoading();
        netplay?.Dispose();
        playingReplay?.Dispose();
        battle?.Dispose();
        arcade?.Dispose();
        arcadeCollisionEvidence?.Dispose();
        demoCollisionEvidence?.Dispose();
        replayEdgeEvidence?.Dispose();
        contentReadEvidence?.Dispose();
        titleEvidence?.Dispose();
    }
}
