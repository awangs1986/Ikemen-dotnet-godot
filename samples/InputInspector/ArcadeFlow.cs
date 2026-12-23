using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Owns the sample game's single-player selection, campaign and between-match screens.</summary>
internal sealed partial class ArcadeFlow : IDisposable
{
    internal enum Mode { Arcade, TeamArcade, TimeAttack, TeamCoop }
    private enum Page { Selection, Intro, Versus, Battle, Continue, Result, Ending, Ranking, Credits }
    private enum RosterExit { Cancel, Confirm }
    private enum VersusExit { None, Battle, Selection }

    private const string SelectSection = "Select Info";
    private const string VersusSection = "VS Screen";
    private static readonly InputBits[] PaletteButtons = [InputBits.A, InputBits.B, InputBits.C, InputBits.X, InputBits.Y, InputBits.Z];
    private const InputBits PaletteConfirmButtons = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z;
    private readonly DesktopStartupPlan startup;
    private readonly DesktopGameplayOptions gameplayOptions;
    private readonly Mode mode;
    private readonly GodotInputSource devices;
    private int playerSlot;
    private readonly int seed, repeatDelay, repeatRate;
    private readonly Func<string?, VBoxContainer> openPanel;
    private readonly Func<string?, Control> openSurface;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly ScreenpackAssets screenpackAssets;
    private readonly Action<ScreenpackSoundCue> playThemeCue;
    private readonly Action<ScreenpackSoundCue>? restartThemeCue;
    private readonly GodotDesktopMusic music;
    private readonly Action close, closeRoster;
    private readonly Action<ArcadeEncounter, int, int, int, QuickVersusMatch?> launch;
    private readonly Func<ArcadeEncounter, int, int, Func<CancellationToken, QuickVersusMatch>>? prepareMatch;
    private VersusMatchLoading? matchLoading;
    private GodotScreenpackVersusLoading? loadingArtwork;
    private readonly Action<Action<int>>? synchronizeAfterBattle;
    private readonly ArcadeCampaignDefinition definition;
    private readonly SelectRosterCharacter?[] cells;
    private readonly SelectRosterCharacter[] randomChoices;
    private readonly IReadOnlyList<SelectRosterCharacter> rosterCharacters;
    private readonly IReadOnlySet<int> groupedSlots;
    private readonly ScreenpackSelectLayout selectionLayout;
    private readonly ScreenpackVersusLayout versusLayout;
    private readonly ScreenpackContinue continueLayout;
    private readonly InputBits continueMove, continueDone, continueSkip;
    private VersusBattle? settledBattle;
    private ContinuePlayback? continuePlayback;
    private GodotScreenpackContinue? continueView;
    private ContinueInput continueInput;
    private readonly ScreenpackTitleFades versusFades;
    private readonly ScreenpackFadeStyle rosterExitStyle;
    private (ScreenpackColorFade Clock, ColorRect Cover, GodotScreenpackFade? Animation, RosterExit Kind, Action Finish)? rosterExit;
    private (SelectRosterCharacter Fighter, int Palette)? confirmedRosterChoice;
    private int rosterPortraitTicks;
    private long? rosterSkipTick;
    private readonly InputBits versusDone, versusSkip, versusCancel;
    private readonly Dictionary<string, int> stageNumbers;
    private GodotScreenpackStoryboard? intro;
    private StoryboardCommand introCommand;
    private InputBits introSkip, introCancel;
    private bool introCanCancel;
    private GodotScreenpackVersus? versus;
    private VersusTeamOrder? versusOrder;
    private int versusOrderElapsed;
    private ScreenpackColorFade? versusFade;
    private ColorRect? versusFadeCover;
    private ScreenpackFadeStyle versusFadeStyle;
    private VersusExit versusExit, requestedVersusExit;
    private bool versusCancelOnRefresh;
    internal bool EnteredVersusOnNaturalIntroRefresh { get; private set; }
    internal bool InterruptedIntroOnRefresh { get; private set; }
    private readonly Dictionary<string, SelectPortraits> portraits = new(StringComparer.Ordinal);
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly Dictionary<(string Character, int Group, int Sprite), Texture2D?> textures = new();
    private readonly Dictionary<RosterPosition, Button> buttons = new();
    private readonly RosterGrid grid;
    private readonly RosterCursor cursor;
    private readonly RosterSlotSelection slots;
    private readonly RosterSlotSelection.Controller slotInput;
    private readonly (InputBits Mask, RosterDirections Move)[] directions;
    private readonly InputBits selectionCancel, selectionDone, paletteNext, palettePrevious;
    private readonly (InputBits Mask, RosterPaletteCommands Command)[] paletteBindings;
    private readonly List<(SelectRosterCharacter Fighter, int Palette)> teamPicks = new();
    private readonly HashSet<int> reservedCharacters = new();
    private readonly bool allowTeamDuplicates;
    private ArcadeTeamMenu? teamMenu;
    private LocalVersusFlow? cooperativeSelection;
    private bool PlaysAsTeam => mode is Mode.TeamArcade or Mode.TeamCoop or Mode.TimeAttack;
    private string TeamMenuMode => IsTimeAttack ? "timeattack" : "arcade";
    private bool OnlineCoop => synchronizeAfterBattle is not null;
    private bool OrderSelectionEnabled => versusLayout.OrderSelection && mode != Mode.TeamCoop;
    private TeamMode playerFormat, opponentFormat;
    private bool playerFormatConfirmed;
    private int teamSize = 1, opponentSize = 1;
    private Control? selectSurface;
    private readonly int[] held = new int[4];
    private readonly Random selectionRandom;
    private readonly RosterCharacterPreview characterPreview;
    private readonly SynchronizedVersusSelection? arcadeSelection;
    private readonly SynchronizedVersusSelection? cooperativeRandom;
    internal bool UsesLocalArcadeSelection => arcadeSelection is not null;
    internal SelectRoster? ActiveSelectionRoster => page == Page.Selection && !OnlineCoop ? roster : null;
    internal bool UsesLocalSingleArcade => UsesLocalArcadeSelection && mode == Mode.Arcade;
    internal string? LocalSelectionMode => OnlineCoop || page != Page.Selection ? null :
        mode == Mode.TeamCoop ? "teamcoop" : TeamMenuMode;

    internal void CancelOnOpeningRefresh()
    {
        if (OnlineCoop || page != Page.Selection || campaign is not null) return;
        if (cooperativeSelection is { } selection) selection.CancelOnOpeningRefresh();
        else if (teamMenu is { } team) team.CancelOnOpeningRefresh();
        else if (UsesLocalSingleArcade && fixedSingleTeamPending)
        {
            // The incoming sample belongs to the fixed Single team step. The
            // next roster iteration consumes it before polling another press.
            fixedSingleTeamPending = false;
            previousRosterPress = previousRosterPress with { MenuCancel = true };
        }
    }

    internal void FinishExpiredTeamCancel()
    {
        if (OnlineCoop) return;
        if (cooperativeSelection is { } selection) selection.FinishExpiredTitleSelectionCancel();
        else teamMenu?.FinishExpiredCancel();
    }
    private bool usesFixedLocalTeamRosterRefresh;
    private bool BuffersLocalRosterRefresh => UsesLocalSingleArcade || usesFixedLocalTeamRosterRefresh;
    // A stock fixed-size Arcade setup already knows the opposing format.
    // Its last selected portrait still finishes (or is skipped) before the exit fade.
    private bool UsesFinalTeamRosterTransition => usesFixedLocalTeamRosterRefresh &&
        teamPicks.Count + 1 == teamSize && (campaign is not null ||
            !NeedsTeamChoice(ScreenpackTeamMenu.Load(startup, TeamMenuMode, 2, enemy: true), allowFixedTeam: true));

    private bool UsesRosterPortraitTransition => mode == Mode.Arcade || UsesFinalTeamRosterTransition;
    internal bool IsInBattleOverlay => page is Page.Result or Page.Continue;
    internal bool IsPreparingNextTimeAttackFight => IsTimeAttack && page == Page.Versus;
    private bool fixedSingleTeamPending, rosterEntered, pendingRosterCancel;
    private InputBits previousRosterHeld;
    private RosterRefreshPress currentRosterPress, previousRosterPress;

    private readonly record struct RosterRefreshPress(bool Escape, bool MenuCancel, bool PortraitCancel,
        bool PortraitDone, InputBits Buttons, RosterPaletteCommands Palette)
    {
        public RosterRefreshPress Merge(RosterRefreshPress other) =>
            new(Escape || other.Escape, MenuCancel || other.MenuCancel, PortraitCancel || other.PortraitCancel,
                PortraitDone || other.PortraitDone, Buttons | other.Buttons, Palette | other.Palette);
    }
    private Page page;
    internal string AcceptanceStage => page switch
    {
        Page.Selection => "select",
        Page.Battle => "battle",
        Page.Result => "results",
        Page.Continue => "continue",
        _ => page.ToString().ToLowerInvariant()
    };
    private ArcadeCampaign? campaign;
    // default.lua marks the end of a campaign with matchNo=-1 before returning to the title.
    internal int MatchNumber => campaign is null or { State: ArcadeCampaignState.Opening }
        ? 1 : campaign.Current?.Number ?? -1;
    private GodotScreenpackSelectView? themedSelection;
    private TextureRect? preview;
    private Label? selectedName;
    private (SelectRosterCharacter Candidate, RosterPaletteSelection State)? paletteSelection;
    private InputBits pendingPaletteButtons;
    private RosterPaletteCommands pendingPaletteCommands;
    private int selectedPalette = 1, versusTicks, attempt, paletteNextHeld, palettePreviousHeld;
    private int selectionSeed;
    private long inputTick;

