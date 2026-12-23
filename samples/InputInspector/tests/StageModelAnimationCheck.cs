using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Exercises both stock model stages through DesktopGame with unmodified game content.</summary>
public partial class StageModelAnimationCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--stage-model-hidden"))
            {
                for (int frame = 0; frame < 120; frame++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (FindChild("StageModelViewport", recursive: true, owned: false) is not null)
                        throw new InvalidOperationException("The disabled stage attached a model viewport.");
                }
                if (FindChild("Fighter1", recursive: true, owned: false) is not Sprite2D { Texture: not null } ||
                    FindChild("Fighter2", recursive: true, owned: false) is not Sprite2D { Texture: not null })
                    throw new InvalidOperationException("The disabled model stage did not reach a rendered fight.");
                GD.Print("PASS model-disabled stage renders both fighters without a model viewport");
                ExitThroughHost();
                return;
            }

            Node? model = null;
            for (int frame = 0; frame < 120 && model is null; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                model = FindChild("StageModel", recursive: true, owned: false);
            }
            if (model is null)
                throw new InvalidOperationException("The fight did not attach the stage model.");

            var meshes = model.FindChildren("*", "MeshInstance3D", recursive: true, owned: false);
            if (meshes.Count != 9 || meshes.OfType<MeshInstance3D>().Any(mesh => mesh.Layers != 2))
                throw new InvalidOperationException("Expected nine stock meshes in the stage background.");

            var player = model.FindChildren("*", "AnimationPlayer", recursive: true, owned: false)
                .OfType<AnimationPlayer>().Single();
            var root = player.GetNode(player.RootNode);
            var poses = new Dictionary<string, Dictionary<Node3D, Transform3D>>();
            foreach (string name in player.GetAnimationList())
            {
                if (name == "RESET") continue;
                var animation = player.GetAnimation(name);
                var targets = new Dictionary<Node3D, Transform3D>();
                for (int track = 0; track < animation.GetTrackCount(); track++)
                {
                    using var path = animation.TrackGetPath(track);
                    using var nodePath = new NodePath(path.GetConcatenatedNames());
                    if (root.GetNodeOrNull<Node3D>(nodePath) is { } target)
                        targets.TryAdd(target, target.Transform);
                }
                poses.Add(name, targets);
            }
            if (poses.Count != 6 || poses.Values.Any(targets => targets.Count != 1) ||
                poses.Values.SelectMany(targets => targets.Keys).Distinct().Count() != 6)
                throw new InvalidOperationException("Expected six clips with independent stock node targets.");

            var moving = new HashSet<string>();
            for (int frame = 0; frame < 180 && moving.Count < poses.Count; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                foreach (var (name, targets) in poses)
                    if (targets.Any(pair => !pair.Key.Transform.IsEqualApprox(pair.Value)))
                        moving.Add(name);
            }
            if (moving.Count != poses.Count)
                throw new InvalidOperationException($"Static animation targets: {string.Join(", ", poses.Keys.Except(moving))}");
            GD.Print($"PASS nine stage meshes and six moving clip targets ({string.Join(", ", moving.Order())})");
            ExitThroughHost();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            ExitThroughHost(1);
        }
    }

    // The child owns the SFX pilot. Quitting its parent immediately would skip
    // the desktop retirement pass and leave a WAV and its playback alive at exit.
    private void ExitThroughHost(int status = 0)
    {
        if (GetNodeOrNull<DesktopGame>("DesktopGame") is { } host) DesktopExit.Quit(host, status);
        else GetTree().Quit(1);
    }
}
