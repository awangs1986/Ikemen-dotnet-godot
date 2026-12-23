using System.IO.Compression;
using System.Text;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SelectRosterChecks
{
    internal static void Run(FixtureDirectory root)
    {
        root.Write("roster-probe.ini", """
            [Config]
            Language = fr-CA
            System = probe37/read.lua
            [Debug]
            StartStage = stages/synthetic-canvas.def
            """);
        root.Write("data/ink/system.def", "[Info]\nname = Ink\n[Files]\nselect = layout/roster.def");
        root.Write("data/ink/layout/roster.def", """
            ; ordinary cells before localized extensions
            [Characters]
            copper, stages/workshop.def, stages/second.def, order = 2, orderarcade = 3, ai = 4.5, time = 42, rounds=2, maxmatches = short
            carbon, stages/backroom.def, exclude=1, includestage=-1
            slot = {
              ivory, stages/shaded.def, includestage=0, hidden = 2
              RandomSelect
            }
            skipslot
            missing-fighter
            dummyslot
            [en.Characters]
            carbon
            [fr.Characters]
            quartz.zip
            [ExtraStages]
            stages/main-floor.def, order = 2
            stages/does-not-exist.def
            [fr.ExtraStages]
            stages/second.def, order=3, unlock = gate(12, 34)
            [Options]
            arcade.maxmatches = 4,2,1
            short.arcade.maxmatches = 2,0,1
            [fr.Options]
            arcade.maxmatches = 1,2,-1
            """);
        root.Write("chars/copper/Copper.DEF", """
            [Info]
            name = Copper
            displayname = "Copper paint"
            [fr.Info]
            name = "Cuivre"
            [Files]
            pal1 = copper.act
            pal3 = brass.act
            pal5 = silver.act
            """);
        root.Write("chars/ivory/ivory.def", "[Info]\nname = Ivory");
        root.Write("chars/carbon/carbon.def", "[Info]\nname = Carbon");
        foreach (string stage in new[] { "workshop", "second", "backroom", "shaded", "main-floor", "synthetic-canvas" })
            root.Write($"stages/{stage}.def", $"[Info]\nname = {stage}");

        using (var archive = ZipFile.Open(Path.Combine(root.Path, "chars/Quartz.ZIP"), ZipArchiveMode.Create))
            Add(archive, "Quartz/QUARTZ.def", "[Info]\nname = Quartz");

        var roster = Read("data/ink/system.def");
        var chars = roster.Characters;
        Require(chars.Select(c => c.Reference).SequenceEqual(
            ["copper", "ivory", "RandomSelect", "skipslot", "missing-fighter", "dummyslot", "quartz.zip", "carbon"]),
            "Grid order, active language and deferred excluded cell");
        Require(chars.Select(c => c.Slot).SequenceEqual([0, 1, 1, 2, 3, 4, 5, -1]),
            "Multi-character slot groups are preserved and excluded characters occupy no player cell");
        Require(chars.Select(c => c.Kind).SequenceEqual([SelectRosterEntryKind.Character, SelectRosterEntryKind.Character,
            SelectRosterEntryKind.Random, SelectRosterEntryKind.Skip, SelectRosterEntryKind.Empty, SelectRosterEntryKind.Empty,
            SelectRosterEntryKind.Character, SelectRosterEntryKind.Character]),
            "Special entries and missing DEFs keep their positions");
        var copper = chars[0];
        // The original returns the requested spelling when a direct stat succeeds.
        string copperPath = File.Exists(Path.Combine(root.Path, "chars/copper/copper.def"))
            ? "chars/copper/copper.def" : "chars/copper/Copper.DEF";
        Require(copper is { DisplayName: "Cuivre", Order: 2, OrderArcade: 3, Ai: 4.5f, Time: 42, Rounds: 2,
            MaxMatchesProfile: "short" } && copper.DefinitionPath == copperPath,
            "Localized player name, resolved loose path and Arcade overrides come from the actual assets");
        Require(copper.AssignedStages.SequenceEqual(["stages/workshop.def", "stages/second.def"]),
            "All assigned stages survive in declaration order");
        string quartzArchive = File.Exists(Path.Combine(root.Path, "chars/quartz.zip"))
            ? "chars/quartz.zip" : "chars/Quartz.ZIP";
        Require(chars[6].DefinitionPath == quartzArchive + "/quartz/quartz.def" && chars[6].DisplayName == "Quartz",
            "Character metadata is loadable from nested DEF in a case-folded archive");
        Require(roster.RandomCandidates.Select(c => c.Reference).SequenceEqual(["copper", "quartz.zip"]),
            "Random pool excludes hidden placeholders and omitted player characters");
        Require(roster.ArcadeMaxMatches.SequenceEqual([1, 2, -1])
            && roster.MaxMatches("arcade", copper.MaxMatchesProfile).SequenceEqual([2, 0, 1])
            && roster.MaxMatches("timeattack").SequenceEqual([6, 1, 1, 0, 0, 0, 0, 0, 0, 0])
            && roster.MaxMatches("survival")[0] == -1,
            "Mode-specific counts, character profile, language override, and default data");
        var stages = roster.Stages;
        Require(stages.Select(s => s.DefinitionPath).SequenceEqual(
            ["stages/main-floor.def", "stages/second.def", "stages/workshop.def", "stages/shaded.def", "stages/backroom.def"]),
            "Explicit stage order, valid assignment order, and no duplicate assignments");
        Require(stages[1] is { Order: 3, IsExtraStage: true, Hidden: true }
            && stages[1].Parameters["unlock"] == "gate(12,34)"
            && !stages[2].IsExtraStage && stages[3].IncludeStage == 0 && stages[4].IncludeStage == -1,
            "Ordered extra stages, unlock declaration and common/manual stage inclusion are independent");

        var bootPlan = Plan("data/ink/system.def");
        var synchronousAssets = new ScreenpackSelectionAssets(bootPlan);
        int callbacks = 0;
        var eager = SelectRoster.LoadAtStartup(bootPlan, () =>
        {
            callbacks++;
            return ValueTask.CompletedTask;
        }, synchronousAssets).AsTask().GetAwaiter().GetResult()
            ?? throw new Exception("Missing eager startup roster");
        Require(callbacks == chars.Count && eager.Stages.Select(stage => stage.DefinitionPath)
            .SequenceEqual(stages.Select(stage => stage.DefinitionPath)),
            "Eager stage preparation must preserve the roster and character refresh cadence");
        foreach (var stage in stages)
            Require(synchronousAssets.Stage(stage.DefinitionPath)?.Name == Path.GetFileNameWithoutExtension(stage.DefinitionPath),
                "Eager startup must materialize every registered stage, including hidden art: " + stage.DefinitionPath);
        var deferred = SelectRoster.LoadAtStartup(bootPlan, () => ValueTask.CompletedTask).AsTask().GetAwaiter().GetResult()
            ?? throw new Exception("Missing deferred startup roster");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            var workerAssets = new ScreenpackSelectionAssets(bootPlan, deferred, cancelled.Token);
            Require(deferred.Stages.All(stage => workerAssets.StagePending(stage.DefinitionPath)),
                "A deferred stage stays pending without its background worker");
        }
        Console.WriteLine("PASS eager stage selection assets are ready before title; deferred registration stays independent");

        var demo = new TitleDemoSelection(Plan("data/ink/system.def"), seed: 783);
        Require(demo.CanStart, "The original title can select from this authored roster");
        string first = copper.DefinitionPath!;
        string second = chars[6].DefinitionPath!;
        string floor = stages[0].DefinitionPath, lab = stages[1].DefinitionPath, shop = stages[2].DefinitionPath;
        // Nine draws from pinned main.f_demoStart and start.stageShuffleBag with the same inputs and seed.
        TitleDemoMatch[] expected =
        [
            new(first, 5, second, 1, floor), new(second, 1, second, 1, shop), new(first, 5, second, 1, lab),
            new(second, 1, second, 1, floor), new(second, 1, first, 3, shop), new(second, 1, first, 1, lab),
            new(second, 1, second, 1, floor), new(first, 1, first, 3, shop), new(second, 1, first, 3, lab),
        ];
        Require(expected.All(draw => draw == demo.Next()),
            "Idle demo draws preserve the random roster, per-side palette draws and included stage bag");

        root.Write("data/ink/empty.def", "[Info]\nname = Ink\n[Files]\nselect = layout/empty.def");
        root.Write("data/ink/layout/empty.def", "[Characters]\nivory, hidden=2\ncarbon, exclude=1\nRandomSelect\n");
        Require(!new TitleDemoSelection(Plan("data/ink/empty.def"), seed: 783).CanStart,
            "An empty random pool leaves the player at the title");
        Console.WriteLine("PASS title demo roster, mirror palettes, included stages and empty-content gate");

        CheckRandomTest(Plan("data/ink/system.def"), first, second, floor, lab, shop);

        root.Write("data/ink/teams.def", """
            [Info]
            name = Team Menu
            [Select Info]
            teammenu.itemname.turns = Staggered Entry
            teammenu.itemname.tag =
            teammenu.itemname.watch.tag = Alternating
            teammenu.itemname.watch.single = Solo
            teammenu.itemname.watch.simul =
            [fr.Select Info]
            teammenu.itemname.watch.tag =
            teammenu.itemname.watch.single = Seul
            """);
        var teamPlan = Plan("data/ink/teams.def");
        var watch = ScreenpackTeamMenu.Load(teamPlan, "watch", 1);
        Require(watch.Modes is [{ Id: "single", Label: "Seul" }],
            "Localized mode rows keep authored order and blank assignments hide their default modes");
        var training = ScreenpackTeamMenu.Load(teamPlan, "training", 1);
        Require(training.Modes.Select(item => item.Id).SequenceEqual(["turns", "single", "simul"]),
            "Shared authored entries precede the remaining default rows, with blank entries suppressed");
        Console.WriteLine("PASS authored team-mode order, labels, localized blanks and default rows");

        using (var archive = ZipFile.Open(Path.Combine(root.Path, "data/inkpack.zip"), ZipArchiveMode.Create))
        {
            Add(archive, "pages/system.def", "[Info]\nname = Archive\n[Files]\nselect = discarded.def\n[fr.Files]\nselect = ../Tables/ROSTER.def");
            Add(archive, "tables/roster.def", "\uFEFF[Characters]\ncopper\n");
        }
        var packed = Read("data/inkpack.zip/pages/system.def");
        Require(packed.Characters.Single().DefinitionPath == copper.DefinitionPath
            && packed.Stages.Single().DefinitionPath == "stages/synthetic-canvas.def"
            && packed.ArcadeMaxMatches[0] == 6,
            "Localized ZIP roster and configured default stage/counts from the same launch plan");
        Console.WriteLine("PASS native roster orders, hidden/random slots, staged resources and match counts from loose and ZIP select.def");

        CheckPreviewAirPath(root);
        CheckLocalVersusMusicDefaults(root);

        SelectRoster Read(string motif) => SelectRoster.Load(Plan(motif));

        DesktopStartupPlan Plan(string motif) =>
            DesktopStartup.Load(root.Path, ["-config", "roster-probe.ini", "-r", motif], persist: false);
    }

    private static void CheckLocalVersusMusicDefaults(FixtureDirectory root)
    {
        const string theme = "data/local-versus-music.def";
        root.Write(theme, "[Info]\nname = Music fixture\n");
        var startup = DesktopStartup.Load(root.Path, ["-config", "roster-probe.ini", "-r", theme], persist: false);
        var implicitMusic = BackgroundMusic.ForMotif(startup);
        int state = 783;
        foreach (string cue in new[] { "title", "select", "vs" })
            Require(implicitMusic.Select(cue, ref state) is null, "Absent menu music is silent.");
        Require(state == 1372171782, "Title, select and versus each consume a silent music draw before match one.");
        foreach (string cue in new[] { "select", "vs" })
            Require(implicitMusic.Select(cue, ref state) is null, "Absent rematch menu music is silent.");
        Require(state == 336611391, "Select and versus each consume a silent music draw before the rematch.");

        root.Write(theme, "[Info]\nname = Music fixture\n[Music]\nselect.bgm = authored.ogg\n");
        startup = DesktopStartup.Load(root.Path, ["-config", "roster-probe.ini", "-r", theme], persist: false);
        int authoredState = 783;
        Require(BackgroundMusic.ForMotif(startup).Select("select", ref authoredState) is { FileName: "authored.ogg" }
            && authoredState == 13159881, "An authored track takes priority and consumes only its own draw.");
    }

    // The fixed Windows observer captured these stock choices and battle-to-menu RNG states.
    internal static void CheckStockTitleDemo(string contentRoot)
    {
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", startup => startup);
        var startup = modes.Open(contentRoot, [], persist: false, systemLocale: "en");
        var music = BackgroundMusic.ForMotif(startup);
        var demo = new TitleDemoSelection(startup, seed: 22);
        var first = demo.Next();
        Require(first == new TitleDemoMatch("chars/kfm_zss/kfm_zss.def", 14, "chars/kfm720/kfm720.def", 2,
                    "stages/kfm.def") && demo.RngState == 938548504,
            "The first stock demo supplies its selected fighters, palettes, stage and battle seed.");

        var flags = new Dictionary<string, string>
        {
            ["-p1"] = first.Player1, ["-p2"] = first.Player2, ["-s"] = first.Stage,
            ["-p1.pal"] = first.Palette1.ToString(), ["-p2.pal"] = first.Palette2.ToString(),
            ["-p1.ai"] = "8", ["-p2.ai"] = "8",
        };
        var context = new MatchModeContext(1, 2) { Name = "demo" };
        var silent = QuickVersusMatch.Load(startup, flags, default, context)
            .Definition.StartLive(demo.RngState, 8, 8, null, preMatchTime: 824);
        Require(silent.StepIntro().RngState == 938548504,
            "Stock demo Fight.PlayBgm=0 must leave the original first combat tick's RNG untouched.");
        var audible = QuickVersusMatch.Load(startup, flags, default, context with { Name = "watch" })
            .Definition.StartLive(demo.RngState, 8, 8, null, preMatchTime: 824);
        Require(audible.StepIntro().RngState == 917319513,
            "The same stage in Watch still takes its opening music draw.");

        demo.ResumeFromMatch(2028713357);
        _ = demo.ChooseMusic(music, "title");
        Require(demo.RngState == 987527680, "Title BGM draws once on the completed fight's RNG stream.");
        var second = demo.Next();
        Require(second == new TitleDemoMatch("chars/kfm_zaxis/kfm_zaxis.def", 12, "chars/kfm_zaxis/kfm_zaxis.def", 10,
                    "stages/stage0-720.def") && demo.RngState == 1524837540,
            "The second stock demo retains its next stage and draws unique mirror colors from the battle's successor state.");

        demo.ResumeFromMatch(1811989066);
        Require(demo.ChooseMusic(music, "hiscore") is null && demo.RngState == 634634155,
            "The blank stock Arcade ranking track still advances the same stream.");
        _ = demo.ChooseMusic(music, "title");
        Require(demo.RngState == 1892452083, "The ranking draw precedes the title's next BGM draw.");
        var next = demo.Next();
        Require(next == new TitleDemoMatch("chars/kfm_zss/kfm_zss.def", 3, "chars/kfm_zaxis/kfm_zaxis.def", 8,
                    "stages/stage1.def") && demo.RngState == 1131200755,
            "The next stock demo continues from the ranking and title music with the existing stage bag.");
        Console.WriteLine("PASS captured stock demo choices, silent fight opening and shared battle, ranking and title RNG");

        CheckStockDemoAirRecovery(startup, context);
    }

    private static void CheckPreviewAirPath(FixtureDirectory root)
    {
        const string definition = "chars/preview/preview.def";
        const string air = "[Begin Action 0]\n0,0,0,0,1";
        root.Write("data/preview-motif.def", "[Files]\nselect = preview-roster.def");
        root.Write("data/preview-roster.def", "[Characters]\npreview");
        root.Write(definition, "[Info]\nname = Preview\n[Files]\nanim = \"only-for-preview.air\"");
        root.Write("data/only-for-preview.air", air);
        for (int mode = 0; mode <= 1; mode++)
        {
            root.Write("preview-mode.ini", $"[Config]\nSystem = probe37/read.lua\nBootLoadingMode = {mode}");
            var startup = DesktopStartup.Load(root.Path,
                ["-config", "preview-mode.ini", "-r", "data/preview-motif.def"], persist: false);
            Require(startup.BootLoadingMode == mode, "Configured preview boot mode must be exercised");
            CheckMissingPreview(startup, mode);
        }

        root.Write("only-for-preview.air", air);
        var ready = DesktopStartup.Load(root.Path,
            ["-config", "preview-mode.ini", "-r", "data/preview-motif.def"], persist: false);
        var preloader = new ScreenpackSelectionAssets(ready, SelectRoster.Load(ready), CancellationToken.None);
        preloader.Completion.GetAwaiter().GetResult();
        Require(preloader.Character(definition)?.HasAction(0) == true, "The desktop worker still loads a root AIR");
        Console.WriteLine("PASS eager and deferred desktop previews require a scoped AIR; root fallback succeeds");

        static void CheckMissingPreview(DesktopStartupPlan startup, int mode)
        {
            try
            {
                if (mode == 0)
                {
                    var assets = new ScreenpackSelectionAssets(startup);
                    _ = SelectRoster.LoadAtStartup(startup, () => ValueTask.CompletedTask, assets)
                        .AsTask().GetAwaiter().GetResult();
                }
                else
                {
                    _ = new ScreenpackSelectionAssets(startup, SelectRoster.Load(startup), CancellationToken.None);
                }
            }
            catch (FileNotFoundException error) when (error.FileName == "only-for-preview.air" &&
                error.Message.Contains(definition, StringComparison.Ordinal))
            {
                return;
            }
            throw new Exception($"Desktop boot mode {mode} incorrectly accepted the data-only preview AIR.");
        }
    }

    private static void CheckStockDemoAirRecovery(DesktopStartupPlan startup, MatchModeContext context)
    {
        // The second native idle fight with title seed 1729 ends on an airborne throw recovery.
        // The state owner's 42 command groups determine the draw. KFM720 resolves index 20 as recovery.
        var flags = new Dictionary<string, string>
        {
            ["-p1"] = "chars/kfm_zaxis/kfm_zaxis.def", ["-p2"] = "chars/kfm720/kfm720.def",
            ["-s"] = "stages/stage3d_outline.def", ["-p1.pal"] = "11", ["-p2.pal"] = "9",
            ["-p1.ai"] = "8", ["-p2.ai"] = "8",
        };
        var match = QuickVersusMatch.Load(startup, flags, default, context)
            .Definition.StartLive(1256138270, 8, 8, null, preMatchTime: 2993);
        CombatFrame Advance() => match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
        for (int tick = 0; tick < 1550; tick++) Advance();

        var before = Advance();
        Require(before.Tick == 1550 && before.Player2.State == 821 && before.RngState == 1796932987,
            $"The stock KFM720 must be in the borrowed throw state before its recovery: {before.Player2.State}, RNG {before.RngState}.");
        var after = Advance();
        Require(after.Tick == 1551 && after.Player2.State == 5210 && after.RngState == 884844776,
            $"The stock CPU must recover from the throw on tick 1551: state {after.Player2.State}, RNG {after.RngState}.");
        Console.WriteLine("PASS the stock CPU recovers during the borrowed throw state using the state owner's command draw");
    }

    private static void CheckRandomTest(DesktopStartupPlan startup, string copper, string quartz,
        string floor, string lab, string shop)
    {
        // main.f_randomtest and start.f_setStage from the pinned engine. The second draw
        // continues with the first draw's RNG unchanged by the synthetic fight.
        (int Seed, string First, string Second)[] cases =
        [
            (783, "0:1 quartz:1 copper:1 shop 955722339",
                "3:3 quartz:1,copper:5,quartz:1 quartz:1,quartz:1,copper:1 shop 1595652888"),
            (40000, "1:3 copper:1,quartz:1,quartz:1 quartz:1,copper:5,quartz:1 lab 16607364",
                "3:4 quartz:1,copper:5,copper:1,quartz:1 quartz:1,quartz:1,quartz:1,copper:3 floor 1246717994"),
            (73000, "2:2 copper:3,copper:1 copper:5,quartz:1 lab 1399422235",
                "1:3 quartz:1,copper:5,quartz:1 copper:1,copper:3,quartz:1 shop 393004810"),
            (112000, "3:2 quartz:1,quartz:1 quartz:1,copper:3 floor 1360799422",
                "0:1 copper:5 copper:3 lab 422744286"),
        ];
        var fighters = new Dictionary<string, string> { [copper] = "copper", [quartz] = "quartz" };
        var stages = new Dictionary<string, string> { [floor] = "floor", [lab] = "lab", [shop] = "shop" };
        foreach (var (seed, first, second) in cases)
        {
            var randomTest = new RandomTestSelection(startup);
            var opening = randomTest.Next(seed);
            Require(Describe(opening) == first, $"RandomTest initial draw for seed {seed}: {Describe(opening)}");
            var rematch = randomTest.Next(opening.BattleSeed);
            Require(Describe(rematch) == second, $"RandomTest subsequent draw for seed {seed}: {Describe(rematch)}");
        }
        Console.WriteLine("PASS eight pinned RandomTest draws across all prior team modes, assigned stages and palette cycles");

        string Team(IReadOnlyList<RandomTestFighter> members) =>
            string.Join(",", members.Select(member => $"{fighters[member.Definition]}:{member.Palette}"));

        string Describe(RandomTestMatch match) => $"{(int)match.TeamMode}:{match.First.Count} {Team(match.First)} "
            + $"{Team(match.Second)} {stages[match.Stage]} {match.BattleSeed}";
    }

    private static void Add(ZipArchive archive, string path, string text)
    {
        using var stream = archive.CreateEntry(path).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    private static void Require(bool rule, string detail)
    {
        if (!rule) throw new Exception(detail);
    }
}
