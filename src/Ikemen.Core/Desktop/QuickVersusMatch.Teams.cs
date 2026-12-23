using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core;

public sealed partial record QuickVersusMatch
{
    private const int CommandLinePlayerLimit = 12;
    private IReadOnlyDictionary<int, int>? QuickPartnerInputs { get; init; }
    private DesktopCommandLineMatch? CommandLineInvocation { get; init; }

    /// <summary>Return this invocation's real settlement to the module that observed the launch.</summary>
    public void NotifyCommandLineCompleted(FightingMatch battle) => CommandLineInvocation?.Deliver(battle);

    /// <summary>Whether the command-line match uses the fully initialized Screenpack.</summary>
    public bool UsesFullScreenpack { get; private init; }

    /// <summary>Session ticks not already accounted for by the launching host.</summary>
    public int StartupRefreshes { get; private init; }

    /// <summary>The command-line controller for an active teammate, when this was a Quick Versus launch.</summary>
    public int? GetQuickPartnerInput(int slot) => QuickPartnerInputs?.TryGetValue(slot, out int input) == true ? input : null;

    private sealed record CommandLineMember(string Character, QuickVersusPlayer Player, int SelectNumber);

    /// <summary>
    /// Starts a native game's direct match after it has loaded its motif and fight screen.
    /// Unlike a full screenpack launch, this does not register a selection roster, change
    /// the home side, or advance the clock for a title screen that never opened.
    /// </summary>
    public static QuickVersusMatch LoadAfterMotif(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        CombatParameters? combatParameters = null) =>
        LoadCommandLine(startup, flags, default, combatParameters, null, motifLoaded: true);

