// Arcade rules from Ikemen GO v1.0.0 external/script/{start,default}.lua.
// See THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public enum ArcadeCampaignState { Playing, Continue, Cleared, GameOver, Opening, Challenger }

public sealed record ArcadeTeamMember(string DefinitionPath, int Palette, float AiLevel);
public sealed record ArcadeTeam(TeamMode Mode, IReadOnlyList<ArcadeTeamMember> Members);

public sealed record ArcadeEncounter(int Number, string Player, string Opponent, string Stage,
    float? Ai = null, int? Time = null, int? Rounds = null)
{
    public MatchWinStreaks InitialWinStreaks { get; init; }
    public MatchScoreTotals InitialScores { get; init; }
    public int InitialTimeTicks { get; init; }
    public int OpponentPalette { get; init; } = 1;
    public bool ShowVersus { get; init; } = true;

    public ArcadeTeam? PlayerTeam { get; init; }
    public ArcadeTeam? OpponentTeam { get; init; }
    internal MatchMusicOverrides? MusicOverrides { get; init; }

    /// <summary>Loads the current Arcade fight with the selected lineups and roster music.</summary>
    public QuickVersusMatch LoadBattle(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchModeContext context, CancellationToken cancellationToken = default) =>
        LoadBattle(startup, flags, context, combatParameters: null, cancellationToken);

    /// <summary>Loads a local Arcade fight with optional timing overrides for its selected lineups.</summary>
    public QuickVersusMatch LoadBattle(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchModeContext context, CombatParameters? combatParameters, CancellationToken cancellationToken)
    {
        return QuickVersusMatch.LoadCampaignTeams(startup, flags, InitialWinStreaks, context, PlayerTeam, OpponentTeam,
            musicOverrides: MusicOverrides, cancellationToken: cancellationToken, combatParameters: combatParameters);
    }
}

/// <summary>The roster, stage pools and match limits for an Arcade run.</summary>
public sealed class ArcadeCampaignDefinition
{
    private readonly string mode;
    private readonly SelectRoster roster;
    private readonly SelectRosterCharacter[] availablePlayers;
    private readonly Dictionary<int, Candidate[]> opponentOrders;
    private readonly Dictionary<int, SelectRosterStage[]> stageOrders;
    private readonly SelectRosterStage[] includedStages;
    private readonly Dictionary<string, SelectRosterStage> stagesByPath;
    private readonly DesktopConfiguration? configuration;
    private readonly Func<string, SelectPortraits>? loadPortraits;

    public ArcadeCampaignDefinition(SelectRoster roster, DesktopConfiguration? configuration = null)
        : this(roster, configuration, null) { }

    public ArcadeCampaignDefinition(SelectRoster roster, DesktopConfiguration? configuration,
        Func<string, SelectPortraits>? loadPortraits)
        : this(roster, configuration, loadPortraits, "arcade") { }

    public static ArcadeCampaignDefinition ForTimeAttack(SelectRoster roster, DesktopConfiguration configuration,
        Func<string, SelectPortraits> loadPortraits) => new(roster, configuration, loadPortraits, "timeattack");

    /// <summary>Reads the online Arcade roster before falling back to the common Arcade orders.</summary>
    public static ArcadeCampaignDefinition ForNetplayCoop(SelectRoster roster, DesktopConfiguration configuration,
        Func<string, SelectPortraits> loadPortraits) => new(roster, configuration, loadPortraits, "netplayteamcoop");