    internal ArcadeFlow(DesktopStartupPlan startup, GodotInputSource devices, int playerSlot, int seed,
        Func<string?, VBoxContainer> openPanel, Func<string?, Control> openSurface, ScreenpackAssets screenpackAssets,
        Action<ScreenpackSoundCue> playThemeCue, GodotDesktopMusic music, Action close,
        Action<ArcadeEncounter, int, int, int, QuickVersusMatch?> launch, Mode mode,
        Action<Action<int>>? synchronizeAfterBattle = null,
        Func<ArcadeEncounter, int, int, Func<CancellationToken, QuickVersusMatch>>? prepareMatch = null,
        RosterCharacterPreview? localCharacterPreview = null, Action<ScreenpackSoundCue>? restartThemeCue = null,
        Action? closeRoster = null, ScreenpackSelectionAssets? selectionAssets = null,
        SynchronizedVersusSelection? localArcadeSelection = null, SynchronizedVersusSelection? cooperativeRandom = null)
    {
        this.startup = startup;
        this.selectionAssets = selectionAssets;
        gameplayOptions = new(startup);
        allowTeamDuplicates = mode is not (Mode.TeamArcade or Mode.TimeAttack) || gameplayOptions.AllowsTeamDuplicates;
        this.devices = devices;
        this.playerSlot = playerSlot;
        this.seed = seed;
        this.openPanel = openPanel;
        this.openSurface = openSurface;
        this.screenpackAssets = screenpackAssets;
        motifSprites = new(screenpackAssets);
        this.playThemeCue = playThemeCue;
        this.restartThemeCue = restartThemeCue;
        this.music = music;
        this.close = close;
        this.closeRoster = closeRoster ?? close;
        this.launch = launch;
        this.prepareMatch = gameplayOptions.LoadDuringVersus ? prepareMatch : null;
        this.mode = mode;
        this.synchronizeAfterBattle = synchronizeAfterBattle;
        if (OnlineCoop) this.cooperativeRandom = cooperativeRandom ?? throw new ArgumentNullException(nameof(cooperativeRandom));
        selectionSeed = seed;
        selectionRandom = new(seed);
        if (mode is Mode.Arcade or Mode.TeamArcade or Mode.TimeAttack or Mode.TeamCoop && !OnlineCoop)
        {
            arcadeSelection = localArcadeSelection ?? new();
            if (localArcadeSelection is null) arcadeSelection.Reseed(seed);
        }
        characterPreview = arcadeSelection?.CharacterPreview(1) ?? localCharacterPreview ?? new(seed);
        repeatDelay = Math.Max(0, ConfigInt("Input", "UiRepeatDelay", 30));
        repeatRate = Math.Max(1, ConfigInt("Input", "UiRepeatRate", 4));
        directions =
        [
            (Binding("cell.up.key", InputBits.Up), RosterDirections.Up),
            (Binding("cell.down.key", InputBits.Down), RosterDirections.Down),
            (Binding("cell.left.key", InputBits.Left), RosterDirections.Left),
            (Binding("cell.right.key", InputBits.Right), RosterDirections.Right)
        ];
        selectionCancel = Binding("cancel.key", InputBits.M);
        selectionDone = Binding("done.key", PaletteConfirmButtons | InputBits.S);
        paletteNext = Binding("p1.palmenu.next.key", InputBits.Up | InputBits.Right);
        palettePrevious = Binding("p1.palmenu.previous.key", InputBits.Down | InputBits.Left);
        paletteBindings =
        [
            (paletteNext, RosterPaletteCommands.Next),
            (palettePrevious, RosterPaletteCommands.Previous),
            (Binding("p1.palmenu.done.key", PaletteConfirmButtons), RosterPaletteCommands.Confirm),
            (Binding("p1.palmenu.cancel.key", InputBits.M), RosterPaletteCommands.Cancel),
            (Binding("p1.palmenu.random.key", InputBits.S), RosterPaletteCommands.ChooseRandom)
        ];

        continueLayout = ScreenpackContinue.Load(startup);
        continueMove = ScreenpackMenuKeys.ParseMask(continueLayout.MoveKeys);
        continueDone = ScreenpackMenuKeys.ParseMask(continueLayout.DoneKeys);
        continueSkip = ScreenpackMenuKeys.ParseMask(continueLayout.SkipKeys);
        versusLayout = ScreenpackVersusLayout.Load(startup);
        versusFades = ScreenpackTitleFades.Load(startup, VersusSection);
        rosterExitStyle = ScreenpackTitleFades.Load(startup, SelectSection).Leave;
        versusDone = VersusBinding("done.key", PaletteConfirmButtons | InputBits.S);
        versusSkip = VersusBinding("skip.key", InputBits.S);
        versusCancel = VersusBinding("cancel.key", InputBits.M);

        var selection = new SelectionRoster(startup, shared: arcadeSelection, seed: seed);
        slots = selection.Slots;
        slotInput = slots.CreateController();
        roster = selection.Content;
        definition = OnlineCoop ? ArcadeCampaignDefinition.ForNetplayCoop(roster, startup.Configuration, PaletteSource)
            : mode == Mode.TimeAttack ? ArcadeCampaignDefinition.ForTimeAttack(roster, startup.Configuration, PaletteSource)
            : new ArcadeCampaignDefinition(roster, startup.Configuration, PaletteSource);
        rosterCharacters = selection.Content.Characters;
        stageNumbers = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < selection.Content.Stages.Count; i++)
            stageNumbers.TryAdd(selection.Content.Stages[i].DefinitionPath, i + 1);
        groupedSlots = selection.GroupedSlots;
        randomChoices = selection.RandomChoices;
        selectionLayout = selection.Layout;
        cells = selection.Cells;
        grid = selection.Grid;
        cursor = grid.CreateCursor(grid.Settings.Player1Start, allowTeamDuplicates, reservedCharacters);
    }

    internal void Open()
    {
        if (mode == Mode.TeamCoop)
        {
            var stream = cooperativeRandom ?? arcadeSelection;
            if (stream is not null)
            {
                music.PlayMotif("select", stream, clearWhenUndefined: true);
                selectionSeed = stream.RandomState;
            }
            cooperativeSelection = new(startup, devices, selectionLayout, motifSprites, openSurface, playThemeCue,
                close, launch: null, selectionSeed, OnlineCoop ? LocalVersusFlow.Mode.NetplayTeamCoop : LocalVersusFlow.Mode.TeamCoop,
                launchCampaign: StartCooperative, synchronizedVersus: stream,
                previousCooperativeTeam: playerFormatConfirmed ? (playerFormat, teamSize) : null,
                selectionAssets: selectionAssets);
            if (stream is null) music.PlayMotif("select", clearWhenUndefined: true);
            return;
        }
        PlaySelectionMusic();
        if (mode == Mode.Arcade)
        {
            ShowSelection();
            return;
        }

        var team = ScreenpackTeamMenu.Load(startup, TeamMenuMode, 1);
        usesFixedLocalTeamRosterRefresh = UsesLocalArcadeSelection && mode == Mode.TeamArcade &&
            team.Modes is [var onlyMode] && onlyMode.Minimum == onlyMode.Maximum;
        if (!NeedsTeamChoice(team, allowFixedTeam: mode == Mode.TeamArcade))
        {
            if (PlaysAsTeam && team.Modes is [var only])
                SetPlayerTeam(Enum.Parse<TeamMode>(only.Id, ignoreCase: true), only.Minimum);
            ShowSelection();
            return;
        }

        ResetSelection();
        var surface = openSurface("selectbg");
        if (selectionLayout.IsDeclared)
        {
            DrawThemedSelection(surface);
            themedSelection!.SetPlayerVisible(false);
        }
        teamMenu = new(surface, startup, devices, playerSlot, team, motifSprites, playThemeCue, OpenTeamRoster, close,
            previous: playerFormatConfirmed ? (playerFormat, teamSize) : null,
            cancelDuringEntry: UsesLocalArcadeSelection && campaign is null);
    }

    private void StartCooperative(LocalVersusFlow.CampaignSelection selection)
    {
        cooperativeSelection = null;
        // Continue with the stream *after* both controllers' preview draws.
        // The next synchronize marker still reseeds the combat phase separately.
        if (cooperativeRandom is not null) selectionSeed = cooperativeRandom.RandomState;
        SetPlayerTeam(selection.Format, selection.Members.Count);
        (opponentFormat, opponentSize) = (selection.OpponentFormat, selection.OpponentSize);
        teamPicks.Clear();
        teamPicks.AddRange(selection.Members.Select(member => (member.Fighter, member.Palette)));
        var lead = teamPicks[0];
        CommitCampaignFighter(lead.Fighter, lead.Palette);
    }

    private void OpenTeamRoster(TeamMode format, int size)
    {
        SetPlayerTeam(format, size);
        teamMenu = null;
        if (themedSelection is null)
        {
            ShowSelection();
            return;
        }
        themedSelection.SetPlayerVisible(true);
        page = Page.Selection;
    }

    private void SetPlayerTeam(TeamMode format, int size)
    {
        (playerFormat, teamSize) = (format, size);
        themedSelection?.SetPortraitTeamSize(teamSize);
        playerFormatConfirmed = true;
    }

    private void PlaySelectionMusic()
    {
        if (!OnlineCoop) music.PlayMotif("select", characterPreview, clearWhenUndefined: true);
    }

    private void ReopenSelection()
    {
        if (PlaysAsTeam) Open();
        else
        {
            PlaySelectionMusic();
            ShowSelection();
        }
    }

    internal int ChallengerLeadController => playerSlot;
    internal bool ReselectingAfterChallenger => page == Page.Selection &&
        campaign is { State: ArcadeCampaignState.Challenger };

    internal bool CanOpenChallenger => mode == Mode.Arcade && page == Page.Battle &&
        campaign is { CanSuspendForChallenger: true } && playerSlot is 1 or 2;

    internal bool CanOpenTeamChallenger(TeamMode format) => mode == Mode.TeamArcade && page == Page.Battle &&
        campaign?.CanSuspendTeamForChallenger(format) == true && playerSlot is 1 or 2;

    internal void SuspendForChallenger(int guest, TeamMode? teamFormat)
    {
        if (teamFormat is { } team) campaign!.SuspendForTeamChallenger(playerSlot, guest, team);
        else campaign!.SuspendForChallenger(playerSlot, guest);
    }

    internal void AbandonChallengerForLocalSelection()
    {
        campaign!.AbandonChallenger();
        Dispose();
    }

    internal void TransferChallengerStageHistory(SynchronizedVersusSelection selection, bool returning) =>
        campaign!.TransferChallengerStageHistory(selection, returning);


    internal bool FinishChallenger(int winner, RosterPosition cursorPosition, TeamMode winnerFormat, int winnerSize)
    {
        if (campaign!.CompleteChallengerBout(winner) is not { } controller) return false;
        playerSlot = controller;
        if (PlaysAsTeam) SetPlayerTeam(winnerFormat, winnerSize);
        cursor.TryFocus(cursorPosition);
        ReopenSelection();
        return true;
    }

    private void ShowSelection()
    {
        ResetSelection();
        if (selectionLayout.IsDeclared)
            DrawThemedSelection(openSurface("selectbg"));
        else
            ShowDefaultSelection();
    }

    private void ResetSelection()
    {
        page = Page.Selection;
        characterPreview.Reset();
        slots.Reset();
        slotInput.Reset();
        fixedSingleTeamPending = UsesLocalSingleArcade;
        rosterEntered = pendingRosterCancel = false;
        previousRosterHeld = InputBits.None;
        currentRosterPress = previousRosterPress = default;
        confirmedRosterChoice = null;
        rosterPortraitTicks = 0;
        rosterSkipTick = null;
        paletteSelection = null;
        pendingPaletteButtons = InputBits.None;
        pendingPaletteCommands = RosterPaletteCommands.None;
        paletteNextHeld = palettePreviousHeld = 0;
        Array.Clear(held);
        buttons.Clear();
        teamPicks.Clear();
        reservedCharacters.Clear();
        themedSelection = null;
        selectSurface = null;
    }

    private void DrawThemedSelection(Control surface)
    {
        selectSurface = surface;
        themedSelection = new(surface, startup, selectionLayout, grid,
            cursor, cells, groupedSlots, Asset, ConfirmAt, SelectionTitle, motifSprites, side: 1,
            selectionAssets: selectionAssets);
        themedSelection.SetPortraitTeamSize(teamSize);
    }

    private string SelectionTitle => mode switch
    {
        Mode.TeamArcade => selectionLayout.TeamArcadeTitleText,
        Mode.TimeAttack => selectionLayout.TimeAttackTitleText,
        _ => selectionLayout.ArcadeTitleText,
    };

    private void ShowDefaultSelection()
    {
        var panel = openPanel("selectbg");
        panel.AddChild(Heading(mode == Mode.Arcade ? Motif(SelectSection, "title.arcade.text", "Choose a fighter") : SelectionTitle));
        var scroll = new ScrollContainer
        {
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, 105)
        };
        panel.AddChild(scroll);
        var layout = new GridContainer { Columns = grid.Settings.Columns };
        scroll.AddChild(layout);
        for (int row = 0; row < grid.Settings.Rows; row++)
        for (int column = 0; column < grid.Settings.Columns; column++)
        {
            var position = new RosterPosition(row, column);
            var cell = grid[position];
            if (!grid.ShowsCellBackground(position))
            {
                layout.AddChild(new Control());
                continue;
            }
            var choice = cells[row * grid.Settings.Columns + column];
            var button = new Button
            {
                Text = cell.IsRandom ? "Random" : cell.IsEmpty ? "" : choice?.DisplayName ?? "",
                Icon = choice?.DefinitionPath is { } source ? Portrait(source, "portrait.spr", 0) : null,
                ExpandIcon = true,
                ClipText = true,
                Disabled = !cursor.CanFocus(position),
                CustomMinimumSize = new Vector2(Math.Clamp(255f / grid.Settings.Columns, 24, 115), 25)
            };
            buttons.Add(position, button);
            layout.AddChild(button);
            button.Pressed += () => ConfirmAt(position);
        }
        preview = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            CustomMinimumSize = new Vector2(64, 37)
        };
        panel.AddChild(preview);
        selectedName = Heading("");
        panel.AddChild(selectedName);
        RefreshSelection();
    }

    internal void Tick(int? sessionClock = null)
    {
        EnteredVersusOnNaturalIntroRefresh = false;
        InterruptedIntroOnRefresh = false;
        if (cooperativeSelection is { } selection)
        {
            selection.Advance();
            return;
        }
        if (AdvancePostMatchScreens(sessionClock: sessionClock)) return;
        if (teamMenu is { } team)
        {
            themedSelection?.Advance();
            team.Advance();
            return;
        }
        if (page == Page.Continue)
        {
            AdvanceContinue(sessionClock: sessionClock);
            return;
        }
        if (page == Page.Intro)
        {
            AdvanceIntro();
            return;
        }
        if (page == Page.Versus)
        {
            AdvanceVersus();
            CommitVersusCancelInput();
            return;
        }
        if (page != Page.Selection) return;

        long tick = inputTick++;
        var frame = devices.SampleMenu(tick);
        var pressed = playerSlot == 1 ? frame.Player1 : frame.Player2;
        if (BuffersLocalRosterRefresh)
        {
            // start.f_selectMenu runs before refresh polls its next menu input.
            // Consume the whole previous sample together, including direction and confirm.
            (pressed, previousRosterHeld) = (previousRosterHeld, pressed);
            var ready = previousRosterPress;
            previousRosterPress = currentRosterPress;
            currentRosterPress = default;
            // f_teamMenu sets up the fixed Single team on the opening refresh.
            // Keep that sample for the first f_selectMenu iteration.
            if (fixedSingleTeamPending)
            {
                fixedSingleTeamPending = false;
                themedSelection?.Advance();
                return;
            }
            if (rosterExit is null && ApplyRosterRefreshPress(ready, tick)) return;
        }
        if (rosterExit is not null)
        {
            StepLeavingRoster(pressed);
            return;
        }
        if (rosterPortraitTicks > 0) rosterPortraitTicks--;
        if (confirmedRosterChoice is { } confirmed)
        {
            themedSelection?.Advance();
            if (pendingRosterCancel) CancelSelection(fadeRoster: true);
            else if (rosterPortraitTicks == 0 || rosterSkipTick is { } skip && tick >= skip)
                LeaveConfirmedRoster(confirmed.Fighter, confirmed.Palette);
            return;
        }
        if (paletteSelection is { } active)
        {
            if (active.State.Phase == RosterPalettePhase.Cancelled)
            {
                paletteSelection = null;
                themedSelection?.SetPaletteState(null, null);
            }
            else
            {
                slotInput.Step(pressed, cursor.Position, allowChange: false);
                AdvancePalette(active.Candidate, active.State, pressed);
                return;
            }
        }

        bool directSelection = AdvanceRosterCursor(pressed);
        if (directSelection || pendingPaletteButtons != InputBits.None)
        {
            int button = RosterPaletteSelection.ButtonNumber(pendingPaletteButtons, (pressed & InputBits.S) != 0);
            bool canSkipDirectPortrait = (pendingPaletteButtons & selectionDone) != 0;
            pendingPaletteButtons = InputBits.None;
            ConfirmChoice(Math.Max(1, button), canSkipDirectPortrait, directSelection);
        }
        // The original processes the active roster slot before checking the screen's cancel command.
        if (pendingRosterCancel) CancelSelection(fadeRoster: true);
    }

    private bool AdvanceRosterCursor(InputBits pressed)
    {
        RosterDirections move = RosterDirections.None;
        for (int index = 0; index < directions.Length; index++)
        {
            var (mask, movement) = directions[index];
            if (Repeats(pressed, mask, ref held[index]))
                move |= movement;
        }
        if (move != RosterDirections.None && cursor.Step(move))
        {
            PlaySelectionCue("p1.cursor.move.snd", 100, 0);
            RefreshSelection();
        }
        // The first f_selectMenu step moves and creates t_selTemp. Only later
        // steps call f_slotSelected. A press on that first step is not deferred.
        var slot = slotInput.Step(pressed | pendingPaletteButtons, cursor.Position, rosterEntered && rosterExit is null);
        if (UsesLocalSingleArcade && !rosterEntered) pendingPaletteButtons = InputBits.None;
        if (slot.Handled && !slot.Confirm) pendingPaletteButtons = InputBits.None;
        if (slot.SwapCue) PlaySelectionCue("p1.swap.snd", -1, -1);
        if (slot.Changed)
        {
            if (buttons.TryGetValue(cursor.Position, out var changed) && cursor.Cell.CharacterId is int current)
            {
                changed.Text = cells[current]?.DisplayName ?? "";
                changed.Icon = cells[current]?.DefinitionPath is { } path ? Portrait(path, "portrait.spr", 0) : null;
                changed.Disabled = !cursor.CanFocus(cursor.Position);
            }
            RefreshSelection();
        }
        // The first selection tick initializes the portrait slot in the original.
        if (rosterEntered && cursor.Cell.IsRandom) AdvanceCharacterPreview();
        rosterEntered = true;
        themedSelection?.Advance();
        if (themedSelection is null && selectionAssets is not null)
        {
            foreach (var (position, button) in buttons)
                if (button.Icon is null && cells[position.Row * grid.Settings.Columns + position.Column]?.DefinitionPath is { } path)
                    button.Icon = Portrait(path, "portrait.spr", 0);
            var focused = cursor.Cell.IsRandom ? characterPreview.Fighter
                : cursor.Cell.CharacterId is { } index ? cells[index] : null;
            selectionAssets.HighlightCharacter(1, focused?.DefinitionPath);
            if (preview is not null) preview.Texture = focused?.DefinitionPath is { } source ? Portrait(source, "p1.face.spr", 1) : null;
        }
        return slot.Confirm;
    }

    private bool Repeats(InputBits pressed, InputBits mask, ref int heldTicks)
    {
        heldTicks = (pressed & mask) != 0 ? heldTicks + 1 : 0;
        int afterDelay = heldTicks - 1 - repeatDelay;
        return heldTicks == 1 || heldTicks > 1 && afterDelay >= 0 && afterDelay % repeatRate == 0;
    }

    internal bool HandlePress(InputEvent input)
    {
        if (rosterExit is not null) return true;
        if (BuffersLocalRosterRefresh && page == Page.Selection && teamMenu is null)
            return BufferRosterRefreshPress(input);
        if (confirmedRosterChoice is not null)
        {
            if (input is InputEventKey { Keycode: Key.Escape, Echo: false } ||
                MatchesCampaignPress(input, selectionCancel, initiatingController: true))
                pendingRosterCancel = true;
            else if (MatchesCampaignPress(input, selectionDone, initiatingController: true))
                // The original refresh collects the command for the next selection step.
                rosterSkipTick ??= inputTick + 1;
            return true;
        }
        if (cooperativeSelection is { } selection) return selection.HandlePress(input);
        if (HandlePostMatchPress(input)) return true;
        if (page == Page.Battle) return false;
        if (page == Page.Continue)
        {
            if (MatchesCampaignPress(input, continueMove, initiatingController: true)) continueInput |= ContinueInput.Move;
            if (MatchesCampaignPress(input, continueDone, initiatingController: true)) continueInput |= ContinueInput.Done;
            if (MatchesCampaignPress(input, continueSkip, initiatingController: true)) continueInput |= ContinueInput.Skip;
            return true;
        }
        if (page == Page.Intro)
        {
            // The terminal storyboard step does not refresh. The new VS screen polls this binding instead.
            if (UsesLocalSingleArcade && introCommand == StoryboardCommand.None &&
                intro!.FinishesOnNextAdvance && MatchesCampaignPress(input, versusCancel))
            {
                versusCancelOnRefresh = true;
                return true;
            }
            if (introCanCancel && (input is InputEventKey { Keycode: Key.Escape, Echo: false } ||
                MatchesCampaignPress(input, introCancel)))
                introCommand = StoryboardCommand.Cancel;
            else if (introCommand == StoryboardCommand.None && MatchesCampaignPress(input, introSkip))
                introCommand = StoryboardCommand.SkipScene;
            return true;
        }
        if (page == Page.Versus)
        {
            if (input is InputEventKey { Keycode: Key.Escape, Echo: false })
                requestedVersusExit = VersusExit.Selection;
            else if (MatchesCampaignPress(input, versusCancel))
            {
                // Local Arcade polls the cancel binding in refresh, after the current VS iteration.
                if (UsesLocalSingleArcade && versus is not null) versusCancelOnRefresh = true;
                else requestedVersusExit = VersusExit.Selection;
            }
            else if (versus is null) return true;
            else if (requestedVersusExit == VersusExit.None)
            {
                if (devices.MatchesPress(mode == Mode.TeamCoop ? 1 : playerSlot, input, versusSkip))
                {
                    if (versusOrder is { } remaining)
                    {
                        remaining.Finish();
                        PlayOrderCue();
                        FinishVersusOrder();
                    }
                    requestedVersusExit = VersusExit.Battle;
                }
                else if (versusOrder is { } order)
                {
                    if (order.Accept(key => devices.MatchesPress(playerSlot, input, key)))
                    {
                        PlayOrderCue();
                        if (order.Complete) FinishVersusOrder();
                        else PresentVersusOrder(versusTicks < 0 ? null : versusOrderElapsed);
                    }
                }
                else if (MatchesCampaignPress(input, versusDone))
                    requestedVersusExit = VersusExit.Battle;
            }
            return true;
        }
        if (teamMenu is { } team) return team.HandlePress(input);
        bool choiceActive = paletteSelection is { State.Phase: not RosterPalettePhase.Cancelled };
        bool paletteOpen = selectionLayout.PaletteMenu.Mode > 0 && choiceActive;
        bool cancel = !input.IsEcho() && (input is InputEventKey { Keycode: Key.Escape } ||
            !paletteOpen && (input.IsActionPressed("ui_cancel") || devices.MatchesPress(playerSlot, input, selectionCancel)));
        if (cancel && choiceActive)
        {
            CancelSelection(fadeRoster: false);
            return true;
        }
        if (page != Page.Selection) return false;
        pendingRosterCancel |= cancel;
        bool commandPressed = cancel;
        if (paletteOpen)
        {
            foreach (var (mask, command) in paletteBindings)
            {
                if (!devices.MatchesPress(playerSlot, input, mask)) continue;
                pendingPaletteCommands |= command;
                commandPressed = true;
            }
        }
        else
        {
            foreach (var button in PaletteButtons)
            {
                if (!devices.MatchesPress(playerSlot, input, button)) continue;
                pendingPaletteButtons |= button;
                commandPressed = true;
            }
        }
        return commandPressed || input.IsActionPressed("ui_accept", allowEcho: true) || input.IsActionPressed("ui_up", allowEcho: true)
            || input.IsActionPressed("ui_down", allowEcho: true) || input.IsActionPressed("ui_left", allowEcho: true)
            || input.IsActionPressed("ui_right", allowEcho: true);
    }

    private bool BufferRosterRefreshPress(InputEvent input)
    {
        bool navigation = input.IsActionPressed("ui_accept", allowEcho: true) ||
            input.IsActionPressed("ui_up", allowEcho: true) || input.IsActionPressed("ui_down", allowEcho: true) ||
            input.IsActionPressed("ui_left", allowEcho: true) || input.IsActionPressed("ui_right", allowEcho: true);
        if (input.IsEcho()) return confirmedRosterChoice is not null || navigation;
        bool escape = input is InputEventKey { Keycode: Key.Escape };
        bool portraitCancel = MatchesCampaignPress(input, selectionCancel, initiatingController: true);
        bool portraitDone = MatchesCampaignPress(input, selectionDone, initiatingController: true);
        bool menuCancel = input.IsActionPressed("ui_cancel") || devices.MatchesPress(playerSlot, input, selectionCancel);
        InputBits buttons = InputBits.None;
        foreach (var button in PaletteButtons)
            if (devices.MatchesPress(playerSlot, input, button)) buttons |= button;
        RosterPaletteCommands palette = RosterPaletteCommands.None;
        foreach (var (mask, command) in paletteBindings)
            if (devices.MatchesPress(playerSlot, input, mask)) palette |= command;
        currentRosterPress = currentRosterPress.Merge(new(escape, menuCancel, portraitCancel, portraitDone, buttons, palette));
        return confirmedRosterChoice is not null || escape || menuCancel || buttons != InputBits.None ||
            palette != RosterPaletteCommands.None || navigation;
    }

    private bool ApplyRosterRefreshPress(RosterRefreshPress press, long tick)
    {
        if (confirmedRosterChoice is not null)
        {
            if (press.Escape || press.PortraitCancel) pendingRosterCancel = true;
            else if (press.PortraitDone) rosterSkipTick ??= tick;
            return false;
        }
        bool choiceActive = paletteSelection is { State.Phase: not RosterPalettePhase.Cancelled };
        bool paletteOpen = selectionLayout.PaletteMenu.Mode > 0 && choiceActive;
        bool cancel = press.Escape || !paletteOpen && press.MenuCancel;
        if (cancel && choiceActive)
        {
            CancelSelection(fadeRoster: false);
            return true;
        }
        pendingRosterCancel |= cancel;
        if (paletteOpen) pendingPaletteCommands |= press.Palette;
        else pendingPaletteButtons |= press.Buttons;
        return false;
    }

    private void CancelSelection(bool fadeRoster)
    {
        pendingRosterCancel = false;
        PlaySelectionCue("cancel.snd", 100, 2);
        if (!fadeRoster || mode != Mode.Arcade || OnlineCoop)
        {
            closeRoster();
            return;
        }
        BeginRosterExit(RosterExit.Cancel, closeRoster);
    }

    // The final selection step consumes the previous refresh's sample. On cancel
    // it returns to the title loop before refresh polls any new buttons.
    internal bool TryFinishExpiredRosterCancel()
    {
        if (!UsesLocalSingleArcade || page != Page.Selection || rosterExit is not { } exit ||
            exit.Kind != RosterExit.Cancel || exit.Clock.IsFading) return false;
        StepLeavingRoster(previousRosterHeld);
        return true;
    }

    private void StepLeavingRoster(InputBits pressed)
    {
        if (paletteSelection is null && confirmedRosterChoice is null) AdvanceRosterCursor(pressed);
        else themedSelection?.Advance();
        AdvanceRosterExit();
    }

    private void BeginRosterExit(RosterExit kind, Action finish)
    {
        if (selectSurface is not { } surface)
        {
            finish();
            return;
        }
        var cover = new ColorRect
        {
            Name = "ArcadeRosterExitFade",
            ZIndex = 4096,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        surface.AddChild(cover);
        cover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        GodotScreenpackFade? animation = rosterExitStyle.Animation >= 0
            ? new(cover, 0, motifSprites, selectionLayout.LocalSize) : null;
        var clock = new ScreenpackColorFade(rosterExitStyle, entering: false,
            animation?.AnimationLength(rosterExitStyle.Animation) ?? 0);
        rosterExit = (clock, cover, animation, kind, finish);
        AdvanceRosterExit();
    }

    private void AdvanceRosterExit()
    {
        var (clock, cover, animation, _, finish) = rosterExit!.Value;
        // start.lua checks fadeActive after the roster tick. refresh then draws and advances the fade.
        if (!clock.IsFading)
        {
            ClearRosterExit();
            finish();
            return;
        }
        if (clock.IsFirstFrame) PlaySelectionCue("fadeout.snd", -1, 0);
        var style = rosterExitStyle;
        cover.Color = Color.Color8(style.Red, style.Green, style.Blue, clock.Alpha);
        animation?.Present(style, 0, clock.AnimationTick, cover.Size);
        clock.Advance();
    }

    private void ClearRosterExit()
    {
        if (rosterExit is not { } exit) return;
        exit.Cover.Hide();
        exit.Cover.QueueFree();
        rosterExit = null;
    }

    private bool MatchesCampaignPress(InputEvent input, InputBits keys, bool initiatingController = false)
    {
        if (mode == Mode.TeamCoop) return devices.MatchesAnyPress(input, keys);
        return initiatingController ? devices.MatchesPress(playerSlot, input, keys) : devices.MatchesPress(input, keys);
    }

    internal void Settle(VersusBattle battle)
    {
        if (BeginSettlement(battle) is { } resume) FinishSettledBattle(battle, resume);
    }

    private Action? BeginSettlement(VersusBattle battle)
    {
        var run = campaign ?? throw new InvalidOperationException("Arcade has no active campaign.");
        int winner = battle.WinnerTeam ?? throw new InvalidOperationException("Arcade match ended without a result.");
        bool finalEncounter = run.IsLastEncounter;
        var streaks = battle.WinStreaks;
        var scores = battle.RecordedScores;
        campaignStatistics!.RecordMatch(winner, battle.ElapsedMatchTicks, battle.OpponentRoundsWon, (int)scores.Player1);
        if (OnlineCoop && winner == 1 && !finalEncounter)
            return () =>
            {
                run.RecordSynchronizedWin(streaks, scores, selectionSeed);
                Advance();
            };

        arcadeSelection?.Reseed(battle.RngState);
        run.RecordResult(winner == 1, streaks, scores);
        if (finalEncounter && ShowCampaignResults(battle)) return null;
        if (run.State != ArcadeCampaignState.Continue) return Advance;
        settledBattle = battle;
        ShowContinue();
        return null;
    }

    private void FinishSettledBattle(VersusBattle battle, Action resume)
    {
        // Result and Continue overlays can spend additional draws before returning to the campaign.
        if (ReferenceEquals(settledBattle, battle)) arcadeSelection?.Reseed(battle.RngState);
        battle.ObserveLocalMotifReturn();
        rankingActivity = battle.MotifActivity;
        battle.Dispose();
        settledBattle = null;
        AfterBattle(resume);
    }

    private void RefreshSelection()
    {
        if (themedSelection is { } themed)
        {
            themed.FocusCursor();
            return;
        }
        if (buttons.TryGetValue(cursor.Position, out var button)) button.GrabFocus();
        var choice = cursor.Cell.IsRandom ? characterPreview.Fighter
            : cursor.Cell.CharacterId is { } index ? cells[index] : null;
        selectedName!.Text = cursor.Cell.IsRandom ? "Random" : choice?.DisplayName ?? "";
        preview!.Texture = choice?.DefinitionPath is { } path ? Portrait(path, "p1.face.spr", 1) : null;
    }

    private void ConfirmAt(RosterPosition position)
    {
        if (pendingRosterCancel || rosterExit is not null || confirmedRosterChoice is not null ||
            paletteSelection is not null || !cursor.TryFocus(position)) return;
        if (cursor.Cell.IsRandom && characterPreview.Fighter is null) AdvanceCharacterPreview();
        ConfirmChoice(1);
    }

    private void ConfirmChoice(int paletteButton, bool canSkipDirectPortrait = false, bool directSlot = false)
    {
        if (!cursor.CanConfirmSelection(directSlot)) return;
        var cell = cursor.Cell;
        var choice = cell.IsRandom ? characterPreview.Fighter : cells[cell.CharacterId!.Value];
        if (choice?.DefinitionPath is not { } path) return;
        if (selectionAssets?.CharacterPending(path) == true)
        {
            selectionAssets.PrioritizeCharacter(path);
            PlaySelectionCue("cancel.snd", 100, 2);
            return;
        }
        cursor.TryConfirm(out _, directSlot);
        PlaySelectionCue("p1.cursor.done.snd", 100, 1);
        var assets = Asset(path);
        var palette = selectionLayout.PaletteMenu;
        var selection = arcadeSelection?.OpenPalette(1, choice, selectionLayout.Player1,
            assets.AvailablePalettes, paletteButton, assets.PaletteForButton)
            ?? new RosterPaletteSelection(palette.Mode, assets.AvailablePalettes, paletteButton,
                assets.PaletteForButton, selectionRandom.Next, palette.RandomSwitchTime, palette.RandomApplyPalette,
                selectionLayout.PrimaryPortrait.ApplyPalette || selectionLayout.SecondaryPortrait.ApplyPalette);
        paletteSelection = (choice, selection);
        paletteNextHeld = palettePreviousHeld = 0;
        pendingPaletteCommands = RosterPaletteCommands.None;
        if (UsesRosterPortraitTransition && themedSelection is { } view)
        {
            // Direct selection never enters a palette menu. The native refresh
            // lets this same done command skip the final portrait immediately.
            if (UsesFinalTeamRosterTransition && palette.Mode == 0 && canSkipDirectPortrait)
            {
                rosterSkipTick = inputTick;
                rosterPortraitTicks = 0;
            }
            else rosterPortraitTicks = RosterPortraitWait(view, choice, selection.Phase);
        }
        if (palette.Mode > 0 || mode == Mode.Arcade) themedSelection?.SetPaletteState(selection, choice);
    }

    private void AdvanceCharacterPreview()
    {
        if (!characterPreview.Advance(randomChoices, allowTeamDuplicates ? null : reservedCharacters,
                selectionLayout.RandomCharacterSwitchTime)) return;

        PlaySelectionCue("p1.random.move.snd", 100, 0, restart: selectionLayout.RestartRandomMoveSound);
        if (themedSelection is { } themed) themed.SetRandomCharacterPreview(characterPreview.Fighter);
        else RefreshSelection();
    }

    private void AdvancePalette(SelectRosterCharacter choice, RosterPaletteSelection selection, InputBits pressed)
    {
        var commands = pendingPaletteCommands;
        pendingPaletteCommands = RosterPaletteCommands.None;
        if (Repeats(pressed, paletteNext, ref paletteNextHeld)) commands |= RosterPaletteCommands.Next;
        if (Repeats(pressed, palettePrevious, ref palettePreviousHeld)) commands |= RosterPaletteCommands.Previous;

        var effects = selection.Step(commands);
        if (UsesRosterPortraitTransition && rosterSkipTick is null && selection.Phase == RosterPalettePhase.Confirmed && themedSelection is { } view)
            rosterPortraitTicks = Math.Max(rosterPortraitTicks, RosterPortraitWait(view, choice, selection.Phase));
        if (selectionLayout.PaletteMenu.Mode > 0 || mode == Mode.Arcade)
            themedSelection?.SetPaletteState(selection, choice, effects);
        themedSelection?.Advance();
        if ((effects & RosterPaletteEffects.MoveCue) != 0) PlayPaletteCue("value");
        if ((effects & RosterPaletteEffects.ConfirmCue) != 0) PlayPaletteCue("done");
        if ((effects & RosterPaletteEffects.CancelCue) != 0) PlayPaletteCue("cancel");
        if ((effects & RosterPaletteEffects.RandomCue) != 0) PlayPaletteCue("value");
        if (selection.Phase == RosterPalettePhase.Committed)
            CommitChoice(choice, selection.ConfirmedPalette!.Value);
    }

    private int RosterPortraitWait(GodotScreenpackSelectView view, SelectRosterCharacter choice, RosterPalettePhase phase)
    {
        int duration = view.PortraitTransitionDelay(choice, phase);
        // start.f_selectScreen ticks screenDelay after the step that starts the animation.
        return BuffersLocalRosterRefresh ? Math.Max(0, duration - 1) : duration;
    }

    private void PlayPaletteCue(string name) => PlaySelectionCue($"p1.palmenu.{name}.snd", -1, 0);

    private void PlaySelectionCue(string key, int fallbackGroup, int fallbackNumber, bool restart = false)
    {
        var (group, number) = Pair(Motif(SelectSection, key, ""), fallbackGroup, fallbackNumber);
        var play = (restart ? restartThemeCue : null) ?? playThemeCue;
        play(new(group, number));
    }

    private void PlayOrderCue()
    {
        var (group, number) = Pair(Motif(VersusSection, "p1.value.snd", ""), -1, 0);
        playThemeCue(new(group, number));
    }

    private void CommitChoice(SelectRosterCharacter choice, int palette)
    {
        paletteSelection = null;
        if (cursor.Cell.IsRandom)
        {
            characterPreview.Reset();
            themedSelection?.SetRandomCharacterPreview(null);
        }
        if (UsesRosterPortraitTransition && themedSelection is { } view)
        {
            view.PresentTeamPick(cursor.Position, choice, palette, complete: true);
            confirmedRosterChoice = (choice, palette);
            if (rosterPortraitTicks == 0) LeaveConfirmedRoster(choice, palette);
            return;
        }
        if (PlaysAsTeam)
        {
            CommitTeamFighter(choice, palette);
            return;
        }
        CommitCampaignFighter(choice, palette);
    }

    private void LeaveConfirmedRoster(SelectRosterCharacter fighter, int palette) =>
        BeginRosterExit(RosterExit.Confirm, () =>
        {
            confirmedRosterChoice = null;
            if (UsesFinalTeamRosterTransition) CommitTeamFighter(fighter, palette, portraitAlreadyPresented: true);
            else CommitCampaignFighter(fighter, palette);
        });

    private static bool NeedsTeamChoice(ScreenpackTeamMenu team, bool allowFixedTeam) =>
        team.Modes.Count > 1 || team.Modes is [{ Id: not "single" } only]
            && (!allowFixedTeam || only.Minimum != only.Maximum);

    private void CommitTeamFighter(SelectRosterCharacter choice, int palette, bool portraitAlreadyPresented = false)
    {
        string path = choice.DefinitionPath!;
        var used = teamPicks.Where(pick => pick.Fighter.DefinitionPath == path).Select(pick => pick.Palette).ToHashSet();
        if (used.Contains(palette))
        {
            var art = Asset(path);
            if (usesFixedLocalTeamRosterRefresh && selectionLayout.PaletteMenu.Mode == 0)
                palette = art.ResolveDirectTeamPalette(palette, used);
            else
            {
                var available = art.AvailablePalettes;
                palette = available.Where(color => color > palette).Concat(available.Where(color => color < palette))
                    .FirstOrDefault(color => !used.Contains(color), palette);
            }
        }
        teamPicks.Add((choice, palette));
        reservedCharacters.Add(choice.SourceLine);
        bool complete = teamPicks.Count == teamSize;
        if (!portraitAlreadyPresented) themedSelection?.PresentTeamPick(cursor.Position, choice, palette, complete);
        foreach (var (position, button) in buttons)
            button.Disabled = complete || !cursor.CanFocus(position);
        if (!complete)
        {
            if (cursor.AdvancePastPickedCell()) RefreshSelection();
            return;
        }

        if (campaign is null)
        {
            var team = ScreenpackTeamMenu.Load(startup, TeamMenuMode, 2, enemy: true);
            if (NeedsTeamChoice(team, allowFixedTeam: !IsTimeAttack))
            {
                Control surface = selectSurface ?? openSurface("selectbg");
                teamMenu = new(surface, startup, devices, playerSlot, team, motifSprites, playThemeCue,
                    StartAgainst, close, side: 2, previous: (opponentFormat, opponentSize));
                return;
            }
            if (team.Modes is [var only]) (opponentFormat, opponentSize) =
                (Enum.Parse<TeamMode>(only.Id, ignoreCase: true), only.Minimum);
        }
        CommitCampaignFighter(teamPicks[0].Fighter, teamPicks[0].Palette);

        void StartAgainst(TeamMode format, int size)
        {
            (opponentFormat, opponentSize) = (format, size);
            CommitCampaignFighter(teamPicks[0].Fighter, teamPicks[0].Palette);
        }
    }

    private void CommitCampaignFighter(SelectRosterCharacter fighter, int palette)
    {
        string path = fighter.DefinitionPath!;
        teamMenu = null;
        themedSelection = null;
        selectSurface = null;
        selectedPalette = palette;
        campaignFighter = path;
        if (campaign is null)
        {
            campaignStatistics = new(startup, RankingMode, RankingDefault);
            int credits = gameplayOptions.Get(DesktopGameplayOption.Credits);
            int continues = !continueLayout.Enabled ? 0 : credits == 0 ? -1 : Math.Max(1, credits) - 1;
            campaign = PlaysAsTeam ? StartTeamCampaign(continues)
                : arcadeSelection is { } selection
                    ? definition.StartSelected(fighter, selection, continues, palette, continueLayout.Enabled)
                    : definition.StartSelected(fighter, seed, continues, palette, continueLayout.Enabled);
            bool deferredOpening = campaign.State == ArcadeCampaignState.Opening;
            if (mode != Mode.TimeAttack && (deferredOpening || campaign.Current is not null) &&
                ScreenpackStoryboard.LoadArcadeIntro(startup, path, deferMusicSelection: deferredOpening) is { } storyboard)
            {
                ShowIntro(storyboard);
                return;
            }
        }
        else if (campaign.State == ArcadeCampaignState.Challenger)
        {
            playerSlot = PlaysAsTeam
                ? campaign.ReselectTeamAfterChallenger(playerFormat, teamPicks)
                : campaign.ReselectAfterChallenger(path, palette);
        }
        else if (PlaysAsTeam) campaign.ResolveSelectedTeamContinue(playerFormat, teamPicks);
        else campaign.ResolveSelectedContinue(fighter, palette);
        Advance();
    }

    private ArcadeCampaign StartTeamCampaign(int continues)
    {
        if (arcadeSelection is { } selection)
            return definition.StartSelectedTeam(playerFormat, teamPicks, selection, continues,
                continueLayout.Enabled, opponentFormat, opponentSize, cooperative: mode == Mode.TeamCoop);

        return definition.StartSelectedTeam(playerFormat, teamPicks, selectionSeed, continues,
            continueLayout.Enabled, opponentFormat, opponentSize,
            cooperative: mode == Mode.TeamCoop, deferFirstEncounter: OnlineCoop);
    }

    private void Advance() => Advance(default);

    private void Advance(ArcadeIntroRefresh introRefresh)
    {
        // default.lua plays the intro before it shuffles the first CPU lineup.
        if (campaign!.State == ArcadeCampaignState.Opening) campaign.BeginFirstEncounter();
        switch (campaign.State)
        {
            case ArcadeCampaignState.Playing:
                ShowVersus(introRefresh);
                break;
            case ArcadeCampaignState.Continue:
                ShowContinue();
                break;
            case ArcadeCampaignState.Cleared:
            case ArcadeCampaignState.GameOver:
                FinishCampaign();
                break;
        }
    }

    private void ShowIntro(ScreenpackStoryboard storyboard)
    {
        page = Page.Intro;
        versusCancelOnRefresh = false;
        introCommand = StoryboardCommand.None;
        introSkip = storyboard.CanSkip ? ScreenpackMenuKeys.ParseMask(storyboard.SkipKeys) : InputBits.None;
        introCancel = ScreenpackMenuKeys.ParseMask(storyboard.CancelKeys);
        introCanCancel = storyboard.CanCancel;
        var surface = openSurface(null);
        surface.Name = "ArcadeIntroStoryboard";
        intro = new(surface, storyboard, music, startup,
            selectMusic: campaign!.State == ArcadeCampaignState.Opening ? campaign.SelectOpeningMusic : null);
        // The first storyboard step supplies the refresh on the roster's handoff tick.
        if (mode == Mode.Arcade) AdvanceIntro();
    }

    private void AdvanceIntro()
    {
        var refresh = intro!.TakeArcadeIntroRefresh(ref introCommand, UsesLocalSingleArcade);
        if (intro.Advance(refresh.Command))
        {
            versusCancelOnRefresh = false;
            return;
        }
        intro = null;
        Advance(refresh);
        EnteredVersusOnNaturalIntroRefresh = refresh.NaturalEnd && page == Page.Versus && versus is not null;
        InterruptedIntroOnRefresh = refresh.Interrupted && page == Page.Versus;
        if (!refresh.NaturalEnd) versusCancelOnRefresh = false;
        CommitVersusCancelInput();
    }

    private void CommitVersusCancelInput()
    {
        if (versusCancelOnRefresh && page == Page.Versus && versus is not null)
            requestedVersusExit = VersusExit.Selection;
        versusCancelOnRefresh = false;
    }

    private void ShowVersus(ArcadeIntroRefresh introRefresh)
    {
        var encounter = campaign!.Current!;
        enteredVersus = true;
        cancelledVersusStage = null;
        page = Page.Versus;
        if (!encounter.ShowVersus)
        {
            if (prepareMatch is null) LaunchFight();
            else
            {
                var wait = openSurface(null);
                var shade = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
                wait.AddChild(shade);
                shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                loadingArtwork = new(wait, startup, versusLayout, motifSprites);
                loadingArtwork.Present(GodotScreenpackVersusLoading.State.Waiting);
                requestedVersusExit = VersusExit.None;
                BeginVersusLoad();
            }
            return;
        }

        // start.f_selectVersus chooses the motif track before the CPU orders its team.
        // Both consume the campaign stream, even if the chosen track file is missing.
        bool chooseMusicBeforeCpuOrder = mode == Mode.TeamArcade && OrderSelectionEnabled &&
            encounter.OpponentTeam is { Members.Count: > 1 };
        if (chooseMusicBeforeCpuOrder) PlayVersusMusic();
        if (OrderSelectionEnabled)
        {
            campaign.ShuffleCurrentOpponentTeam();
            if (encounter.PlayerTeam is { Members.Count: > 1 } player)
            {
                var keys = Enumerable.Range(0, player.Members.Count)
                    .Select(member => VersusBinding($"p{member * 2 + 1}.key", InputBits.None)).ToArray();
                versusOrder = new(keys);
                versusOrder.Accept(_ => false);
                versusOrderElapsed = 0;
            }
        }
        var stage = selectionAssets?.Stage(encounter.Stage) ?? ScreenpackStagePortrait.Load(startup, encounter.Stage);
        var surface = openSurface("versusbg");
        surface.Name = "ArcadeVersus";
        versus = new(surface, startup, versusLayout, VersusPortraits(encounter.PlayerTeam, encounter.Player, selectedPalette),
            VersusPortraits(encounter.OpponentTeam, encounter.Opponent, encounter.OpponentPalette), stage, motifSprites,
            stageNumbers.GetValueOrDefault(encounter.Stage), encounter.Number, selectionAssets);
        if (prepareMatch is not null)
        {
            loadingArtwork = new(surface, startup, versusLayout, motifSprites);
            loadingArtwork.Present(GodotScreenpackVersusLoading.State.Loading);
        }
        versusFadeCover = new ColorRect
        {
            Name = "ArcadeVersusFade", ZIndex = 4096, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        surface.AddChild(versusFadeCover);
        versusFadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        versusTicks = -Math.Max(0, versusFades.Enter.Time);
        versusExit = requestedVersusExit = VersusExit.None;
        StartVersusFade(versusFades.Enter, entering: true);
        if (versusOrder is { Complete: true } ||
            versusOrder is null && OrderSelectionEnabled && encounter.OpponentTeam is { Members.Count: > 1 })
            FinishVersusOrder();
        else PresentVersusOrder(elapsed: null);
        if (versusOrder is null) BeginVersusLoad();
        if (!chooseMusicBeforeCpuOrder) PlayVersusMusic();
        // The refresh that polled an interrupt still belongs to the intro.
        // A naturally completed storyboard returns before polling, so VS steps now.
        if ((mode == Mode.Arcade || OnlineCoop) && !introRefresh.Interrupted) AdvanceVersus();
    }

    private void PlayVersusMusic()
    {
        if (arcadeSelection is { } selection) music.PlayMotif("vs", selection);
        else music.PlayMotif("vs");
    }

    private ScreenpackVersusFighter[] VersusPortraits(ArcadeTeam? team, string lead, int palette) =>
        team is null ? [VersusFighter(lead, palette)]
            : team.Members.Select(member => VersusFighter(member.DefinitionPath, member.Palette)).ToArray();

    private ScreenpackVersusFighter VersusFighter(string path, int palette) =>
        new(rosterCharacters.First(character => character.DefinitionPath == path),
            selectionAssets?.CharacterPending(path) == true ? null : Asset(path), palette);

    private void FinishVersusOrder()
    {
        var encounter = campaign!.Current!;
        bool enemyOrdered = OrderSelectionEnabled && encounter.OpponentTeam is { Members.Count: > 1 };
        if (versusOrder is { } order)
        {
            campaign.OrderCurrentTeam(order.Selected);
            encounter = campaign.Current!;
        }
        else if (!enemyOrdered) return;
        versus!.PresentTeams(VersusPortraits(encounter.PlayerTeam, encounter.Player, selectedPalette),
            VersusPortraits(encounter.OpponentTeam, encounter.Opponent, encounter.OpponentPalette),
            versusOrder is not null, enemyOrdered);
        versusOrder = null;
        versusTicks = versusLayout.Time - versusLayout.DoneTime;
        PresentVersusOrder(elapsed: null);
        BeginVersusLoad();
    }

    private void PresentVersusOrder(int? elapsed)
    {
        if (!OrderSelectionEnabled) return;
        var encounter = campaign!.Current!;
        int players = encounter.PlayerTeam?.Members.Count ?? 0;
        int opponents = encounter.OpponentTeam?.Members.Count ?? 0;
        if (players < 2 && opponents < 2) return;
        bool done = versusOrder is null;
        ScreenpackVersusOrderState first = players > 1
            ? new(players, versusOrder?.Selected.Count ?? players, done)
            : default;
        ScreenpackVersusOrderState second = opponents > 1 ? new(opponents, opponents, done ? true : null) : default;
        versus!.PresentOrder(first, second, elapsed);
    }

    private void AdvanceVersus()
    {
        if (versus is null)
        {
            if (requestedVersusExit == VersusExit.Selection) ReturnFromVersus();
            else if (matchLoading?.IsReady == true) LaunchFight();
            else loadingArtwork?.Present(GodotScreenpackVersusLoading.State.Waiting);
            return;
        }
        versus.Advance();
        versusTicks++;
        if (versusOrder is { } order && versusTicks >= 0 && versusLayout.OrderTimer is { } timer)
        {
            if (versusOrderElapsed > timer.TimeoutFrame)
            {
                order.Finish();
                PlayOrderCue();
                FinishVersusOrder();
            }
            else PresentVersusOrder(versusOrderElapsed++);
        }
        if (requestedVersusExit == VersusExit.Selection && versusExit != VersusExit.Selection)
        {
            matchLoading?.Dispose();
            matchLoading = null;
            LeaveVersus(VersusExit.Selection);
        }
        else if (versusExit != VersusExit.Selection)
        {
            bool ready = prepareMatch is null || matchLoading?.IsReady == true;
            loadingArtwork?.Present(ready ? GodotScreenpackVersusLoading.State.Ready : GodotScreenpackVersusLoading.State.Loading);
            if (ready && versusExit == VersusExit.None &&
                (requestedVersusExit == VersusExit.Battle || versusOrder is null && versusTicks >= versusLayout.Time))
                LeaveVersus(VersusExit.Battle);
        }

        if (TryFinishVersusExit()) return;
        var fade = versusFade!;
        if (fade.IsFirstFrame) playThemeCue(versusFadeStyle.Sound);
        DrawVersusFade();
        fade.Advance();
    }

    private void LeaveVersus(VersusExit destination)
    {
        versusExit = destination;
        StartVersusFade(versusFades.Leave, entering: false);
    }

    // Completion of a VS fade returns before the destination reads its first input.
    internal bool TryFinishExpiredVersus() => (versusExit == VersusExit.Battle && requestedVersusExit == VersusExit.None ||
        versusExit == VersusExit.Selection && UsesLocalSingleArcade) && TryFinishVersusExit();

    private bool TryFinishVersusExit()
    {
        if (versusExit == VersusExit.None || versusFade is not { IsFading: false })
            return false;
        if (versusExit == VersusExit.Selection) ReturnFromVersus();
        else LaunchFight();
        return true;
    }

    private void StartVersusFade(ScreenpackFadeStyle style, bool entering)
    {
        versusFadeStyle = style;
        versusFade = new(style, entering);
        DrawVersusFade();
    }

    private void DrawVersusFade()
    {
        var style = versusFadeStyle;
        versusFadeCover!.Color = Color.Color8(style.Red, style.Green, style.Blue, versusFade!.Alpha);
    }

    internal void ReturnFromVersus()
    {
        // The pre-fight cancel leaves the submitted stage in the engine selection
        // until the next VS sequence submits its own stage.
        if (ObservesPreBattleVersusCancel && requestedVersusExit == VersusExit.Selection)
            cancelledVersusStage = ReadAcceptanceVersusStage();
        ClearVersus();
        campaign = null;
        selectedPalette = 1;
        attempt = 0;
        ReopenSelection();
    }

    private void ClearVersus()
    {
        matchLoading?.Dispose();
        matchLoading = null;
        loadingArtwork = null;
        versus = null;
        versusOrder = null;
        versusFade = null;
        versusFadeCover = null;
    }

    private void LaunchFight()
    {
        if (page != Page.Versus) return;
        var encounter = BattleEncounter();
        if (UsesLocalSingleArcade)
            LastSubmittedAcceptanceSelection = ReadAcceptanceVersusStage() is { } stage
                ? ReadAcceptanceFightSelection(encounter, stage) : null;
        launchedBattle = true;
        page = Page.Battle;
        lastBattleTeam = encounter.PlayerTeam;
        var prepared = matchLoading?.Take();
        ClearVersus();
        int matchSeed = arcadeSelection?.RandomState ?? (attempt++ == 0 ? seed : selectionRandom.Next(1, int.MaxValue));
        launch(encounter, encounter.PlayerTeam?.Members[0].Palette ?? selectedPalette,
            mode == Mode.TeamCoop ? 1 : playerSlot, matchSeed, prepared);
    }

    private void BeginVersusLoad()
    {
        if (prepareMatch is null || matchLoading is not null) return;
        var encounter = BattleEncounter();
        matchLoading = new(prepareMatch(encounter, encounter.PlayerTeam?.Members[0].Palette ?? selectedPalette,
            mode == Mode.TeamCoop ? 1 : playerSlot));
    }

    private ArcadeEncounter BattleEncounter()
    {
        var encounter = campaign!.Current!;
        return IsTimeAttack ? encounter with { InitialTimeTicks = campaignStatistics!.ElapsedTicks } : encounter;
    }

    private void ShowContinue()
    {
        page = Page.Continue;
        settledBattle!.OpenPostMatchOverlay(continueLayout.CharacterSounds);
        var surface = openSurface("continuebg");
        surface.Name = "ArcadeContinue";
        continueInput = ContinueInput.None;
        continuePlayback = GodotScreenpackContinue.CreatePlayback(continueLayout, campaign!.ContinuesRemaining, motifSprites);
        continueView = new(surface, startup, continueLayout, continuePlayback, motifSprites);
        settledBattle.SetMenuPaused(true);
        settledBattle.PresentPostMatch(continueLayout.Entry);
        settledBattle.SetContinueScriptState(active: true);
        PlayPostMatchMusic("continue");
    }

    private void AdvanceContinue(TwoPlayerInputFrame? synchronizedInput = null, int? sessionClock = null)
    {
        var battle = settledBattle!;
        var input = continueInput;
        continueInput = ContinueInput.None;
        // Local campaign motifs run after the actors. Sample the motif only
        // after Continue can choose its end music and advance the shared RNG.
        bool observeLateMotif = UsesLocalSingleArcade ||
            UsesLocalArcadeSelection && mode is (Mode.TeamArcade or Mode.TimeAttack or Mode.TeamCoop);
        if (synchronizedInput is { } sample) battle.StepPostMatch(sample, continueLayout.CharacterSounds);
        else if (observeLateMotif) battle.StepPostMatch(continueLayout.CharacterSounds, sessionClock, afterMotif: true);
        if (StepContinue(input, sessionClock))
        {
            FinishSettledBattle(battle, FinishContinue());
            return;
        }
        if (!synchronizedInput.HasValue && !observeLateMotif)
            battle.StepPostMatch(continueLayout.CharacterSounds, sessionClock);
        if (observeLateMotif) battle.CommitLocalMotifObservation();
        else battle.CompleteOfflineMotifPass();
        continueView!.Present();
    }

    private bool StepContinue(ContinueInput input, int? sessionClock = null)
    {
        var playback = continuePlayback!;
        var battle = settledBattle!;
        (int Before, int After, bool Accepted)? decision = null;
        if (playback.Advance(input, battle.PostMatchAnimationLength))
        {
            bool accepted = playback.Accepted == true;
            var run = campaign!;
            int before = run.ContinuesRemaining;
            if (accepted) run.CommitContinue();
            decision = (before, run.ContinuesRemaining, accepted);
            battle.PresentPostMatch(accepted ? continueLayout.Accepted : continueLayout.Declined);
            // The authored presentation state changes before the result becomes visible to triggers.
            battle.SetContinueScriptState(active: true, confirmed: accepted);
        }
        if (playback.Complete) battle.SetContinueScriptState(active: false);
        playThemeCue(playback.Cue);
        if (playback.EndMusic) PlayPostMatchMusic("continue.end");
        if (sessionClock is { } clock && UsesLocalSingleArcade)
            battle.ObserveContinueRefresh(clock, decision);
        return playback.Complete;
    }

    private void PlayPostMatchMusic(string key)
    {
        if (settledBattle is { } battle && (battle.UsesRollback || UsesLocalArcadeSelection)) battle.PlayPostMatchMusic(key);
        else music.PlayMotif(key);
    }

    private Action FinishContinue()
    {
        bool accepted = continuePlayback!.Accepted == true;
        continuePlayback = null;
        continueView = null;
        return () => ResolveContinue(accepted);
    }

    private void ResolveContinue(bool accepted)
    {
        if (accepted && mode != Mode.TimeAttack && gameplayOptions.Get(DesktopGameplayOption.QuickContinue) == 0)
        {
            ReopenSelection();
            return;
        }
        campaign!.ResolveContinue(accepted);
        Advance();
    }

    private SelectPortraits Asset(string path)
    {
        if (!portraits.TryGetValue(path, out var asset))
            portraits.Add(path, asset = selectionAssets?.Character(path) ?? SelectPortraits.Load(startup, path));
        return asset;
    }

    private SelectPortraits PaletteSource(string path) => selectionAssets?.CharacterPending(path) == true
        ? SelectPortraits.LoadDeclaredPalettes(startup, path) : Asset(path);

    private Texture2D? Portrait(string path, string key, int defaultSprite)
    {
        if (selectionAssets?.CharacterPending(path) == true) return null;
        var (group, number) = Pair(Motif(SelectSection, key, ""), 9000, defaultSprite);
        if (group < 0 || number < 0) return null;
        var cacheKey = (path, group, number);
        if (textures.TryGetValue(cacheKey, out var existing)) return existing;
        Texture2D? texture = null;
        if (Asset(path).Sprites is { } archive && archive.Find(group, number) is { Width: > 0, Height: > 0 } sprite)
        {
            using var image = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, archive.Rgba(sprite, 1));
            texture = ImageTexture.CreateFromImage(image);
        }
        textures.Add(cacheKey, texture);
        return texture;
    }

    private InputBits Binding(string key, InputBits fallback)
    {
        var mask = ScreenpackMenuKeys.ReadMask(startup, SelectSection, key);
        return mask == InputBits.None ? fallback : mask;
    }

    private InputBits VersusBinding(string key, InputBits fallback)
    {
        var motif = startup.Motif;
        return motif.TryGetValue($"{startup.Language}.{VersusSection}", key, out var keys) ||
            motif.TryGetValue(VersusSection, key, out keys) ? ScreenpackMenuKeys.ParseMask(keys) : fallback;
    }

    private int MotifInt(string section, string key, int fallback) =>
        ReadInt(ScreenpackMenuKeys.ReadValue(startup, section, key), fallback);

    private string Motif(string section, string key, string fallback)
    {
        var value = ScreenpackMenuKeys.ReadValue(startup, section, key);
        return value.Length == 0 ? fallback : value;
    }

    private int ConfigInt(string section, string key, int fallback) =>
        ReadInt(startup.Configuration.GetValue(section, key), fallback);

    private static int ReadInt(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    private static (int First, int Second) Pair(string value, int first, int second)
    {
        var terms = value.Split(',', 2);
        return (ReadInt(terms[0], first), terms.Length == 2 ? ReadInt(terms[1], second) : second);
    }

    private static Label Heading(string text) => new() { Text = text, HorizontalAlignment = HorizontalAlignment.Center };

    public void Dispose()
    {
        ClearRosterExit();
        ClearVersus();
        // The synchronized host owns a rollback battle until the UDP phase ends.
        if (settledBattle is { UsesRollback: false } localBattle) localBattle.Dispose();
        foreach (var texture in textures.Values) texture?.Dispose();
        textures.Clear();
    }
}