    /// <summary>Reuses the exact roster registered at the desktop's timed loading checkpoints.</summary>
    public static QuickVersusMatch LoadAfterScreenpack(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        SelectRoster roster, CombatParameters? combatParameters = null)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if (!flags.ContainsKey("-loadmotif"))
            throw new ArgumentException("A prepared Quick Versus roster requires -loadmotif.", nameof(flags));
        return LoadCommandLine(startup, flags, default, combatParameters, null, roster);
    }

    private static QuickVersusMatch LoadCommandLine(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchWinStreaks winStreaks, CombatParameters? combatParameters, MatchMusicOverrides? musicOverrides,
        SelectRoster? preparedRoster = null, bool motifLoaded = false)
    {
        var selected = new SortedDictionary<int, string>();
        foreach (var (key, value) in flags)
        {
            if (!key.StartsWith("-p", StringComparison.Ordinal) || key.AsSpan(2).IndexOfAnyExceptInRange('0', '9') >= 0 ||
                !int.TryParse(key.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)) continue;
            if (slot is < 1 or > CommandLinePlayerLimit)
                throw new InvalidDataException($"Invalid Quick Versus player number: {slot}.");
            selected.Add(slot, value);
        }
        if (!selected.ContainsKey(1) || !selected.ContainsKey(2))
            throw new InvalidDataException("Quick Versus requires both -p1 and -p2.");

        bool fullScreenpack = flags.ContainsKey("-loadmotif");
        var references = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int nextReference = fullScreenpack
            ? ReadScreenpackReferences(startup, preparedRoster ?? SelectRoster.Load(startup), references) : 0;
        var assignedPalettes = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var members = new SortedDictionary<int, CommandLineMember>();
        var startingStats = new Dictionary<int, FighterStartingStats>();
        var hooks = fullScreenpack ? startup.NativeModules?.Value : null;
        var hookPlayers = hooks is null ? null : new List<DesktopCommandLinePlayer>(selected.Count);
        var hookFlags = hooks is null ? null : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(flags));
        FighterStartingStats? firstStats = null, secondStats = null;
        foreach (var (slot, character) in selected)
        {
            if (!references.TryGetValue(character, out int reference)) references.Add(character, reference = nextReference++);
            if (!assignedPalettes.TryGetValue(character, out var palettes)) assignedPalettes.Add(character, palettes = []);
            int palette = Enumerable.Range(1, 12).FirstOrDefault(value => !palettes.Contains(value), 1);
            var player = Player(flags, slot, palette, commandLine: true);
            palettes.Add(player.Palette);
            members.Add(slot, new(character, player, reference));
            var stats = StartingStats(flags, $"-p{slot}.");
            if (hooks is not null)
            {
                var item = new DesktopCommandLinePlayer(slot, character, player, hookFlags!, stats ?? default);
                hooks.CommandLinePlayer.Run(item);
                hookPlayers!.Add(item);
            }
            else CaptureStats(slot, stats);
        }

        // The original folds each entry after all player callbacks, but before the aggregate hook.
        if (hookPlayers is not null)
            foreach (var item in hookPlayers)
                CaptureStats(item.Number, item.Overrides == default ? null : item.Overrides);

        void CaptureStats(int slot, FighterStartingStats? stats)
        {
            if (slot == 1) firstStats = stats;
            else if (slot == 2) secondStats = stats;
            else if (stats is { } partnerStats) startingStats.Add(slot, partnerStats);
        }

        var first = members.Where(member => member.Key % 2 == 1).Select(member => member.Value).ToArray();
        var second = members.Where(member => member.Key % 2 == 0).Select(member => member.Value).ToArray();
        var (firstMode, firstRuleMode) = ReadMode(1, first.Length);
        var (secondMode, secondRuleMode) = ReadMode(2, second.Length);
        int tagClockTeamSize = Math.Max(firstRuleMode == TeamMode.Tag ? first.Length : 1,
            secondRuleMode == TeamMode.Tag ? second.Length : 1);
        bool teamMatch = firstMode != TeamMode.Single || secondMode != TeamMode.Single;
        var selectNumbers = new Dictionary<int, int>();
        var partnerInputs = new Dictionary<int, int>();
        var context = new MatchModeContext(1, fullScreenpack ? 2 : 1)
        {
            // loadMotif supplies fields. Only the full command-line path calls main.f_default
            // to enable dialogue controllers through setMotifElements.
            Name = "quickvs", SuppressDialogue = !fullScreenpack,
            DirectMotifLoaded = motifLoaded && !fullScreenpack,
            Player1StartingStats = firstStats, Player2StartingStats = secondStats
        };
        if (teamMatch || fullScreenpack)
        {
            Register(first, 1, firstMode);
            Register(second, 2, secondMode);
            context = context with
            {
                TeamStartingStats = startingStats.Count == 0 ? null : startingStats,
                QuickSelectNumbers = selectNumbers,
                QuickWinsRequired = teamMatch ? new(WinsAgainst(secondRuleMode, second.Length), WinsAgainst(firstRuleMode, first.Length)) : null
            };
        }

        // main.f_commandLine runs after player overrides have been copied to loadStart parameters.
        DesktopCommandLineMatch? invocation = null;
        if (hooks is not null)
        {
            invocation = new(hookPlayers!.AsReadOnly(), hookFlags!, firstMode, secondMode);
            hooks.CommandLine.Run(invocation);
        }
        var match = LoadMatch(startup, flags, winStreaks, context,
            Partners(first, firstMode == TeamMode.Turns, (member, _) => new TurnsReserve(member.Character, member.Player.Palette)),
            Partners(second, secondMode == TeamMode.Turns, (member, _) => new TurnsReserve(member.Character, member.Player.Palette)),
            Partners(first, firstMode == TeamMode.Simul && first.Length > 1, (member, index) =>
                new SimulPartner(member.Character, member.Player.Palette, Ai(1, index))),
            Partners(second, secondMode == TeamMode.Simul && second.Length > 1, (member, index) =>
                new SimulPartner(member.Character, member.Player.Palette, Ai(2, index))),
            Partners(first, firstMode == TeamMode.Tag && first.Length > 1, (member, index) =>
                new TagPartner(member.Character, member.Player.Palette, Ai(1, index))),
            Partners(second, secondMode == TeamMode.Tag && second.Length > 1, (member, index) =>
                new TagPartner(member.Character, member.Player.Palette, Ai(2, index))),
            combatParameters, musicOverrides, default, first[0].Player, second[0].Player, commandLine: true,
            cliTagClockTeamSize: tagClockTeamSize,
            cliUsesRoundCount: firstRuleMode != TeamMode.Turns || secondRuleMode != TeamMode.Turns);
        return match with
        {
            CommandLineInvocation = invocation,
            QuickPartnerInputs = partnerInputs.Count == 0 ? null : new ReadOnlyDictionary<int, int>(partnerInputs),
            UsesFullScreenpack = fullScreenpack,
            // Timed loading was already recorded for a prepared desktop roster.
            StartupRefreshes = selected.Count + (fullScreenpack && preparedRoster is null ? 1 : 0)
        };

        (TeamMode Engine, TeamMode Rules) ReadMode(int side, int count)
        {
            double raw = Number(flags, $"-tmode{side}", 0, stock: true);
            if (raw == 0 && count > 1) raw = (int)TeamMode.Simul;

            // Stock Lua compares the original numeric value for timing and wins. Only
            // the native setTeamMode bridge truncates when assigning the engine enum.
            int mode = checked((int)raw);
            if (mode is < 0 or > 3) throw new InvalidDataException($"Invalid Quick Versus team mode: {mode}.");
            if (mode != (int)TeamMode.Turns && count > 4)
                throw new InvalidDataException($"Quick Versus side {side} cannot use {count} simultaneous characters.");
            return ((TeamMode)mode, raw == mode ? (TeamMode)mode : TeamMode.Single);
        }

        int WinsAgainst(TeamMode mode, int count)
        {
            if (mode == TeamMode.Turns) return count;
            string option = mode switch { TeamMode.Simul => "Simul.Match.Wins", TeamMode.Tag => "Tag.Match.Wins", _ => "Match.Wins" };
            return checked((int)Number(flags, "-rounds", startup.Configuration.GetInt("Options", option), stock: true));
        }

        void Register(CommandLineMember[] team, int side, TeamMode mode)
        {
            for (int index = 0; index < team.Length; index++)
            {
                // Selection compacts missing characters. CPU and input remaps retain their original slot numbers.
                int slot = side + index * 2;
                selectNumbers.Add(slot, team[index].SelectNumber);
                if (index > 0 && mode is (TeamMode.Simul or TeamMode.Tag))
                    partnerInputs.Add(slot, members.GetValueOrDefault(slot)?.Player.Input ?? slot);
            }
        }

        float Ai(int side, int index) => members.GetValueOrDefault(side + index * 2)?.Player.AiLevel ?? 0;

        T[]? Partners<T>(CommandLineMember[] team, bool use, Func<CommandLineMember, int, T> convert)
        {
            if (!use) return null;
            var search = new CharacterFileSearch(startup.ContentRoot);
            return team.Skip(1).Select((member, index) => convert(member with { Character = Fighter(search, member.Character) }, index + 1)).ToArray();
        }
    }

    private static int ReadScreenpackReferences(DesktopStartupPlan startup, SelectRoster roster, Dictionary<string, int> references)
    {
        var grid = RosterGridSettings.Load(
            key => startup.Motif.GetValue(startup.Language + ".Select Info", key),
            key => startup.Motif.GetValue("Select Info", key));
        int index = 0, occupiedCells = 0;
        foreach (var member in roster.Characters)
        {
            if (member.Excluded) continue;
            Register(member);
            occupiedCells = Math.Max(occupiedCells, member.Slot + 1);
        }
        // The original pads the grid before adding excluded characters and the Training fallback.
        index += Math.Max(0, checked(grid.Rows * grid.Columns) - occupiedCells);
        foreach (var member in roster.Characters)
            if (member.Excluded) Register(member);
        string training = startup.Configuration.GetValue("Config", "TrainingChar");
        if (training.Length != 0 && references.TryAdd(training, index)) index++;
        return index;

        void Register(SelectRosterCharacter member)
        {
            if (member.DefinitionPath is not null || member.Kind == SelectRosterEntryKind.Random)
                references[member.Reference] = index;
            index++;
        }
    }
}
