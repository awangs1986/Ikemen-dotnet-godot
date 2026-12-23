using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class MotifVarChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string dir = "chars/hit-confirm";
        const string probe = dir + "/motif-value.def";
        const string customMotif = "reference/motif-value.def";
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        if (!definition.Contains("st4 = round.cns", StringComparison.Ordinal))
            throw new InvalidOperationException("The MotifVar fixture needs the base state list.");
        File.WriteAllText(Path.Combine(game, probe),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = motif-value.cns"));
        File.WriteAllText(Path.Combine(game, dir, "motif-value.cns"), """
            [Statedef -4]
            [State -4, read effective demo settings even in an ordinary match]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d/%d/%d/%d/%d|%d/%d/%d/%d/%d/%d/%d/%d"
            params = MotifVar(Demo_Mode.Fight.EndTime), MotifVar(demo_mode.fight.bars.display), MotifVar(demo_mode.cancel.key), MotifVar(demo_mode.fight.playbgm), MotifVar(demo_mode.unknown), MotifVar(demo_mode.fadein.time), MotifVar(demo_mode.fadeout.time), MotifVar(demo_mode.fadein.anim), MotifVar(demo_mode.fadeout.anim), MotifVar(demo_mode.select.enabled), MotifVar(demo_mode.vsscreen.enabled), MotifVar(demo_mode.debuginfo), MotifVar(demo_mode.fadein.missing)
            """);
        File.WriteAllText(Path.Combine(game, customMotif), """
            [Demo Mode]
            fight.endtime = 0
            fight.endtime = 39
            fight.bars.display = 1
            cancel.key = s
            fadein.time = 0
            fadeout.time = 7
            fadein.anim = 810
            fadeout.anim = 811
            select.enabled = 1
            vsscreen.enabled = 1
            debuginfo = 1
            """);
        var original = (setup with { Player1 = probe }).Load(game).Start(1729);
        Check(original, "1500/0/0/0/0|50/50/-1/-1/0/0/0/0");
        var saved = original.CaptureSnapshot();
        var selected = (setup with { Player1 = probe, Motif = customMotif }).Load(game).Start(1729);
        Check(selected, "0/1/0/0/0|0/7/810/811/1/1/1/0");
        Check(saved.Restore(), "1500/0/0/0/0|50/50/-1/-1/0/0/0/0");
        Console.WriteLine("PASS MotifVar reads effective demo settings per match; explicit zero, flags and missing or nonnumeric values follow CNS behavior");
        CheckScreenFields(game, setup, definition);
        CheckDirectLaunch(game, setup, definition);
    }

    private static void CheckDirectLaunch(string game, MatchSetup setup, string definition)
    {
        const string dir = "chars/hit-confirm/";
        const string probe = dir + "motif-direct.def";
        const string motif = "reference/motif-direct.def";
        File.WriteAllText(Path.Combine(game, probe),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = motif-direct.cns"));
        File.WriteAllText(Path.Combine(game, dir, "motif-direct.cns"), """
            [Statedef -4]
            [State -4, evaluate force only when mode enables the controller]
            type = Dialogue
            trigger1 = 1
            text0 = "hello"
            force = (var(34) := 1) * 0
            [State -4, sample]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%T:%d:%d"
            params = MotifVar(select_info.rows), MotifVar(select_info.rows), var(34)
            """);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", plan => plan);
        File.WriteAllText(Path.Combine(game, "reference/motif-direct-select.def"),
            "[Characters]\nhit-confirm/motif-direct\nhit-confirm/robot\n");
        foreach (var (rows, expected) in new[] { ("", 2), ("rows = 3", 3), ("rows = 5", 5) })
        {
            File.WriteAllText(Path.Combine(game, motif),
                $"[Files]\nfight = fight.def\nselect = motif-direct-select.def\n[Select Info]\n{rows}\n");
            string[] args = ["-config", "reference/config.ini", "-r", motif, "-p1", probe,
                "-p2", setup.Player2, "-s", setup.Stage, "-fight", setup.Fight];
            var startup = modes.Open(game, args, persist: false);
            var early = QuickVersusMatch.Load(startup);
            var native = QuickVersusMatch.LoadAfterMotif(startup, startup.CommandLine);
            if (native.UsesFullScreenpack || native.StartupRefreshes != early.StartupRefreshes ||
                native.Definition.Setup.ModeContext is not { HomeTeam: 1, Name: "quickvs" })
                throw new InvalidOperationException("A loaded motif alone must not start title or roster loading.");
            Check(early.Definition.Start(1729), "int32:0:0");
            Check(native.Definition.Start(1729), $"int32:{expected}:0");
            Check(native.Definition.Setup.Load(game).Start(1729), $"int32:{expected}:0");
            var active = native.Definition.Setup with { ModeContext = new MatchModeContext(1, 1) { Name = "freebattle" } };
            Check(active.Load(game).Start(1729), $"int32:{expected}:1");
            var full = QuickVersusMatch.Load(modes.Open(game, [.. args, "-loadmotif"], persist: false));
            Check(full.Definition.Start(1729), $"int32:{expected}:1");
            string path = Path.Combine(game, $"motif-direct-{expected}.json");
            DiagnosticReplay.Write(path, native.Definition, 1729, [new TwoPlayerInputFrame(0, default, default)]);
            var replay = DiagnosticReplay.Read(path);
            Check(replay.LoadDefinition(game, native.Definition.Setup).Start(1729), $"int32:{expected}:0");
            try
            {
                replay.LoadDefinition(game, early.Definition.Setup);
                throw new InvalidOperationException("A direct host recording accepted an unloaded motif.");
            }
            catch (InvalidDataException error) when (error.Message.Contains("motif availability", StringComparison.Ordinal)) { }
            Check(QuickVersusMatch.Load(startup).Definition.Start(1729), "int32:0:0");
        }
        Console.WriteLine("PASS native motif, early CLI and reloaded setup keep independent typed rows and startup clocks");
    }

    private static void CheckScreenFields(string game, MatchSetup setup, string definition)
    {
        const string probe = "chars/hit-confirm/motif-screen.def";
        const string custom = "reference/motif-screen.def";
        File.WriteAllText(Path.Combine(game, probe),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = motif-screen.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/motif-screen.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%d:%d:%d:%d:%d:%d:%d|%.2f:%.2f:%d|%d:%d:%d:%d:%d:%d|%d:%d:%d|%T:%T:%T:%T";
                params: MotifVar(Select_Info.Rows), MotifVar(select_info.columns), MotifVar(select_info.wrapping),
                    MotifVar(select_info.paletteselect), MotifVar(select_info.cell.random.switchtime),
                    MotifVar(select_info.palmenu.random.applypal), MotifVar(select_info.p1.face.num),
                    MotifVar(select_info.p1.face.slot.angle), (Player(2), MotifVar(select_info.p3.face.slot.angle)),
                    MotifVar(select_info.p1.face.slot.layerno), MotifVar(vs_screen.time),
                    MotifVar(vs_screen.done.time), MotifVar(vs_screen.orderselect.enabled),
                    MotifVar(victory_screen.winquote.textdelay), MotifVar(continue_screen.enabled),
                    MotifVar(title_info.fadein.time), MotifVar(select_info.pos),
                    MotifVar(info.name), MotifVar(select_info.unknown), MotifVar(select_info.rows),
                    MotifVar(select_info.p1.face.slot.angle), MotifVar(continue_screen.enabled), MotifVar(select_info.pos);
            }
            """);
        const string authored = """
            [Info]
            name = 75
            [Title Info]
            fadein.time = 27
            [Select Info]
            rows = 8
            rows = 2
            columns = 7
            wrapping = 1
            paletteselect = 0
            cell.random.switchtime = 13
            palmenu.random.applypal = true
            p1.face.num = 3
            p1.face.slot.angle = 13.25
            p1.face.slot.layerno = 2
            pos = 17,18
            unknown = 123
            [VS Screen]
            time = 77
            done.time = 6
            orderselect.enabled = 1
            [Victory Screen]
            winquote.textdelay = 4
            [Continue Screen]
            enabled = 1
            """;
        const string tail = "|77:6:1:4:1:27|0:0:0|int32:float32:int32:int32";
        var plan = setup with { Player1 = probe, Motif = custom };
        File.WriteAllText(Path.Combine(game, custom), authored);
        var early = new MatchModeContext(1, 1) { Name = "quickvs", SuppressDialogue = true };
        var quick = (plan with { ModeContext = early }).Load(game).Start(1729);
        var savedQuick = quick.CaptureSnapshot();
        const string uninitialized = "0:0:0:0:0:0:0|0.00:0.00:0|0:0:0:0:0:0|0:0:0|int32:float32:int32:int32";
        Check(quick, uninitialized);
        const string loaded = "8:7:1:0:13:1:3|13.25:13.25:0" + tail;
        Check((plan with { ModeContext = early with { SuppressDialogue = false } }).Load(game).Start(1729), loaded);
        Check((plan with { ModeContext = early with { Name = "arcade" } }).Load(game).Start(1729), loaded);
        Check(savedQuick.Restore(), uninitialized);
        Console.WriteLine("PASS early Quick VS leaves MotifVar typed zero before motif loading, including snapshot restore");
        var first = plan.Load(game).Start(1729);
        var snapshot = first.CaptureSnapshot();
        File.WriteAllText(Path.Combine(game, custom), authored.Replace("p1.face.slot.angle = 13.25",
            "p1.face.angle = 9.5\np3.face.slot.angle = -3.75").Replace("wrapping = 1", "wrapping = 0"));
        Check(plan.Load(game).Start(1729), "8:7:0:0:13:1:3|9.50:-3.75:0" + tail);
        Check(first, loaded);
        Check(snapshot.Restore(), loaded);
        Console.WriteLine("PASS MotifVar reads typed screenpack scalars and inherited member art without leaking INI text or arrays");
    }

    private static void Check(FightingMatch match, string expected)
    {
        var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
            throw new InvalidOperationException($"Expected MotifVar {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
    }
}
