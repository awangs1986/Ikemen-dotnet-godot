using System.Text.Json;
using Ikemen.Core.Combat;

internal static class DesktopRefreshChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("ikemen-refresh-");
        try
        {
            CheckStops(folder.FullName);
            CheckDiagnosticIdentity(folder.FullName);
            CheckSelectionRefresh(folder.FullName);
            CheckNaturalArcadeIntroHandoff(folder.FullName);
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine("PASS fixed-tick and event stops retain the final UI refresh while the title runs its storyboard");
        Console.WriteLine("PASS desktop refresh records the engine selection and emits each mode transition once");
    }

    private static void CheckDiagnosticIdentity(string folder)
    {
        string scene = Path.Combine(folder, "diagnostic.json");
        File.WriteAllText(scene, """
            {"schema":1,"id":"diagnostic","entry":"game","ui_from_startup":true,
             "limits":{"ui":1,"battle":0},"input":[],"stop":{"domain":"ui","tick":0}}
            """);
        string Capture(string name, string? pin)
        {
            string path = Path.Combine(folder, name);
            var run = pin is null ? BehaviorAcceptanceRun.Open(scene, path) : BehaviorAcceptanceRun.Open(scene, path, pin);
            run.ObserveStartupLoading(0, 1);
            if (!run.Passed) throw new Exception("Missing startup sample.");
            return File.ReadAllText(path);
        }
        string ordinary = Capture("ordinary.json", null);
        string digest = new('b', 64);
        string diagnostic = Capture("clock.json", digest);
        if (ordinary.Contains("diagnostic_startup_clock_sha256", StringComparison.Ordinal) ||
            diagnostic != ordinary[..^1] + ",\"diagnostic_startup_clock_sha256\":\"" + digest + "\"}")
            throw new Exception("Startup diagnostic changed records or omitted the clock digest.");
    }

    private static void CheckStops(string folder)
    {
        var scenario = Path.Combine(folder, "scene.json");
        var output = Path.Combine(folder, "trace.json");
        foreach (var stop in new object[] { new { domain = "ui", tick = 1 }, new { domain = "ui", @event = "title" } })
        {
            File.WriteAllText(scenario, JsonSerializer.Serialize(new
            {
                schema = 1, id = "opening", entry = "game", ui_from_startup = true, limits = new { ui = 2, battle = 0 },
                input = new[] { new { domain = "ui", tick = 1, players = new[] { 16, 0 } } }, stop
            }));
            var run = BehaviorAcceptanceRun.Open(scenario, output);
            run.ObserveStartupLoading(0, 1);
            run.StepUi("title", "menuarcade", 1, (_, _) => { });
            if (run.Finished || File.Exists(output))
                throw new Exception("Stopped before the terminal title refresh.");
            run.ObserveUiRefresh("opening", 1, 1, initialGroup: "title_info");
            using var trace = JsonDocument.Parse(File.ReadAllBytes(output));
            var rows = trace.RootElement.GetProperty("observations");
            var final = rows[3].GetProperty("values");
            if (!run.Passed || rows.GetArrayLength() != 4 || rows[3].GetProperty("tick").GetInt32() != 1 ||
                rows[2].GetProperty("values").GetProperty("stage").GetString() != "title" ||
                final.GetProperty("stage").GetString() != "opening" || final.GetProperty("input")[0].GetInt32() != 16 ||
                final.GetProperty("frame_counter").GetInt32() != 1 || final.GetProperty("ui_frame_counter").GetInt32() != 2 ||
                final.GetProperty("selected_stage").GetInt32() != -1 || final.GetProperty("group").GetString() != "title_info")
                throw new Exception("Title input, storyboard presentation or terminal refresh differs.");
            File.Delete(output);
        }
    }

    private static void CheckSelectionRefresh(string folder)
    {
        var scenario = Path.Combine(folder, "selection.json");
        var output = Path.Combine(folder, "selection-trace.json");
        File.WriteAllText(scenario, """
            {"schema":1,"id":"selection","entry":"game","limits":{"ui":2,"battle":0},
             "input":[],"stop":{"domain":"ui","tick":1}}
            """);
        var run = BehaviorAcceptanceRun.Open(scenario, output);
        run.StepUi("select", null, 0, (_, _) => { });
        run.ObserveUiRefresh("select", 0, 1, selection: ("title_info", "arcade", [[], []], -1));
        run.StepUi("versus", null, 1, (_, _) => { });
        run.ObserveUiRefresh("versus", 1, 1, selection: ("title_info", "arcade", [[[0, 2]], [[1, 1]]], 3));

        using var trace = JsonDocument.Parse(File.ReadAllBytes(output));
        var root = trace.RootElement;
        var observations = root.GetProperty("observations");
        var select = observations[1].GetProperty("values");
        var versus = observations[3].GetProperty("values");
        if (!run.Passed || select.GetProperty("selected")[0].GetArrayLength() != 0 ||
            select.GetProperty("selected_stage").GetInt32() != -1 ||
            versus.GetProperty("selected_stage").GetInt32() != 3 ||
            versus.GetProperty("selected")[0][0][1].GetInt32() != 2 ||
            versus.GetProperty("selected")[1][0][0].GetInt32() != 1 ||
            root.GetProperty("events").EnumerateArray().Count(e => e.GetProperty("key").GetString() == "mode_changed") != 1)
            throw new Exception("An observed lineup, stage or mode transition was omitted or duplicated.");
    }

    private static void CheckNaturalArcadeIntroHandoff(string folder)
    {
        var scenario = Path.Combine(folder, "arcade-intro.json");
        File.WriteAllText(scenario, """
            {"schema":1,"id":"arcade-intro","entry":"game","limits":{"ui":3,"battle":0},
             "input":[{"domain":"ui","tick":1,"players":[8192,0]}],"stop":{"domain":"ui","tick":2}}
            """);
        foreach (bool natural in new[] { false, true })
        {
            var output = Path.Combine(folder, $"arcade-intro-{natural}.json");
            var run = BehaviorAcceptanceRun.Open(scenario, output);
            run.StepUi("intro", null, 0, (_, _) => { });
            run.ObserveUiRefresh("intro", 0, 1);
            run.StepUi("intro", null, 1, (first, second) =>
            {
                if ((int)first != 8192 || (int)second != 0)
                    throw new Exception("The Arcade handoff lost its physical Menu sample.");
            });
            run.ObserveUiRefresh("versus", 1, 1, arcadeIntroVersusRefresh: natural);
            run.StepUi("versus", null, 2, (_, _) => { });
            run.ObserveUiRefresh("versus", 2, 1);

            using var trace = JsonDocument.Parse(File.ReadAllBytes(output));
            var root = trace.RootElement;
            var rows = root.GetProperty("observations");
            var versus = root.GetProperty("events").EnumerateArray().Single(row =>
                row.GetProperty("key").GetString() == "ui-stage" &&
                row.GetProperty("values").GetProperty("stage").GetString() == "versus");
            if (!run.Passed || versus.GetProperty("tick").GetInt32() != (natural ? 1 : 2) ||
                rows[2].GetProperty("values").GetProperty("stage").GetString() != (natural ? "versus" : "intro") ||
                rows[2].GetProperty("values").GetProperty("input")[0].GetInt32() != 8192 ||
                rows[3].GetProperty("values").GetProperty("stage").GetString() != "versus")
                throw new Exception("Arcade VS refresh ownership changed for neutral expiry or a storyboard command.");
        }
    }

}
