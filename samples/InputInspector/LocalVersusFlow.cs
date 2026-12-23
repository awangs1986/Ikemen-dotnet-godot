using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>The roster, team and stage selection shared by desktop versus modes.</summary>
internal sealed partial class LocalVersusFlow
{
    internal enum Mode
    {
        Versus, Training, Watch, FreeBattle, Survival, NetplayVersus, TeamVersus,
        TeamCoop, SurvivalCoop, VersusCoop, NetplayTeamCoop, NetplaySurvivalCoop, Bonus
    }
    internal sealed record Pick(SelectRosterCharacter Fighter, int Palette, RosterPosition Cell);
    internal sealed record Team(TeamMode Mode, IReadOnlyList<Pick> Members, IReadOnlyList<Pick> SelectionOrder);
    internal sealed record Selection(Team FirstTeam, Team SecondTeam, ScreenpackStagePortrait Stage, int StageNumber)
    {
        internal Pick First => FirstTeam.Members[0];
        internal Pick Second => SecondTeam.Members[0];
        internal RosterPosition? FirstCursor { get; init; }
        internal RosterPosition? SecondCursor { get; init; }
        internal IReadOnlyDictionary<string, int>? FirstTeamSizes { get; init; }
        internal IReadOnlyDictionary<string, int>? SecondTeamSizes { get; init; }
        internal MatchMusicOverrides? MusicOverrides { get; init; }
    }

    internal readonly record struct ReplayStageInput(InputBits Player1, InputBits Player2, InputBits Pressed,
        InputBits RepeatedDirections);
    internal readonly record struct ReplayMenuConsumption(bool Stage, InputBits Player1, InputBits Player2)
    {
        public bool VersusExitFadeStarted { get; init; }
    }

    private enum Page { Team, Characters, Stage, Versus }
    private const string SelectSection = "Select Info";
    private const string VersusSection = "VS Screen";
    private const InputBits PaletteButtons = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z;
    private readonly DesktopStartupPlan startup;
    private readonly GodotInputSource devices;
    private readonly SelectionRoster roster;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly Func<string?, Control> openSurface;
    private readonly Action<ScreenpackSoundCue> playCue;
    internal Action<Ikemen.Core.Audio.SoundEntry>? PlayCharacterWave { private get; init; }
    private readonly Action close;
    private readonly Action<Selection, QuickVersusMatch?>? launch;
    private readonly Func<Selection, Func<CancellationToken, QuickVersusMatch>>? prepareMatch;
    private readonly Func<bool>? pollPeerLoading;
    private VersusMatchLoading? matchLoading;
    private GodotScreenpackVersusLoading? loadingArtwork;
    private DesktopStoryboardSequence? loadingStoryboard;
    private readonly Func<Control, string, DesktopStoryboardSequence>? openLoadingStoryboard;
    private Selection? loadingSelection;
    private bool leavingAfterLoad, waitingWithoutVersus;
    private readonly Random random;
    private readonly SynchronizedVersusSelection? synchronizedVersus;
    private readonly Dictionary<string, SelectPortraits> portraits = new(StringComparer.Ordinal);
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly Side[] sides;
    private readonly IndependentTeamMenu?[]? independentTeams;
    private readonly int? selectionController;
    private readonly Mode mode;
    private readonly Selection? previous;
    private bool remappedMenuInput;
    private readonly Action<Selection>? returnFromVersus;
    private readonly Action? playVersusMusic;
    private readonly SelectRosterCharacter? forcedOpponent;
    private readonly ScreenpackStagePortrait? forcedStage;
    private readonly BonusGame? bonus;
    private readonly Action<string>? reportUnsupported;
    private GodotScreenpackTeamMenu? team;
    private readonly IReadOnlyDictionary<string, int>?[] teamSizes = new IReadOnlyDictionary<string, int>?[2];
    private int teamSide;
    private InputBits teamNext, teamPrevious, teamDone, teamAdd, teamSubtract;
    private readonly int[,] teamHeld = new int[2, 4];
    private readonly ScreenpackStageSelection stages;
    private readonly ScreenpackStagePreviewLayout stageLayout;
    private readonly ScreenpackVersusLayout versusLayout;
    private readonly ScreenpackTitleFades selectFades, versusFades;
    private readonly InputBits selectDone, selectCancel, versusDone, versusCancel;
    private readonly (InputBits Mask, RosterDirections Direction, int StageOffset)[] directions;
    private readonly int repeatDelay, repeatRate;
    private readonly int[,] stageHeld = new int[8, 4];
    private readonly Control selectSurface;
    private Control surface;
    private GodotScreenpackStagePreview? stagePreview;
    private GodotScreenpackVersus? versus;
    private Page page;
    private ScreenpackStagePortrait? pickedStage;
    private bool confirmStage, stageConfirmed, skipConfirmation;
    private RosterDirections pendingStageMove;
    private int versusTicks;
    private long tick;
    private ScreenpackColorFade? fade;
    private ScreenpackFadeStyle fadeStyle;
    private ColorRect? fadeCover;
    private Action? afterFade;

    // The original f_selectScreen runs team and roster input during its fade-in.
    private bool IsSelectFadeIn => fade is { IsEntering: true } && page != Page.Versus;
    private bool WaitingForConfirmation => forcedStage is not null && sides.All(side => side.Picked is not null)
        && sides.Any(side => side.ConfirmationPending);
    public bool ReadyForReplaySync => page == Page.Versus || stageConfirmed || pickedStage is not null;
    internal bool IsPlayingLoadingStoryboard => loadingStoryboard is not null;
    internal bool IsLocalVersus => mode == Mode.Versus;
    internal string? TitleSelectionMode => mode switch
    {
        Mode.Versus or Mode.TeamVersus => "versus",
        Mode.TeamCoop => "teamcoop",
        Mode.Watch => "watch",
        Mode.FreeBattle => "freebattle",
        Mode.Survival => "survival",
        Mode.SurvivalCoop => "survivalcoop",
        Mode.Training => "training",
        Mode.VersusCoop => "versuscoop",
        _ => null
    };
    internal bool IsVersusScreen => page == Page.Versus;
    internal SelectRoster? ActiveSelectionRoster => TitleSelectionMode is not null && !IsVersusScreen &&
        !IsPlayingLoadingStoryboard ? roster.Content : null;
    internal bool HasExpiredReplayVersusLaunch => mode == Mode.NetplayVersus && page == Page.Versus &&
        fade is { IsEntering: false, IsFading: false } && afterFade == Launch;

    internal object ObserveReplayEdge() => new
    {
        page = page.ToString(), stageConfirmed, stageIndex = stages.Number,
        selectedStage = pickedStage?.Path, versusPresented = versus is not null,
        fade = fade is { } current ? new
        {
            current.IsEntering, current.IsFading, current.IsActive, current.IsFirstFrame, current.IsLastFadingFrame,
            coverAlpha = fadeCover!.Color.A, configuredTime = fadeStyle.Time, configuredAnimation = fadeStyle.Animation,
        } : null,
    };

    internal bool CanUnwindReplaySelection => mode == Mode.NetplayVersus && page != Page.Versus &&
        loadingStoryboard is null && fade is not { IsEntering: false };

    internal bool ReadsGlobalReplayStageInput => mode == Mode.NetplayVersus && page == Page.Stage;

    internal bool ReadsGlobalReplayTeamCancel => mode == Mode.NetplayVersus && page == Page.Characters
        && independentTeams?.Any(team => team is not null) == true;

    private bool IsReplaySelectionCancelFade => ReadsGlobalReplayTeamCancel &&
        fade is { IsEntering: false } && afterFade == close;

    private bool ReadsGlobalReplayVersusCancel => mode == Mode.NetplayVersus && page == Page.Versus
        && !waitingWithoutVersus && versus is not null;

    internal bool ResumesReplayServerOnCancel => ReadsGlobalReplayTeamCancel || ReadsGlobalReplayVersusCancel;

    internal int? ReplayVersusRemappedControllers
    {
        get
        {
            if (!ReadsGlobalReplayVersusCancel) return null;
            // Go remaps active Simul/Tag partners before entering the VS screen.
            int mask = 0;
            for (int side = 0; side < sides.Length; side++)
                if (SelectedFormat(side) is TeamMode.Simul or TeamMode.Tag)
                    for (int member = 1; member < TeamPicks(side).Count; member++)
                        mask |= 1 << (member * sides.Length + side);
            return mask;
        }
    }