    private ArcadeCampaignDefinition(SelectRoster roster, DesktopConfiguration? configuration,
        Func<string, SelectPortraits>? loadPortraits, string mode)
    {
        ArgumentNullException.ThrowIfNull(roster);
        this.mode = mode;
        this.roster = roster;
        this.configuration = configuration;
        this.loadPortraits = loadPortraits;
        var candidates = roster.Characters.Where(character => character.DefinitionPath is not null)
            .Select((character, index) => new Candidate(index, character)).ToArray();
        availablePlayers = candidates.Select(candidate => candidate.Character)
            .Where(character => !character.Excluded && character.Hidden <= 1).ToArray();
        SelectableFighters = Array.AsReadOnly(availablePlayers.Where(character => character.Hidden == 0)
            .Select(character => character.DefinitionPath!).ToArray());

        // A mode-specific order table replaces the base table as a whole.
        string? orderKey = new[] { "order" + mode, "orderarcade" }
            .FirstOrDefault(key => candidates.Any(candidate => ReadOrder(candidate, key).HasValue));
        opponentOrders = orderKey is null
            ? candidates.GroupBy(candidate => candidate.Character.Order).ToDictionary(group => group.Key, group => group.ToArray())
            : candidates.Select(candidate => (Candidate: candidate, Order: ReadOrder(candidate, orderKey)))
                .Where(entry => entry.Order.HasValue).GroupBy(entry => entry.Order!.Value, entry => entry.Candidate)
                .ToDictionary(group => group.Key, group => group.ToArray());

        stageOrders = roster.Stages.Where(stage => stage.IsExtraStage).GroupBy(stage => stage.Order)
            .ToDictionary(group => group.Key, group => group.ToArray());
        includedStages = roster.Stages.Where(stage => stage.IncludeStage == 1).ToArray();
        // main.f_addStage records the most recently registered row for a character's stage path.
        stagesByPath = roster.Stages.GroupBy(stage => stage.DefinitionPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
    }

    private static int? ReadOrder(Candidate candidate, string key) =>
        SelectRoster.Integer(candidate.Character.Parameters, key);

    public static ArcadeCampaignDefinition Load(DesktopStartupPlan startup) =>
        new(SelectRoster.Load(startup), startup.Configuration, path => SelectPortraits.Load(startup, path));

    public IReadOnlyList<string> SelectableFighters { get; }

    /// <param name="player">A selectable fighter reference or resolved definition path.</param>
    /// <param name="seed">The initial state of the campaign's reference random number stream.</param>
    /// <param name="remainingContinues">Retries still available, or -1 for unlimited.</param>
    public ArcadeCampaign Start(string player, int seed, int remainingContinues = 0) =>
        Start(player, seed, remainingContinues, playerPalette: 1);

    public ArcadeCampaign Start(string player, int seed, int remainingContinues, int playerPalette) =>
        Start(player, seed, remainingContinues, playerPalette, showContinueWhenExhausted: false);

    public ArcadeCampaign Start(string player, int seed, int remainingContinues, int playerPalette,
        bool showContinueWhenExhausted) =>
        StartSingle(SelectPlayer(player), new CombatRandom(seed), remainingContinues, playerPalette, showContinueWhenExhausted);

    /// <summary>Starts Arcade with the selected row, which can share its DEF with another selection.</summary>
    public ArcadeCampaign StartSelected(SelectRosterCharacter player, int seed, int remainingContinues,
        int playerPalette, bool showContinueWhenExhausted = false) =>
        StartSingle(SelectPlayer(player), new CombatRandom(seed), remainingContinues, playerPalette, showContinueWhenExhausted);

    /// <summary>Plans the Single Arcade roster on the selection session's stream before the intro.</summary>
    public ArcadeCampaign StartSelected(SelectRosterCharacter player, SynchronizedVersusSelection selection,
        int remainingContinues, int playerPalette, bool showContinueWhenExhausted = false) =>
        StartSingle(SelectPlayer(player), selection.SharedRandom, remainingContinues, playerPalette,
            showContinueWhenExhausted, deferFirstEncounter: true);

    private ArcadeCampaign StartSingle(SelectRosterCharacter player, CombatRandom random, int remainingContinues,
        int playerPalette, bool showContinueWhenExhausted, bool deferFirstEncounter = false)
    {
        if (random.State is <= 0 or int.MaxValue)
            throw new ArgumentOutOfRangeException("seed");
        if (remainingContinues < -1)
            throw new ArgumentOutOfRangeException(nameof(remainingContinues));
        return new(this, player, random, remainingContinues, playerPalette,
            configuration is null ? null : new CampaignAiLevels(configuration), showContinueWhenExhausted,
            deferFirstEncounter: deferFirstEncounter);
    }

    public ArcadeCampaign StartTeam(TeamMode format, IReadOnlyList<MatchFighterSource> selections, int seed,
        int remainingContinues, bool showContinueWhenExhausted = false, TeamMode opponentFormat = TeamMode.Single,
        int opponentSize = 1, bool cooperative = false) =>
        StartTeam(format, SelectTeam(format, selections), seed, remainingContinues, showContinueWhenExhausted,
            opponentFormat, opponentSize, cooperative);

    /// <summary>Starts team Arcade with the exact rows selected for each team slot.</summary>
    /// <remarks>Deferring the first encounter plans the roster now and resolves its first opponent after the intro.</remarks>
    public ArcadeCampaign StartSelectedTeam(TeamMode format,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections, int seed,
        int remainingContinues, bool showContinueWhenExhausted = false, TeamMode opponentFormat = TeamMode.Single,
        int opponentSize = 1, bool cooperative = false, bool deferFirstEncounter = false) =>
        StartTeam(format, SelectTeam(format, selections), seed, remainingContinues, showContinueWhenExhausted,
            opponentFormat, opponentSize, cooperative, deferFirstEncounter);

    /// <summary>Plans a local campaign on the random stream already used by its team selection.</summary>
    public ArcadeCampaign StartSelectedTeam(TeamMode format,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections, SynchronizedVersusSelection selection,
        int remainingContinues, bool showContinueWhenExhausted, TeamMode opponentFormat, int opponentSize,
        bool cooperative = false) =>
        StartTeam(format, SelectTeam(format, selections), selection.RandomState, remainingContinues, showContinueWhenExhausted,
            opponentFormat, opponentSize, cooperative, deferFirstEncounter: true, sessionRandom: selection.SharedRandom);

    private ArcadeCampaign StartTeam(TeamMode format, Pick[] team, int seed,
        int remainingContinues, bool showContinueWhenExhausted, TeamMode opponentFormat, int opponentSize, bool cooperative,
        bool deferFirstEncounter = false, CombatRandom? sessionRandom = null)
    {
        var leader = team[0];
        if (seed <= 0 || seed >= int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(seed));
        if (remainingContinues < -1)
            throw new ArgumentOutOfRangeException(nameof(remainingContinues));
        if (!ValidTeamSize(opponentFormat, opponentSize))
            throw new ArgumentException($"Invalid {opponentFormat} Arcade opponent size.", nameof(opponentSize));
        return new(this, leader.Character, sessionRandom ?? new CombatRandom(seed), remainingContinues, leader.Palette,
            configuration is null ? null : new CampaignAiLevels(configuration, team: opponentFormat != TeamMode.Single),
            showContinueWhenExhausted, format, team, opponentFormat, opponentSize, cooperative, deferFirstEncounter);
    }

    internal Pick[] SelectTeam(TeamMode format, IReadOnlyList<MatchFighterSource> selections)
    {
        ArgumentNullException.ThrowIfNull(selections);
        ValidateTeamSize(format, selections.Count);
        return selections.Select(item => new Pick(SelectPlayer(item.DefinitionPath), item.Palette ?? 1)).ToArray();
    }

    internal Pick[] SelectTeam(TeamMode format, IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections)
    {
        ArgumentNullException.ThrowIfNull(selections);
        ValidateTeamSize(format, selections.Count);
        return selections.Select(item => new Pick(SelectPlayer(item.Fighter), item.Palette)).ToArray();
    }

    private static void ValidateTeamSize(TeamMode format, int count)
    {
        if (!ValidTeamSize(format, count))
            throw new ArgumentException($"Invalid {format} Arcade lineup size.", "selections");
    }

    private static bool ValidTeamSize(TeamMode format, int size) => format switch
    {
        TeamMode.Single => size == 1,
        TeamMode.Simul or TeamMode.Tag => size is >= 2 and <= 4,
        TeamMode.Turns => size is >= 1 and <= 8,
        _ => false,
    };

    internal SelectRosterCharacter SelectPlayer(string selection)
    {
        selection = selection.Replace('\\', '/');
        return availablePlayers.FirstOrDefault(character =>
            string.Equals(character.DefinitionPath, selection, StringComparison.OrdinalIgnoreCase)
            || string.Equals(character.Reference, selection, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Character '{selection}' cannot be selected for Arcade.", nameof(selection));
    }

    internal SelectRosterCharacter SelectPlayer(SelectRosterCharacter selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return availablePlayers.FirstOrDefault(character => character.SourceLine == selection.SourceLine &&
            string.Equals(character.DefinitionPath, selection.DefinitionPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Row {selection.SourceLine} cannot be selected for Arcade.", nameof(selection));
    }

    internal bool AppendOpponents(SelectRosterCharacter player, CombatRandom random, Queue<Candidate[]> destination,
        TeamMode format, int size) =>
        CampaignLineup.AppendLineups(roster.MaxMatches(format == TeamMode.Single ? mode : "team", player.MaxMatchesProfile),
            opponentOrders, random, size, candidate => SelectRoster.Integer(candidate.Character.Parameters, "single") == 1,
            destination.Enqueue);

    internal int SelectOpponentPalette(Candidate opponent, SelectRosterCharacter player, int playerPalette, CombatRandom random)
    {
        if (loadPortraits is null) return 1;
        string definition = opponent.Character.DefinitionPath!;
        var portraits = loadPortraits(definition);
        int assigned = string.Equals(definition, player.DefinitionPath, StringComparison.OrdinalIgnoreCase) ? playerPalette : 0;
        return CampaignLineup.SelectPalette(portraits, assigned, configuration?.GetFlag("Arcade", "AI.RandomColor") == true, random);
    }

    internal int SelectOpponentPalette(Candidate opponent, IReadOnlyList<Pick> picks, CombatRandom random)
    {
        if (loadPortraits is null) return 1;
        var portraits = loadPortraits(opponent.Character.DefinitionPath!);
        var used = picks
            .Where(pick => string.Equals(pick.Character.DefinitionPath, opponent.Character.DefinitionPath, StringComparison.OrdinalIgnoreCase))
            .Select(pick => pick.Palette).ToHashSet();
        return CampaignLineup.SelectPalette(portraits, used, configuration?.GetFlag("Arcade", "AI.RandomColor") == true, random);
    }

    internal sealed record Pick(SelectRosterCharacter Character, int Palette);

    internal (StagePool Key, IReadOnlyList<SelectRosterStage> Stages) StagesFor(Candidate opponent)
    {
        if (opponent.Character.AssignedStages.Count > 0)
            return (new(StageSource.Character, opponent.Index),
                opponent.Character.AssignedStages.Select(path => stagesByPath[path]).ToArray());
        if (stageOrders.TryGetValue(opponent.Character.Order, out var stages))
            return (new(StageSource.Order, opponent.Character.Order), stages);
        return (new(StageSource.Included, 0), includedStages);
    }

    internal sealed record Candidate(int Index, SelectRosterCharacter Character);
    internal readonly record struct StagePool(StageSource Source, int Index);
    internal enum StageSource { Included, Character, Order }
}

/// <summary>One Arcade run. A retry keeps the current opponent, stage and encounter number.</summary>
public sealed class ArcadeCampaign
{
    private readonly ArcadeCampaignDefinition definition;
    private readonly CombatRandom random;
    private readonly CampaignAiLevels? aiLevels;
    private readonly bool showContinueWhenExhausted, cooperative;
    private readonly Queue<ArcadeCampaignDefinition.Candidate[]> opponents = new();
    private readonly TeamMode opponentFormat;
    private readonly int opponentSize;
    private readonly StageShuffleBags<ArcadeCampaignDefinition.StagePool> stageBags = new();

    /// <summary>Shares the last stage-draw index, without merging the distinct Arcade and menu bags.</summary>
    public void TransferChallengerStageHistory(SynchronizedVersusSelection selection, bool returning)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (returning) stageBags.LastIndex = selection.LastStageShuffleIndex;
        else selection.LastStageShuffleIndex = stageBags.LastIndex;
    }
    private readonly List<MatchScoreTotals> settledScores = new();
    private SelectRosterCharacter player;
    private int playerPalette;
    private TeamMode playerFormat;
    private ArcadeCampaignDefinition.Pick[]? picks;
    private ArcadeTeam? selectedOpponentTeam;
    private IReadOnlyList<string> stageMusic = [];
    private IReadOnlyList<SelectRosterCharacter> playerRoster = [], opponentRoster = [];
    private IReadOnlyList<SelectRosterCharacter> selectedOpponentRoster = [];
    private bool repeatRoster, continueCommitted;
    private MatchWinStreaks winStreaks;
    private int encounterNumber;

    internal ArcadeCampaign(ArcadeCampaignDefinition definition, SelectRosterCharacter player, CombatRandom random,
        int remainingContinues, int playerPalette, CampaignAiLevels? aiLevels, bool showContinueWhenExhausted,
        TeamMode playerFormat = TeamMode.Single, ArcadeCampaignDefinition.Pick[]? picks = null,
        TeamMode opponentFormat = TeamMode.Single, int opponentSize = 1, bool cooperative = false,
        bool deferFirstEncounter = false)
    {
        this.definition = definition;
        this.player = player;
        this.playerPalette = playerPalette;
        this.aiLevels = aiLevels;
        this.playerFormat = playerFormat;
        this.picks = playerFormat == TeamMode.Single ? null : picks;
        this.opponentFormat = opponentFormat;
        this.opponentSize = opponentSize;
        this.showContinueWhenExhausted = showContinueWhenExhausted;
        this.cooperative = cooperative;
        this.random = random;
        ContinuesRemaining = remainingContinues;
        PlanRoster();
        if (opponents.Count == 0)
            Finish(ArcadeCampaignState.GameOver);
        else if (deferFirstEncounter)
            State = ArcadeCampaignState.Opening;
        else
            Advance();
    }

    public ArcadeEncounter? Current { get; private set; }
    public ArcadeCampaignState State { get; private set; }
    public int ContinuesRemaining { get; private set; }
    public bool IsLastEncounter => Current is not null && opponents.Count == 0 && !repeatRoster;
    public int SelectedPlayerPalette => playerPalette;
    private (int Owner, int Challenger)? challengerControllers;
    public int? ChallengerSelectionController { get; private set; }

    /// <summary>The first desktop Challenger handoff targets non-cooperative Single Arcade.</summary>
    public bool CanSuspendForChallenger => State == ArcadeCampaignState.Playing && Current is not null &&
        !cooperative && playerFormat == TeamMode.Single && opponentFormat == TeamMode.Single;

    /// <summary>The opt-in audit supports local Simul arrays with up to four fighters per side.</summary>
    public bool CanSuspendSimulForChallenger => CanSuspendTeamForChallenger(TeamMode.Simul);

    /// <summary>Allows a local Simul or Tag team against solo or the same team mode.</summary>
    public bool CanSuspendTeamForChallenger(TeamMode format) =>
        State == ArcadeCampaignState.Playing && !cooperative &&
        Current is { } encounter && IsChallengerTeam(encounter.PlayerTeam) && encounter.PlayerTeam!.Mode == format &&
        (encounter.OpponentTeam is null ||
            IsChallengerTeam(encounter.OpponentTeam) && encounter.OpponentTeam.Mode == format);

    private static bool IsChallengerTeam(ArcadeTeam? team) =>
        team is { Members.Count: >= 2 and <= 4, Mode: TeamMode.Simul or TeamMode.Tag };

    /// <summary>Separates an interrupted campaign from the temporary versus match.</summary>
    public void SuspendForChallenger(int ownerController, int challengerController) =>
        SuspendForChallenger(ownerController, challengerController, allowSimul: false);

    /// <summary>Allows the diagnostic Simul path without widening ordinary Challenger play.</summary>
    public void SuspendForChallenger(int ownerController, int challengerController, bool allowSimul)
    {
        if (!CanSuspendForChallenger && !(allowSimul && CanSuspendSimulForChallenger))
            throw new InvalidOperationException("The current Arcade encounter cannot accept a Challenger.");
        SuspendChallenger(ownerController, challengerController);
    }

    public void SuspendForTeamChallenger(int ownerController, int challengerController, TeamMode format)
    {
        if (!CanSuspendTeamForChallenger(format))
            throw new InvalidOperationException("The current Arcade team cannot accept a Challenger.");
        SuspendChallenger(ownerController, challengerController);
    }

    private void SuspendChallenger(int ownerController, int challengerController)
    {
        if (ownerController <= 0 || challengerController <= 0 || ownerController == challengerController)
            throw new ArgumentException("Arcade and Challenger must have distinct local controllers.");
        challengerControllers = (ownerController, challengerController);
        State = ArcadeCampaignState.Challenger;
    }

    /// <summary>Routes the winner to Arcade reselect; an aborted or drawn challenge exits the campaign.</summary>
    public int? CompleteChallengerBout(int winningSide)
    {
        RequireSuspendedChallenger();
        if (ChallengerSelectionController.HasValue)
            throw new InvalidOperationException("The Challenger bout has already been applied.");
        if (winningSide is not (1 or 2))
        {
            AbandonChallenger();
            return null;
        }
        var (owner, challenger) = challengerControllers!.Value;
        return ChallengerSelectionController = winningSide == 1 ? owner : challenger;
    }

    /// <summary>Applies the winning controller's new Single selection without advancing the interrupted encounter.</summary>
    public int ReselectAfterChallenger(string selectedPlayer, int palette)
    {
        RequireSuspendedChallenger();
        int controller = ChallengerSelectionController ??
            throw new InvalidOperationException("The Challenger bout has no winning controller.");
        if (Current!.PlayerTeam is not null)
            throw new InvalidOperationException("A suspended team encounter requires a team selection.");
        ArgumentNullException.ThrowIfNull(selectedPlayer);
        if (palette is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(palette));
        var selected = definition.SelectPlayer(selectedPlayer);
        player = selected;
        playerPalette = palette;
        playerRoster = [selected];
        // start.f_selectChallenger preserves P2 and re-enters launchFight with the saved caller args.
        // No opponent draws, score updates, round handoffs or credits occur during this reselect.
        Current = Current! with { Player = player.DefinitionPath!, MusicOverrides = MusicForCurrentOrder() };
        ClearChallenger();
        State = ArcadeCampaignState.Playing;
        return controller;
    }

    /// <summary>Updates the winning team's selection without advancing the interrupted encounter.</summary>
    public int ReselectSimulAfterChallenger(IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections) =>
        ReselectTeamAfterChallenger(TeamMode.Simul, selections);

    public int ReselectTeamAfterChallenger(TeamMode format,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections)
    {
        RequireSuspendedChallenger();
        int controller = ChallengerSelectionController ??
            throw new InvalidOperationException("The Challenger bout has no winning controller.");
        if (!IsChallengerTeam(Current!.PlayerTeam))
            throw new InvalidOperationException("The suspended encounter did not start with a supported team.");

        // The winner can select their own format. Only the left roster changes.
        var selected = definition.SelectTeam(format, selections);
        player = selected[0].Character;
        playerPalette = selected[0].Palette;
        playerFormat = format;
        picks = format == TeamMode.Single ? null : selected;
        playerRoster = SelectedPlayerRoster();
        Current = Current with
        {
            Player = player.DefinitionPath!,
            PlayerTeam = BuildTeam(),
            MusicOverrides = MusicForCurrentOrder(),
        };
        ClearChallenger();
        State = ArcadeCampaignState.Playing;
        return controller;
    }

    /// <summary>Leaves the run without committing the interrupted match or consuming a continue.</summary>
    public void AbandonChallenger()
    {
        RequireSuspendedChallenger();
        ClearChallenger();
        Finish(ArcadeCampaignState.GameOver);
    }

    private void ClearChallenger()
    {
        challengerControllers = null;
        ChallengerSelectionController = null;
    }

    private void RequireSuspendedChallenger()
    {
        if (State != ArcadeCampaignState.Challenger || Current is null)
            throw new InvalidOperationException("Arcade is not suspended for a Challenger.");
    }


    /// <summary>Chooses a storyboard scene's track on the campaign stream as the scene opens.</summary>
    public BackgroundMusicTrack? SelectOpeningMusic(StoryboardScene scene)
    {
        RequireOpening();
        // Go's Music.Read chooses a candidate before attempting to resolve its file.
        return scene.MusicCandidates is { } authored ? authored.Select("", random) : scene.Music;
    }

    /// <summary>Resolves the first encounter after the opening storyboard has finished or been skipped.</summary>
    public void BeginFirstEncounter()
    {
        RequireOpening();
        Advance();
    }

    private void RequireOpening()
    {
        if (State != ArcadeCampaignState.Opening)
            throw new InvalidOperationException("The Arcade run is not at its opening.");
    }

    public ArcadeCampaignState RecordResult(bool playerWon) => RecordResult(playerWon, winStreaks);

    public ArcadeCampaignState RecordResult(bool playerWon, MatchWinStreaks resultingStreaks) =>
        RecordResult(playerWon, resultingStreaks, default);

    public ArcadeCampaignState RecordResult(bool playerWon, MatchWinStreaks resultingStreaks, MatchScoreTotals scores) =>
        RecordResult(playerWon, resultingStreaks, scores, nextEncounterSeed: null);

    /// <summary>Advances the existing roster after the peers have synchronized at the end of a winning fight.</summary>
    public ArcadeCampaignState RecordSynchronizedWin(MatchWinStreaks resultingStreaks, MatchScoreTotals scores, int seed) =>
        RecordResult(true, resultingStreaks, scores, seed);

    private ArcadeCampaignState RecordResult(bool playerWon, MatchWinStreaks resultingStreaks, MatchScoreTotals scores,
        int? nextEncounterSeed)
    {
        if (State != ArcadeCampaignState.Playing)
            throw new InvalidOperationException("There is no active Arcade encounter.");
        winStreaks = resultingStreaks;
        settledScores.Add(scores);
        if (playerWon)
        {
            if (nextEncounterSeed is { } seed) random.Reseed(seed);
            Advance();
        }
        else if (ContinuesRemaining != 0 || showContinueWhenExhausted)
            State = ArcadeCampaignState.Continue;
        else
            Finish(ArcadeCampaignState.GameOver);
        return State;
    }

    public ArcadeCampaignState ResolveContinue(bool accepted, string? selectedPlayer = null) =>
        ResolveContinue(accepted, selectedPlayer, playerPalette);

    public ArcadeCampaignState ResolveContinue(bool accepted, string? selectedPlayer, int selectedPalette) =>
        ResolveContinue(accepted, selectedPlayer, selectedPalette, selectedRow: null);

    public ArcadeCampaignState ResolveSelectedContinue(SelectRosterCharacter selectedPlayer, int selectedPalette) =>
        ResolveContinue(true, selectedPlayer: null, selectedPalette, selectedPlayer);

    /// <summary>Spends the accepted retry before the player reselects or rematches.</summary>
    public void CommitContinue()
    {
        RequireAvailableContinue();
        if (continueCommitted) return;
        if (ContinuesRemaining > 0) ContinuesRemaining--;
        continueCommitted = true;
    }

    private ArcadeCampaignState ResolveContinue(bool accepted, string? selectedPlayer, int selectedPalette,
        SelectRosterCharacter? selectedRow)
    {
        if (State != ArcadeCampaignState.Continue)
            throw new InvalidOperationException("The Arcade run is not waiting for a continue decision.");
        if (!accepted)
        {
            continueCommitted = false;
            Finish(ArcadeCampaignState.GameOver);
            return State;
        }
        RequireAvailableContinue();
        if (selectedRow is not null || selectedPlayer is not null)
        {
            player = selectedRow is null ? definition.SelectPlayer(selectedPlayer!) : definition.SelectPlayer(selectedRow);
            playerPalette = selectedPalette;
            playerFormat = TeamMode.Single;
            picks = null;
        }
        CommitContinue();
        playerRoster = SelectedPlayerRoster();
        opponentRoster = selectedOpponentRoster;
        Current = Current! with
        {
            Player = player.DefinitionPath!, InitialWinStreaks = winStreaks, PlayerTeam = BuildTeam(),
            MusicOverrides = MusicForCurrentOrder(),
        };
        if (selectedOpponentTeam is { } team)
        {
            var lead = team.Members[0];
            Current = Current with { Opponent = lead.DefinitionPath, OpponentPalette = lead.Palette, Ai = lead.AiLevel, OpponentTeam = team };
        }
        continueCommitted = false;
        State = ArcadeCampaignState.Playing;
        return State;
    }

    public ArcadeCampaignState ResolveTeamContinue(TeamMode format, IReadOnlyList<MatchFighterSource> selections)
    {
        RequireAvailableContinue();
        return RetryWithTeam(format, definition.SelectTeam(format, selections));
    }

    public ArcadeCampaignState ResolveSelectedTeamContinue(TeamMode format,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> selections)
    {
        RequireAvailableContinue();
        return RetryWithTeam(format, definition.SelectTeam(format, selections));
    }

    private ArcadeCampaignState RetryWithTeam(TeamMode format, ArcadeCampaignDefinition.Pick[] team)
    {
        player = team[0].Character;
        playerPalette = team[0].Palette;
        playerFormat = format;
        picks = format == TeamMode.Single ? null : team;
        return ResolveContinue(accepted: true);
    }

    private void RequireAvailableContinue()
    {
        if (State != ArcadeCampaignState.Continue || !continueCommitted && ContinuesRemaining == 0)
            throw new InvalidOperationException("The Arcade run has no available continue.");
    }

    /// <summary>Applies the VS order to this encounter while keeping the original selection for later VS screens.</summary>
    public void OrderCurrentTeam(IReadOnlyList<int> order)
    {
        if (State != ArcadeCampaignState.Playing || Current!.PlayerTeam is not { } team || picks is null)
            throw new InvalidOperationException("There is no Arcade team to reorder.");
        if (order.Count != picks.Length || order.Any(index => index < 0 || index >= picks.Length) ||
            order.Distinct().Count() != picks.Length)
            throw new ArgumentException("The order must contain every player team member exactly once.", nameof(order));
        var arranged = Reorder(team, order);
        playerRoster = ReorderRoster(playerRoster, order);
        Current = Current with
        {
            Player = arranged.Members[0].DefinitionPath, PlayerTeam = arranged,
            MusicOverrides = MusicForCurrentOrder(),
        };
    }

    public void ShuffleCurrentOpponentTeam()
    {
        if (State != ArcadeCampaignState.Playing || Current!.OpponentTeam is not { Members.Count: > 1 } team)
            return;
        int[] order = Enumerable.Range(0, team.Members.Count).ToArray();
        Shuffle(order);
        var arranged = Reorder(team, order);
        var lead = arranged.Members[0];
        opponentRoster = ReorderRoster(opponentRoster, order);
        Current = Current with
        {
            Opponent = lead.DefinitionPath, OpponentPalette = lead.Palette, Ai = lead.AiLevel, OpponentTeam = arranged,
            MusicOverrides = MusicForCurrentOrder(),
        };
    }

    private static ArcadeTeam Reorder(ArcadeTeam team, IReadOnlyList<int> order)
    {
        var members = order.Select((index, slot) => team.Members[index] with { AiLevel = team.Members[slot].AiLevel }).ToArray();
        return new(team.Mode, Array.AsReadOnly(members));
    }

    private static IReadOnlyList<SelectRosterCharacter> ReorderRoster(IReadOnlyList<SelectRosterCharacter> roster,
        IReadOnlyList<int> order) => Array.AsReadOnly(order.Select(index => roster[index]).ToArray());

    private IReadOnlyList<SelectRosterCharacter> SelectedPlayerRoster() =>
        picks is null ? [player] : Array.AsReadOnly(picks.Select(pick => pick.Character).ToArray());

    private MatchMusicOverrides? MusicForCurrentOrder() => SelectRoster.TeamMusic(stageMusic, playerRoster, opponentRoster);

    private ArcadeTeam? BuildTeam() => picks is null ? null :
        new(playerFormat, Array.AsReadOnly(picks.Select(BuildMember).ToArray()));

    private ArcadeTeamMember BuildMember(ArcadeCampaignDefinition.Pick pick, int index)
    {
        // start.f_remapAI leaves cooperative members human-controlled, including Simul partners.
        float ai = !cooperative && playerFormat == TeamMode.Simul && index > 0
            ? AiLevel(pick.Character, encounterNumber) ?? 0
            : 0;
        return new(pick.Character.DefinitionPath!, pick.Palette, ai);
    }

    private void Advance()
    {
        if (opponents.Count == 0 && repeatRoster)
            PlanRoster();
        if (!opponents.TryPeek(out var lineup))
        {
            Finish(ArcadeCampaignState.Cleared);
            return;
        }

        // default.lua shuffles the generated team before passing it to launchFight.
        var opponentsForMatch = (ArcadeCampaignDefinition.Candidate[])lineup.Clone();
        Shuffle(opponentsForMatch);
        var opponent = opponentsForMatch[0];
        var (key, stages) = definition.StagesFor(opponent);
        if (stages.Count == 0)
            throw new InvalidOperationException($"No Arcade stage is available for '{opponent.Character.Reference}'.");
        // launchFight chooses the opponent palette before it consumes any stage-shuffle draws.
        int nextNumber = encounterNumber + 1;
        var assigned = new List<ArcadeCampaignDefinition.Pick>(picks ?? [new(player, playerPalette)]);
        var opponentsPicked = new List<ArcadeTeamMember>(opponentsForMatch.Length);
        foreach (var candidate in opponentsForMatch)
        {
            int palette = picks is null && opponentsForMatch.Length == 1
                ? definition.SelectOpponentPalette(candidate, player, playerPalette, random)
                : definition.SelectOpponentPalette(candidate, assigned, random);
            opponentsPicked.Add(new(candidate.Character.DefinitionPath!, palette, AiLevel(candidate.Character, nextNumber) ?? 0));
            assigned.Add(new(candidate.Character, palette));
        }
        var stage = stages[stageBags.NextIndex(key, stages.Count, random)];
        opponents.Dequeue();
        selectedOpponentTeam = opponentFormat == TeamMode.Single ? null : new(opponentFormat, opponentsPicked.AsReadOnly());
        stageMusic = stage.MusicOptions;
        playerRoster = SelectedPlayerRoster();
        opponentRoster = selectedOpponentRoster = Array.AsReadOnly(
            opponentsForMatch.Select(candidate => candidate.Character).ToArray());
        Current = new(++encounterNumber, player.DefinitionPath!, opponent.Character.DefinitionPath!, stage.DefinitionPath,
            AiLevel(opponent.Character, nextNumber), opponent.Character.Time, opponent.Character.Rounds)
        {
            InitialWinStreaks = winStreaks,
            // f_prefightHUD reads results only through matchNo - 1, also after a retry.
            InitialScores = encounterNumber == 1 ? default : settledScores[encounterNumber - 2],
            OpponentPalette = opponentsPicked[0].Palette,
            PlayerTeam = BuildTeam(),
            OpponentTeam = selectedOpponentTeam,
            MusicOverrides = MusicForCurrentOrder(),
            ShowVersus = opponentsForMatch.All(candidate => SelectRoster.Integer(candidate.Character.Parameters, "vsscreen") != 0),
        };
        State = ArcadeCampaignState.Playing;
    }

    private void PlanRoster()
    {
        repeatRoster = definition.AppendOpponents(player, random, opponents, opponentFormat, opponentSize);
        int rosterSize = encounterNumber + opponents.Count + (repeatRoster ? 1 : 0);
        aiLevels?.Plan(encounterNumber + 1, rosterSize);
    }

    private float? AiLevel(SelectRosterCharacter character, int number) =>
        character.Ai is { } authored ? Math.Clamp(authored, 0, 8) : aiLevels?.At(number);

    private void Shuffle<T>(T[] values)
    {
        for (int index = values.Length - 1; index > 0; index--)
        {
            int other = random.Range(0, index);
            (values[index], values[other]) = (values[other], values[index]);
        }
    }

    private void Finish(ArcadeCampaignState state)
    {
        State = state;
        Current = null;
    }
}
