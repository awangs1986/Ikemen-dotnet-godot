using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core;

public sealed record QuickVersusPlayer(float AiLevel, int Input, int Palette);

/// <summary>The two active slots, selected teams, rules and output of a native versus match.</summary>
public sealed partial record QuickVersusMatch(MatchDefinition Definition, QuickVersusPlayer Player1,
    QuickVersusPlayer Player2, string? LogPath)
{
    // Ikemen GO v1.0.0 external/script/main.lua main.f_commandLine and Select.AddChar.
    public static QuickVersusMatch Load(DesktopStartupPlan startup, IReadOnlyDictionary<string, string>? options = null) =>
        Load(startup, options, default);

    public static QuickVersusMatch Load(DesktopStartupPlan startup, IReadOnlyDictionary<string, string>? options,
        MatchWinStreaks initialWinStreaks, MatchModeContext? modeContext = null) =>
        Load(startup, options, initialWinStreaks, modeContext, combatParameters: null);

    /// <summary>Loads a desktop match with the timing parameters supplied by its native game mode.</summary>
    public static QuickVersusMatch Load(DesktopStartupPlan startup, IReadOnlyDictionary<string, string>? options,
        MatchWinStreaks initialWinStreaks, MatchModeContext? modeContext, CombatParameters? combatParameters,
        MatchMusicOverrides? musicOverrides = null)
    {
        var flags = options ?? startup.CommandLine;
        return modeContext is null
            ? LoadCommandLine(startup, flags, initialWinStreaks, combatParameters, musicOverrides)
            : LoadSelected(startup, flags, initialWinStreaks, modeContext, null, null, null, null,
                null, null, combatParameters, musicOverrides);
    }

    internal static QuickVersusMatch LoadCampaignTeams(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchWinStreaks initialWinStreaks, MatchModeContext context, ArcadeTeam? player, ArcadeTeam? opponent,
        bool preserveSoloTeam = false, MatchMusicOverrides? musicOverrides = null, CancellationToken cancellationToken = default,
        CombatParameters? combatParameters = null)
    {
        return LoadSelected(startup, flags, initialWinStreaks, context,
            Partners(player, TeamMode.Turns, member => new TurnsReserve(member.DefinitionPath, member.Palette)),
            Partners(opponent, TeamMode.Turns, member => new TurnsReserve(member.DefinitionPath, member.Palette)),
            Partners(player, TeamMode.Simul, member => new SimulPartner(member.DefinitionPath, member.Palette, member.AiLevel)),
            Partners(opponent, TeamMode.Simul, member => new SimulPartner(member.DefinitionPath, member.Palette, member.AiLevel)),
            Partners(player, TeamMode.Tag, member => new TagPartner(member.DefinitionPath, member.Palette, member.AiLevel)),
            Partners(opponent, TeamMode.Tag, member => new TagPartner(member.DefinitionPath, member.Palette, member.AiLevel)),
            combatParameters, musicOverrides, cancellationToken);

        T[]? Partners<T>(ArcadeTeam? team, TeamMode mode, Func<ArcadeTeamMember, T> convert) =>
            team?.Mode == mode && (mode == TeamMode.Turns || preserveSoloTeam || team.Members.Count > 1)
                ? team.Members.Skip(1).Select(convert).ToArray() : null;
    }

    /// <summary>Loads a menu matchup with its active partners or ordered Turns reserves.</summary>
    public static QuickVersusMatch LoadSelected(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchWinStreaks initialWinStreaks, MatchModeContext? modeContext,
        IReadOnlyList<TurnsReserve>? firstTurnsReserves, IReadOnlyList<TurnsReserve>? secondTurnsReserves,
        IReadOnlyList<SimulPartner>? firstSimulPartners = null, IReadOnlyList<SimulPartner>? secondSimulPartners = null,
        IReadOnlyList<TagPartner>? firstTagPartners = null, IReadOnlyList<TagPartner>? secondTagPartners = null) =>
        LoadSelected(startup, flags, initialWinStreaks, modeContext, firstTurnsReserves, secondTurnsReserves,
            firstSimulPartners, secondSimulPartners, firstTagPartners, secondTagPartners, combatParameters: null);

    /// <summary>Loads a selected matchup using the game-supplied timing parameters for both teams.</summary>
    public static QuickVersusMatch LoadSelected(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchWinStreaks initialWinStreaks, MatchModeContext? modeContext,
        IReadOnlyList<TurnsReserve>? firstTurnsReserves, IReadOnlyList<TurnsReserve>? secondTurnsReserves,
        IReadOnlyList<SimulPartner>? firstSimulPartners, IReadOnlyList<SimulPartner>? secondSimulPartners,
        IReadOnlyList<TagPartner>? firstTagPartners, IReadOnlyList<TagPartner>? secondTagPartners,
        CombatParameters? combatParameters, MatchMusicOverrides? musicOverrides = null, CancellationToken cancellationToken = default)
        => LoadMatch(startup, flags, initialWinStreaks, modeContext, firstTurnsReserves, secondTurnsReserves,
            firstSimulPartners, secondSimulPartners, firstTagPartners, secondTagPartners, combatParameters, musicOverrides,
            cancellationToken);

    private static QuickVersusMatch LoadMatch(DesktopStartupPlan startup, IReadOnlyDictionary<string, string> flags,
        MatchWinStreaks initialWinStreaks, MatchModeContext? modeContext,
        IReadOnlyList<TurnsReserve>? firstTurnsReserves, IReadOnlyList<TurnsReserve>? secondTurnsReserves,
        IReadOnlyList<SimulPartner>? firstSimulPartners, IReadOnlyList<SimulPartner>? secondSimulPartners,
        IReadOnlyList<TagPartner>? firstTagPartners, IReadOnlyList<TagPartner>? secondTagPartners,
        CombatParameters? combatParameters, MatchMusicOverrides? musicOverrides, CancellationToken cancellationToken,
        QuickVersusPlayer? selectedFirst = null, QuickVersusPlayer? selectedSecond = null, bool commandLine = false,
        int? cliTagClockTeamSize = null, bool cliUsesRoundCount = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (flags.ContainsKey("-ip")) throw new NotSupportedException("The native quick versus mode does not yet implement -ip.");
        bool turns = firstTurnsReserves is not null || secondTurnsReserves is not null;
        bool simul = firstSimulPartners is not null || secondSimulPartners is not null;
        bool tag = firstTagPartners is not null || secondTagPartners is not null;
        // The original early command-line branch loads the fight screen before the motif's dialogue.
        modeContext ??= new MatchModeContext(1, 1) { Name = "quickvs", SuppressDialogue = true };
        modeContext = modeContext.Value with
        {
            // Command-line players were resolved before the module callbacks. Re-reading their
            // original flags here would undo both replacements and explicit removals by a module.
            Player1StartingStats = commandLine ? modeContext.Value.Player1StartingStats :
                StartingStats(flags, "-p1.") ?? modeContext.Value.Player1StartingStats,
            Player2StartingStats = commandLine ? modeContext.Value.Player2StartingStats :
                StartingStats(flags, "-p2.") ?? modeContext.Value.Player2StartingStats,
            MaximumPower = modeContext.Value.MaximumPower || flags.ContainsKey("-maxpowermode") ||
                startup.CommandLine.ContainsKey("-maxpowermode")
        };
        var config = startup.Configuration;
        var gameplay = new DesktopGameplayOptions(startup);
        var search = new CharacterFileSearch(startup.ContentRoot);
        string p1 = flags["-p1"], p2 = flags["-p2"];
        var player1 = selectedFirst ?? Player(flags, 1, 1);
        int secondPalette = p1 == p2 && player1.Palette == 1 ? 2 : 1;
        var player2 = selectedSecond ?? Player(flags, 2, secondPalette);

        string stage = config.GetValue("Debug", "StartStage");
        if (flags.TryGetValue("-s", out var choice))
        {
            // The original -s flag first locates the supplied file, then calls AddStage.
            // Keep the candidate spelling so AddStage can inspect the archive if it is a ZIP.
            // argv has already been tokenized, so quotes still present are part of the filename.
            string stageName = (commandLine ? choice : CharacterIni.Unquote(choice.Trim(), files: true))
                .Replace('\\', '/');
            foreach (string candidate in new[] { stageName, "stages/" + stageName, "stages/" + stageName + ".def" })
            {
                if (candidate.Length > 0 && DesktopMotifFile.Find(startup.ContentRoot, candidate) is not null)
                {
                    stage = candidate;
                    break;
                }
            }
        }

        string stageDefinition = DesktopMotifFile.ResolveStageDefinition(startup.ContentRoot, stage, out var stageError)
            ?? throw new FileNotFoundException(stageError ?? $"Quick Versus stage definition not found: '{stage}'.", stage);
        string fight = ScreenpackAssets.ResolveFightDefinition(startup,
            flags.GetValueOrDefault("-fight") ?? startup.CommandLine.GetValueOrDefault("-fight"),
            early: modeContext.Value.IsEarlyQuickVersus);
        // With active partners, the opposing team mode supplies each side's default.
        // A CLI matchup with two Turns sides uses only opposing team sizes.
        bool needsMatchWins = !commandLine || cliUsesRoundCount;
        int? matchWins = needsMatchWins && (flags.ContainsKey("-rounds") || !simul && !tag)
            ? checked((int)Number(flags, "-rounds", config.GetInt("Options", "Match.Wins"), stock: commandLine))
            : null;
        // main.f_commandLine disables asynchronous loading only after any motif roster
        // has registered. Never write this temporary value back to the launcher or
        // overwrite host-authoritative replay and peer settings.
        var scriptConfiguration = config;
        if (commandLine && startup.LaunchMode == DesktopLaunchMode.QuickVersus &&
            !config.IsSessionConfiguration && !startup.CommandLine.ContainsKey("-ip") && startup.BootLoadingMode != 0)
        {
            scriptConfiguration = config.Snapshot();
            scriptConfiguration.SetOption("Config", "BootLoadingMode", "0");
        }
        var definition = MatchDefinition.Load(startup.ContentRoot, Fighter(search, p1), Fighter(search, p2),
            stageDefinition, fight,
            DesktopStartup.ExistingFile(startup.ContentRoot, startup.ConfigPath)
                // Preserve loose files (even below a directory ending in .zip). A real member
                // must also reach the match reader and its replay resource manifest.
                ?? (DesktopMotifFile.ArchiveSeparator(DesktopStartup.Slash(startup.ConfigPath)) >= 0
                    ? DesktopMotifFile.Find(startup.ContentRoot, startup.ConfigPath) : null)
                ?? DesktopStartup.ExistingFile(startup.ContentRoot, "resources/defaultConfig.ini"),
            roundTimeTicks: null,
            matchWins: matchWins,
            maxDraws: checked((int)Number(flags, "-draws", config.GetInt("Options", "Match.MaxDrawGames"), stock: commandLine)),
            motifDefinition: startup.MotifPath, roundTimeCounts: Number(flags, "-time", config.GetInt("Options", "Time"), stock: commandLine),
            legacyDirectionalInput: false, lifePercentage: gameplay.LifePercentage,
            player1Palette: player1.Palette, player2Palette: player2.Palette,
            initialWinStreaks: initialWinStreaks == default ? null : initialWinStreaks, modeContext: modeContext,
            autoGuard: config.GetFlag("Options", "AutoGuard"),
            dizzy: config.GetFlag("Options", "Dizzy"),
            guardBreak: config.GetFlag("Options", "GuardBreak"),
            turnsRecoveryBase: gameplay.GetFloat(DesktopGameplayOption.TurnsRecoveryBase),
            turnsRecoveryBonus: gameplay.GetFloat(DesktopGameplayOption.TurnsRecoveryBonus),
            redLife: config.GetFlag("Options", "RedLife"),
            sessionConfiguration: config.IsSessionConfiguration || turns || simul || tag ? config : null,
            player1TurnsReserves: firstTurnsReserves, player2TurnsReserves: secondTurnsReserves,
            player1SimulPartners: firstSimulPartners, player2SimulPartners: secondSimulPartners,
            player1TagPartners: firstTagPartners, player2TagPartners: secondTagPartners,
            combatParameters: combatParameters, musicOverrides: musicOverrides, cancellationToken: cancellationToken,
            deferTurnsMembers: true,
            // Go sets scrrect from the process flags before the script changes any live options.
            // Do not substitute the local display for a replay or a peer's session settings.
            quickCanvasAspect: commandLine && startup.LaunchMode == DesktopLaunchMode.QuickVersus &&
                !config.IsSessionConfiguration && !turns && !simul && !tag && !startup.CommandLine.ContainsKey("-ip") &&
                (startup.CommandLine.ContainsKey("-width") || startup.CommandLine.ContainsKey("-height")) &&
                startup.Video is { GameWidth: > 0, GameHeight: > 0 }
                    ? startup.Video.GameWidth / (float)startup.Video.GameHeight : null,
            stereoEffects: gameplay.Get(DesktopGameplayOption.StereoEffects) == 1,
            panningRange: gameplay.GetFloat(DesktopGameplayOption.PanningRange), preparedFightMedia: startup.BootFightMedia,
            quickTagClockTeamSize: cliTagClockTeamSize, scriptConfiguration: scriptConfiguration);
        if (definition.AssetHashes[definition.Setup.Motif!] != startup.MotifSha256)
            throw new InvalidDataException($"The selected motif changed after startup: {startup.MotifPath}.");
        // An explicit empty destination fails at write time, not as the content directory.
        string? log = flags.TryGetValue("-log", out var name)
            ? (name.Length == 0 ? name : Path.GetFullPath(name, startup.ContentRoot)) : null;
        return new(definition, player1, player2, log);
    }

    private static FighterStartingStats? StartingStats(IReadOnlyDictionary<string, string> flags, string prefix)
    {
        var stats = new FighterStartingStats(Read("life"), Read("lifeMax"), Read("power"),
            Read("dizzyPoints"), Read("guardPoints"));
        return stats == default ? null : stats;

        int? Read(string key)
        {
            if (!flags.TryGetValue(prefix + key, out var raw)) return null;
            // Quick VS passes tonumber's result to OverrideCharData, which reads its decimal integer prefix.
            if (!DesktopCommandLine.TryParseStockNumber(raw, out double number)) return null;

            // GopherLua emits an integer only when its double round-trips through int64.
            // Otherwise Go's shortest decimal uses scientific notation outside this interval.
            double magnitude = Math.Abs(number);
            bool wholeInt64 = number >= long.MinValue && number < -(double)long.MinValue && number == Math.Truncate(number);
            if (!wholeInt64 && (magnitude < .0001 || magnitude >= 1_000_000))
            {
                string shortest = magnitude.ToString("R", CultureInfo.InvariantCulture);
                int digit = shortest.AsSpan().IndexOfAnyInRange('1', '9');
                return Math.Sign(number) * (shortest[digit] - '0');
            }
            return (int)Math.Clamp(Math.Truncate(number), int.MinValue, int.MaxValue);
        }
    }

    private static string Fighter(CharacterFileSearch search, string selection)
    {
        string name = selection.Split(',', 2)[0].Trim().Replace('\\', '/');
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return DesktopMotifFile.ResolveSelectionArchive(search.Root, name, "chars", out var archiveError)
                ?? throw new FileNotFoundException(archiveError, name);
        if (!name.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
            name = name.Contains('/') ? name + ".def" : $"{name}/{name}.def";
        return RequiredFile(search, name, name.StartsWith("chars/", StringComparison.OrdinalIgnoreCase)
            ? ["", "data"] : ["", "chars", "data", "data/chars"]);
    }

    private static string RequiredFile(CharacterFileSearch search, string name, string[] directories)
    {
        var path = search.Find(name, directories) ?? throw new FileNotFoundException($"Quick Versus content not found: '{name}'.", name);
        return search.Relative(path);
    }

    private static QuickVersusPlayer Player(IReadOnlyDictionary<string, string> flags, int slot, int defaultPalette,
        bool commandLine = false)
    {
        string prefix = $"-p{slot}.";
        string colorFlag = prefix + "color", palFlag = prefix + "pal";
        // The original CLI tries its second alias when tonumber(color) returns nil.
        string paletteFlag = flags.TryGetValue(colorFlag, out var color) &&
            (!commandLine || DesktopCommandLine.TryParseStockNumber(color, out _) || !flags.ContainsKey(palFlag)) ? colorFlag : palFlag;
        int input = checked((int)Number(flags, prefix + "input", (slot - 1) % 2 + 1, stock: commandLine));
        int maximumInput = commandLine ? CommandLinePlayerLimit : 2;
        if (input < 1 || input > maximumInput)
            throw new ArgumentOutOfRangeException(prefix + "input", input, $"Input slots 1 through {maximumInput} are available.");
        return new((float)Math.Clamp(Number(flags, prefix + "ai", 0, stock: commandLine), 0, 8), input,
            checked((int)Number(flags, paletteFlag, defaultPalette, stock: commandLine)));
    }

    private static double Number(IReadOnlyDictionary<string, string> flags, string key, int fallback, bool stock = false)
    {
        if (!flags.TryGetValue(key, out var text)) return fallback;
        if (stock ? DesktopCommandLine.TryParseStockNumber(text, out var value) : TryFiniteNumber(text, out value))
            return value;
        throw new ArgumentException($"Quick Versus option {key} requires a number, received '{text}'.");
    }

    private static bool TryFiniteNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
