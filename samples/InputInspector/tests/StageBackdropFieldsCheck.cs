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
/// Headless Godot backdrop transform consumer test for stages/stage0-720.def and stages/stageZ.def.
/// Verifies localcoord, delta, xscale, yscalestart, yscaledelta, sin.x/sin.y, and zoomdelta each alter
/// real computed layer projections via GodotScreenpackBackdrop.SampleStageLayers(), runs a single-field
/// mutation matrix, and checks stale-trigger isolation across stage switches with a negative control.
/// </summary>
public partial class StageBackdropFieldsCheck : Node
{
    private const string Fighter = "chars/kfm_zss/kfm_zss.def";
    private const string Stage0720 = "stages/stage0-720.def";
    private const string StageZ = "stages/stageZ.def";
    private static readonly int[] SampleTicks = [0, 15, 30];

    private sealed record ProjectionDiff(bool Match, string? Field, int LayerIndex, int Tick, string Detail);

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length < 1 || args.Length > 2)
                throw new InvalidOperationException("Usage: StageBackdropFieldsCheck --headless -- <stock-root> [output-json]");
            string root = Path.GetFullPath(args[0]);
            string? outputPath = args.Length == 2 ? Path.GetFullPath(args[1]) : null;

            using var temp = new TempDirectory();
            string configPath = Path.Combine(temp.Path, "backdrop-check.ini");
            File.WriteAllText(configPath, """
                [Config]
                System = external/script/main.lua
                Motif = data/ikemen1/system.def
                [Video]
                GameWidth = 1280
                GameHeight = 720
                EnableModel = 1
                """);
            string mutDir = Path.Combine(temp.Path, "stages");
            Directory.CreateDirectory(mutDir);
            File.Copy(Path.Combine(root, "stages/stage0-720.sff"), Path.Combine(mutDir, "stage0-720.sff"));
            File.Copy(Path.Combine(root, "stages/stageZ.sff"), Path.Combine(mutDir, "stageZ.sff"));

            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var plan = modes.Open(root, ["-config", configPath, "-nojoy", "-nosound", "-nomusic"], persist: false);

            // 1. Baseline samples for stock stage0-720.def and stageZ.def.
            var base0720 = SampleStage(root, configPath, plan, Stage0720, camX: 120f, camY: -80f, zoom: 0.85f);
            var baseZ = SampleStage(root, configPath, plan, StageZ, camX: 90f, camY: -50f, zoom: 0.85f);
            Require(base0720.Count == SampleTicks.Length && base0720[0].Length >= 2, "stage0-720 expected >= 2 layers.");
            Require(baseZ.Count == SampleTicks.Length && baseZ[0].Length >= 4, "stageZ expected >= 4 layers.");

            // 2. Single-field mutation matrix.
            string src0720 = File.ReadAllText(Path.Combine(root, Stage0720));
            string srcZ = File.ReadAllText(Path.Combine(root, StageZ));
            var mutations = new List<object>();

            (string Name, string BaseDef, string Source, List<StageLayerProjection[]> Baseline,
                float CamX, float CamY, float Zoom, Func<string, string> Mutate, string ExpectedField, int ExpectedLayer)[] matrix =
            [
                ("stage0-720.localcoord", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "localcoord = 1280, 720", "localcoord = 640, 360"), "LocalScale", 0),
                ("stage0-720.delta", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "delta = .75, .75", "delta = 1.25, 0.40"), "DeltaX", 0),
                ("stage0-720.stageinfo.xscale", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "xscale = 1\nyscale = 1", "xscale = 1.5\nyscale = 1"), "Start", 0),
                ("stage0-720.parallax.xscale", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "xscale = 1, 3", "xscale = 1, 5"), "ParallaxRasterScale", 1),
                ("stage0-720.yscalestart", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "yscalestart = 100", "yscalestart = 150"), "ParallaxVerticalScale", 1),
                ("stage0-720.yscaledelta", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => ReplaceOnce(s, "yscaledelta = .3", "yscaledelta = .9"), "ParallaxVerticalScale", 1),
                ("stage0-720.sin.x", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => InsertInSection(s, "[BG 0]", "sin.x = 20, 60, 0"), "Motion", 0),
                ("stage0-720.sin.y", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => InsertInSection(s, "[BG 0]", "sin.y = 12, 60, 0"), "Motion", 0),
                ("stage0-720.zoomdelta", Stage0720, src0720, base0720, 120f, -80f, 0.85f,
                    s => InsertInSection(s, "[BG 0]", "zoomdelta = 0.5, 0.5"), "Zoom", 0),
                ("stageZ.delta", StageZ, srcZ, baseZ, 90f, -50f, 0.85f,
                    s => ReplaceOnce(s, "start = 0, -12\ndelta = 0.8667, 1", "start = 0, -12\ndelta = 0.5, 0.75"), "DeltaX", 1),
                ("stageZ.sin.x", StageZ, srcZ, baseZ, 90f, -50f, 0.85f,
                    s => InsertInSection(s, "[BG Wall]", "sin.x = 15, 60, 0"), "Motion", 1),
                ("stageZ.sin.y", StageZ, srcZ, baseZ, 90f, -50f, 0.85f,
                    s => InsertInSection(s, "[BG Wall]", "sin.y = 10, 60, 0"), "Motion", 1),
                ("stageZ.zoomdelta", StageZ, srcZ, baseZ, 90f, -50f, 0.85f,
                    s => InsertInSection(s, "[BG Wall]", "zoomdelta = 0.25, 0.25"), "Zoom", 1),
            ];

            foreach (var item in matrix)
            {
                string mutPath = Path.Combine(mutDir, item.Name.Replace('.', '_') + ".def");
                File.WriteAllText(mutPath, item.Mutate(item.Source));
                var mutated = SampleStage(root, configPath, plan, mutPath, item.CamX, item.CamY, item.Zoom);
                var diff = CompareSeries(item.Baseline, mutated);
                Require(!diff.Match, $"Mutation '{item.Name}' produced identical projections!");
                Require(diff.Field == item.ExpectedField,
                    $"Mutation '{item.Name}' expected first differing field '{item.ExpectedField}', got '{diff.Field}' ({diff.Detail}).");
                Require(diff.LayerIndex == item.ExpectedLayer,
                    $"Mutation '{item.Name}' expected layer {item.ExpectedLayer}, got {diff.LayerIndex} ({diff.Detail}).");
                mutations.Add(new
                {
                    name = item.Name,
                    expectedField = item.ExpectedField,
                    expectedLayer = item.ExpectedLayer,
                    actualField = diff.Field,
                    actualLayer = diff.LayerIndex,
                    actualTick = diff.Tick,
                    detail = diff.Detail,
                    rejected = true,
                });
            }

            // 3. Stale-trigger negative control across stage switches:
            // stageA (BGCtrl/sin/modified delta) -> stageZ -> stage0-720 -> stageA
            string stageAPath = Path.Combine(mutDir, "stageA.def");
            string stageASrc = src0720;
            stageASrc = ReplaceOnce(stageASrc, "delta = .75, .75", "delta = 1.1, 0.6");
            stageASrc = InsertInSection(stageASrc, "[BG 0]", "id = 10\nsin.x = 16, 60, 0\nsin.y = 8, 60, 0");
            stageASrc += """

                [BGCtrlDef StageACtrl]
                looptime = -1
                ctrlID = 10

                [BGCtrl MoveA]
                type = PosAdd
                time = 5, 25
                x = 2
                y = 1
                """;
            File.WriteAllText(stageAPath, stageASrc);

            var sharedBackdrop = new GodotScreenpackBackdrop(plan);
            var visitA1 = SampleStage(root, configPath, plan, stageAPath, 120f, -80f, 0.85f, sharedBackdrop);
            var visitZ = SampleStage(root, configPath, plan, StageZ, 90f, -50f, 0.85f, sharedBackdrop);
            var visit0720 = SampleStage(root, configPath, plan, Stage0720, 120f, -80f, 0.85f, sharedBackdrop);
            var visitA2 = SampleStage(root, configPath, plan, stageAPath, 120f, -80f, 0.85f, sharedBackdrop);

            var diffZ = CompareSeries(baseZ, visitZ);
            Require(diffZ.Match, $"stageZ leaked state after stageA: {diffZ.Field} layer={diffZ.LayerIndex} {diffZ.Detail}");
            Require(visitZ.All(tick => tick.All(l => !l.HasStageEdit)), "stageZ must have HasStageEdit == false on all layers.");

            var diff0720 = CompareSeries(base0720, visit0720);
            Require(diff0720.Match, $"stage0-720 leaked state after stageZ: {diff0720.Field} layer={diff0720.LayerIndex} {diff0720.Detail}");
            Require(visit0720.All(tick => tick.All(l => !l.HasStageEdit)), "stage0-720 must have HasStageEdit == false on all layers.");

            var diffA = CompareSeries(visitA1, visitA2);
            Require(diffA.Match, $"Return to stageA did not replay identically: {diffA.Field} layer={diffA.LayerIndex} {diffA.Detail}");

            // Negative control: inject stale stageA StageBackgroundLayerFrame edits onto stageZ.
            var staleEdits = new Dictionary<int, StageBackgroundLayerFrame>
            {
                [0] = new(ActionNumber: null, AnimationTicks: 0, DeltaX: 1.1f, Transparency: null)
                {
                    DeltaY = 0.6f,
                    LinearOffset = new(42f, 21f),
                    SineOffset = new(16f, 8f),
                    PlaybackTicks = 20,
                    Enabled = true,
                },
            };
            var poisonedZ = SampleStage(root, configPath, plan, StageZ, 90f, -50f, 0.85f,
                reuseBackdrop: null, injectedEdits: staleEdits);
            var poisonedDiff = CompareSeries(baseZ, poisonedZ);
            Require(!poisonedDiff.Match, "Negative control failed: stale stageA edits injected onto stageZ were not caught!");

            sharedBackdrop.DisposeStage();

            var report = new
            {
                stage0720LayerCount = base0720[0].Length,
                stageZLayerCount = baseZ[0].Length,
                sampleTicks = SampleTicks,
                mutations,
                stageSwitch = new
                {
                    stageZClean = diffZ.Match,
                    stage0720Clean = diff0720.Match,
                    stageAReplayIdentical = diffA.Match,
                    stageAHasLiveEdit = visitA1.Any(t => t.Any(l => l.HasStageEdit)),
                    negativeControlPoisonedZ = new
                    {
                        caught = !poisonedDiff.Match,
                        field = poisonedDiff.Field,
                        layerIndex = poisonedDiff.LayerIndex,
                        tick = poisonedDiff.Tick,
                        detail = poisonedDiff.Detail,
                    },
                },
                passed = true,
            };
            if (outputPath is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            GD.Print($"PASS StageBackdropFieldsCheck: {mutations.Count} mutations rejected, switch isolation clean, stale edit caught ({poisonedDiff.Field} layer {poisonedDiff.LayerIndex})");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private List<StageLayerProjection[]> SampleStage(string root, string configPath, DesktopStartupPlan plan,
        string stagePath, float camX, float camY, float zoom, GodotScreenpackBackdrop? reuseBackdrop = null,
        IReadOnlyDictionary<int, StageBackgroundLayerFrame>? injectedEdits = null)
    {
        var def = MatchDefinition.Load(root, Fighter, Fighter, stagePath, "data/fight.def", configPath);
        var background = ScreenpackBackground.LoadStage(root, stagePath, "en");
        var backdrop = reuseBackdrop ?? new GodotScreenpackBackdrop(plan);
        var screen = new Control { Size = new Vector2(1280, 720) };
        AddChild(screen);
        try
        {
            float nativeRatio = def.Stage.Width > 0 && def.Stage.Height > 0
                ? (float)def.Stage.Width / def.Stage.Height : 4f / 3f;
            backdrop.AttachStage(screen, background, stageTop: 0f, def.Stage, nativeStageRatio: nativeRatio);
            var match = def.Start(783);
            var samples = new List<StageLayerProjection[]>();
            int maxTick = SampleTicks[^1];
            for (int tick = 0; tick <= maxTick; tick++)
            {
                var frame = match.Step(new(match.NextFrame, default, default));
                var cameraFrame = frame with
                {
                    ZoomDrawCamera = new CombatDrawCamera(camX, camY, zoom, 1f),
                    StageBackgroundLayers = injectedEdits ?? frame.StageBackgroundLayers,
                };
                backdrop.PresentStage(cameraFrame);
                if (Array.IndexOf(SampleTicks, tick) >= 0)
                    samples.Add(backdrop.SampleStageLayers());
            }
            return samples;
        }
        finally
        {
            backdrop.ReleaseStageMedia();
            if (reuseBackdrop is null) backdrop.DisposeStage();
            screen.Free();
        }
    }

    private static ProjectionDiff CompareSeries(
        IReadOnlyList<StageLayerProjection[]> expected,
        IReadOnlyList<StageLayerProjection[]> actual)
    {
        if (expected.Count != actual.Count)
            return new(false, "TickCount", -1, -1, $"{expected.Count} vs {actual.Count}");
        for (int t = 0; t < expected.Count; t++)
        {
            var eTick = expected[t];
            var aTick = actual[t];
            if (eTick.Length != aTick.Length)
                return new(false, "LayerCount", -1, SampleTicks[t], $"{eTick.Length} vs {aTick.Length}");
            for (int i = 0; i < eTick.Length; i++)
            {
                var e = eTick[i];
                var a = aTick[i];
                if (e.StageLayerIndex != a.StageLayerIndex)
                    return new(false, "StageLayerIndex", e.StageLayerIndex, SampleTicks[t], $"{e.StageLayerIndex} vs {a.StageLayerIndex}");
                if (e.Id != a.Id)
                    return new(false, "Id", e.StageLayerIndex, SampleTicks[t], $"{e.Id} vs {a.Id}");
                if (e.Group != a.Group)
                    return new(false, "Group", e.StageLayerIndex, SampleTicks[t], $"{e.Group} vs {a.Group}");
                if (e.Number != a.Number)
                    return new(false, "Number", e.StageLayerIndex, SampleTicks[t], $"{e.Number} vs {a.Number}");
                if (e.DeltaX != a.DeltaX)
                    return new(false, "DeltaX", e.StageLayerIndex, SampleTicks[t], $"{e.DeltaX} vs {a.DeltaX}");
                if (e.DeltaY != a.DeltaY)
                    return new(false, "DeltaY", e.StageLayerIndex, SampleTicks[t], $"{e.DeltaY} vs {a.DeltaY}");
                if (e.Zoom != a.Zoom)
                    return new(false, "Zoom", e.StageLayerIndex, SampleTicks[t], $"{e.Zoom} vs {a.Zoom}");
                if (e.SpriteScale != a.SpriteScale)
                    return new(false, "SpriteScale", e.StageLayerIndex, SampleTicks[t], $"{e.SpriteScale} vs {a.SpriteScale}");
                if (e.Motion != a.Motion)
                    return new(false, "Motion", e.StageLayerIndex, SampleTicks[t], $"{e.Motion} vs {a.Motion}");
                if (e.Start != a.Start)
                    return new(false, "Start", e.StageLayerIndex, SampleTicks[t], $"{e.Start} vs {a.Start}");
                if (e.ParallaxVerticalScale != a.ParallaxVerticalScale)
                    return new(false, "ParallaxVerticalScale", e.StageLayerIndex, SampleTicks[t], $"{e.ParallaxVerticalScale} vs {a.ParallaxVerticalScale}");
                if (e.ParallaxRasterScale != a.ParallaxRasterScale)
                    return new(false, "ParallaxRasterScale", e.StageLayerIndex, SampleTicks[t], $"{e.ParallaxRasterScale} vs {a.ParallaxRasterScale}");
                if (e.LocalScale != a.LocalScale)
                    return new(false, "LocalScale", e.StageLayerIndex, SampleTicks[t], $"{e.LocalScale} vs {a.LocalScale}");
                if (e.Drawable != a.Drawable)
                    return new(false, "Drawable", e.StageLayerIndex, SampleTicks[t], $"{e.Drawable} vs {a.Drawable}");
                if (e.HasStageEdit != a.HasStageEdit)
                    return new(false, "HasStageEdit", e.StageLayerIndex, SampleTicks[t], $"{e.HasStageEdit} vs {a.HasStageEdit}");
            }
        }
        return new(true, null, -1, -1, "ok");
    }

    private static string ReplaceOnce(string text, string target, string replacement)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int index = normalized.IndexOf(target, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException($"Mutation target not found: {target}");
        if (normalized.IndexOf(target, index + target.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"Mutation target is ambiguous: {target}");
        return normalized.Remove(index, target.Length).Insert(index, replacement);
    }

    private static string InsertInSection(string text, string sectionHeader, string line)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var match = Regex.Match(normalized, "^" + Regex.Escape(sectionHeader) + @"\s*$", RegexOptions.Multiline);
        if (!match.Success) throw new InvalidOperationException($"Section not found: {sectionHeader}");
        int pos = match.Index + match.Length;
        return normalized.Insert(pos, "\n" + line);
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("stage-backdrop-fields-").FullName;
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