    public LocalVersusFlow(DesktopStartupPlan startup, GodotInputSource devices, ScreenpackSelectLayout layout,
        GodotScreenpackSprite motifSprites, Func<string?, Control> openSurface, Action<ScreenpackSoundCue> playCue,
        Action close, Action<Selection, QuickVersusMatch?>? launch, int seed, Mode mode = Mode.Versus,
        int? selectionController = null, Action<string>? reportUnsupported = null, Selection? previous = null,
        bool remappedMenuInput = false, Action<Selection>? returnFromVersus = null, Action? playVersusMusic = null,
        Action<CampaignSelection>? launchCampaign = null,
        (TeamMode Mode, int Size)? previousCooperativeTeam = null,
        SynchronizedVersusSelection? synchronizedVersus = null, BonusGame? bonus = null,
        Func<Selection, Func<CancellationToken, QuickVersusMatch>>? prepareMatch = null,
        Func<bool>? pollPeerLoading = null, ScreenpackSelectionAssets? selectionAssets = null,
        TeamMode? fixedChallengerFormat = null, TeamMode? fixedChallengerGuestFormat = null,
        (int First, int Second)? fixedChallengerSizes = null,
        Func<Control, string, DesktopStoryboardSequence>? openLoadingStoryboard = null)
    {
        this.startup = startup;
        this.selectionAssets = selectionAssets;
        this.devices = devices;
        this.motifSprites = motifSprites;
        this.openSurface = openSurface;
        this.playCue = playCue;
        this.close = close;
        this.launch = launch;
        this.openLoadingStoryboard = openLoadingStoryboard;
        this.prepareMatch = new DesktopGameplayOptions(startup).LoadDuringVersus ? prepareMatch : null;
        this.pollPeerLoading = this.prepareMatch is null ? null : pollPeerLoading;
        this.launchCampaign = launchCampaign;
        this.previousCooperativeTeam = previousCooperativeTeam;
        random = new(seed);
        if (mode is (Mode.NetplayTeamCoop or Mode.NetplaySurvivalCoop) && synchronizedVersus is null)
            throw new ArgumentNullException(nameof(synchronizedVersus), "Recorded co-op requires the session's selection stream.");
        this.synchronizedVersus = synchronizedVersus;
        this.bonus = bonus;
        roster = new(startup, layout, synchronizedVersus, seed);
        this.mode = mode;
        this.previous = previous;
        this.selectionController = selectionController;
        this.remappedMenuInput = remappedMenuInput;
        this.returnFromVersus = returnFromVersus;
        this.playVersusMusic = playVersusMusic;
        this.reportUnsupported = reportUnsupported;
        if (mode == Mode.Training)
        {
            forcedOpponent = roster.Content.TrainingOpponent(startup);
            forcedStage = roster.Content.TrainingStage(startup, selectionAssets);
        }
        stageLayout = ScreenpackStagePreviewLayout.Load(startup, SelectSection);
        versusLayout = ScreenpackVersusLayout.Load(startup);
        stages = new(startup, roster.Content, stageLayout.RandomMode, selectionAssets);
        if (previous is not null) stages.Move(previous.StageNumber - stages.Number);
        selectFades = ScreenpackTitleFades.Load(startup, SelectSection);
        versusFades = ScreenpackTitleFades.Load(startup, VersusSection);
        repeatDelay = Math.Max(0, Integer(startup.Configuration.GetValue("Input", "UiRepeatDelay"), 30));
        repeatRate = Math.Max(1, Integer(startup.Configuration.GetValue("Input", "UiRepeatRate"), 4));
        selectDone = Binding(SelectSection, "done.key", PaletteButtons | InputBits.S);
        selectCancel = Binding(SelectSection, "cancel.key", InputBits.M);
        versusDone = Binding(VersusSection, "done.key", PaletteButtons | InputBits.S);
        versusCancel = Binding(VersusSection, "cancel.key", InputBits.M);
        directions =
        [
            (Binding(SelectSection, "cell.left.key", InputBits.Left), RosterDirections.Left, -1),
            (Binding(SelectSection, "cell.right.key", InputBits.Right), RosterDirections.Right, 1),
            (Binding(SelectSection, "cell.up.key", InputBits.Up), RosterDirections.Up, -10),
            (Binding(SelectSection, "cell.down.key", InputBits.Down), RosterDirections.Down, 10)
        ];
        surface = selectSurface = openSurface("selectbg");
        var firstCursor = PreviouslySelectedMembers(1)?[0].Cell ?? previous?.FirstCursor ?? previous?.First.Cell;
        var secondCursor = PreviouslySelectedMembers(2)?[0].Cell ?? previous?.SecondCursor ?? previous?.Second.Cell;
        sides = [new(this, 1, firstCursor,
            cooperativeController: IsCooperative ? 1 : 0, sharedReservations: IsCooperative ? cooperativeReservations[0] : null),
            new(this, 2, secondCursor,
                cooperativeController: IsVersusCoop ? 2 : 0, sharedReservations: IsVersusCoop ? cooperativeReservations[1] : null)];
        page = Page.Characters;
        if (bonus is not null)
        {
            var opponent = bonus.Opponent;
            sides[1].SetVisible(false);
            sides[1].ForcePick(opponent, bonus.OpponentPalette(Portrait(opponent.DefinitionPath!)));
        }
        else if (mode is Mode.TeamVersus or Mode.NetplayVersus or Mode.VersusCoop)
        {
            independentTeams = new IndependentTeamMenu?[sides.Length];
            string gameMode = mode switch
            {
                Mode.NetplayVersus => "netplayversus",
                Mode.VersusCoop => "versuscoop",
                _ => "versus",
            };
            for (int index = 0; index < sides.Length; index++)
            {
                var side = sides[index];
                var menu = ScreenpackTeamMenu.Load(startup, gameMode, side.Number);
                if (menu.Modes.Count == 0)
                {
                    if (IsVersusCoop) SetSelectionTeam(side.Number, TeamMode.Single, 1);
                    continue;
                }
                var challengerFormat = side.Number == 2 ? fixedChallengerGuestFormat ?? fixedChallengerFormat : fixedChallengerFormat;
                int challengerSize = (side.Number == 2 ? fixedChallengerSizes?.Second : fixedChallengerSizes?.First)
                    ?? (challengerFormat == TeamMode.Single ? 1 : 2);
                // Auto-select only when the motif itself declared one fixed-size row.
                // Narrowing a normal menu for the diagnostic bout does not remove its confirmation.
                if (menu.Modes is [var only] && only.Minimum == only.Maximum &&
                    GameTeamMode(only.Id) is { } fixedMode &&
                    (!fixedChallengerFormat.HasValue || fixedMode == challengerFormat && only.Minimum == challengerSize))
                {
                    SetSelectionTeam(side.Number, fixedMode, only.Minimum);
                    continue;
                }
                if (fixedChallengerFormat.HasValue && challengerFormat is { } format)
                {
                    var selected = menu.Modes.First(m => m.Id.Equals(format.ToString(), StringComparison.OrdinalIgnoreCase));
                    menu = menu with { Modes = [selected with { Minimum = challengerSize, Maximum = challengerSize }] };
                }
                side.SetVisible(false);
                var picker = new IndependentTeamMenu(this, menu, side.Number);
                if ((index == 0 ? previous?.FirstTeam : previous?.SecondTeam) is { } remembered)
                    picker.Restore(remembered);
                independentTeams[index] = picker;
            }
        }
        else if (selectionController.HasValue || IsCooperative)
        {
            sides[1].SetVisible(false);
            BeginTeamSelection(1);
        }
        Fade(selectFades.Enter, entering: true);
    }

    public bool HandlePress(InputEvent input)
    {
        if (input is not (InputEventKey or InputEventJoypadButton or InputEventJoypadMotion)) return false;
        if (loadingStoryboard is { } storyboard)
        {
            storyboard.HandleInput(input);
            return true;
        }
        bool escape = input is InputEventKey { Keycode: Key.Escape, Echo: false };
        bool cancelDuringLoading = prepareMatch is not null && page == Page.Versus &&
            fade is { IsEntering: true } && (escape || devices.MatchesPress(input, versusCancel));
        // start.f_selectVersus accepts skip independently of done, even during the entering fade.
        // Free Battle maps its menu controller onto the only human side; Local VS has two.
        bool singleSkip = page == Page.Versus && !waitingWithoutVersus && !HasTeams && versusSkip != InputBits.None &&
            (selectionController is int human
                ? devices.MatchesPress(human, input, versusSkip)
                : devices.MatchesPress(input, versusSkip));
        if (fade is not null && !IsSelectFadeIn && !AcceptsVersusInputDuringFade && !cancelDuringLoading &&
            !(fade.IsEntering && singleSkip)) return true;
        if (page == Page.Team && !escape)
        {
            HandleTeamInput(input);
            return true;
        }
        if (escape || page == Page.Versus && devices.MatchesPress(input, versusCancel) ||
            page == Page.Stage && MatchSelectionInput(input, selectCancel))
        {
            Cancel();
            return true;
        }
        if (page == Page.Versus)
        {
            if (waitingWithoutVersus) return true;
            if (IsVersusCoop && MatchSelectionInput(input, versusCancel))
            {
                Cancel();
                return true;
            }
            if (!HandleVersusOrder(input) && (singleSkip || devices.MatchesPress(input, versusDone))) FinishVersus();
            return true;
        }
        if (page == Page.Stage)
        {
            confirmStage |= MatchSelectionInput(input, selectDone);
            foreach (var (mask, direction, _) in directions)
                if (MatchSelectionInput(input, mask)) pendingStageMove |= direction;
            return true;
        }
        if (WaitingForConfirmation)
        {
            int controller = Controller(sides[0]);
            if (devices.MatchesPress(controller, input, selectCancel)) Cancel();
            else skipConfirmation |= devices.MatchesPress(controller, input, selectDone);
            return true;
        }

        if (IsCooperativeCampaign)
        {
            HandleCooperativeRosterInput(0, input);
            return true;
        }

        if (IsVersusCoop && independentTeams!.Any(picker => picker is not null) && MatchSelectionInput(input, selectCancel))
        {
            Cancel();
            return true;
        }
        foreach (var side in sides)
        {
            if (independentTeams?[side.Number - 1] is { } picker)
            {
                if (devices.MatchesPress(side.Number, input, selectCancel))
                {
                    Cancel();
                    return true;
                }
                picker.HandlePress(input);
                continue;
            }
            if (IsVersusCoop)
            {
                if (HandleCooperativeRosterInput(side.Number - 1, input)) return true;
                continue;
            }
            if (!CanSelect(side)) continue;
            if (!side.InPalette && devices.MatchesPress(Controller(side), input, selectCancel))
            {
                Cancel();
                return true;
            }
            side.HandlePress(input);
        }
        return true;
    }

