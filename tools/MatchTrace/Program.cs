using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

var flags = new Dictionary<string, string>();
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length || args[i] is not ("--root" or "--p1" or "--p2" or "--stage" or "--fight"
        or "--config" or "--motif" or "--input" or "--output" or "--details" or "--rounds" or "--round-ticks"
        or "--wins" or "--max-draws" or "--initial-streaks" or "--match-no" or "--home-team" or "--game-mode"
        or "--record" or "--replay" or "--intro" or "--intro-input" or "--suppress-dialogue" or "--combat-parameters"
        or "--effect-commands" or "--scenario" or "--core-binding" or "--snapshot-at" or "--branch-input" or "--branches")
        || !flags.TryAdd(args[i], args[i + 1])) return Usage();
}
if (flags.ContainsKey("--scenario") && flags.ContainsKey("--combat-parameters"))
{
    Console.Error.WriteLine("--scenario cannot use --combat-parameters. Use --input for local timing experiments.");
    return 2;
}
bool snapshotBranches = new[] { "--snapshot-at", "--branch-input", "--branches" }.Any(flags.ContainsKey);
if (!flags.ContainsKey("--root") || !flags.ContainsKey("--output")
    || new[] { "--input", "--replay", "--scenario" }.Count(flags.ContainsKey) != 1
    || (snapshotBranches && (!new[] { "--input", "--snapshot-at", "--branch-input", "--branches" }.All(flags.ContainsKey)
        || flags.ContainsKey("--record")))
    || (flags.ContainsKey("--core-binding") && !flags.ContainsKey("--scenario") && !snapshotBranches)
    || (flags.ContainsKey("--intro-input") && (!flags.ContainsKey("--intro") || flags.ContainsKey("--record") || flags.ContainsKey("--replay")))
    || (!flags.ContainsKey("--replay") && !new[] { "--p1", "--p2", "--stage", "--fight" }.All(flags.ContainsKey)))
    return Usage();
