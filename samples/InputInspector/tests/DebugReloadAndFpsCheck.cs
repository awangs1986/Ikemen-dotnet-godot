using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>
/// Headless Godot verification for ticket R26:
/// - Shift+F4 reload() picks up live disk edits to fighter ZSS and stage DEF, closes pause menu,
///   resets training settings, honors DebugKeys gate and modifier/echo guards, and does not leak nodes.
/// - getGameFPS reflects real injected and wall-clock elapsed timing (never hardcoded 60 FPS).
/// </summary>
public partial class DebugReloadAndFpsCheck : Node
{
    public override async void _Ready()
    {
        var temp = Directory.CreateTempSubdirectory("ikemen-r26-");
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Require(DisplayServer.GetName() == "headless" && AudioServer.GetDriverName() == "Dummy",
                "Run with --headless --audio-driver Dummy.");
            Require(args.Length == 1 && File.Exists(args[0]), "Pass path to duel.zip.");

            ZipFile.ExtractToDirectory(args[0], temp.FullName);
            CheckDebugKeysGates(temp.FullName);
            await CheckLiveBattleReloadAndMenuCloseAsync(temp.FullName);
            CheckLiveTrainingResetAndFps(temp.FullName);

            GD.Print("PASS DebugReloadAndFpsCheck");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
        finally
        {
            try { temp.Delete(recursive: true); } catch { /* best-effort temp cleanup */ }
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static InputEventKey MakeKey(Key key, bool ctrl = false, bool shift = false, bool alt = false,
        bool echo = false, bool pressed = true) => new()
    {
        Keycode = key,
        PhysicalKeycode = key,
        CtrlPressed = ctrl,
        ShiftPressed = shift,
        AltPressed = alt,
        Echo = echo,
        Pressed = pressed,
    };

    private static DesktopStartupPlan MakeStartup(string root, bool debugKeys)
    {
        var configPath = Path.Combine(root, "reference/config.ini");
        var text = File.ReadAllText(configPath);
        if (!text.Contains("[Debug]", StringComparison.OrdinalIgnoreCase))
            text += "\n[Debug]\n";
        text = text.Replace("AllowDebugKeys = 1", $"AllowDebugKeys = {(debugKeys ? 1 : 0)}")
                   .Replace("AllowDebugKeys = 0", $"AllowDebugKeys = {(debugKeys ? 1 : 0)}");
        if (!text.Contains("AllowDebugKeys", StringComparison.OrdinalIgnoreCase))
            text = text.Replace("[Debug]", $"[Debug]\nAllowDebugKeys = {(debugKeys ? 1 : 0)}");
        File.WriteAllText(configPath, text);
        return DesktopStartup.Load(root, ["-nojoy", "-nosound", "-config", "reference/config.ini"], persist: false);
    }

    private void CheckDebugKeysGates(string root)
    {
        var setup = new MatchSetup("chars/hit-confirm/robot.def", "chars/hit-confirm/robot.def",
            "stages/robot-duel.def", "reference/fight.def", "reference/config.ini");

        // DebugKeys=0 must reject Shift+F4 and bare F4.
        var disabledPlan = MakeStartup(root, debugKeys: false);
        var disabledOpts = new DesktopGameplayOptions(disabledPlan);
        var disabledMatch = setup.Load(root).WithDebugRoundReset().Start(783);
        int closedCount = 0;
        var disabledKeys = new GodotFightDebugKeys(disabledOpts, disabledMatch, GetWindow(), () => { })
        {
            CloseMenu = () => closedCount++
        };
        using (var shiftF4 = MakeKey(Key.F4, shift: true))
        {
            Require(!disabledKeys.HandleInput(shiftF4), "DebugKeys=0 accepted Shift+F4.");
            Require(!disabledKeys.HandleReloadInput(shiftF4), "DebugKeys=0 accepted HandleReloadInput.");
        }
        Require(!disabledMatch.AssetRestartPending && closedCount == 0, "DebugKeys=0 mutated reload state.");

        // DebugKeys=1: modifier, echo, release guards + bare F4 stays round-reset only.
        var enabledPlan = MakeStartup(root, debugKeys: true);
        var enabledOpts = new DesktopGameplayOptions(enabledPlan);
        var enabledMatch = setup.Load(root).WithDebugRoundReset().Start(783);
        var enabledKeys = new GodotFightDebugKeys(enabledOpts, enabledMatch, GetWindow(), () => { })
        {
            CloseMenu = () => closedCount++
        };

        using (var ctrlF4 = MakeKey(Key.F4, ctrl: true))
            Require(!enabledKeys.HandleInput(ctrlF4) && !enabledKeys.HandleReloadInput(ctrlF4), "Ctrl+F4 accepted.");
        using (var ctrlShiftF4 = MakeKey(Key.F4, ctrl: true, shift: true))
            Require(!enabledKeys.HandleInput(ctrlShiftF4) && !enabledKeys.HandleReloadInput(ctrlShiftF4), "Ctrl+Shift+F4 accepted.");
        using (var altShiftF4 = MakeKey(Key.F4, alt: true, shift: true))
            Require(!enabledKeys.HandleInput(altShiftF4) && !enabledKeys.HandleReloadInput(altShiftF4), "Alt+Shift+F4 accepted.");
        using (var echoShiftF4 = MakeKey(Key.F4, shift: true, echo: true))
            Require(!enabledKeys.HandleInput(echoShiftF4) && !enabledKeys.HandleReloadInput(echoShiftF4), "Echo Shift+F4 accepted.");
        using (var releaseShiftF4 = MakeKey(Key.F4, shift: true, pressed: false))
            Require(!enabledKeys.HandleInput(releaseShiftF4) && !enabledKeys.HandleReloadInput(releaseShiftF4), "Release Shift+F4 accepted.");

        // Bare F4 queues round reset ONLY (never AssetRestartPending or CloseMenu).
        using (var bareF4 = MakeKey(Key.F4))
        {
            Require(enabledKeys.HandleInput(bareF4), "Bare F4 rejected.");
            Require(!enabledKeys.HandleReloadInput(bareF4), "HandleReloadInput accepted bare F4.");
        }
        Require(!enabledMatch.AssetRestartPending && closedCount == 0, "Bare F4 triggered asset reload or closeMenu.");

        // Shift+F4 triggers reload AND closeMenu.
        using (var shiftF4 = MakeKey(Key.F4, shift: true))
            Require(enabledKeys.HandleInput(shiftF4), "Shift+F4 rejected.");
        Require(enabledMatch.AssetRestartPending && closedCount == 1,
            $"Shift+F4 did not latch reload + closeMenu (pending={enabledMatch.AssetRestartPending}, closed={closedCount}).");

        // HandleReloadInput works directly too (pause-menu path).
        var pausedMatch = setup.Load(root).WithDebugRoundReset().Start(783);
        int pausedClosed = 0;
        var pausedKeys = new GodotFightDebugKeys(enabledOpts, pausedMatch, GetWindow(), () => { })
        {
            CloseMenu = () => pausedClosed++
        };
        using (var shiftF4 = MakeKey(Key.F4, shift: true))
            Require(pausedKeys.HandleReloadInput(shiftF4), "HandleReloadInput rejected Shift+F4.");
        Require(pausedMatch.AssetRestartPending && pausedClosed == 1,
            "HandleReloadInput did not latch reload + closeMenu.");

        GD.Print("PASS DebugReloadAndFpsCheck: DebugKeys gate, modifier/echo/release guards, bare F4 vs Shift+F4, CloseMenu");
    }

    private async System.Threading.Tasks.Task CheckLiveBattleReloadAndMenuCloseAsync(string root)
    {
        const string defRel = "chars/hit-confirm/godot-r26.def";
        const string zssRel = "chars/hit-confirm/godot-r26.zss";
        const string stageRel = "stages/godot-r26.def";

        string defPath = Path.Combine(root, defRel);
        string zssPath = Path.Combine(root, zssRel);
        string stagePath = Path.Combine(root, stageRel);

        File.WriteAllText(defPath, File.ReadAllText(Path.Combine(root, "chars/hit-confirm/robot.def"))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = godot-r26.zss"));
        File.WriteAllText(zssPath, """
            [StateDef -4]
            DisplayToClipboard {
                text: "disk-v1:%d";
                params: Floor(StageConst(R26Tag));
            }
            """);
        File.WriteAllText(stagePath,
            File.ReadAllText(Path.Combine(root, "stages/robot-duel.def")) + "\n[Constants]\nR26Tag = 101\n");

        var plan = MakeStartup(root, debugKeys: true);
        var args = new[] { "-nojoy", "-nosound", "-config", "reference/config.ini", "-p1", defRel, "-p2", "hit-confirm/robot.def",
            "-s", stageRel, "-rounds", "1", "-draws", "0", "-time", "99" };
        var launch = DesktopStartup.Load(root, args, persist: false);
        var selection = QuickVersusMatch.Load(launch, launch.CommandLine);
        var devices = new GodotInputSource();

        const long freq = 10_000_000;
        long counter = 500_000;
        var injectedClock = new DesktopDebugFps(freq, () => counter += freq / 40); // 40 FPS

        using var battle = new VersusBattle(this, launch, selection, devices, displayHud: false,
            battleSeed: 783, debugFps: injectedClock);
        int menuClosed = 0;
        battle.ClosePauseMenu = () => menuClosed++;

        // Advance a few frames to reach live gameplay and observe disk-v1:101.
        var matchField = typeof(VersusBattle).GetField("match", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (int i = 0; i < 6; i++)
        {
            Require(!battle.Advance(60, out int shown) && shown == 1, "Initial battle ended unexpectedly.");
        }
        var initialMatch = (FightingMatch)matchField.GetValue(battle)!;
        var initialProbe = initialMatch.Step(new(initialMatch.NextFrame, default, default));
        Require(initialProbe.Player1.DebugClipboard is ["disk-v1:101"],
            $"Expected disk-v1:101 before reload, got {string.Join(",", initialProbe.Player1.DebugClipboard ?? [])}");

        // Verify injected FPS is tracked (NOT hardcoded 60!).
        float fpsBefore = battle.GameFps;
        string infoBefore = battle.FormatEngineInfo();
        Require(fpsBefore > 0 && fpsBefore < 25f,
            $"Expected real EMA FPS from 40 FPS ticks (<25 after ~6 frames), got {fpsBefore}. Info={infoBefore}");
        Require(infoBefore.Contains($"FPS: {fpsBefore:F1}", StringComparison.Ordinal),
            $"engineInfo missing live FPS: {infoBefore}");
        Require(MathF.Abs(fpsBefore - 60f) > 35f, "FPS looks hardcoded to 60!");

        // Perform live disk edits to BOTH fighter ZSS and stage DEF, then send Shift+F4 while "paused".
        File.WriteAllText(zssPath, """
            [StateDef -4]
            DisplayToClipboard {
                text: "disk-v2:%d";
                params: Floor(StageConst(R26Tag));
            }
            """);
        File.WriteAllText(stagePath,
            File.ReadAllText(Path.Combine(root, "stages/robot-duel.def")) + "\n[Constants]\nR26Tag = 202\n");

        using (var shiftF4 = MakeKey(Key.F4, shift: true))
            Require(battle.HandleDebugReloadInput(shiftF4), "VersusBattle rejected Shift+F4 reload.");
        Require(menuClosed == 1, $"Expected ClosePauseMenu to fire once, got {menuClosed}.");

        // Next Advance() applies ApplyAssetRestart() and steps the reloaded match.
        Require(!battle.Advance(60, out _), "Battle unexpectedly ended after Shift+F4 reload.");
        var reloadedMatch = (FightingMatch)matchField.GetValue(battle)!;
        Require(!ReferenceEquals(initialMatch, reloadedMatch), "Reload did not replace FightingMatch instance.");
        var reloadedProbe = reloadedMatch.IntroPending
            ? reloadedMatch.StepIntro(new(-1, default, default))
            : reloadedMatch.Step(new(reloadedMatch.NextFrame, default, default));
        Require(reloadedProbe.Player1.DebugClipboard is ["disk-v2:202"],
            $"Reload failed to pick up disk edit; got {string.Join(",", reloadedProbe.Player1.DebugClipboard ?? [])}");

        // Warmup + repeat reload check for ObjectNodeCount leaks across real frames (no forced GC!).
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        double baselineNodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int round = 0; round < 4; round++)
        {
            using (var shiftF4 = MakeKey(Key.F4, shift: true))
                Require(battle.HandleDebugInput(shiftF4), $"Reload {round} rejected.");
            Require(!battle.Advance(60, out _), $"Reload {round} ended match.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        double afterNodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        GD.Print($"[r26-nodes] baseline={baselineNodes} after4Reloads={afterNodes} delta={afterNodes - baselineNodes}");
        Require(afterNodes <= baselineNodes,
            $"ObjectNodeCount leaked across 4 reloads: baseline={baselineNodes}, after={afterNodes}");

        GD.Print($"PASS DebugReloadAndFpsCheck: live VersusBattle Shift+F4 reloaded ZSS+stage (v1:101->v2:202), fps={fpsBefore:F2}");
    }

    private void CheckLiveTrainingResetAndFps(string root)
    {
        var launch = DesktopStartup.Load(root, ["-nojoy", "-nosound", "-config", "reference/config.ini", "-p1", "hit-confirm/robot.def",
            "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def", "-rounds", "1", "-draws", "0", "-time", "99"], persist: false);
        var selection = QuickVersusMatch.Load(launch, launch.CommandLine);
        var devices = new GodotInputSource();

        // Feed 90 FPS timestamps and verify FPS rises above 60 after convergence.
        const long freq = 10_000_000;
        long counter = 900_000;
        var fastClock = new DesktopDebugFps(freq, () => counter += freq / 90);
        using var battle = new VersusBattle(this, launch, selection, devices, displayHud: false,
            battleSeed: 783, training: true, debugFps: fastClock);

        battle.SetTrainingDummy(new TrainingDummySettings(
            Control: TrainingDummyControl.Ai,
            AiLevel: 8,
            Posture: TrainingDummyPosture.Jump,
            Guard: TrainingDummyGuard.All,
            ButtonJam: InputBits.B)
        {
            FallRecovery = TrainingDummyFallRecovery.Ground,
            Distance = TrainingDummyDistance.Close
        });
        Require(battle.DummySettings.Control == TrainingDummyControl.Ai && battle.DummySettings.AiLevel == 8,
            "Failed to configure training dummy before reload.");

        for (int i = 0; i < 120; i++)
            Require(!battle.Advance(60, out _), "Training battle ended unexpectedly.");
        Require(battle.GameFps > 85f && battle.GameFps < 91f,
            $"Expected converged ~90 FPS, got {battle.GameFps}.");

        using (var shiftF4 = MakeKey(Key.F4, shift: true))
            Require(battle.HandleDebugInput(shiftF4), "Training Shift+F4 rejected.");
        Require(!battle.Advance(60, out _), "Training battle ended after reload.");

        var expectedDifficulty = new DesktopGameplayOptions(launch).Get(DesktopGameplayOption.Difficulty);
        var reset = battle.DummySettings;
        Require(reset.Control == TrainingDummyControl.Cooperative &&
                reset.AiLevel == expectedDifficulty &&
                reset.Posture == TrainingDummyPosture.Stand &&
                reset.Guard == TrainingDummyGuard.None &&
                reset.FallRecovery == TrainingDummyFallRecovery.None &&
                reset.Distance == TrainingDummyDistance.Any &&
                reset.ButtonJam == InputBits.None,
            $"Training dummy not reset after Shift+F4: {reset}");

        GD.Print($"PASS DebugReloadAndFpsCheck: training reset after Shift+F4 (diff={expectedDifficulty}), fastFps={battle.GameFps:F2}");
    }
}