    public void Advance() => AdvanceFrame(null, InputBits.None, InputBits.None);

    // The menu's terminal refresh already sampled the cancel for f_selectScreen.
    // Normally AdvanceFrame would step this newly started fade on the same tick.
    internal void CancelOnOpeningRefresh()
    {
        Cancel();
        if (afterFade == close) AdvanceFade(endWhenFadingStops: false);
    }

    internal void FinishExpiredTitleSelectionCancel()
    {
        if (TitleSelectionMode is not null && page != Page.Versus && afterFade == close &&
            fade is { IsEntering: false, IsActive: false })
            AdvanceFade(endWhenFadingStops: true);
    }

    internal void FinishExpiredFixedStageTraining()
    {
        if (mode == Mode.Training && forcedStage is not null && pickedStage is not null &&
            fade is { IsEntering: false, IsFading: false })
            AdvanceFade(endWhenFadingStops: true);
    }

    internal void FinishExpiredChallengerLaunch()
    {
        // A completed VS exit hands its next refresh directly to the fight.
        // A cancel fade or an in-progress fade still belongs to selection.
        if (page == Page.Versus && prepareMatch is null && afterFade == Launch &&
            fade is { IsEntering: false, IsActive: false })
            AdvanceFade(endWhenFadingStops: true);
    }

    internal void FinishExpiredLocalSurvivalSelect()
    {
        // start.f_selectScreen returns before refresh once the stage exit fade ends.
        // The first fight, not an extra selection input, owns that same tick.
        if (mode is (Mode.Survival or Mode.SurvivalCoop) && page == Page.Stage && stageConfirmed &&
            fade is { IsEntering: false, IsActive: false })
            AdvanceFade(endWhenFadingStops: true);
    }

    internal void FinishExpiredReplayCancel()
    {
        if (fade is { IsEntering: false, IsFading: false })
            AdvanceFade(endWhenFadingStops: true);
    }

    internal void FinishPresentedReplaySelectionCancel()
    {
        if (IsReplaySelectionCancelFade && fade is { IsActive: false })
            FinishExpiredReplayCancel();
    }

    internal void FinishExpiredReplayVersusLaunch() => AdvanceFade(endWhenFadingStops: true);

    public ReplayMenuConsumption AdvanceReplay(TwoPlayerInputFrame frame, InputBits pressed1, InputBits pressed2,
        InputBits additionalUiPresses = default, InputBits additionalVersusCancelPresses = default,
        ReplayStageInput? replayStage = null, (InputBits First, InputBits Second)? publicReplayVersusPresses = null) =>
        AdvanceFrame(frame, pressed1, pressed2, additionalUiPresses, additionalVersusCancelPresses,
            replayStage, publicReplayVersusPresses);

    internal bool WaitingForPeerLoading => pollPeerLoading is not null && matchLoading is not null;

    internal bool AdvanceAfterLocalVersusLoad()
    {
        if (!WaitingForPeerLoading || !matchLoading!.IsReady) return false;
        // The loading barrier owns the connection now. Keep animating the VS screen on neutral
        // input without adding frames to the outgoing network selection phase.
        AdvanceFrame(new TwoPlayerInputFrame(-1, InputBits.None, InputBits.None), InputBits.None, InputBits.None);
        return true;
    }

    internal void PresentPendingVersusLoad()
    {
        versus?.Advance();
        AdvanceVersusLoading();
    }

    private ReplayMenuConsumption AdvanceFrame(TwoPlayerInputFrame? recorded, InputBits pressed1, InputBits pressed2,
        InputBits additionalUiPresses = default, InputBits additionalVersusCancelPresses = default,
        ReplayStageInput? replayStage = null, (InputBits First, InputBits Second)? publicReplayVersusPresses = null)
    {
        var consumption = default(ReplayMenuConsumption);
        bool wasVersusPage = page == Page.Versus;
        if (wasVersusPage)
        {
            versus?.Advance();
            // The local VS loop accepts ordering during fade-in too. Recorded
            // and network inputs have their own scan in AdvanceSynchronizedVersus.
            if (!recorded.HasValue && fade is not { IsEntering: false } && AwaitingOrder)
                ScanLocalVersusOrder();
        }
        else if (page == Page.Team) team?.Advance();
        if (remappedMenuInput)
        {
            remappedMenuInput = false;
            // Ikemen samples the newly mapped physical input into the first logical command slot.
            var held = devices.SampleMenu(tick);
            if (page == Page.Team && (held.Player2 & ~held.Player1 & teamDone) != 0) ConfirmTeam();
        }
        bool isSelectFadeIn = IsSelectFadeIn;
        if (page != Page.Versus && fade is not null && !isSelectFadeIn)
        {
            AdvanceSelectionVisuals();
            stagePreview?.Present(stages.Number, stages.Current, done: stageConfirmed);
        }
        bool canUseVersusInput = recorded.HasValue && wasVersusPage && fade is { IsEntering: true };
        // The recorded cancel's final refresh still belongs to selection. The
        // server takes over before the next refresh polls its input.
        bool showFinalReplaySelectionFade = publicReplayVersusPresses.HasValue && IsReplaySelectionCancelFade;
        bool endWhenFadingStops = (recorded.HasValue || forcedStage is not null) &&
            fade is { IsEntering: false } && !showFinalReplaySelectionFade;
        if (AdvanceFade(endWhenFadingStops) && !isSelectFadeIn && !canUseVersusInput)
        {
            // A latched human skip can leave as soon as the worker is ready, not just after fade-in.
            if (wasVersusPage && !recorded.HasValue && leavingAfterLoad && !HasTeams &&
                versusSkip != InputBits.None && fade is { IsEntering: true })
                AdvanceVersusLoading();
            // The original leaves selection before refresh and starts the VS loop on the same sample.
            if (!recorded.HasValue || wasVersusPage || page != Page.Versus || versus is null) return default;
        }
        var input = recorded ?? devices.SampleMenu(tick++);
        InputBits pressed = pressed1 | pressed2;
        switch (page)
        {
            case Page.Team:
                AdvanceSelectionVisuals();
                if (recorded.HasValue) AdvanceRecordedCampaignTeam(input, pressed);
                break;
            case Page.Characters:
                if (IsCooperativeCampaign && recorded.HasValue) AdvanceRecordedCooperativeRoster(input, pressed1, pressed2);
                else if (IsCooperativeCampaign) AdvanceCooperativeRoster(0, input);
                else if (recorded.HasValue)
                {
                    // Remote team cursor and confirmation remain side-specific. The
                    // original team screen's cancel key can come from any configured controller.
                    if (ReadsGlobalReplayTeamCancel && (additionalUiPresses & selectCancel) != 0)
                        Cancel();
                    else consumption = AdvanceRecordedCharacters(input, pressed1, pressed2);
                }
                else AdvanceCharacters(input);
                break;
            case Page.Stage:
                if (stageConfirmed)
                {
                    AdvanceSelectionVisuals();
                    // f_selectScreen starts the fade on the sample after the stage was confirmed.
                    Fade(selectFades.Leave, entering: false, StartSelectedMatch);
                    break;
                }
                if (replayStage is { } commands)
                {
                    consumption = consumption with { Stage = true };
                    pressed = commands.Pressed;
                    input = input with { Player1 = commands.Player1, Player2 = commands.Player2 };
                }
                else pressed |= additionalUiPresses;
                if ((pressed & selectCancel) != 0)
                {
                    Cancel();
                    break;
                }
                confirmStage |= (pressed & selectDone) != 0;
                if (IsCooperative) AdvanceSelectionVisuals();
                else if (mode == Mode.Survival) sides[0].AdvanceVisuals();
                else
                {
                    sides[0].Advance(input.Player1);
                    sides[1].Advance(input.Player2);
                }
                int move = replayStage is { } stage
                    ? ReplayStageMove(pressed | stage.RepeatedDirections)
                    : StageMove(input, pressed);
                pendingStageMove = RosterDirections.None;
                if (move != 0)
                {
                    if (stages.Move(move) && stages.Current is { } focusedStage)
                        selectionAssets?.PrioritizeStage(focusedStage.Path);
                    Cue(SelectSection, "stage.move.snd", 100, 0);
                }
                stagePreview!.Present(stages.Number, stages.Current);
                if (!confirmStage) break;
                confirmStage = false;
                if (stages.Current is { } current && selectionAssets?.StagePending(current.Path) == true)
                {
                    selectionAssets.PrioritizeStage(current.Path);
                    Cue(SelectSection, "cancel.snd", 100, 2);
                    break;
                }
                bool deferredStage = stages.Number == 0 && (mode == Mode.NetplaySurvivalCoop || synchronizedVersus is not null);
                pickedStage = deferredStage ? null : stages.Confirm(random);
                if (pickedStage is null && !deferredStage) break;
                stageConfirmed = true;
                Cue(SelectSection, "stage.done.snd", 100, 1);
                stagePreview.Present(stages.Number, stages.Current, done: true);
                if (mode != Mode.NetplaySurvivalCoop)
                    Fade(selectFades.Leave, entering: false, StartSelectedMatch);
                break;
            case Page.Versus:
                if (loadingStoryboard is { } storyboard)
                {
                    storyboard.HandlePress(pressed | additionalVersusCancelPresses);
                    AdvanceVersusLoading();
                    break;
                }
                // Only cancel reads every configured controller; skip and order still belong to their two sides.
                if (((pressed | additionalVersusCancelPresses) & versusCancel) != 0) Cancel();
                else if (waitingWithoutVersus) AdvanceVersusLoading();
                else if (recorded.HasValue)
                {
                    var precedingFade = fade;
                    var (first, second) = publicReplayVersusPresses ?? (pressed1, pressed2);
                    AdvanceSynchronizedVersus(first, second);
                    AdvanceVersusLoading();
                    // f_selectVersus initializes the outgoing fade before refresh draws and steps it.
                    if (publicReplayVersusPresses.HasValue && fade is { IsEntering: false, IsFirstFrame: true } &&
                        !ReferenceEquals(precedingFade, fade) && afterFade == Launch)
                    {
                        AdvanceFade(endWhenFadingStops: true);
                        consumption = consumption with { VersusExitFadeStarted = true };
                    }
                }
                else
                {
                    if (!AdvanceVersusOrder() && --versusTicks <= 0) FinishVersus();
                    AdvanceVersusLoading();
                }
                break;
        }
        return consumption;
    }

