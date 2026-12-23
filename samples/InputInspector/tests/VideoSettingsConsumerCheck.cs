using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>
/// Headless consumer verification for Options persistence and real video setting readback:
/// Time, Video.MSAA (including invalid 3 -> 0), Video.EnableModelShadow (0 vs 1 on GodotStageModel),
/// and Video.RenderMode (Vulkan 1.3, OpenGL 3.3, OpenGL ES 3.2, invalid fallback warning).
/// Includes a negative control that mutates the saved INI while bypassing consumer reload.
/// </summary>
public partial class VideoSettingsConsumerCheck : Node
{
    private const string Fighter = "chars/kfm_zss/kfm_zss.def";
    private const string Stage3d = "stages/stage3d.def";

    private sealed record ConsumerSnapshot(
        int Time,
        int Msaa,
        bool EnableModelShadow,
        string RenderMode,
        string RenderingDriver,
        string? RenderWarning,
        Viewport.Msaa WindowMsaa2D,
        Viewport.Msaa WindowMsaa3D,
        Viewport.Msaa GameViewportMsaa2D,
        Viewport.Msaa GameViewportMsaa3D,
        Viewport.Msaa? StageViewportMsaa2D,
        Viewport.Msaa? StageViewportMsaa3D,
        bool StageModelShadowsEnabled,
        int MeshCount,
        int MeshShadowOnCount,
        int MeshShadowOffCount,
        int LightCount,
        int LightShadowOnCount,
        int LightShadowOffCount);

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length < 1 || args.Length > 2)
                throw new InvalidOperationException("Usage: VideoSettingsConsumerCheck --headless -- <stock-root> [output-json]");
            string root = Path.GetFullPath(args[0]);
            string? outputPath = args.Length == 2 ? Path.GetFullPath(args[1]) : null;
            using var temp = new TempDirectory();
            string configPath = Path.Combine(temp.Path, "video-settings.ini");

            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);

            // 1. Seed initial INI and persist normalized form.
            File.WriteAllText(configPath, """
                [Config]
                System = external/script/main.lua
                Motif = data/ikemen1/system.def
                WindowTitle = VideoSettingsCheck

                [Options]
                Time = 99

                [Video]
                GameWidth = 1280
                GameHeight = 720
                WindowWidth = 1280
                WindowHeight = 720
                EnableModel = 1
                EnableModelShadow = 1
                MSAA = 0
                RenderMode = OpenGL 3.3
                """);
            string[] cli = ["-config", configPath, "-nojoy", "-nosound", "-nomusic"];
            var plan0 = modes.Open(root, cli, persist: true);
            byte[] savedBytes0 = File.ReadAllBytes(configPath);
            var initialRead = CaptureConsumers(root, configPath, plan0);
            Require(initialRead.Time == 99 && initialRead.Msaa == 0 && initialRead.EnableModelShadow
                && initialRead.RenderMode == "OpenGL 3.3" && initialRead.RenderingDriver == "opengl3"
                && initialRead.RenderWarning is null
                && initialRead.WindowMsaa2D == Viewport.Msaa.Disabled && initialRead.WindowMsaa3D == Viewport.Msaa.Disabled
                && initialRead.GameViewportMsaa3D == Viewport.Msaa.Disabled
                && initialRead.StageViewportMsaa3D == Viewport.Msaa.Disabled
                && initialRead.MeshCount > 0 && initialRead.MeshShadowOnCount == initialRead.MeshCount
                && initialRead.MeshShadowOffCount == 0,
                "Initial consumer readback mismatch.");

            // 2. Pending edits then discard: disk bytes remain untouched and fresh reload keeps old values.
            var discarded = new DesktopGameplayOptions(modes.Open(root, cli, persist: false));
            Require(discarded.Adjust(DesktopGameplayOption.RoundTime, -1), "Adjust Time");
            Require(discarded.Adjust(DesktopGameplayOption.Msaa, 1), "Adjust MSAA 0->2");
            Require(discarded.Adjust(DesktopGameplayOption.Msaa, 1), "Adjust MSAA 2->4");
            Require(discarded.Adjust(DesktopGameplayOption.EnableModelShadow, -1), "Adjust EnableModelShadow 1->0");
            discarded.SetRenderer("Vulkan 1.3");
            byte[] afterDiscardBytes = File.ReadAllBytes(configPath);
            Require(savedBytes0.SequenceEqual(afterDiscardBytes), "Discard must not modify saved INI bytes.");
            var afterDiscardPlan = modes.Open(root, cli, persist: false);
            var afterDiscard = CaptureConsumers(root, configPath, afterDiscardPlan);
            var discardCmp = CompareAgainstSnapshot(afterDiscard, initialRead);
            Require(discardCmp.Count == 0, "Discard leaked into reloaded state: " + string.Join("; ", discardCmp));

            // 3. Save edits -> reload -> real consumer readback (Time=95, MSAA=4, EnableModelShadow=0, RenderMode=Vulkan 1.3).
            var pending = new DesktopGameplayOptions(modes.Open(root, cli, persist: false));
            for (int i = 0; i < 4; i++) Require(pending.Adjust(DesktopGameplayOption.RoundTime, -1), "Decrement Time");
            Require(pending.Adjust(DesktopGameplayOption.Msaa, 1), "MSAA 0->2");
            Require(pending.Adjust(DesktopGameplayOption.Msaa, 1), "MSAA 2->4");
            Require(pending.Adjust(DesktopGameplayOption.EnableModelShadow, -1), "EnableModelShadow 1->0");
            pending.SetRenderer("Vulkan 1.3");
            pending.Save();

            var reloadedVulkan = modes.Open(root, cli, persist: false);
            var vulkanSnap = CaptureConsumers(root, configPath, reloadedVulkan);
            Require(vulkanSnap.Time == 95, $"Expected Time 95, got {vulkanSnap.Time}");
            Require(vulkanSnap.Msaa == 4, $"Expected MSAA 4, got {vulkanSnap.Msaa}");
            Require(!vulkanSnap.EnableModelShadow, "Expected EnableModelShadow false.");
            Require(vulkanSnap.RenderMode == "Vulkan 1.3" && vulkanSnap.RenderingDriver == "vulkan" && vulkanSnap.RenderWarning is null,
                $"Expected vulkan driver without warning, got {vulkanSnap.RenderingDriver} / {vulkanSnap.RenderWarning}");
            Require(vulkanSnap.WindowMsaa2D == Viewport.Msaa.Msaa4X && vulkanSnap.WindowMsaa3D == Viewport.Msaa.Msaa4X,
                "Root window did not receive MSAA 4x.");
            Require(vulkanSnap.GameViewportMsaa2D == Viewport.Msaa.Msaa4X && vulkanSnap.GameViewportMsaa3D == Viewport.Msaa.Msaa4X,
                "GameViewport did not receive MSAA 4x.");
            Require(vulkanSnap.StageViewportMsaa2D == Viewport.Msaa.Msaa4X && vulkanSnap.StageViewportMsaa3D == Viewport.Msaa.Msaa4X,
                "StageModelViewport did not receive MSAA 4x.");
            Require(!vulkanSnap.StageModelShadowsEnabled && vulkanSnap.MeshCount > 0
                && vulkanSnap.MeshShadowOffCount == vulkanSnap.MeshCount && vulkanSnap.MeshShadowOnCount == 0
                && vulkanSnap.LightShadowOnCount == 0,
                "Stage model did not disable shadows on all MeshInstance3D/Light3D nodes.");

            // 4. EnableModelShadow = 1, MSAA = 8, OpenGL ES 3.2.
            var pendingHigh = new DesktopGameplayOptions(reloadedVulkan);
            Require(pendingHigh.Adjust(DesktopGameplayOption.Msaa, 1), "MSAA 4->8");
            Require(pendingHigh.Adjust(DesktopGameplayOption.EnableModelShadow, 1), "EnableModelShadow 0->1");
            pendingHigh.SetRenderer("OpenGL ES 3.2");
            pendingHigh.Save();

            var reloadedHigh = modes.Open(root, cli, persist: false);
            var highSnap = CaptureConsumers(root, configPath, reloadedHigh);
            Require(highSnap.Msaa == 8 && highSnap.EnableModelShadow
                && highSnap.RenderMode == "OpenGL ES 3.2" && highSnap.RenderingDriver == "opengl3" && highSnap.RenderWarning is null
                && highSnap.WindowMsaa3D == Viewport.Msaa.Msaa8X && highSnap.GameViewportMsaa3D == Viewport.Msaa.Msaa8X
                && highSnap.StageViewportMsaa3D == Viewport.Msaa.Msaa8X
                && highSnap.StageModelShadowsEnabled && highSnap.MeshShadowOnCount == highSnap.MeshCount
                && highSnap.MeshShadowOffCount == 0 && highSnap.LightShadowOffCount == 0,
                "MSAA=8 / EnableModelShadow=1 / OpenGL ES 3.2 consumer readback mismatch.");

            // 5. Invalid MSAA 3 -> normalized 0 -> Disabled.
            string invalidMsaaIni = SetIniValue(File.ReadAllText(configPath), "MSAA", "3");
            File.WriteAllText(configPath, invalidMsaaIni);
            var invalidMsaaPlan = modes.Open(root, cli, persist: true);
            var invalidMsaaSnap = CaptureConsumers(root, configPath, invalidMsaaPlan);
            Require(invalidMsaaSnap.Msaa == 0
                && invalidMsaaSnap.WindowMsaa2D == Viewport.Msaa.Disabled && invalidMsaaSnap.WindowMsaa3D == Viewport.Msaa.Disabled
                && invalidMsaaSnap.GameViewportMsaa3D == Viewport.Msaa.Disabled
                && invalidMsaaSnap.StageViewportMsaa3D == Viewport.Msaa.Disabled,
                $"Expected invalid MSAA 3 to normalize to 0/Disabled, got {invalidMsaaSnap.Msaa}/{invalidMsaaSnap.StageViewportMsaa3D}");

            // 6. Invalid RenderMode -> fallback opengl3 with warning.
            string invalidRenderIni = SetIniValue(File.ReadAllText(configPath), "RenderMode", "DirectX 99");
            File.WriteAllText(configPath, invalidRenderIni);
            var invalidRenderPlan = modes.Open(root, cli, persist: false);
            var invalidRenderSnap = CaptureConsumers(root, configPath, invalidRenderPlan);
            Require(invalidRenderSnap.RenderingDriver == "opengl3"
                && invalidRenderSnap.RenderWarning is { } warn
                && warn.Contains("DirectX 99", StringComparison.Ordinal)
                && warn.Contains("OpenGL 3.3", StringComparison.Ordinal),
                $"Expected invalid RenderMode fallback warning, got {invalidRenderSnap.RenderingDriver} / {invalidRenderSnap.RenderWarning}");

            // 7. Negative control: mutate saved INI on disk while bypassing consumer reload (compare fresh disk plan vs stale highSnap).
            var staleConsumer = highSnap;
            string mutatedDisk = File.ReadAllText(configPath);
            mutatedDisk = SetIniValue(mutatedDisk, "Time", "60");
            mutatedDisk = SetIniValue(mutatedDisk, "MSAA", "2");
            mutatedDisk = SetIniValue(mutatedDisk, "EnableModelShadow", "0");
            mutatedDisk = SetIniValue(mutatedDisk, "RenderMode", "Vulkan 1.3");
            File.WriteAllText(configPath, mutatedDisk);
            var diskPlanBypassed = modes.Open(root, cli, persist: false);
            var diskExpected = CaptureConsumers(root, configPath, diskPlanBypassed);
            var mismatches = CompareAgainstSnapshot(staleConsumer, diskExpected);
            string[] expectedFields = ["Time", "Video.MSAA", "Video.EnableModelShadow", "Video.RenderMode"];
            foreach (var field in expectedFields)
                Require(mismatches.Any(m => m.StartsWith(field + ":", StringComparison.Ordinal)),
                    $"Negative control failed to report mismatched field '{field}': {string.Join("; ", mismatches)}");

            // 8. Also check ToGodotMsaa mapping directly.
            var msaaMap = new[] { 0, 1, 2, 4, 6, 8, 16, 32 }
                .ToDictionary(s => s.ToString(), s => GodotDesktopBootstrap.ToGodotMsaa(s).ToString());
            Require(GodotDesktopBootstrap.ToGodotMsaa(0) == Viewport.Msaa.Disabled
                && GodotDesktopBootstrap.ToGodotMsaa(2) == Viewport.Msaa.Msaa2X
                && GodotDesktopBootstrap.ToGodotMsaa(4) == Viewport.Msaa.Msaa4X
                && GodotDesktopBootstrap.ToGodotMsaa(8) == Viewport.Msaa.Msaa8X,
                "ToGodotMsaa mapping mismatch.");

            // Restore window MSAA to disabled before quitting.
            GodotDesktopBootstrap.SetMsaa(GetWindow(), 0);

            var report = new
            {
                initial = initialRead,
                afterDiscard,
                vulkanMsaa4ShadowOff = vulkanSnap,
                openglEsMsaa8ShadowOn = highSnap,
                invalidMsaa3Normalized = invalidMsaaSnap,
                invalidRenderModeFallback = invalidRenderSnap,
                negativeControl = new
                {
                    bypassedConsumer = staleConsumer,
                    diskExpected,
                    mismatches,
                },
                msaaMap,
                passed = true,
            };
            if (outputPath is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            GD.Print("PASS VideoSettingsConsumerCheck: save/discard/reload, MSAA 3->0, EnableModelShadow 0/1, RenderMode fallback, negative control");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private ConsumerSnapshot CaptureConsumers(string root, string configPath, DesktopStartupPlan plan)
    {
        var window = GetWindow();
        GodotDesktopBootstrap.ApplyWindow(window, plan);
        var (driver, warning) = DesktopStartup.ResolveRenderingDriver(plan.Video.RenderMode);
        var desktopFrame = new GodotDesktopFrame(plan, []);
        var backdrop = new GodotScreenpackBackdrop(plan);
        var def = MatchDefinition.Load(root, Fighter, Fighter, Stage3d, "data/fight.def", configPath);
        var background = ScreenpackBackground.LoadStage(root, Stage3d, "en");
        var screen = new Control { Size = new Vector2(1280, 720) };
        AddChild(screen);
        AddChild(desktopFrame.Output);
        try
        {
            backdrop.AttachStage(screen, background, null, def.Stage);
            var views = screen.FindChildren("StageModelViewport", recursive: true, owned: false).OfType<SubViewport>().ToArray();
            var meshes = screen.FindChildren("*", "MeshInstance3D", recursive: true, owned: false).OfType<MeshInstance3D>().ToArray();
            var lights = screen.FindChildren("*", "Light3D", recursive: true, owned: false).OfType<Light3D>().ToArray();
            return new ConsumerSnapshot(
                new DesktopGameplayOptions(plan).Get(DesktopGameplayOption.RoundTime),
                plan.Video.Msaa,
                plan.Video.ModelShadowsEnabled,
                plan.Video.RenderMode,
                driver,
                warning,
                window.Msaa2D,
                window.Msaa3D,
                desktopFrame.GameViewport.Msaa2D,
                desktopFrame.GameViewport.Msaa3D,
                views.SingleOrDefault()?.Msaa2D,
                views.SingleOrDefault()?.Msaa3D,
                backdrop.StageModelShadowsEnabled,
                meshes.Length,
                meshes.Count(m => m.CastShadow == GeometryInstance3D.ShadowCastingSetting.On),
                meshes.Count(m => m.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off),
                lights.Length,
                lights.Count(l => l.ShadowEnabled),
                lights.Count(l => !l.ShadowEnabled));
        }
        finally
        {
            backdrop.ReleaseStageMedia();
            backdrop.DisposeStage();
            screen.Free();
            desktopFrame.Output.Free();
        }
    }

    private static List<string> CompareAgainstSnapshot(ConsumerSnapshot actual, ConsumerSnapshot expected)
    {
        var diffs = new List<string>();
        if (actual.Time != expected.Time)
            diffs.Add($"Time: actual={actual.Time} expected={expected.Time}");
        if (actual.Msaa != expected.Msaa || actual.WindowMsaa3D != expected.WindowMsaa3D
            || actual.GameViewportMsaa3D != expected.GameViewportMsaa3D
            || actual.StageViewportMsaa3D != expected.StageViewportMsaa3D)
            diffs.Add($"Video.MSAA: actual=({actual.Msaa},{actual.WindowMsaa3D},{actual.GameViewportMsaa3D},{actual.StageViewportMsaa3D}) expected=({expected.Msaa},{expected.WindowMsaa3D},{expected.GameViewportMsaa3D},{expected.StageViewportMsaa3D})");
        if (actual.EnableModelShadow != expected.EnableModelShadow
            || actual.StageModelShadowsEnabled != expected.StageModelShadowsEnabled
            || actual.MeshShadowOnCount != expected.MeshShadowOnCount
            || actual.MeshShadowOffCount != expected.MeshShadowOffCount)
            diffs.Add($"Video.EnableModelShadow: actual=({actual.EnableModelShadow},on={actual.MeshShadowOnCount},off={actual.MeshShadowOffCount}) expected=({expected.EnableModelShadow},on={expected.MeshShadowOnCount},off={expected.MeshShadowOffCount})");
        if (actual.RenderMode != expected.RenderMode || actual.RenderingDriver != expected.RenderingDriver)
            diffs.Add($"Video.RenderMode: actual=({actual.RenderMode},{actual.RenderingDriver}) expected=({expected.RenderMode},{expected.RenderingDriver})");
        return diffs;
    }

    private static string SetIniValue(string text, string key, string value)
    {
        var regex = new Regex(@"^(\s*" + Regex.Escape(key) + @"\s*=\s*)[^\r\n]*", RegexOptions.Multiline);
        int count = 0;
        var updated = regex.Replace(text, m =>
        {
            count++;
            return m.Groups[1].Value + value;
        });
        Require(count > 0, $"INI key not found for mutation: {key}");
        return updated;
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("video-settings-check-").FullName;
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
