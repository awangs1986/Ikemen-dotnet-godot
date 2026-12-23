using System.IO.Compression;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class NativeGameModeChecks
{
    public static void Run()
    {
        using var game = new FixtureDirectory();
        game.Write("data/system.def", "[Info]\nname = First game\n");
        game.Write("my.ini", "[Config]\nSystem = modes/arcade\nMotif = data/system.def\n");
        string[] arguments = ["-config", "my.ini", "-p1", "visitor", "-p2", "challenger"];

        var first = new DesktopGameModes<string>();
        first.Register("modes/arcade", p => $"first {p.MotifName} {p.LaunchMode}");
        var second = new DesktopGameModes<string>();
        second.Register("modes/arcade", p => $"second {p.CommandLine["-p1"]}");

        if (first.Open(game.Path, arguments, false) != "first First game QuickVersus"
            || second.Open(game.Path, arguments, false) != "second visitor")
            throw new Exception("Each game must dispatch its own native mode without an on-disk script.");
        Console.WriteLine("PASS two consumer registrations use their own C# modes without script files");
        game.Write("modes/unported.lua", "-- a legacy file is not a registered mode");
        game.Write("my.ini", "[Config]\nSystem = modes/unported.lua\nMotif = data/system.def\n");
        try
        {
            first.Open(game.Path, arguments, false);
            throw new Exception("An unregistered physical script must not dispatch a native game mode.");
        }
        catch (UnknownGameModeException error) when (error.Message.Contains("modes/unported.lua", StringComparison.Ordinal)
            && error.Message.Contains("my.ini", StringComparison.Ordinal))
        {
            Console.WriteLine("PASS unregistered system names its selected config even when the old physical script exists");
        }
        CheckNativeQuickMatch();
        CheckQuickConfiguration();
    }

    private static void CheckQuickConfiguration()
    {
        using var game = new FixtureDirectory();
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), game.Path);
        const string folder = "chars/hit-confirm/";
        string Read(string file) => File.ReadAllText(Path.Combine(game.Path, file));
        game.Write(folder + "robot.def", Read(folder + "robot.def")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = limit.zss"));
        game.Write(folder + "body.cns", Read(folder + "body.cns").Replace("life = 130", "life = 1000"));
        game.Write(folder + "limit.zss", """
            [Statedef -3]
            if TeamSide = 1 && GameTime = 270 {
                Explod { id: 3701; anim: 0; removetime: -1; }
                Explod { id: 3702; anim: 0; removetime: -1; }
            }
            if TeamSide = 1 && GameTime = 274 {
                DisplayToClipboard { text: "%d:%d:%d"; params: NumExplod(3701), NumExplod(3702), Life; }
            }
            """);

        string Settings(int cap, int life = 77) => Read("reference/config.ini")
            .Replace("[Config]", $"[Config]\nExplodMax = {cap}").Replace("[Options]", $"[Options]\nLife = {life}");
        const string fallback = "resources/defaultConfig.ini";
        game.Write(fallback, Settings(2, 100));
        game.Write("cap-two.ini", Settings(2));
        game.Write("inherit.ini", Read("reference/config.ini").Replace("[Options]", "[Options]\nLife = 77"));
        game.Write("loose.ini", Settings(1));
        game.Write("folder.zip/loose.ini", Settings(1));
        game.Write("invalid.zip", "not a ZIP archive");
        string zip = Path.Combine(game.Path, "config.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(Path.Combine(game.Path, "loose.ini"), "Sub/One.ini");
            archive.CreateEntryFromFile(Path.Combine(game.Path, "cap-two.ini"), "Sub/Two.ini");
            archive.CreateEntryFromFile(Path.Combine(game.Path, "inherit.ini"), "Sub/Inherit.ini");
        }
        var original = File.ReadAllBytes(zip);
        Check("loose.ini", 1);
        Check("folder.zip/loose.ini", 1);
        Check("config.zip/sub/one.ini", 1, replay: true);
        Check("config.zip/sub/two.ini", 2, replay: true);
        Check("config.zip/sub/absent.ini", 2, fallback);
        Check("invalid.zip/sub/one.ini", 2, fallback);

        // Persisting the loose input flattens its defaults. The same archived bytes
        // must inherit without writing, and an authored value must still win.
        const string inheritedMember = "config.zip/sub/inherit.ini";
        game.Write(fallback, Settings(1, 100));
        Check(inheritedMember, 1, replay: true, sourceFile: "inherit.ini");
        Check("config.zip/sub/two.ini", 2, replay: true);
        Check("inherit.ini", 1, replay: true, sourceFile: "inherit.ini");

        game.Write(fallback, Settings(2, 100));
        try
        {
            DiagnosticReplay.Read(Recording(inheritedMember)).LoadDefinition(game.Path);
            throw new Exception("A different external default was accepted for an archived configuration.");
        }
        catch (InvalidDataException error) when (error.Message.Contains(fallback, StringComparison.Ordinal)) { }
        if (!original.SequenceEqual(File.ReadAllBytes(zip)))
            throw new Exception("Loading a match or replay changed the selected configuration archive.");
        Console.WriteLine("PASS Quick VS consumes the selected ZIP member's Explod limit and retains its replay identity");

        string Recording(string requested) => Path.Combine(game.Path, requested.Replace('/', '-') + ".replay.json");
        static string Digest(byte[] bytes) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

        void Check(string requested, int cap, string? resolved = null, bool replay = false, string? sourceFile = null)
        {
            var startup = DesktopStartup.Load(game.Path, ["-config", requested, "-p1", "hit-confirm/robot",
                "-p2", "hit-confirm/robot", "-s", "robot-duel"], persist: replay);
            var definition = QuickVersusMatch.Load(startup).Definition;
            RequireMarker(definition);
            string path = resolved ?? requested;
            var bytes = sourceFile is null ? System.Text.Encoding.UTF8.GetBytes(Settings(cap, resolved is null ? 77 : 100))
                : File.ReadAllBytes(Path.Combine(game.Path, sourceFile));
            if (definition.Setup.Config != path || definition.AssetHashes.GetValueOrDefault(path) != Digest(bytes))
                throw new Exception($"Expected the selected INI and its own digest for {requested}.");
            if (!replay) return;
            if (definition.AssetHashes.GetValueOrDefault(fallback) != Digest(File.ReadAllBytes(Path.Combine(game.Path, fallback))))
                throw new Exception($"External defaults not bound to {requested}.");
            string recording = Recording(requested);
            DiagnosticReplay.Write(recording, definition, 783, [new(0, InputBits.None, InputBits.None)]);
            RequireMarker(DiagnosticReplay.Read(recording).LoadDefinition(game.Path));

            void RequireMarker(MatchDefinition source)
            {
                var match = source.Start(783);
                CombatFrame frame = match.Step(new(0, InputBits.None, InputBits.None));
                while (frame.ScriptGameTime < 274 && match.NextFrame < 300)
                    frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                string expected = resolved is not null ? "1:1:1000" : cap == 1 ? "1:0:770" : "1:1:770";
                if (frame.ScriptGameTime != 274 || frame.Player1.DebugClipboard is not [var line] || line != expected)
                    throw new Exception($"{requested}: expected {expected} at GT274, got {string.Join(",", frame.Player1.DebugClipboard ?? [])}.");
            }
        }
    }

    private static void CheckNativeQuickMatch()
    {
        using var game = new FixtureDirectory();
        using (var fixture = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "duel.zip")))
        {
            foreach (var entry in fixture.Entries.Where(e => !e.FullName.EndsWith(".lua")))
            {
                string path = Path.Combine(game.Path, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
            }
        }

        CheckConcurrentGames(game.Path);
        var modes = new DesktopGameModes<QuickVersusMatch>();
        modes.Register("reference/match.lua", startup => QuickVersusMatch.Load(startup));
        CheckUnsupportedQuickOptions(modes, game.Path);
        CheckQuickDialogue(game.Path);
        CheckFightOverride(game.Path);
        var match = modes.Open(game.Path, ["-config", "reference/config.ini",
            "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot", "-s", "robot-duel",
            "-p1.ai", "4.5", "-p2.input", "1", "-time", "9", "-rounds", "1", "-draws", "0",
            "-tmode1", "0", "-tmode2", "0", "-log", "quick-match.log"], persist: false);
        var setup = match.Definition.Setup;
        if (setup.Player1 != "chars/hit-confirm/robot.def" || setup.Player2 != setup.Player1
            || setup.Stage != "stages/robot-duel.def" || setup.Fight != "reference/fight.def"
            || setup.MatchWins != 1 || setup.MaxDraws != 0 || match.Definition.Timing.TimeLimit != 540
            || match.Player1.AiLevel != 4.5f || match.Player2.AiLevel != 0 || match.Player2.Input != 1
            || match.Player1.Palette != 1 || match.Player2.Palette != 2
            || match.LogPath != Path.Combine(game.Path, "quick-match.log"))
            throw new Exception("Quick Versus must start the selected 1v1 match with its own settings and log.");
        string replay = Path.Combine(game.Path, "match.replay.json");
        var running = match.Definition.Start(783);
        var frame = running.Step(new(0, InputBits.None, InputBits.None));
        DiagnosticReplay.Write(replay, match.Definition, 783, [frame.Input]);
        var recording = DiagnosticReplay.Read(replay);
        var restarted = recording.LoadDefinition(game.Path);
        if (restarted.Timing != match.Definition.Timing)
            throw new Exception("Replay must preserve the resolved quick match timer.");
        game.Write("reference/system.def", "[Files]\nfight = alternate.def\n");
        try
        {
            recording.LoadDefinition(game.Path);
            throw new Exception("Replay must detect a change to the selected motif.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("reference/system.def"))
        {
            Console.WriteLine("PASS Quick Versus replay verifies its selected motif and reuses its resolved clock");
        }
        Console.WriteLine("PASS original Quick Versus flags select the actual fighters, stage, rules and player slots");
    }

    private static void CheckQuickDialogue(string game)
    {
        string motif = Path.Combine(game, "reference", "system.def");
        File.AppendAllText(motif, "\n[Dialogue Info]\nenabled = 1\n");
        string[] args = ["-config", "reference/config.ini", "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot", "-s", "robot-duel"];
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        var startup = modes.Open(game, args, persist: false);
        var direct = QuickVersusMatch.Load(startup);
        var menu = QuickVersusMatch.Load(startup, startup.CommandLine, default, new(1, 1) { Name = "arcade" });
        if (direct.Definition.DialogueEnabled || !menu.Definition.DialogueEnabled)
            throw new Exception("Direct Quick Versus must defer motif dialogue while menu modes keep it.");
        Console.WriteLine("PASS direct Quick Versus and menu matches follow their original dialogue behavior");

        File.WriteAllText(motif, File.ReadAllText(motif).Replace("fight = fight.def", "fight = fight.def\nselect = roster.def")
            + "\n[en.Files]\nfight = localized-fight.def\n");
        string fight = Path.Combine(game, "reference", "fight.def");
        File.WriteAllText(Path.Combine(game, "reference", "localized-fight.def"),
            File.ReadAllText(fight).Replace("framespercount = 60", "framespercount = 30"));
        var fullStartup = modes.Open(game, [.. args, "-time", "1", "-loadmotif"], persist: false);
        try
        {
            QuickVersusMatch.Load(fullStartup);
            throw new Exception("Full Quick Versus skipped the missing Screenpack roster.");
        }
        catch (FileNotFoundException error) when (error.FileName == "roster.def") { }

        string roster = Path.Combine(game, "reference", "roster.def");
        File.WriteAllText(roster, "[Characters]\nrandomselect\nhit-confirm/robot\n");
        var full = QuickVersusMatch.Load(fullStartup);
        if (!full.UsesFullScreenpack || full.StartupRefreshes != 3 || direct.StartupRefreshes != 2 ||
            !full.Definition.DialogueEnabled || full.Definition.Setup.Fight != "reference/localized-fight.def" ||
            full.Definition.Timing.TimeLimit != 30 || full.Definition.Setup.ModeContext?.HomeTeam != 2 ||
            full.Definition.Setup.ModeContext?.QuickSelectNumbers is not { } references || references[1] != 1 || references[2] != 1)
            throw new Exception("Full Quick Versus must use the Screenpack roster, localized timer and dialogue.");
        var registered = SelectRoster.Load(fullStartup);
        string registeredText = File.ReadAllText(roster);
        try
        {
            File.WriteAllText(roster, "[Characters]\nhit-confirm/robot\n");
            var prepared = QuickVersusMatch.LoadAfterScreenpack(fullStartup, fullStartup.CommandLine, registered);
            if (prepared.StartupRefreshes != 2 || prepared.Definition.Setup.ModeContext?.QuickSelectNumbers is not { } saved ||
                saved[1] != 1 || saved[2] != 1)
                throw new Exception("Quick Versus must reuse the registered roster and count only actual player flags.");
        }
        finally { File.WriteAllText(roster, registeredText); }
        Console.WriteLine("PASS full Quick Versus reuses the registered roster without inventing a loading tick");
    }

    private static void CheckFightOverride(string game)
    {
        string contents = File.ReadAllText(Path.Combine(game, "reference", "fight.def"));
        string Fight(int ticks) => contents.Replace("framespercount = 60", $"framespercount = {ticks}");
        File.WriteAllText(Path.Combine(game, "override.def"), Fight(54));
        File.WriteAllText(Path.Combine(game, "reference", "override.def"), Fight(41));
        File.WriteAllText(Path.Combine(game, "fight.def"), Fight(36));
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        string[] arguments = ["-config", "reference/config.ini", "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot",
            "-s", "robot-duel", "-time", "1"];
        var early = modes.Open(game, [.. arguments, "-fight", "override.def"], persist: false);
        Check(QuickVersusMatch.Load(early), "override.def", 54);
        var full = modes.Open(game, [.. arguments, "-loadmotif", "-fight", "override.def"], persist: false);
        Check(QuickVersusMatch.Load(full), "reference/override.def", 41);
        var menu = QuickVersusMatch.Load(early, new Dictionary<string, string>
        {
            ["-p1"] = "hit-confirm/robot", ["-p2"] = "hit-confirm/robot", ["-s"] = "robot-duel", ["-time"] = "1"
        }, default, new(1, 2) { Name = "arcade" });
        Check(menu, "reference/override.def", 41);
        Check(QuickVersusMatch.Load(modes.Open(game, [.. arguments, "-fight", "-nojoy", "-log", "blank.log"],
            persist: false)), "fight.def", 36);

        File.WriteAllText(Path.Combine(game, "reference", "theme-only.def"), Fight(57));
        try
        {
            QuickVersusMatch.Load(modes.Open(game, [.. arguments, "-fight", "theme-only.def"], persist: false));
            throw new Exception("Early Quick Versus incorrectly looked inside the Screenpack folder for its fight override.");
        }
        catch (FileNotFoundException error) when (error.FileName == "theme-only.def") { }

        const string archivedFight = "hud.zip/forms/arena.def", archivedSound = "hud.zip/forms/common.snd";
        using (var archive = ZipFile.Open(Path.Combine(game, "hud.zip"), ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("forms/arena.def").Open()))
                writer.Write(Fight(48).Replace("localcoord = 320,240", "localcoord = 400,240")
                    .Replace("snd =", "snd =\ncommon.snd = common.snd"));
            archive.CreateEntryFromFile(Path.Combine(game, "chars", "hit-confirm", "trainingdummy.snd"), "forms/common.snd");
        }
        var packedStart = modes.Open(game, [.. arguments, "-fight", archivedFight], persist: false);
        var packed = QuickVersusMatch.Load(packedStart);
        Check(packed, archivedFight, 48);
        if (new FightScreenContent(packedStart, packed.Definition).LocalSize.X != 400 ||
            !packed.Definition.AssetHashes.ContainsKey(archivedSound))
            throw new Exception("An archived fight screen did not load its own layout and adjacent resource.");
        string replayPath = Path.Combine(game, "packed-fight.replay.json");
        DiagnosticReplay.Write(replayPath, packed.Definition, 783, [new(0, InputBits.None, InputBits.None)]);
        var restored = DiagnosticReplay.Read(replayPath).LoadDefinition(game);
        if (restored.Setup.Fight != archivedFight || restored.Timing.TimeLimit != 48)
            throw new Exception("Replay did not retain the exact fight screen selected at startup.");
        Console.WriteLine("PASS -fight overrides the Screenpack clock and resolves root, theme and archived assets correctly");

        static void Check(QuickVersusMatch match, string path, int ticks)
        {
            if (match.Definition.Setup.Fight != path || match.Definition.Timing.TimeLimit != ticks)
                throw new Exception($"Expected {path} with {ticks} ticks, got {match.Definition.Setup.Fight} with {match.Definition.Timing.TimeLimit}.");
        }
    }

    private static void CheckConcurrentGames(string root)
    {
        // Two consumers register the same system name with their own match factory.
        static DesktopGameModes<FightingMatch> Register(int seed)
        {
            var game = new DesktopGameModes<FightingMatch>();
            game.Register("reference/match.lua", plan =>
            {
                var selected = QuickVersusMatch.Load(plan);
                return selected.Definition.Start(seed, selected.Player1.AiLevel, selected.Player2.AiLevel);
            });
            return game;
        }

        FightingMatch Open(DesktopGameModes<FightingMatch> game, string seconds) => game.Open(root,
            ["-config", "reference/config.ini", "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot",
             "-s", "robot-duel", "-time", seconds, "-rounds", "1", "-draws", "0", "-p2.ai", "3"], false);
        static CombatFrame Advance(FightingMatch match, InputBits player1) =>
            match.Step(new(match.NextFrame, player1, InputBits.None));

        var practice = Register(71);
        var versus = Register(783);
        var solo = Open(versus, "3");
        var expected = new List<CombatFrame>();
        while (!solo.Complete && expected.Count < 400)
            expected.Add(Advance(solo, InputBits.Right));
        if (!solo.Complete) throw new Exception("The three-second control match must settle.");

        var shortMatch = Open(practice, "1");
        var longMatch = Open(versus, "3");
        var actual = new List<CombatFrame>();
        int remainingAfterSettlement = 0;
        for (int i = 0; i < expected.Count; i++)
        {
            if (shortMatch.Complete) remainingAfterSettlement++;
            else Advance(shortMatch, InputBits.Left | InputBits.A);
            actual.Add(Advance(longMatch, InputBits.Right));
        }
        string reference = Path.Combine(root, "solo-frames.json"), interleaved = Path.Combine(root, "interleaved-frames.json");
        CombatTrace.WriteDetails(reference, expected);
        CombatTrace.WriteDetails(interleaved, actual);
        if (!shortMatch.Complete || !longMatch.Complete || remainingAfterSettlement == 0
            || !File.ReadAllBytes(interleaved).SequenceEqual(File.ReadAllBytes(reference)))
            throw new Exception("A second native game's input, seed or settlement changed the versus match's frames.");
        Console.WriteLine("PASS two registered games run concurrently, one settles early and the other's frames match its solo run");
    }

    private static void CheckUnsupportedQuickOptions(DesktopGameModes<QuickVersusMatch> modes, string root)
    {
        string[] singles = ["-config", "reference/config.ini", "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot", "-s", "robot-duel"];
        const string flag = "-ip";
        try
        {
            modes.Open(root, [.. singles, flag, "127.0.0.1"], persist: false);
            throw new Exception($"Unsupported {flag} silently constructed a different game.");
        }
        catch (NotSupportedException error) when (error.Message.Contains(flag, StringComparison.Ordinal)) { }
        Console.WriteLine("PASS unsupported network Quick Versus is diagnosed");
    }

}