    private int Controller(Side side) =>
        side.CooperativeController > 0 ? side.CooperativeController : selectionController ?? side.Number;

    private bool MatchSelectionInput(InputEvent input, InputBits bits, bool allowEcho = false) =>
        IsCooperative ? devices.MatchesAnyPress(input, bits, allowEcho)
            : devices.MatchesPress(input, bits, allowEcho);

    private void AdvanceSelectionVisuals()
    {
        foreach (var side in RosterSides()) side.AdvanceVisuals();
    }

    private IEnumerable<Side> RosterSides()
    {
        for (int index = 0; index < sides.Length; index++)
        {
            if (cooperativeTeams[index] is { } team)
                foreach (var member in team.Members) yield return member;
            else yield return sides[index];
        }
    }

    private bool CanSelect(Side side) => side.CooperativeController > 0 ? page == Page.Characters &&
        cooperativeTeams[side.Number - 1] is not null && CooperativeTurn(side)
        : independentTeams?[side.Number - 1] is null &&
        (!selectionController.HasValue || (side.Number == 1 ? sides[0].Picked is null
            : mode != Mode.Survival && sides[0].Picked is not null && sides[1].Picked is null));

    private void BeginTeamSelection(int side)
    {
        var gameMode = mode switch
        {
            Mode.Watch => "watch",
            Mode.FreeBattle => "freebattle",
            Mode.Survival => "survival",
            Mode.TeamCoop => "teamcoop",
            Mode.SurvivalCoop => "survivalcoop",
            Mode.NetplayTeamCoop => "netplayteamcoop",
            Mode.NetplaySurvivalCoop => "netplaysurvivalcoop",
            _ => "training",
        };
        var layout = ScreenpackTeamMenu.Load(startup, gameMode, side,
            enemy: side == 2 && (IsCooperative || mode is Mode.Watch or Mode.FreeBattle or Mode.Survival));
        var only = layout.Modes.Count == 1 ? layout.Modes[0] : null;
        TeamMode? fixedMode = only is not null && only.Minimum == only.Maximum ? GameTeamMode(only.Id) : null;
        bool needsChoice = layout.Modes.Count > 1 || only is not null && fixedMode is null;
        sides[side - 1].SetVisible(false);
        if (!needsChoice)
        {
            if (fixedMode is { } teamMode) SetSelectionTeam(side, teamMode, only!.Minimum);
            else if (IsCooperativeCampaign && side == 1) SetSelectionTeam(1, TeamMode.Single, 1);
            TeamSelected(side);
            return;
        }
        page = Page.Team;
        teamSide = side;
        Array.Clear(teamHeld);
        team = new(selectSurface, startup, layout, motifSprites);
        if ((KeepsTeamSetup || mode == Mode.FreeBattle) && PreviousTeam(side) is { } remembered)
        {
            if ((side == 1 ? previous!.FirstTeamSizes : previous!.SecondTeamSizes) is { } sizes)
                team.RestoreSizes(sizes);
            team.Restore(remembered.Mode.ToString().ToLowerInvariant(), remembered.Members.Count);
        }
        else if (IsCooperative && side == 1 && previousCooperativeTeam is { } cooperative)
            team.Restore(cooperative.Mode.ToString().ToLowerInvariant(), cooperative.Size);
        var prefix = TeamPrefix;
        teamNext = Binding(SelectSection, prefix + "next.key", InputBits.Down);
        teamPrevious = Binding(SelectSection, prefix + "previous.key", InputBits.Up);
        teamDone = Binding(SelectSection, prefix + "done.key", PaletteButtons | InputBits.S);
        teamAdd = Binding(SelectSection, prefix + "add.key", side == 1 ? InputBits.Right : InputBits.Left);
        teamSubtract = Binding(SelectSection, prefix + "subtract.key", side == 1 ? InputBits.Left : InputBits.Right);
    }

    private string TeamPrefix => $"p{teamSide}.teammenu.";

    private void HandleTeamInput(InputEvent input)
    {
        bool Press(InputBits bits, bool echo = false) => IsCooperative ? MatchSelectionInput(input, bits, echo)
            : devices.MatchesPress(selectionController!.Value, input, bits, echo);
        if (Press(selectCancel)) Cancel();
        else if (Press(teamPrevious, echo: true)) MoveTeam(-1);
        else if (Press(teamNext, echo: true)) MoveTeam(1);
        else if (Press(teamAdd, echo: true)) AdjustTeam(1);
        else if (Press(teamSubtract, echo: true)) AdjustTeam(-1);
        else if (Press(teamDone)) ConfirmTeam();
    }

    private void AdjustTeam(int direction)
    {
        if (team!.AdjustSize(direction)) Cue(SelectSection, TeamPrefix + "value.snd", 100, 0);
    }

    private void MoveTeam(int direction)
    {
        if (team!.Move(direction)) Cue(SelectSection, TeamPrefix + "move.snd", 100, 0);
    }

    private void ConfirmTeam()
    {
        var selected = team!.Selected;
        if (GameTeamMode(selected.Id) is not { } teamMode)
        {
            string label = selected.Label;
            Fade(selectFades.Leave, entering: false, () =>
            {
                close();
                reportUnsupported?.Invoke(label);
            });
            return;
        }
        if (KeepsTeamSetup) teamSizes[teamSide - 1] = team.CaptureSizes();
        SetSelectionTeam(teamSide, teamMode, team.SelectedSize);
        Cue(SelectSection, TeamPrefix + "done.snd", 100, 1);
        team.Close();
        team = null;
        TeamSelected(teamSide);
    }

    private TeamMode? GameTeamMode(string id) => id switch
    {
        "single" => TeamMode.Single,
        "turns" when AllowsTurns => TeamMode.Turns,
        "simul" when AllowsTurns || IsVersusCoop => TeamMode.Simul,
        "tag" when AllowsTurns || IsVersusCoop => TeamMode.Tag,
        _ => null,
    };

    private void SetSelectionTeam(int side, TeamMode format, int size)
    {
        if (IsVersusCoop || IsCooperativeCampaign && side == 1)
            BeginCooperativeRoster(side - 1, format, size);
        else sides[side - 1].SetTeam(format, size);
    }

    private bool OngoingTeamCampaign => IsCooperativeCampaign || mode == Mode.Survival;
    private bool AllowsTurns => OngoingTeamCampaign ||
        mode is Mode.Training or Mode.Watch or Mode.FreeBattle or Mode.TeamVersus or Mode.NetplayVersus;
    private bool KeepsTeamSetup => mode is Mode.Training or Mode.Watch;
    private Team? PreviousTeam(int side) => side == 1 ? previous?.FirstTeam : previous?.SecondTeam;
    private IReadOnlyList<Pick>? PreviouslySelectedMembers(int side) => KeepsTeamSetup ? PreviousTeam(side)?.SelectionOrder : null;

    private void TeamSelected(int side)
    {
        if (IsCooperativeCampaign)
        {
            if (side == 2)
            {
                if (mode is Mode.SurvivalCoop or Mode.NetplaySurvivalCoop) OpenStageSelection();
                else Fade(selectFades.Leave, entering: false, LaunchCampaign);
            }
            return;
        }
        if (mode == Mode.Survival && side == 2)
        {
            OpenStageSelection();
            return;
        }
        sides[side - 1].SetVisible(true);
        page = Page.Characters;
    }