try
{
    var replay = flags.TryGetValue("--replay", out var replayPath) ? DiagnosticReplay.Read(replayPath) : null;
    var acceptance = flags.TryGetValue("--scenario", out var scenario)
        ? BehaviorAcceptanceRun.Open(scenario, flags["--output"]) : null;
    var tape = replay?.Tape ?? acceptance?.CreateEngineTape() ?? CombatInputTape.Read(flags["--input"]);
    var recordedMode = replay?.Match.ModeContext;
    MatchModeContext? modeContext = flags.ContainsKey("--match-no") || flags.ContainsKey("--home-team") ||
        flags.ContainsKey("--game-mode") || flags.ContainsKey("--suppress-dialogue")
        ? new MatchModeContext(flags.TryGetValue("--match-no", out var matchNo) ? int.Parse(matchNo) : recordedMode?.MatchNumber ?? 1,
              flags.TryGetValue("--home-team", out var homeTeam) ? int.Parse(homeTeam) : recordedMode?.HomeTeam ?? 1)
        {
            Name = flags.GetValueOrDefault("--game-mode") ?? recordedMode?.Name,
            PersistLife = recordedMode?.PersistLife ?? false,
            SuppressDialogue = flags.TryGetValue("--suppress-dialogue", out var suppressDialogue)
                ? bool.Parse(suppressDialogue) : recordedMode?.SuppressDialogue ?? false,
        }
        : recordedMode;
    var setup = new MatchSetup(flags.GetValueOrDefault("--p1") ?? replay!.Match.Player1,
        flags.GetValueOrDefault("--p2") ?? replay!.Match.Player2, flags.GetValueOrDefault("--stage") ?? replay!.Match.Stage,
        flags.GetValueOrDefault("--fight") ?? replay!.Match.Fight, flags.GetValueOrDefault("--config") ?? replay?.Match.Config,
        flags.TryGetValue("--round-ticks", out var ticks) ? int.Parse(ticks) : replay?.Match.RoundTimeTicks)
    {
        Motif = flags.GetValueOrDefault("--motif") ?? replay?.Match.Motif,
        MatchWins = flags.TryGetValue("--wins", out var wins) ? int.Parse(wins) : replay?.Match.MatchWins,
        InitialWinStreaks = flags.TryGetValue("--initial-streaks", out var streaks)
            ? ParseStreaks(streaks) : replay?.Match.InitialWinStreaks,
        ModeContext = modeContext,
        CombatParameters = flags.TryGetValue("--combat-parameters", out var parametersPath)
            ? CombatParameters.Read(parametersPath) : replay?.Match.CombatParameters,
        Player1TurnsReserves = replay?.Match.Player1TurnsReserves,
        Player2TurnsReserves = replay?.Match.Player2TurnsReserves,
        TurnsRecoveryBase = replay?.Match.TurnsRecoveryBase,
        TurnsRecoveryBonus = replay?.Match.TurnsRecoveryBonus,
        MaxDraws = flags.TryGetValue("--max-draws", out var draws) ? int.Parse(draws) : replay?.Match.MaxDraws
    };
    var contentRoot = Path.GetFullPath(flags["--root"]);
    var definition = replay?.LoadDefinition(contentRoot, setup) ?? setup.Load(contentRoot);
    var activeAssets = definition;
    var effects = flags.TryGetValue("--effect-commands", out string? effectPath) ? new EffectCommands() : null;
    var introFrames = new List<CombatFrame>();
    var match = flags.ContainsKey("--intro") ? definition.StartLive(tape.Seed, 0, 0, null, tape.PreMatchTime)
        : definition.Start(tape.Seed, 0, 0, null, tape.PreMatchTime);
    if (flags.TryGetValue("--intro-input", out var introInput))
    {
        var opening = CombatInputTape.Read(introInput);
        if (opening.Seed != tape.Seed) throw new InvalidDataException("The introduction and battle tapes must use the same seed.");
        foreach (var input in opening.Frames)
        {
            if (match.AssetRestartPending) (activeAssets, match) = match.RestartAssets();
            introFrames.Add(match.StepIntro(input));
        }
    }
    while (match.IntroPending)
    {
        if (match.AssetRestartPending) (activeAssets, match) = match.RestartAssets();
        if (match.IntroAwaitingCancel)
            throw new InvalidOperationException("The opening dialogue requires input. Supply its cancel input with --intro-input.");
        introFrames.Add(match.StepIntro());
    }
    List<CombatFrame> frames = snapshotBranches
        ? SnapshotBranches.Run(match, tape, int.Parse(flags["--snapshot-at"]),
            CombatInputTape.Read(flags["--branch-input"]), flags["--branches"], effects, activeAssets)
        : [];
    if (!snapshotBranches)
    {
        foreach (var input in tape.Frames)
        {
            if (match.AssetRestartPending) (activeAssets, match) = match.RestartAssets();
            if (acceptance is not null && (acceptance.Finished || match.Complete)) break;
            var frame = effects?.Step(match, input, activeAssets) ?? match.Step(input);
            frames.Add(frame);
            acceptance?.ObserveBattle(frame, match.WinnerTeam, definition.Setup.ModeContext?.Name);
        }
    }
    if (acceptance is null) CombatTrace.Write(flags["--output"], tape.Seed, frames);
    else acceptance.OnExit();
    if (flags.TryGetValue("--intro", out var intro)) CombatTrace.WriteDetails(intro, introFrames);
    if (flags.TryGetValue("--rounds", out var rounds)) CombatTrace.WriteRounds(rounds, frames);
    if (flags.TryGetValue("--details", out var details))
        CombatTrace.WriteDetails(details, frames);
    effects?.Write(effectPath!, frames);
    if (flags.TryGetValue("--record", out var record))
        DiagnosticReplay.Write(record, definition, tape.Seed, frames.Select(frame => frame.Input), tape.PreMatchTime);
    if ((acceptance is { Passed: true } || snapshotBranches) && flags.TryGetValue("--core-binding", out var binding))
    {
        string core = typeof(FightingMatch).Assembly.Location;
        using var output = File.Open(binding, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(output, new
        {
            assembly = core,
            sha256 = Digest(core),
            trace_sha256 = Digest(flags["--output"]),
        });
    }
    return acceptance is { Passed: false } ? 2 : 0;
}
catch (Ikemen.Core.States.StateCompileException error)
{
    var diagnostic = error.Diagnostic;
    Console.Error.WriteLine($"{diagnostic.Source}:{diagnostic.ReportedLine}: {diagnostic.Controller} {diagnostic.Field}: {diagnostic.Message}{diagnostic.AuthoredLineSuffix}");
    return 1;
}
catch (Exception error) when (error is IOException or InvalidDataException or FormatException or JsonException or ArgumentException or InvalidOperationException
    or Ikemen.Core.Content.CharacterImportException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
static string Digest(string path)
{
    using var input = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
}

static MatchWinStreaks ParseStreaks(string text)
{
    var sides = text.Split(',');
    if (sides.Length != 2 || !int.TryParse(sides[0], out int first) || !int.TryParse(sides[1], out int second))
        throw new FormatException("Use --initial-streaks P1,P2.");
    return new(first, second);
}

static int Usage()
{
    Console.Error.WriteLine("MatchTrace --root GAME --output TRACE.json [--details DETAILS.json] [--rounds ROUNDS.json] [--wins N] [--max-draws N] [--initial-streaks P1,P2] [--match-no N] [--home-team SIDE] [--game-mode NAME] [--intro INTRO.json] [--suppress-dialogue true|false]\n"
        + "  --p1 P1.def --p2 P2.def --stage STAGE.def --fight FIGHT.def --input TAPE.json [--motif SYSTEM.def] [--config GAME.ini] [--combat-parameters FILE] [--round-ticks N] [--record MATCH.json]\n"
        + "  --intro-input TAPE.json requires --intro and cannot be combined with --record or --replay.\n"
        + "  --replay MATCH.json\n"
        + "  --input A.json --snapshot-at NEXT --branch-input B.json --branches DIRECTORY writes independent snapshot branches.\n"
        + "  --scenario SCENE.json writes an acceptance trace to --output and excludes --combat-parameters.\n"
        + "  --effect-commands FILE emits CPU-only effect submissions; with snapshots it also writes branch requests.\n"
        + "  --core-binding FILE records the loaded combat assembly and completed trace SHA-256.");
    return 2;
}
