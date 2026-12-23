// Ikemen GO v1.0.0 main.lua survival/survivalcoop and start.lua f_makeRoster, f_matchPersistence and f_setRounds.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public sealed record SurvivalEncounter(SelectRosterCharacter Opponent, int Palette, float Difficulty)
{
    public ArcadeTeam? OpponentTeam { get; init; }
    internal IReadOnlyList<SelectRosterCharacter> OpponentRoster { get; init; } = [];
}

/// <summary>The selected team, stage and successive CPU lineups of a Survival run.</summary>
public sealed class SurvivalCampaign
{
    private readonly DesktopStartupPlan startup;
    private CombatRandom random;
    private readonly CampaignAiLevels aiLevels;
    private readonly IReadOnlyList<int> limits;
    private readonly Dictionary<int, SelectRosterCharacter[]> orders;
    private readonly Queue<SelectRosterCharacter[]> queued = new();
    private readonly TeamMode playerMode, opponentMode;
    private readonly int opponentSize;
    private readonly (SelectRosterCharacter Fighter, int Palette)[] picks;
    private readonly IReadOnlyList<string> stageMusic;
    private readonly int?[] startingLife;
    private IReadOnlyDictionary<int, int>? startingPower;
    private MatchScoreTotals startingScores;
    private bool repeatRoster, awaitingSynchronizedEncounter;
    private bool continueRoundMusic;
    private int turnsOffset;

    public SurvivalCampaign(DesktopStartupPlan startup, SelectRosterCharacter player, int palette, string stage, int seed)
        : this(startup, SelectRoster.Load(startup), [(player, palette)], TeamMode.Single, TeamMode.Single, 1, stage, new(seed),
            "survival") { }

    public SurvivalCampaign(DesktopStartupPlan startup, IReadOnlyList<MatchFighterSource> players, TeamMode playerMode,
        TeamMode opponentMode, int opponentSize, string stage, int seed, bool cooperative = false)
        : this(startup, SelectRoster.Load(startup), players, playerMode, opponentMode, opponentSize, stage, seed,
            cooperative ? "survivalcoop" : "survival") { }

    public static SurvivalCampaign OpenNetplay(DesktopStartupPlan startup, IReadOnlyList<MatchFighterSource> players,
        TeamMode playerMode, TeamMode opponentMode, int opponentSize, string? stage, int seed) =>
        new(startup, SelectRoster.Load(startup), players, playerMode, opponentMode, opponentSize, stage, seed,
            "netplaysurvivalcoop");

    /// <summary>Starts Survival with the selected roster rows, including alternate rows for the same DEF.</summary>
    public static SurvivalCampaign OpenSelected(DesktopStartupPlan startup,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> players,
        TeamMode playerMode, TeamMode opponentMode, int opponentSize, ScreenpackStagePortrait stage, int seed, bool cooperative) =>
        new(startup, SelectRoster.Load(startup), players.ToArray(), playerMode, opponentMode, opponentSize,
            stage.Path, new(seed), cooperative ? "survivalcoop" : "survival", stage.RosterEntry);

    /// <summary>Starts local Survival with the stage menu and its shared selection random stream.</summary>
    public static SurvivalCampaign OpenFromStageMenu(DesktopStartupPlan startup,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> players, TeamMode playerMode,
        TeamMode opponentMode, int opponentSize, ScreenpackStageSelection stages,
        SynchronizedVersusSelection selection, bool cooperative) =>
        new(startup, SelectRoster.Load(startup), players.ToArray(), playerMode, opponentMode, opponentSize,
            null, selection.SharedRandom, cooperative ? "survivalcoop" : "survival",
            confirmStage: () => selection.ConfirmStage(stages));

    public static SurvivalCampaign OpenNetplaySelected(DesktopStartupPlan startup,
        IReadOnlyList<(SelectRosterCharacter Fighter, int Palette)> players,
        TeamMode playerMode, TeamMode opponentMode, int opponentSize, ScreenpackStagePortrait? stage, int seed) =>
        new(startup, SelectRoster.Load(startup), players.ToArray(), playerMode, opponentMode, opponentSize,
            stage?.Path, new(seed), "netplaysurvivalcoop", stage?.RosterEntry);