    private void AdvanceCharacters(TwoPlayerInputFrame input)
    {
        bool firstWasPicked = sides[0].Picked is not null;
        if (!selectionController.HasValue)
        {
            if (IsVersusCoop)
            {
                for (int index = 0; index < sides.Length; index++)
                {
                    InputBits held = index == 0 ? input.Player1 : input.Player2;
                    for (int controller = index + 3; controller <= devices.PlayerCount; controller += 2)
                        held |= devices.SampleMenuPlayer(controller).Buttons;
                    if (!AdvanceIndependentTeam(index, held)) AdvanceCooperativeRoster(index, input);
                }
            }
            else
            {
                if (!AdvanceIndependentTeam(0, input.Player1)) sides[0].Advance(input.Player1);
                if (!AdvanceIndependentTeam(1, input.Player2)) sides[1].Advance(input.Player2);
            }
        }
        else
        {
            var active = sides[firstWasPicked ? 1 : 0];
            active.Advance(selectionController == 1 ? input.Player1 : input.Player2);
            if (firstWasPicked) sides[0].AdvanceVisuals();
            if (bonus is null && !firstWasPicked && sides[0].Picked is not null)
            {
                if (mode is Mode.Watch or Mode.FreeBattle or Mode.Survival) BeginTeamSelection(2);
                // A configured Training opponent is selected without exposing its roster cursor or portrait.
                else if (forcedOpponent is { } fighter) sides[1].ForcePick(fighter);
                else sides[1].SetVisible(true);
            }
        }
        if (forcedStage is not null)
        {
            foreach (var side in sides) side.AdvanceConfirmation(skipConfirmation);
            skipConfirmation = false;
        }
        ContinueAfterCharacterSelection();
    }

    private ReplayMenuConsumption AdvanceRecordedCharacters(TwoPlayerInputFrame frame, InputBits pressed1, InputBits pressed2)
    {
        var cancel1 = sides[0].InPalette ? InputBits.None : pressed1 & selectCancel;
        var cancel2 = sides[1].InPalette ? InputBits.None : pressed2 & selectCancel;
        if ((cancel1 | cancel2) != InputBits.None)
        {
            Cancel();
            return new(false, cancel1, cancel2);
        }
        var consumed1 = AdvanceRecordedSide(0, frame.Player1, pressed1);
        var consumed2 = AdvanceRecordedSide(1, frame.Player2, pressed2);
        ContinueAfterCharacterSelection();
        return new(false, consumed1, consumed2);
    }

    private InputBits AdvanceRecordedSide(int index, InputBits held, InputBits pressed)
    {
        var side = sides[index];
        if (AdvanceIndependentTeam(index, held, pressed)) return InputBits.None;
        var consumed = side.HandleRecordedPress(pressed);
        return consumed | side.Advance(held);
    }

    private bool AdvanceIndependentTeam(int index, InputBits held, InputBits pressed = InputBits.None)
    {
        if (independentTeams?[index] is not { } picker) return false;
        var side = sides[index];
        side.AdvanceVisuals();
        if (picker.Advance(held, pressed) is { } choice)
        {
            if (GameTeamMode(choice.Mode.Id) is not { } teamMode)
                throw new NotSupportedException($"Replay team mode '{choice.Mode.Label}' is unavailable.");
            SetSelectionTeam(side.Number, teamMode, choice.Size);
            independentTeams[index] = null;
            if (!IsVersusCoop) side.SetVisible(true);
        }
        return true;
    }

    private void ContinueAfterCharacterSelection()
    {
        if (!TeamComplete(0) || !TeamComplete(1) || WaitingForConfirmation) return;
        var stage = bonus?.SelectStage(roster.Content) ?? forcedStage;
        if (stage is not null)
        {
            pickedStage = stage;
            Fade(selectFades.Leave, entering: false, Launch);
            return;
        }
        OpenStageSelection();
    }

    private void OpenStageSelection()
    {
        page = Page.Stage;
        stagePreview = new(selectSurface, startup, stageLayout, motifSprites, selectionAssets);
        if (stages.Current is { } stage) selectionAssets?.PrioritizeStage(stage.Path);
        stagePreview.Present(stages.Number, stages.Current);
    }

    private void StartSelectedMatch()
    {
        // Survival draws the random stage after the opponent and CPU palette,
        // even when the menu is fed by a replay or a synchronized peer.
        if (synchronizedVersus is not null && pickedStage is null &&
            mode is not (Mode.Survival or Mode.SurvivalCoop or Mode.NetplaySurvivalCoop))
            pickedStage = synchronizedVersus.ConfirmStage(stages)
                ?? throw new System.IO.InvalidDataException("Online Versus has no selectable stage.");
        if (OngoingTeamCampaign) LaunchCampaign();
        else if (mode == Mode.Training) Launch();
        else ShowVersus();
    }

    private int ReplayStageMove(InputBits active)
    {
        foreach (var (mask, direction, offset) in directions)
            if ((active & mask) != 0 || (pendingStageMove & direction) != 0) return offset;
        return 0;
    }

    private int StageMove(TwoPlayerInputFrame input, InputBits pressed)
    {
        Span<InputBits> controllers = stackalloc InputBits[IsCooperative && !IsOnlineCooperative
            ? Math.Max(2, devices.PlayerCount) : 2];
        controllers[0] = input.Player1;
        controllers[1] = input.Player2;
        if (IsCooperative && !IsOnlineCooperative)
        {
            for (int index = 2; index < controllers.Length; index++)
                controllers[index] = devices.SampleMenuPlayer(index + 1).Buttons;
        }

        int move = 0;
        for (int i = 0; i < directions.Length; i++)
        {
            var (mask, direction, offset) = directions[i];
            bool pulse = (pendingStageMove & direction) != 0 || (pressed & mask) != 0;
            for (int index = 0; index < controllers.Length; index++)
                pulse |= Repeat(controllers[index], mask, ref stageHeld[index, i]);
            if (move == 0 && pulse) move = offset;
        }
        return move;
    }

    private void ShowVersus()
    {
        page = Page.Versus;
        var first = TeamPicks(0)[0];
        var secondTeam = TeamPicks(1);
        var second = secondTeam[0];
        versusTicks = versusLayout.Time;
        // f_selectVersus only tests the time limit once ordering is complete.
        // Even time = 0 opens VS unless the mode or a P2 roster entry opts out.
        if (secondTeam.Any(pick => pick.Fighter.Parameters.GetValueOrDefault("vsscreen") == "0"))
        {
            if (prepareMatch is null) Launch();
            else
            {
                waitingWithoutVersus = true;
                surface = openSurface(null);
                var shade = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
                surface.AddChild(shade);
                shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                BeginVersusLoad();
                // The original starts the worker before playing the skipped-VS loading storyboard.
                if (versusLayout.LoadingStoryboard is { } path && openLoadingStoryboard is not null)
                {
                    loadingStoryboard = openLoadingStoryboard(surface, path);
                    if (loadingStoryboard.Advance(loadingReady: false)) return;
                    loadingStoryboard.Dispose();
                    loadingStoryboard = null;
                }
                PresentVersusLoadingWait();
            }
            return;
        }
        if (mode == Mode.NetplayVersus)
            versusTicks += Math.Max(0, versusFades.Enter.Time);
        surface = openSurface("versusbg");
        playVersusMusic?.Invoke();
        if (HasTeams)
            ShowTeamVersus();
        else
        {
            // Watch has no human side. Recorded/online selection owns its separate input stream.
            if (mode is Mode.Versus or Mode.TeamVersus or Mode.FreeBattle)
                versusSkip = startup.Motif.TryGetValue($"{startup.Language}.{VersusSection}", "skip.key", out var skip) ||
                    startup.Motif.TryGetValue(VersusSection, "skip.key", out skip)
                    ? ScreenpackMenuKeys.ParseMask(skip.Replace('&', ',')) : InputBits.S;
            versus = new(surface, startup, versusLayout, first.Fighter, Portrait(first.Fighter.DefinitionPath!), first.Palette,
                second.Fighter, Portrait(second.Fighter.DefinitionPath!), second.Palette, pickedStage!, motifSprites,
                selectionAssets: selectionAssets);
        }
        if (prepareMatch is not null)
        {
            loadingArtwork = new(surface, startup, versusLayout, motifSprites);
            loadingArtwork.Present(GodotScreenpackVersusLoading.State.Loading);
            if (!AwaitingOrder) BeginVersusLoad();
        }
        Fade(versusFades.Enter, entering: true);
    }

    internal void Cancel()
    {
        CancelLoading();
        if (page != Page.Versus)
        {
            Cue(SelectSection, "cancel.snd", 100, 2);
            Fade(selectFades.Leave, entering: false, close);
        }
        else Fade(versusFades.Leave, entering: false,
            returnFromVersus is null ? close : () => returnFromVersus(Selected()));
    }

    private void FinishVersus()
    {
        if (prepareMatch is not null)
        {
            leavingAfterLoad = true;
            BeginVersusLoad();
            return;
        }
        Fade(versusFades.Leave, entering: false, Launch);
    }

    private void BeginVersusLoad()
    {
        if (prepareMatch is null || matchLoading is not null) return;
        loadingSelection = Selected();
        matchLoading = new(prepareMatch(loadingSelection));
    }

