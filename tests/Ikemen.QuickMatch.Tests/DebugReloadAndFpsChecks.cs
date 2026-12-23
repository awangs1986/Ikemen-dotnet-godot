using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class DebugReloadAndFpsChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        CheckDebugFps();
        CheckDebugReloadDiskEdit(game, original);
        CheckDebugReloadTrainingReset(game, original);
        CheckDebugReloadGuardsAndFailure(game, original);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void CheckDebugFps()
    {
        const long freq = 10_000_000;
        var fps = new DesktopDebugFps(freq);
        long t = 1_000_000;

        // First call seeds previous counter without dividing by process uptime.
        Require(fps.Update(t) == 0f, "Initial FPS sample should seed counter and stay 0.");

        // Single 60 FPS frame: 0 * 0.95 + 60 * 0.05 = 3.0f (upstream system_sdl.go:358).
        t += freq / 60;
        float first = fps.Update(t);
        Require(MathF.Abs(first - 3.0f) < 0.001f, $"Expected EMA 3.0 after first 60 FPS frame, got {first}.");

        // Feed 30 FPS frames -> converges far below 60 (hardcoded 60 MUST fail!).
        for (int i = 0; i < 120; i++)
        {
            t += freq / 30;
            fps.Update(t);
        }
        float low = fps.Value;
        Require(low > 29.5f && low < 30.8f, $"Expected convergence near 30 FPS, got {low}.");
        Require(MathF.Abs(low - 60f) > 20f, "FPS stayed pinned near 60 under 30 FPS input.");
        string lowInfo = fps.FormatEngineInfo(12, 1, 60, 100);
        Require(lowInfo == $"Frames: 12, VSync: 1; Speed: 60/100%; FPS: {low:F1}",
            $"Unexpected engineInfo format: {lowInfo}");

        // Feed 120 FPS frames -> converges far above 60.
        for (int i = 0; i < 150; i++)
        {
            t += freq / 120;
            fps.Update(t);
        }
        float high = fps.Value;
        Require(high > 118.5f && high < 120.5f, $"Expected convergence near 120 FPS, got {high}.");
        Require(MathF.Abs(high - 60f) > 50f, "FPS stayed pinned near 60 under 120 FPS input.");

        // Non-monotonic / zero-delta counter must leave value unchanged (system_sdl.go:355).
        Require(fps.Update(t) == high, "Zero-delta sample changed FPS.");
        Require(fps.Update(t - 100) == high, "Negative-delta sample changed FPS.");

        // FightingMatch validation.
        Require(fps.Value == high, "Negative delta altered tracked FPS.");
        fps.Reset();
        Require(fps.Value == 0f, "Reset did not clear FPS.");

        // Guard against invalid frequency.
        bool rejected = false;
        try { _ = new DesktopDebugFps(0); } catch (ArgumentOutOfRangeException) { rejected = true; }
        Require(rejected, "Zero frequency was accepted.");

        Console.WriteLine($"PASS desktop getGameFPS tracks real timing (30->{low:F2}, 120->{high:F2}) and formats engineInfo");
    }

    private static void CheckDebugReloadDiskEdit(string game, MatchSetup original)
    {
        const string defRel = "chars/hit-confirm/debug-reload-p1.def";
        const string zssRel = "chars/hit-confirm/debug-reload-p1.zss";
        const string stageRel = "stages/debug-reload-stage.def";

        string defPath = Path.Combine(game, defRel);
        string zssPath = Path.Combine(game, zssRel);
        string stagePath = Path.Combine(game, stageRel);

        File.WriteAllText(defPath, File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-reload-p1.zss"));
        File.WriteAllText(zssPath, """
            [StateDef -4]
            DisplayToClipboard {
                text: "v1:%d";
                params: Floor(StageConst(ReloadStageTag));
            }
            """);
        File.WriteAllText(stagePath,
            File.ReadAllText(Path.Combine(game, original.Stage)) + "\n[Constants]\nReloadStageTag = 11\n");

        var setup = original with { Player1 = defRel, Stage = stageRel };
        var def = setup.Load(game).WithDebugRoundReset();
        var match = def.Start(783);
        match.SetGameFps(42.5f);

        var initial = match.Step(new(match.NextFrame, default, default));
        Require(initial.Player1.DebugClipboard is ["v1:11"],
            $"Expected initial clipboard v1:11, got {string.Join(",", initial.Player1.DebugClipboard ?? [])}");

        // Edit BOTH the character ZSS and stage DEF on disk while match is live.
        File.WriteAllText(zssPath, """
            [StateDef -4]
            DisplayToClipboard {
                text: "v2:%d";
                params: Floor(StageConst(ReloadStageTag));
            }
            """);
        File.WriteAllText(stagePath,
            File.ReadAllText(Path.Combine(game, original.Stage))
                .Replace("p1startx = -52", "p1startx = -99") + "\n[Constants]\nReloadStageTag = 22\n");

        Require(match.RequestDebugReload(), "Local debug reload request was rejected.");
        Require(match.AssetRestartPending, "RequestDebugReload did not latch AssetRestartPending.");

        var (reloadedDef, reloaded) = match.RestartAssets();
        Require(reloadedDef.Stage.Player1.Position.X == -99,
            $"Stage DEF edit not reloaded; expected p1startx -99, got {reloadedDef.Stage.Player1.Position.X}.");
        Require(MathF.Abs(reloaded.GameFps - 42.5f) < 0.001f,
            $"Reload lost live GameFps value (got {reloaded.GameFps}).");

        var after = reloaded.Step(new(reloaded.NextFrame, default, default));
        Require(after.Player1.DebugClipboard is ["v2:22"],
            $"Reload did not pick up edited ZSS and stage DEF; got {string.Join(",", after.Player1.DebugClipboard ?? [])}");

        Console.WriteLine("PASS debug reload (Shift+F4) re-reads character ZSS and stage DEF from disk and preserves FPS");
    }

    private static void CheckDebugReloadTrainingReset(string game, MatchSetup original)
    {
        var def = original.Load(game).WithDebugRoundReset();
        var match = def.StartTraining(783, difficulty: 3);
        match.SetTrainingDummy(new TrainingDummySettings(
            Control: TrainingDummyControl.Ai,
            AiLevel: 7,
            Posture: TrainingDummyPosture.Crouch,
            Guard: TrainingDummyGuard.All,
            ButtonJam: InputBits.A)
        {
            FallRecovery = TrainingDummyFallRecovery.Air,
            Distance = TrainingDummyDistance.Far
        });
        Require(match.DummySettings!.Control == TrainingDummyControl.Ai && match.DummySettings.AiLevel == 7,
            "Training dummy settings did not apply.");

        Require(match.RequestDebugReload(), "Training debug reload was rejected.");
        var (_, reloaded) = match.RestartAssets();
        var reset = reloaded.DummySettings!;
        Require(reset.Control == TrainingDummyControl.Cooperative &&
                reset.AiLevel == 3 &&
                reset.Posture == TrainingDummyPosture.Stand &&
                reset.Guard == TrainingDummyGuard.None &&
                reset.FallRecovery == TrainingDummyFallRecovery.None &&
                reset.Distance == TrainingDummyDistance.Any &&
                reset.ButtonJam == InputBits.None,
            $"Training settings were not reset to defaults (difficulty=3): {reset}");

        // Verify P2 AI level is 0 after reset (menu.f_trainingReset).
        var frame = reloaded.IntroPending
            ? reloaded.StepIntro(new(-1, default, default))
            : reloaded.Step(new(reloaded.NextFrame, default, default));
        Require(frame.Player2.AiLevel == 0,
            $"Expected P2 AI level 0 after training reset, got {frame.Player2.AiLevel}.");

        Console.WriteLine("PASS debug reload resets training menu settings to defaults and P2 AI level to 0");
    }

    private static void CheckDebugReloadGuardsAndFailure(string game, MatchSetup original)
    {
        const string defRel = "chars/hit-confirm/debug-reload-guard.def";
        const string zssRel = "chars/hit-confirm/debug-reload-guard.zss";
        string defPath = Path.Combine(game, defRel);
        string zssPath = Path.Combine(game, zssRel);
        File.WriteAllText(defPath, File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-reload-guard.zss"));
        File.WriteAllText(zssPath, "[StateDef -4]\n");

        var def = (original with { Player1 = defRel }).Load(game);
        var sync = def.Start(783);
        sync.UseSynchronizedMatchInput();
        Require(!sync.RequestDebugReload(), "Synchronized match accepted debug reload.");

        var rollback = def.Start(783);
        rollback.UseSynchronizedMatchInput(rollback: true);
        Require(!rollback.RequestDebugReload(), "Rollback match accepted debug reload.");

        // Invalid GameFps rejected.
        var match = def.Start(783);
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, -1f })
        {
            bool threw = false;
            try { match.SetGameFps(bad); } catch (ArgumentOutOfRangeException) { threw = true; }
            Require(threw, $"SetGameFps accepted invalid value {bad}.");
        }

        // Corrupt edit on disk leaves live match intact on RestartAssets().
        File.Delete(zssPath);
        Require(match.RequestDebugReload(), "Local reload rejected.");
        bool failed = false;
        try { _ = match.RestartAssets(); }
        catch (InvalidDataException) { failed = true; }
        Require(failed, "Missing ZSS on reload unexpectedly succeeded.");
        Require(match.AssetRestartPending && match.NextFrame == 0, "Failed reload mutated live match.");

        Console.WriteLine("PASS debug reload rejects synchronized/rollback matches, rejects invalid FPS, and fails atomically");
    }
}
