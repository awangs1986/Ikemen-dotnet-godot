using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>
/// Reuse the public backdrop, retire each fight's surface, then return to the first
/// stage. Capture the actual animation transforms without asking for a rendered image.
/// </summary>
public partial class StageModelLifecycleCheck : Node
{
    private const string Fighter = "chars/kfm_zss/kfm_zss.def";
    private const string Config = "stage-check/model-1.ini";

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length != 4 ||
                args[0] != "-nojoy" || args[1] != "-nosound")
                throw new InvalidOperationException("An isolated, no-device headless run is required.");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var plan = modes.Open(args[2], ["-config", Config, "-nojoy", "-nosound", "-nomusic"], persist: false);
            Require(plan.Video.StageModelsEnabled, "Models must be enabled");
            var backdrop = new GodotScreenpackBackdrop(plan);
            var visits = new List<object>();
            var errors = new Dictionary<string, string>();
            foreach (var name in new[] { "stage3d", "stageZ", "stage3d_outline", "kfm" })
                visits.Add(Visit(args[2], name, backdrop));
            foreach (var name in new[] { "missing", "header", "chunk", "dependency", "camera" })
            {
                try
                {
                    Visit(args[2], "check-" + name, backdrop);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    errors.Add(name, ex.GetType().Name + ": " + ex.Message);
                }
                Require(errors.ContainsKey(name), "Invalid stage accepted: " + name);
            }
            visits.Add(Visit(args[2], "stage3d", backdrop));
            using (var output = new FileStream(args[3], FileMode.CreateNew, System.IO.FileAccess.Write))
                JsonSerializer.Serialize(output, new { visits, errors });
            GD.Print("PASS retired stages and revisited the initial scene");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private object Visit(string root, string name, GodotScreenpackBackdrop backdrop)
    {
        var path = $"stages/{name}.def";
        var def = MatchDefinition.Load(root, Fighter, Fighter, path, "data/fight.def", Config);
        var background = ScreenpackBackground.LoadStage(root, path, "en");
        var screen = new Control { Size = new Vector2(1280, 720) };
        AddChild(screen);
        Node[] owned = [];
        try
        {
            backdrop.AttachStage(screen, background, null, def.Stage);
            var model = screen.FindChild("StageModel", true, false) as Node3D;
            var views = Children<SubViewport>(screen, "StageModelViewport");
            var meshes = Children<MeshInstance3D>(screen);
            var expected = def.Stage.Model is not null;
            Require((model is not null) == expected && meshes.Length == (expected ? 9 : 0)
                    && views.Length == (expected ? 1 : 0), "Nodes for " + name);
            var nodes = model is null ? Array.Empty<Node3D>() : Children<Node3D>(model);
            owned = views.Cast<Node>().Concat(nodes).ToArray();
            var materials = meshes.Select(m => new
            {
                name = m.Name.ToString(), mask = m.Layers, surfaces = m.Mesh.GetSurfaceCount(),
                textures = Enumerable.Range(0, m.Mesh.GetSurfaceCount()).Count(i =>
                    m.GetActiveMaterial(i) is BaseMaterial3D { AlbedoTexture: not null }),
                outline = m.MaterialOverlay is ShaderMaterial material ? new
                {
                    width = material.GetShaderParameter("outline_width").AsSingle(),
                    attribute = material.GetShaderParameter("outline_attribute").AsBool(),
                    scale = V(material.GetShaderParameter("stage_scale").AsVector3()),
                    shader = material.Shader.Code.Length
                } : null
            }).ToArray();
            var match = def.Start(783);
            var frames = new List<object>();
            for (int i = 0; i < 282; ++i)
            {
                var frame = match.Step(new(match.NextFrame, default, default));
                backdrop.PresentStage(frame);
                var pose = nodes.Select(n => new { local = Matrix(n.Transform), world = Matrix(n.GlobalTransform) }).ToArray();
                var camera = views.SingleOrDefault()?.GetChildren().OfType<Camera3D>().Single();
                frames.Add(new
                {
                    frame.Tick, frame.StageAnimationTicks, frame.ScriptGameTime, frame.RngState,
                    p1 = FighterSample(frame.Player1), p2 = FighterSample(frame.Player2),
                    draw = new[] { frame.DrawCamera.X, frame.DrawCamera.Y, frame.DrawCamera.Scale },
                    pose, origin = model is null ? null : Matrix(model.Transform),
                    lens = camera is null ? null : new
                    {
                        camera.Near, camera.Far, camera.Size, camera.CullMask,
                        shift = new[] { camera.FrustumOffset.X, camera.FrustumOffset.Y },
                        view = new[] { views[0].Size.X, views[0].Size.Y }
                    }
                });
                if (model is not null && i is (0 or 39 or 247 or 281))
                {
                    var before = nodes.Select(n => n.Transform).ToArray();
                    backdrop.PresentStage(frame);
                    Require(nodes.Select(n => n.Transform).SequenceEqual(before), "Duplicate delivery moved the model.");
                }
            }
            return new
            {
                name, def.Stage.GroundLine, def.Stage.Width, def.Stage.Height, expected,
                nodes = nodes.Select(n => new { name = n.Name.ToString(), parent = n.GetParent().Name.ToString() }).ToArray(),
                plane = views.SingleOrDefault()?.GetParent().Name.ToString(), materials, frames
            };
        }
        finally
        {
            backdrop.ReleaseStageMedia();
            screen.Free();
            Require(GetChildCount() == 0 && owned.All(node => !GodotObject.IsInstanceValid(node)),
                "Retired fight left a live node");
        }
    }

    private static T[] Children<T>(Node node, string pattern = "*") where T : Node =>
        node.FindChildren(pattern, recursive: true, owned: false).OfType<T>().ToArray();

    private static object FighterSample(FighterFrame actor) =>
        new { actor.State, actor.StateTime, actor.Life, actor.StageScale, actor.Facing,
              actor.Position.X, actor.Position.Y, actor.Position.Z };

    private static float[] V(Vector3 p) => [p.X, p.Y, p.Z];
    private static float[][] Matrix(Transform3D pose) =>
        [V(pose.Basis.X), V(pose.Basis.Y), V(pose.Basis.Z), V(pose.Origin)];

    private static void Require(bool valid, string label)
    {
        if (!valid) throw new InvalidOperationException(label);
    }
}