    private void PresentVersusLoadingWait()
    {
        loadingArtwork = new(surface, startup, versusLayout, motifSprites);
        loadingArtwork.Present(GodotScreenpackVersusLoading.State.Waiting);
    }

    private void AdvanceVersusLoading()
    {
        if (loadingArtwork is null && loadingStoryboard is null) return;
        bool ready = matchLoading?.IsReady == true && (pollPeerLoading?.Invoke() ?? true);
        if (loadingStoryboard is { } storyboard)
        {
            if (storyboard.Advance(ready)) return;
            loadingStoryboard = null;
            storyboard.Dispose();
            if (storyboard.WasCanceled)
            {
                var selection = Selected();
                CancelLoading();
                if (returnFromVersus is null) close();
                else returnFromVersus(selection);
                return;
            }
            if (ready) { Launch(); return; }
            PresentVersusLoadingWait();
        }
        loadingArtwork!.Present(waitingWithoutVersus ? GodotScreenpackVersusLoading.State.Waiting
            : ready ? GodotScreenpackVersusLoading.State.Ready : GodotScreenpackVersusLoading.State.Loading);
        if (!ready) return;
        if (waitingWithoutVersus) Launch();
        else if (leavingAfterLoad) Fade(versusFades.Leave, entering: false, Launch);
    }

    internal void CancelLoading()
    {
        foreach (var order in versusOrders) order?.ClearLocalPresses();
        loadingStoryboard?.Dispose();
        loadingStoryboard = null;
        matchLoading?.Dispose();
        matchLoading = null;
        loadingSelection = null;
        loadingArtwork = null;
        leavingAfterLoad = waitingWithoutVersus = false;
    }

    internal void Dispose()
    {
        CancelLoading();
        motifSprites.Dispose();
    }

    private Selection Selected()
    {
        var first = SelectedTeam(0, OrderedMembers(0));
        var second = SelectedTeam(1, OrderedMembers(1));
        return new(first, second, pickedStage!, stages.Number)
        {
            FirstCursor = sides[0].Picks[^1].Cell,
            SecondCursor = sides[1].Picks[^1].Cell,
            FirstTeamSizes = teamSizes[0],
            SecondTeamSizes = teamSizes[1],
            MusicOverrides = bonus is null
                ? roster.Content.VersusMusic(pickedStage!.Path, first.Members.Select(pick => pick.Fighter),
                    second.Members.Select(pick => pick.Fighter))
                : roster.Content.MatchMusic(pickedStage!.Path, first.Members[0].Fighter, second.Members[0].Fighter),
        };

        Team SelectedTeam(int index, IReadOnlyList<Pick> order) => new(SelectedFormat(index),
            Array.AsReadOnly(order.ToArray()), Array.AsReadOnly(TeamPicks(index).ToArray()));
    }

    private bool HasTeams => IsVersusCoop || sides[0].TeamMode != TeamMode.Single || sides[1].TeamMode != TeamMode.Single;

    private void Launch()
    {
        var selection = loadingSelection ?? Selected();
        var battle = matchLoading?.Take();
        CancelLoading();
        launch!(selection, battle);
    }