    private SurvivalCampaign(DesktopStartupPlan startup, SelectRoster roster, IReadOnlyList<MatchFighterSource> players,
        TeamMode playerMode, TeamMode opponentMode, int opponentSize, string? stage, int seed, string mode)
        : this(startup, roster, ResolvePicks(roster, players), playerMode, opponentMode, opponentSize, stage, new(seed), mode) { }

    private SurvivalCampaign(DesktopStartupPlan startup, SelectRoster roster, (SelectRosterCharacter Fighter, int Palette)[] picks,
        TeamMode playerMode, TeamMode opponentMode, int opponentSize, string? stage, CombatRandom random, string mode,
        SelectRosterStage? selectedStage = null, Func<ScreenpackStagePortrait?>? confirmStage = null)
    {
        ModeName = mode;
        if (!CampaignLineup.ValidTeamSize(playerMode, picks.Length) ||
            IsCooperative && playerMode is not (TeamMode.Simul or TeamMode.Tag))
            throw new ArgumentException($"Invalid {playerMode} Survival player lineup.", nameof(picks));
        if (!CampaignLineup.ValidTeamSize(opponentMode, opponentSize))
            throw new ArgumentException($"Invalid {opponentMode} Survival opponent size.", nameof(opponentSize));

        this.startup = startup;
        this.playerMode = playerMode;
        this.opponentMode = opponentMode;
        this.opponentSize = opponentSize;
        this.picks = picks;
        Player = picks[0].Fighter.DefinitionPath ?? throw new ArgumentException("Survival requires a resolved player.", nameof(picks));
        Palette = picks[0].Palette;
        startingLife = new int?[picks.Length];
        this.random = random;
        limits = roster.SurvivalMaxMatches(ModeName, picks[0].Fighter.MaxMatchesProfile, opponentMode);
        var candidates = roster.Characters.Where(character => character.DefinitionPath is not null).ToArray();
        // f_getOrderChars chooses an entire mode table, then falls back to ordersurvival.
        string orderKey = "order" + mode;
        orders = IsCooperative && candidates.Any(character => SelectRoster.Integer(character.Parameters, orderKey).HasValue)
            ? candidates.Where(character => SelectRoster.Integer(character.Parameters, orderKey).HasValue)
                .GroupBy(character => SelectRoster.Integer(character.Parameters, orderKey)!.Value)
                .ToDictionary(group => group.Key, group => group.ToArray())
            : candidates.GroupBy(character => character.OrderSurvival).ToDictionary(group => group.Key, group => group.ToArray());
        aiLevels = new(startup.Configuration, survival: true);
        FillRoster();
        Advance();
        // launchFight picks a Random stage only after the roster and the first CPU palette are ready.
        var confirmedStage = confirmStage is not null ? confirmStage()
            : stage is null ? new ScreenpackStageSelection(startup, roster, randomMode: 1).Confirm(random) : null;
        Stage = stage ?? confirmedStage?.Path
            ?? throw new InvalidOperationException("There are no selectable Survival stages.");
        stageMusic = (selectedStage ?? confirmedStage?.RosterEntry ??
            roster.Stages.FirstOrDefault(entry => SameFighter(entry.DefinitionPath, Stage)))?.MusicOptions ?? [];
    }

    public string Player { get; }
    public int Palette { get; }
    public string Stage { get; }
    public bool IsCooperative => ModeName is "survivalcoop" or "netplaysurvivalcoop";
    public string ModeName { get; }
    public int MatchNumber { get; private set; }
    public int MatchesWon { get; private set; }
    public int? PlayerStartingLife => startingLife[0];
    public MatchWinStreaks WinStreaks { get; private set; }
    public SurvivalEncounter? Current { get; private set; }
    public int RngState => random.State;

    public ArcadeTeam PlayerTeam => new(playerMode, Array.AsReadOnly(picks.Select((pick, index) => new ArcadeTeamMember(
        pick.Fighter.DefinitionPath!, pick.Palette,
        !IsCooperative && index > 0 && playerMode == TeamMode.Simul ? Difficulty(pick.Fighter) : 0)).ToArray()));

