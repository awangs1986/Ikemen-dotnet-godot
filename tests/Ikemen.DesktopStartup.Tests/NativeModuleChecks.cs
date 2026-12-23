using System.IO.Compression;
using Ikemen.Core;

internal static class NativeModuleChecks
{
    public static void Run()
    {
        using var game = new FixtureDirectory();
        using (var zip = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "duel.zip")))
        {
            foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(game.Path, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
            }
        }
        const string configPath = "reference/module.ini";
        const string motifPath = "reference/system.def";
        const string config = """
            [Config]
            System = external/script/main.lua
            Motif = reference/system.def
            [Common]
            Air =
            Cmd =
            Const =
            States =
            Fx =
            Lua =
            Modules = ./external/mods/01-auto.lua, external/02-config.lua
            Modules2 = external/unrelated.lua
            """;
        const string motif = """
            [Files]
            fight = fight.def
            select = roster.def
            module = external/03-motif.lua
            """;
        game.Write(configPath, config);
        game.Write(motifPath, motif);
        game.Write("reference/roster.def", "[Characters]\nhit-confirm/robot\n");

        var log = new List<string>();
        var modules = new DesktopNativeModules();
        NativeModuleFixture.Register(modules, log.Add);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", modules.Bind);
        string[] plain = ["-config", configPath, "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot",
            "-s", "robot-duel", "-p1.color", "3", "-p2.input", "1", "-p1.life", "85"];
        string[] full = [.. plain, "-loadmotif"];
        int OpeningLife(DesktopStartupPlan startup) => QuickVersusMatch.Load(startup).Definition.StartLive(1).StepIntro().Player1.Life;

        if (OpeningLife(modes.Open(game.Path, plain, false)) != 85 || log.Count != 0)
            throw new Exception("Plain Quick VS must exit before external module registration.");
        for (int run = 0; run < 2; run++)
        {
            var startup = modes.Open(game.Path, full, false);
            if (OpeningLife(startup) != 73) throw new Exception("A player hook failed to supersede the CLI's explicit life.");
            startup.LoadNativeModules();
            if (log.Count != 6 || !log.Take(3).SequenceEqual(["MOD51:load:auto", "MOD51:load:config", "MOD51:load:motif"]) ||
                !log.Skip(3).Take(2).Order(StringComparer.Ordinal).SequenceEqual(["MOD51:player:motif:1:1:3:0:1", "MOD51:player:motif:2:2:1:0:1"]) ||
                log[^1] != "MOD51:aggregate:2:hit-confirm/robot:hit-confirm/robot")
                throw new Exception("Unexpected module order, alias, stop, arguments or lifetime: " + string.Join(", ", log));
            log.Clear();
        }
        if (OpeningLife(modes.Open(game.Path, plain, false)) != 85 || log.Count != 0)
            throw new Exception("Reopening without a motif must not inherit earlier hooks.");
        Console.WriteLine("PASS command-line module priority, player overrides, stop, alias caching and reopen");

        CheckDependencies(game.Path, full);

        // Same public startup + native module entry as the desktop fixture. Observe the
        // loaded players, not just the final mutable callback table (which also passed before).
        foreach (string fold in new[] { "default", "own", "late", "both" })
        {
            string[] overrides = fold == "default" ? [] : ["-p1.life", "85", "-p2.life", "96"];
            var startup = modes.Open(game.Path, ["-config", configPath, "-loadmotif", "-p1", "hit-confirm/robot",
                "-p2", "hit-confirm/robot", "-s", "robot-duel", "-fold51", fold, .. overrides], false);
            var frame = QuickVersusMatch.Load(startup).Definition.StartLive(1).StepIntro();
            var (a, b) = fold switch { "default" => (-1, -1), "late" => (85, 96), _ => (71, 82) };
            if (!log.TakeLast(2).SequenceEqual([$"FOLD51:1:{a}", $"FOLD51:2:{b}"]) ||
                frame.Player1.Life != (a < 0 ? frame.Player1.MaximumLife : a) ||
                frame.Player2.Life != (b < 0 ? frame.Player2.MaximumLife : b))
                throw new Exception($"Override fold {fold}: {frame.Player1.Life}/{frame.Player2.Life}: {string.Join(", ", log)}");
            log.Clear();
        }
        Console.WriteLine("PASS player override fold window, default stats and aggregate isolation");

        game.Write(configPath, config.Replace("external/02-config.lua", "external/missing.lua"));
        game.Write("external/missing.lua", "not a compiled module");
        try
        {
            _ = OpeningLife(modes.Open(game.Path, full, false));
            throw new Exception("A physical script cannot satisfy a missing native registration.");
        }
        catch (UnknownDesktopModuleException error) when (error.Message.Contains(configPath, StringComparison.Ordinal)
            && error.Message.Contains("external/missing.lua", StringComparison.Ordinal)) { }
        game.Write(configPath, config);
        game.Write(motifPath, motif.Replace("external/03-motif.lua", "missing-theme.lua"));
        try
        {
            _ = OpeningLife(modes.Open(game.Path, full, false));
            throw new Exception("The motif's unported module must be diagnosed.");
        }
        catch (UnknownDesktopModuleException error) when (error.Message.Contains(motifPath, StringComparison.Ordinal)
            && error.Message.Contains("missing-theme.lua", StringComparison.Ordinal)) { }
        Console.WriteLine("PASS unregistered native modules identify the selecting config or motif without executing Lua");

        // Exercise the same linked registration used by DesktopGame, not a second mode resolver.
        game.Write(motifPath, motif);
        game.Write(configPath, config.Replace("external/script/main.lua", NativeModuleFixture.SystemId));
        try
        {
            modes.Open(game.Path, full, false);
            throw new Exception("A System not linked to this game must not fall back to main.");
        }
        catch (UnknownGameModeException error) when (error.Message.Contains(configPath, StringComparison.Ordinal)
            && error.Message.Contains(NativeModuleFixture.SystemId, StringComparison.Ordinal)) { }
        NativeModuleFixture.RegisterSystem(modes, modules.Bind, log.Add);
        log.Clear();
        _ = OpeningLife(modes.Open(game.Path, [.. plain, "-time", "3"], false));
        if (!log.SequenceEqual(["SYS51:hit-confirm/robot:hit-confirm/robot:3"]))
            throw new Exception("The custom System must run even when plain Quick VS bypasses module callbacks.");

        log.Clear();
        var interrupted = QuickVersusMatch.Load(modes.Open(game.Path, [.. full, "-time", "9"], false));
        var abandoned = interrupted.Definition.Start(77);
        abandoned.Step(new(abandoned.NextFrame, InputBits.None, InputBits.None));
        interrupted.NotifyCommandLineCompleted(abandoned);
        if (abandoned.Complete || log.Count != 7 || log.Any(entry => entry.StartsWith("RESULT51:", StringComparison.Ordinal)))
            throw new Exception("Abandoning an unfinished match must not synthesize an outcome.");

        // 79 lies between the original 85 and the overridden 73: skipping the player hook flips this result.
        foreach (var (time, life, expected) in new[] { ("1", "79", "RESULT51:2:0:1"), ("2", "1", "RESULT51:1:1:0") })
        {
            log.Clear();
            var plan = modes.Open(game.Path, [.. full, "-rounds", "1", "-draws", "0", "-time", time, "-p2.life", life], false);
            var selection = QuickVersusMatch.Load(plan);
            var battle = selection.Definition.Start(51);
            battle.Step(new(battle.NextFrame, InputBits.None, InputBits.None));
            selection.NotifyCommandLineCompleted(battle);
            if (log.Count != 7 || log[0] != $"SYS51:hit-confirm/robot:hit-confirm/robot:{time}" ||
                log[^1] != "MOD51:aggregate:2:hit-confirm/robot:hit-confirm/robot")
                throw new Exception("Startup arguments, callback order or unfinished match guard changed: " + string.Join(", ", log));
            while (!battle.Complete && battle.NextFrame < 1200)
                battle.Step(new(battle.NextFrame, InputBits.None, InputBits.None));
            selection.NotifyCommandLineCompleted(battle);
            selection.NotifyCommandLineCompleted(battle);
            if (!battle.Complete || log.Count != 8 || log[^1] != expected)
                throw new Exception("The module must receive the real result exactly once: " + string.Join(", ", log));
        }
        Console.WriteLine("PASS custom System delegates to the full frontend and returns opposite actual match results exactly once");
    }

    // The same registry is bound more than once; a dependency is not a second
    // global loader. A request from a hook must see that startup's catalog.
    private static void CheckDependencies(string root, string[] arguments)
    {
        const string auto = "external/mods/01-auto.lua", configured = "external/02-config.lua";
        const string late = "external/mods/-late.lua";
        var seen = new List<string>();
        var registry = new DesktopNativeModules();
        registry.Register(auto, session =>
        {
            seen.Add("start");
            session.RequireModule(@".\external\02-config.lua");
            session.CommandLinePlayer.Add("need", _ => session.RequireModule(late));
        });
        registry.Register(configured, _ => seen.Add("config"));
        registry.Register("external/03-motif.lua", session => session.RequireModule(configured));
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", registry.Bind);
        DesktopStartupPlan Open() => modes.Open(root, arguments, false);
        var frozen = Open();
        registry.Register(late, session =>
        {
            seen.Add("late");
            session.CommandLinePlayer.Add("leaf", player => seen.Add($"player:{player.Number}"));
        });
        try
        {
            _ = QuickVersusMatch.Load(frozen);
            throw new Exception("A module registered after Bind leaked into an existing startup.");
        }
        catch (UnknownDesktopModuleException error) when (error.Message.Contains(late)
            && error.Message.Contains("callback")) { }
        for (int run = 0; run < 2; run++)
        {
            seen.Clear();
            var plan = Open();
            _ = QuickVersusMatch.Load(plan);
            plan.LoadNativeModules();
            if (!seen.SequenceEqual(["start", "config", "late", "player:1", "player:2"]))
                throw new Exception("A native dependency was repeated, leaked or ran too late: " + string.Join(", ", seen));
        }

        var broken = new DesktopNativeModules();
        int attempts = 0;
        broken.Register(auto, session =>
        {
            for (int i = 0; i < 2; i++)
            {
                try { session.RequireModule(configured); }
                catch (UnknownDesktopModuleException error) when (
                    error.Message.Contains("loop or previous error") &&
                    (i == 0 ? error.Message.Contains(configured) && error.Message.Contains("external.mods.01-auto")
                            : error.Message.Contains(auto) && error.Message.Contains("external.02-config"))) { continue; }
                throw new Exception("A dependency cycle or failed initializer was accepted.");
            }
            // The parent was restored after that nested error, and a miss is
            // not itself a failed initializer.
            for (int i = 0; i < 2; i++)
            {
                try { session.RequireModule("unknown.lua"); }
                catch (UnknownDesktopModuleException error) when (error.Message.Contains(auto)
                    && error.Message.Contains("unknown.lua") && !error.Message.Contains("loop")) { continue; }
                throw new Exception("A missing module was cached or lost its requesting path.");
            }
            try { session.RequireModule("   "); }
            catch (ArgumentException) { return; }
            throw new Exception("An empty dependency name was accepted.");
        });
        broken.Register(configured, session =>
        {
            if (++attempts > 1) throw new Exception("Repeated a failed initializer.");
            session.RequireModule(auto);
        });
        var invalid = new DesktopGameModes<DesktopStartupPlan>();
        invalid.Register("external/script/main.lua", broken.Bind);
        try
        {
            invalid.Open(root, arguments, false).LoadNativeModules();
            throw new Exception("Suppressed initializer failure.");
        }
        catch (UnknownDesktopModuleException error) when (attempts == 1 && error.Message.Contains("loop or previous error")
            && error.Message.Contains("external.02-config") && error.Message.Contains("reference/module.ini")) { }
        Console.WriteLine("PASS nested and lazy native dependencies share a frozen per-startup cache and reject cycles");

        // FC-07: extensionless identifiers inside dotted directories must not collide, while file extensions still strip.
        var dotted = new DesktopNativeModules();
        var dottedSeen = new List<string>();
        dotted.Register("mods/v1.0/alpha", _ => dottedSeen.Add("alpha"));
        dotted.Register("mods/v1.0/beta", _ => dottedSeen.Add("beta"));
        dotted.Register("script/main.lua", session =>
        {
            dottedSeen.Add("main");
            session.RequireModule("mods/v1.0/alpha");
            session.RequireModule("mods/v1.0/beta");
        });
        using var dottedGame = new FixtureDirectory();
        dottedGame.Write("cfg.ini", "[Config]\nSystem = external/script/main.lua\nMotif = sys.def\n[Common]\nModules = script/main.lua\n");
        dottedGame.Write("sys.def", "[Files]\n");
        var dottedModes = new DesktopGameModes<DesktopStartupPlan>();
        dottedModes.Register("external/script/main.lua", dotted.Bind);
        dottedModes.Open(dottedGame.Path, ["-config", "cfg.ini", "-loadmotif"], false).LoadNativeModules();
        if (!dottedSeen.SequenceEqual(["main", "alpha", "beta"]))
            throw new Exception("Dotted-directory module names collided or failed to strip .lua: " + string.Join(", ", dottedSeen));
        Console.WriteLine("PASS FC-07 RequireName preserves dots in directories while stripping file extensions");
    }
}