    private void Fade(ScreenpackFadeStyle style, bool entering, Action? finish = null)
    {
        if (fadeCover is not null)
        {
            fadeCover.Hide();
            fadeCover.QueueFree();
            fadeCover = null;
            fade = null;
            afterFade = null;
        }
        if (style.Time <= 0)
        {
            finish?.Invoke();
            return;
        }
        fadeStyle = style;
        fade = new(style, entering);
        afterFade = finish;
        fadeCover = new ColorRect { ZIndex = 4096, MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(fadeCover);
        fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        DrawFade();
    }

    private bool AdvanceFade(bool endWhenFadingStops)
    {
        if (fade is null) return false;
        if (fade.IsFirstFrame) playCue(fadeStyle.Sound);
        // In the synchronized select and VS loops, fadeActive becomes false at remaining time zero.
        if (fade.IsActive && (!endWhenFadingStops || fade.IsFading))
        {
            DrawFade();
            fade.Advance();
            return true;
        }
        fadeCover!.QueueFree();
        fadeCover = null;
        fade = null;
        var finish = afterFade;
        afterFade = null;
        finish?.Invoke();
        return true;
    }

    private void DrawFade() => fadeCover!.Color = Color.Color8(fadeStyle.Red, fadeStyle.Green, fadeStyle.Blue, fade!.Alpha);

    private SelectPortraits Portrait(string path)
    {
        if (!portraits.TryGetValue(path, out var art))
            portraits.Add(path, art = selectionAssets?.Character(path) ?? SelectPortraits.Load(startup, path));
        return art;
    }

    private bool Repeat(InputBits input, InputBits mask, ref int held) =>
        MenuRepeat(input, mask, ref held, repeatDelay, repeatRate);

    internal static bool MenuRepeat(InputBits input, InputBits mask, ref int held, int delay, int rate)
    {
        held = (input & mask) == 0 ? 0 : held + 1;
        int elapsed = held - 1 - delay;
        return held == 1 || held > 1 && elapsed >= 0 && elapsed % rate == 0;
    }

    private InputBits Binding(string section, string field, InputBits fallback)
    {
        var keys = ScreenpackMenuKeys.ReadMask(startup, section, field);
        return keys == InputBits.None ? fallback : keys;
    }

    private void Cue(string section, string key, int group, int number)
    {
        string[] values = ScreenpackMenuKeys.ReadValue(startup, section, key).Split(',');
        playCue(new(Integer(values[0].Trim(), group), values.Length > 1 ? Integer(values[1].Trim(), number) : number));
    }

    private static int Integer(string raw, int fallback) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

    private sealed class IndependentTeamMenu
    {
        private readonly LocalVersusFlow flow;
        private readonly GodotScreenpackTeamMenu menu;
        private readonly int side;
        private readonly string prefix;
        private readonly InputBits previous, next, add, subtract, done;
        private int previousHeld, nextHeld, addHeld, subtractHeld;
        private bool movePrevious, moveNext, increaseSize, decreaseSize, confirm;

        public IndependentTeamMenu(LocalVersusFlow flow, ScreenpackTeamMenu layout, int side)
        {
            this.flow = flow;
            this.side = side;
            menu = new(flow.selectSurface, flow.startup, layout, flow.motifSprites, $"P{side}TeamModeMenu");
            prefix = $"p{side}.teammenu.";
            previous = flow.Binding(SelectSection, prefix + "previous.key", InputBits.Up);
            next = flow.Binding(SelectSection, prefix + "next.key", InputBits.Down);
            add = flow.Binding(SelectSection, prefix + "add.key", side == 1 ? InputBits.Right : InputBits.Left);
            subtract = flow.Binding(SelectSection, prefix + "subtract.key", side == 1 ? InputBits.Left : InputBits.Right);
            done = flow.Binding(SelectSection, prefix + "done.key", PaletteButtons | InputBits.S);
        }

        public void Restore(Team selected) =>
            menu.Restore(selected.Mode.ToString().ToLowerInvariant(), selected.Members.Count);

        public void HandlePress(InputEvent input)
        {
            // A complete tap can arrive between two selection ticks.
            movePrevious |= Matches(previous);
            moveNext |= Matches(next);
            increaseSize |= Matches(add);
            decreaseSize |= Matches(subtract);
            confirm |= Matches(done);

            bool Matches(InputBits bits)
            {
                if (!flow.IsVersusCoop) return flow.devices.MatchesPress(side, input, bits);
                for (int controller = side; controller <= flow.devices.PlayerCount; controller += 2)
                    if (flow.devices.MatchesPress(controller, input, bits)) return true;
                return false;
            }
        }

        public (ScreenpackTeamMode Mode, int Size)? Advance(InputBits held, InputBits pressed)
        {
            menu.Advance();
            bool moveUp = flow.Repeat(held, previous, ref previousHeld) | movePrevious | ((pressed & previous) != 0);
            bool moveDown = flow.Repeat(held, next, ref nextHeld) | moveNext | ((pressed & next) != 0);
            bool grow = flow.Repeat(held, add, ref addHeld) | increaseSize | ((pressed & add) != 0);
            bool shrink = flow.Repeat(held, subtract, ref subtractHeld) | decreaseSize | ((pressed & subtract) != 0);
            movePrevious = moveNext = increaseSize = decreaseSize = false;
            if (moveUp || moveDown)
            {
                if (menu.Move(moveUp ? -1 : 1)) flow.Cue(SelectSection, prefix + "move.snd", 100, 0);
            }
            else if ((grow || shrink) && menu.AdjustSize(grow ? 1 : -1))
                flow.Cue(SelectSection, prefix + "value.snd", 100, 0);

            if (!confirm && (pressed & done) == 0) return null;
            flow.Cue(SelectSection, prefix + "done.snd", 100, 1);
            menu.Close();
            return (menu.Selected, menu.SelectedSize);
        }
    }

    private sealed class Side
    {
        private readonly LocalVersusFlow owner;
        private readonly RosterCursor cursor;
        private readonly RosterSlotSelection.Controller slotInput;
        private readonly GodotScreenpackSelectView view;
        private readonly ScreenpackSelectPlayerLayout style;
        private readonly InputBits next, previous, done, cancel, random;
        private readonly bool allowDuplicates;
        private readonly HashSet<int> reservedCharacters;
        private readonly List<Pick> picks = new();
        private readonly int[] held = new int[4];
        private int nextHeld, previousHeld;
        private SelectRosterCharacter? candidate;
        private SelectRosterCharacter? randomCharacter;
        private bool rosterEntered;
        private RosterPaletteSelection? palette;
        private InputBits pendingButtons;
        private RosterPaletteCommands pendingPalette;
        private int teamSize = 1;
        private int confirmationFrames;
        public int Number { get; }
        public int CooperativeController { get; }
        private int CooperativeMember => owner.IsVersusCoop ? (CooperativeController - Number) / 2 + 1 : CooperativeController;
        public int TeamSize => teamSize;
        internal TeamMode TeamMode { get; private set; }
        internal IReadOnlyList<Pick> Picks => picks;
        public bool InPalette => style.PaletteMenu.Mode > 0 && palette is not null && Picked is null;
        public Pick? Picked => picks.Count == teamSize ? picks[^1] : null;
        public bool ConfirmationPending => confirmationFrames > 0;
        private string Prefix => $"p{Number}.";
        private string CursorPrefix => $"p{(CooperativeController == 0 ? Number : CooperativeController)}.";

        public Side(LocalVersusFlow owner, int number, RosterPosition? rememberedCell,
            int cooperativeController = 0, HashSet<int>? sharedReservations = null)
        {
            this.owner = owner;
            Number = number;
            CooperativeController = cooperativeController;
            reservedCharacters = sharedReservations ?? new();
            var roster = owner.roster;
            slotInput = roster.Slots.CreateController();
            style = cooperativeController == 0 ? roster.Layout.GetPlayer(number)
                : roster.Layout.GetCooperativePlayer(cooperativeController, number, owner.IsVersusCoop ? CooperativeMember : 0);
            allowDuplicates = !owner.IsCooperative && !owner.OngoingTeamCampaign &&
                owner.mode is not (Mode.Training or Mode.Watch or Mode.FreeBattle or Mode.TeamVersus or Mode.NetplayVersus) ||
                new DesktopGameplayOptions(owner.startup).AllowsTeamDuplicates;
            var start = cooperativeController > 0 ? roster.Layout.GetCooperativeStart(cooperativeController)
                : number == 1 ? roster.Grid.Settings.Player1Start : roster.Grid.Settings.Player2Start;
            cursor = roster.Grid.CreateCursor(start, allowDuplicates, allowDuplicates ? null : reservedCharacters);
            if (rememberedCell is { } position) cursor.TryFocus(position);
            next = Key("next", InputBits.Up | InputBits.Right);
            previous = Key("previous", InputBits.Down | InputBits.Left);
            done = Key("done", PaletteButtons);
            cancel = Key("cancel", InputBits.M);
            random = Key("random", InputBits.S);
            view = new(owner.selectSurface, owner.startup, roster.Layout, roster.Grid, cursor, roster.Cells,
                roster.GroupedSlots, owner.Portrait, ConfirmAt,
                owner.mode switch
                {
                    Mode.Training => roster.Layout.TrainingTitleText,
                    Mode.Watch => roster.Layout.WatchTitleText,
                    Mode.NetplayVersus => roster.Layout.NetplayVersusTitleText,
                    Mode.FreeBattle => roster.Layout.FreeBattleTitleText,
                    Mode.Bonus => roster.Layout.BonusTitleText,
                    Mode.TeamVersus => roster.Layout.TeamVersusTitleText,
                    Mode.VersusCoop => roster.Layout.VersusCoopTitleText,
                    Mode.Survival => roster.Layout.SurvivalTitleText,
                    Mode.TeamCoop => roster.Layout.TeamCoopTitleText,
                    Mode.SurvivalCoop => roster.Layout.SurvivalCoopTitleText,
                    Mode.NetplayTeamCoop => roster.Layout.NetplayTeamCoopTitleText,
                    Mode.NetplaySurvivalCoop => roster.Layout.NetplaySurvivalCoopTitleText,
                    _ => roster.Layout.VersusTitleText,
                },
                owner.motifSprites, number, cooperativeController, owner.IsVersusCoop ? CooperativeMember : 0, owner.selectionAssets);
        }

        public void HandlePress(InputEvent input)
        {
            if (Picked is not null) return;
            if (InPalette)
            {
                if (Press(input, done)) pendingPalette |= RosterPaletteCommands.Confirm;
                if (Press(input, cancel)) pendingPalette |= RosterPaletteCommands.Cancel;
                if (Press(input, random)) pendingPalette |= RosterPaletteCommands.ChooseRandom;
                return;
            }
            for (int bit = (int)InputBits.A; bit <= (int)InputBits.Z; bit <<= 1)
                if (Press(input, (InputBits)bit)) pendingButtons |= (InputBits)bit;
        }

        public InputBits HandleRecordedPress(InputBits pressed)
        {
            if (Picked is not null) return InputBits.None;
            if (InPalette)
            {
                if ((pressed & done) != 0) pendingPalette |= RosterPaletteCommands.Confirm;
                if ((pressed & cancel) != 0) pendingPalette |= RosterPaletteCommands.Cancel;
                if ((pressed & random) != 0) pendingPalette |= RosterPaletteCommands.ChooseRandom;
                return pressed & (done | cancel | random);
            }
            var consumed = pressed & PaletteButtons;
            pendingButtons |= consumed;
            return consumed;
        }

        public InputBits Advance(InputBits input)
        {
            InputBits consumed = InputBits.None;
            if (palette is not null)
            {
                slotInput.Step(input, cursor.Position, allowChange: false);
                if (Picked is null) consumed = AdvancePalette(input);
                else if (teamSize == 1) view.SetPaletteState(palette, candidate, RosterPaletteEffects.None, Picked.Palette);
                view.Advance();
                return consumed;
            }

            RosterDirections movement = RosterDirections.None;
            for (int i = 0; i < owner.directions.Length; i++)
            {
                var (mask, direction, _) = owner.directions[i];
                if (!owner.Repeat(input, mask, ref held[i])) continue;
                movement |= direction;
                consumed |= input & mask;
            }
            if (movement != RosterDirections.None && cursor.Step(movement))
            {
                FocusCooperativePortrait();
                owner.Cue(SelectSection, CursorPrefix + "cursor.move.snd", 100, 0);
                view.FocusCursor();
            }
            var slot = slotInput.Step(input | pendingButtons, cursor.Position, rosterEntered);
            if (slot.Handled && !slot.Confirm) pendingButtons = InputBits.None;
            if (slot.SwapCue) owner.Cue(SelectSection, Prefix + "swap.snd", -1, -1);
            if (slot.Changed) FocusCooperativePortrait();
            if (owner.synchronizedVersus is { } synchronized)
            {
                // The first tick initializes the portrait slot. Subsequent ticks draw before confirming.
                if (rosterEntered && cursor.Cell.IsRandom)
                {
                    var preview = synchronized.AdvanceCharacterPreview(Number, owner.roster.RandomChoices,
                        allowDuplicates ? null : reservedCharacters, owner.roster.Layout.RandomCharacterSwitchTime,
                        CooperativeController);
                    randomCharacter = preview.Fighter;
                    view.SetRandomCharacterPreview(randomCharacter);
                    if (preview.Refreshed) owner.Cue(SelectSection, CursorPrefix + "random.move.snd", -1, -1);
                }
            }
            rosterEntered = true;
            view.Advance();
            if (!slot.Confirm && pendingButtons == InputBits.None) return consumed;
            int button = RosterPaletteSelection.ButtonNumber(pendingButtons, (input & InputBits.S) != 0);
            pendingButtons = InputBits.None;
            Confirm(Math.Max(1, button), slot.Confirm);
            return consumed;
        }

        public void AdvanceVisuals()
        {
            if (Picked is not null && teamSize == 1)
                view.SetPaletteState(palette, candidate, RosterPaletteEffects.None, Picked.Palette);
            view.Advance();
        }

        public void AdvanceConfirmation(bool skip)
        {
            if (skip) confirmationFrames = 0;
            else if (confirmationFrames > 0) confirmationFrames--;
        }

        internal void SetVisible(bool visible) => view.SetPlayerVisible(visible);

        internal void SetPortraitPriority(bool priority) => view.SetSinglePortraitPriority(priority);

        internal void SetPortraitTeamSize(int size) => view.SetPortraitTeamSize(size);

        internal void SetNameVisible(bool visible) => view.SetNameVisible(visible);

        internal void SetDoneCursorVisible(bool visible) => view.SetDoneCursorVisible(visible);

        private void FocusCooperativePortrait()
        {
            if (CooperativeController > 0 && owner.cooperativeTeams[Number - 1] is { } team)
                team.PortraitController = CooperativeController;
        }

        internal void SetTeam(TeamMode mode, int size)
        {
            TeamMode = mode;
            teamSize = Math.Max(1, size);
            SetPortraitTeamSize(teamSize);
        }

        internal void ForcePick(SelectRosterCharacter fighter, int? assignedPalette = null)
        {
            candidate = fighter;
            var art = owner.Portrait(fighter.DefinitionPath!);
            int selected = assignedPalette ?? ResolveColor(art, art.AvailablePalettes[0]);
            palette = new(0, art.AvailablePalettes, 1, _ => selected, owner.random.Next);
            palette.Step(RosterPaletteCommands.None);
            palette.Step(RosterPaletteCommands.None);
            picks.Add(new(fighter, selected, cursor.Position));
            view.SetPaletteState(palette, candidate, RosterPaletteEffects.None, confirmedPalette: selected);
        }

        private void ConfirmAt(RosterPosition position)
        {
            if (owner.CanSelect(this) && palette is null && cursor.TryFocus(position)) Confirm(1);
        }

        private void Confirm(int button, bool directSlot = false)
        {
            if (!cursor.CanConfirmSelection(directSlot)) return;
            var cell = cursor.Cell;
            var roster = owner.roster;
            if (cell.IsRandom && (owner.synchronizedVersus is not null || owner.startup.BootLoadingMode == 2)) candidate = randomCharacter;
            else if (cell.IsRandom)
            {
                var available = allowDuplicates ? roster.RandomChoices
                    : roster.RandomChoices.Where(choice => !reservedCharacters.Contains(choice.SourceLine)).ToArray();
                if (available.Length == 0) return;
                candidate = available[owner.random.Next(available.Length)];
            }
            else candidate = roster.Cells[cell.CharacterId!.Value];
            if (candidate?.DefinitionPath is not { } path) return;
            if (owner.selectionAssets?.CharacterPending(path) == true)
            {
                owner.selectionAssets.PrioritizeCharacter(path);
                owner.Cue(SelectSection, "cancel.snd", 100, 2);
                candidate = null;
                return;
            }
            cursor.TryConfirm(out _, directSlot);
            FocusCooperativePortrait();
            var asset = owner.Portrait(path);
            if (owner.IsVersusCoop && !allowDuplicates) reservedCharacters.Add(candidate.SourceLine);
            var menu = style.PaletteMenu;
            int MapButton(int pressed) => ResolveColor(asset, asset.PaletteForButton(pressed));
            palette = owner.synchronizedVersus is { } synchronized
                ? synchronized.OpenPalette(Number, candidate, style, asset.AvailablePalettes, button, MapButton, CooperativeController)
                : new(menu.Mode, asset.AvailablePalettes, button, MapButton,
                    owner.random.Next, menu.RandomSwitchTime, menu.RandomApplyPalette,
                    style.PrimaryPortrait.ApplyPalette || style.SecondaryPortrait.ApplyPalette);
            nextHeld = previousHeld = 0;
            owner.Cue(SelectSection, CursorPrefix + "cursor.done.snd", 100, 1);
            if (menu.Mode == 0) CharacterWave("select.snd");
            else if ((CooperativeController > 0 || style.PrimaryPortrait.Count > 1 || picks.Count + 1 == teamSize)
                && (menu.PreviewFace.Sprite.Animation != -1 || menu.PreviewFace.Sprite.Group != -1))
                CharacterWave("palmenu.preview.snd");
            view.SetPaletteState(palette, candidate);
        }

        // start.f_playWave requests the character bank, even when the motif has the same key.
        private void CharacterWave(string key)
        {
            if (owner.PlayCharacterWave is not { } play || candidate is null) return;
            string[] pair = ScreenpackMenuKeys.ReadValue(owner.startup, SelectSection, Prefix + key).Split(',');
            var cue = new ScreenpackSoundCue(Integer(pair[0].Trim(), -1), pair.Length > 1 ? Integer(pair[1].Trim(), 0) : 0);
            if (cue.IsEnabled && SelectPortraits.GetCursorWave(owner.startup, candidate, cue) is { } wave)
                play(wave);
        }

        private InputBits AdvancePalette(InputBits input)
        {
            var commands = pendingPalette;
            pendingPalette = RosterPaletteCommands.None;
            InputBits consumed = InputBits.None;
            if (owner.Repeat(input, next, ref nextHeld))
            {
                commands |= RosterPaletteCommands.Next;
                consumed |= input & next;
            }
            if (owner.Repeat(input, previous, ref previousHeld))
            {
                commands |= RosterPaletteCommands.Previous;
                consumed |= input & previous;
            }
            var effects = palette!.Step(commands);
            view.SetPaletteState(palette, candidate, effects);
            if (owner.forcedStage is not null && palette.Phase == RosterPalettePhase.Confirmed)
                StartConfirmation();
            if ((effects & (RosterPaletteEffects.MoveCue | RosterPaletteEffects.RandomCue)) != 0)
                owner.Cue(SelectSection, Prefix + "palmenu.value.snd", 100, 0);
            if ((effects & RosterPaletteEffects.CharacterCue) != 0)
                CharacterWave("select.snd");
            if ((effects & RosterPaletteEffects.ConfirmCue) != 0)
                owner.Cue(SelectSection, Prefix + "palmenu.done.snd", 100, 1);
            if ((effects & RosterPaletteEffects.CancelCue) != 0)
                owner.Cue(SelectSection, Prefix + "palmenu.cancel.snd", 100, 2);
            if (palette.Phase == RosterPalettePhase.Cancelled)
            {
                if (owner.IsVersusCoop && !allowDuplicates) reservedCharacters.Remove(candidate!.SourceLine);
                palette = null;
                candidate = null;
                view.SetPaletteState(null, null);
            }
            else if (palette.Phase == RosterPalettePhase.Committed)
            {
                int color = ResolveColor(owner.Portrait(candidate!.DefinitionPath!), palette.ConfirmedPalette!.Value);
                picks.Add(new(candidate!, color, cursor.Position));
                reservedCharacters.Add(candidate!.SourceLine);
                if (cursor.Cell.IsRandom) owner.synchronizedVersus?.CompleteRandomCharacterPick(Number, CooperativeController);
                bool complete = Picked is not null;
                if (teamSize > 1 || CooperativeController > 0) view.PresentTeamPick(cursor.Position, candidate!, color, complete);
                if (!complete)
                {
                    rosterEntered = false;
                    randomCharacter = null;
                    view.SetRandomCharacterPreview(null);
                    palette = null;
                    candidate = null;
                    bool moved = cursor.AdvancePastPickedCell();
                    if (moved)
                        owner.Cue(SelectSection, CursorPrefix + "cursor.move.snd", 100, 0);
                    bool restored = owner.PreviouslySelectedMembers(Number) is { } earlier && picks.Count < earlier.Count &&
                        cursor.TryFocus(earlier[picks.Count].Cell);
                    if (moved || restored) view.FocusCursor();
                }
            }
            return consumed;
        }

        private void StartConfirmation()
        {
            var art = owner.Portrait(candidate!.DefinitionPath!);
            bool completesTeam = picks.Count + 1 == teamSize;
            int preview = style.PaletteMenu.Mode > 0 ? style.PaletteMenu.PreviewFace.Sprite.Animation : -1;
            int length = Math.Max(Length(style.PrimaryPortrait, preview), Length(style.SecondaryPortrait, -1));
            // The selection screen holds a confirmed portrait for at most 120 refreshes.
            confirmationFrames = Math.Min(120, Math.Max(confirmationFrames, length));

            int Length(ScreenpackSelectPortrait portrait, int previewAction)
            {
                if (portrait.Count <= 1 && !completesTeam) return 0;
                var done = portrait.Done.Sprite;
                if (done.Group < 0 && (done.Animation == portrait.Idle.Sprite.Animation || done.Animation == previewAction))
                    return 0;
                int ticks = done.Animation >= 0 ? art.AnimationLength(done.Animation) : 0;
                if (ticks > 0) return ticks;
                return done.Group >= 0 && art.Sprites?.Find(done.Group, done.Number) is not null ? 1 : 0;
            }
        }

        private int ResolveColor(SelectPortraits asset, int color)
        {
            if (owner.IsCooperative || owner.HasTeams)
            {
                string? character = candidate?.DefinitionPath;
                var used = owner.RosterSides().SelectMany(side => side.picks)
                    .Where(pick => pick.Fighter.DefinitionPath == character).Select(pick => pick.Palette).ToHashSet();
                if (!used.Contains(color)) return color;
                var available = asset.AvailablePalettes;
                foreach (int alternate in available.Where(palette => palette > color).Concat(available.Where(palette => palette < color)))
                    if (!used.Contains(alternate)) return alternate;
                return color;
            }
            var other = owner.sides[Number == 1 ? 1 : 0].Picked;
            if (other is null || candidate!.DefinitionPath != other.Fighter.DefinitionPath || color != other.Palette)
                return color;
            int maximum = Integer(owner.startup.Configuration.GetValue("Config", "PaletteMax"), 12);
            int requested = color < maximum ? color + 1 : 1;
            // The original advances the numbered slot, then validates against the character's sparse palettes.
            foreach (int available in asset.AvailablePalettes)
                if (available >= requested) return available;
            return asset.AvailablePalettes[0];
        }

        private InputBits Key(string name, InputBits fallback) =>
            owner.Binding(SelectSection, Prefix + "palmenu." + name + ".key", fallback);

        private bool Press(InputEvent input, InputBits mask) => owner.devices.MatchesPress(owner.Controller(this), input, mask);
    }
}