    public QuickVersusMatch LoadBattle(int playerInput, MatchWinCounts initialWinCounts = default) =>
        LoadBattle(playerInput, initialWinCounts, combatParameters: null);

    /// <summary>Loads the current encounter with optional battle timing overrides.</summary>
    public QuickVersusMatch LoadBattle(int playerInput, MatchWinCounts initialWinCounts, CombatParameters? combatParameters)
    {
        var encounter = RequireEncounter();
        var flags = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["-p1"] = Player,
            ["-p2"] = encounter.Opponent.DefinitionPath!,
            ["-s"] = Stage,
            ["-p1.pal"] = Palette.ToString(CultureInfo.InvariantCulture),
            ["-p2.pal"] = encounter.Palette.ToString(CultureInfo.InvariantCulture),
            ["-p1.input"] = playerInput.ToString(CultureInfo.InvariantCulture),
            ["-p2.ai"] = encounter.Difficulty.ToString(CultureInfo.InvariantCulture),
            ["-rounds"] = "1",
            ["-draws"] = "0",
        };
        if (encounter.Opponent.Time is { } time) flags["-time"] = time.ToString(CultureInfo.InvariantCulture);
        var context = new MatchModeContext(MatchNumber, 2)
        {
            Name = ModeName,
            PersistLife = true,
            PersistMusic = true,
            ContinueRoundMusic = continueRoundMusic,
            PersistRounds = true,
            Player1StartingLife = PlayerStartingLife,
            Player1TeamStartingLife = MatchesWon == 0 ? null : startingLife,
            StartingPowerBySlot = startingPower,
            Player1TurnsOffset = turnsOffset,
            InitialScores = startingScores,
            InitialWinCounts = initialWinCounts,
        };
        // RequiredWins gives Turns opponent size precedence over the Survival one-round setting.
        var music = SelectRoster.TeamMusic(stageMusic, picks.Select(pick => pick.Fighter), encounter.OpponentRoster);
        return QuickVersusMatch.LoadCampaignTeams(startup, flags, WinStreaks, context, PlayerTeam, encounter.OpponentTeam,
            preserveSoloTeam: true, combatParameters: combatParameters, musicOverrides: music);
    }

    public bool RecordResult(FightingMatch battle)
    {
        ArgumentNullException.ThrowIfNull(battle);
        RequireEncounter();
        if (battle.ModeContext is not { } context || context.Name != ModeName || context.MatchNumber != MatchNumber)
            throw new InvalidOperationException("The battle is not this Survival encounter.");
        int winner = battle.WinnerTeam ?? throw new InvalidOperationException("The Survival battle has not settled.");
        if (ModeName != "netplaysurvivalcoop") random.Reseed(battle.RngState);
        if (winner == 1)
        {
            continueRoundMusic = battle.CanContinueRoundMusic;
            // start.f_prefightHUD seeds the next encounter with the preceding settled score totals.
            startingScores = battle.RecordedScores;
            // Go initChars keeps the previous slot's meter on a Survival win, including a replacement CPU fighter.
            startingPower = battle.CaptureSlotPower();
            var (remaining, elapsed) = battle.SurvivalRoundTimer;
            var options = new DesktopGameplayOptions(startup);
            double recoveryBase = options.GetFloat(DesktopGameplayOption.TurnsRecoveryBase);
            double recoveryBonus = options.GetFloat(DesktopGameplayOption.TurnsRecoveryBonus);
            foreach (var fighter in battle.SurvivalPlayerLife())
            {
                int index = fighter.MemberIndex;
                if (!fighter.KnockedOut || fighter.Life > 0)
                    startingLife[index] = fighter.Life;
                else if (playerMode == TeamMode.Turns && !IsCooperative)
                {
                    startingLife[index] = 0;
                    turnsOffset = Math.Max(turnsOffset, index + 1);
                }
                else
                {
                    double bonus = fighter.MaximumLife * recoveryBonus / 100;
                    double recovery = fighter.MaximumLife * recoveryBase / 100 + Math.Floor(
                        (double)remaining / (remaining + (double)elapsed) * bonus + .5);
                    startingLife[index] = double.IsFinite(recovery) ? (int)Math.Clamp(recovery, 1, int.MaxValue) : 1;
                }
            }
        }
        return Finish(winner, battle.WinStreaks);
    }

    public bool RecordResult(int winner, int playerLife, MatchWinStreaks winStreaks)
    {
        RequireEncounter();
        if (playerMode != TeamMode.Single)
            throw new InvalidOperationException("Team Survival requires a per-member battle result.");
        if (winner == 1) startingLife[0] = playerLife;
        continueRoundMusic = false;
        startingPower = null;
        return Finish(winner, winStreaks);
    }

    private SurvivalEncounter RequireEncounter() => Current
        ?? throw new InvalidOperationException("There is no active Survival match.");

    /// <summary>Opens the next online encounter with the seed agreed after the previous match.</summary>
    public void AdvanceAfterSynchronization(int seed)
    {
        if (!awaitingSynchronizedEncounter)
            throw new InvalidOperationException("Survival is not waiting for the next synchronized encounter.");
        awaitingSynchronizedEncounter = false;
        random = new(seed);
        Advance();
    }

    private bool Finish(int winner, MatchWinStreaks winStreaks)
    {
        if (winner != 1)
        {
            Current = null;
            return false;
        }

        MatchesWon++;
        WinStreaks = winStreaks;
        if (ModeName == "netplaysurvivalcoop")
        {
            // Go synchronizes as game() returns, before default.lua draws the next palette and lineup.
            Current = null;
            awaitingSynchronizedEncounter = queued.Count > 0 || repeatRoster;
            return awaitingSynchronizedEncounter;
        }
        Advance();
        return Current is not null;
    }

    private void Advance()
    {
        if (queued.Count == 0 && repeatRoster) FillRoster();
        if (!queued.TryDequeue(out var lineup))
        {
            Current = null;
            return;
        }

        MatchNumber++;
        CampaignLineup.Shuffle(lineup, random);
        // Online Survival leaves main.rotationChars off, so f_selectPal uses the normal CPU color option.
        string colorOption = ModeName == "netplaysurvivalcoop" ? "AI.RandomColor" : "AI.SurvivalColor";
        bool randomizeColor = startup.Configuration.GetFlag("Arcade", colorOption);
        var team = new List<ArcadeTeamMember>(lineup.Length);
        foreach (var opponent in lineup)
        {
            string path = opponent.DefinitionPath!;
            var assigned = picks.Where(pick => SameFighter(pick.Fighter.DefinitionPath, path)).Select(pick => pick.Palette)
                .Concat(team.Where(member => SameFighter(member.DefinitionPath, path)).Select(member => member.Palette)).ToHashSet();
            int palette = CampaignLineup.SelectPalette(SelectPortraits.Load(startup, path), assigned, randomizeColor, random);
            team.Add(new(path, palette, Difficulty(opponent)));
        }
        Current = new(lineup[0], team[0].Palette, team[0].AiLevel)
        {
            OpponentTeam = new(opponentMode, team.AsReadOnly()),
            OpponentRoster = Array.AsReadOnly(lineup),
        };
    }

    private float Difficulty(SelectRosterCharacter fighter) =>
        Math.Clamp(fighter.Ai ?? aiLevels.At(Math.Max(1, MatchNumber)), 0, 8);

    private void FillRoster()
    {
        repeatRoster = CampaignLineup.AppendLineups(limits, orders, random, opponentSize,
            character => SelectRoster.Integer(character.Parameters, "single") == 1, queued.Enqueue);
        aiLevels.Plan(MatchNumber + 1, MatchNumber + queued.Count + (repeatRoster ? 1 : 0));
    }

    private static (SelectRosterCharacter Fighter, int Palette)[] ResolvePicks(SelectRoster roster,
        IReadOnlyList<MatchFighterSource> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        return players.Select(player =>
        {
            string? path = player.DefinitionPath?.Replace('\\', '/');
            var fighter = roster.Characters.FirstOrDefault(character =>
                character.DefinitionPath is not null && !character.Excluded && SameFighter(character.DefinitionPath, path));
            return (fighter ?? throw new ArgumentException(
                $"Character '{path}' cannot be selected for Survival.", nameof(players)), player.Palette ?? 1);
        }).ToArray();
    }

    private static bool SameFighter(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
