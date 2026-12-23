using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Skeletal3D;

public partial class StageRenderCheck : Node
{
    private readonly List<object> observations = new();
    private string output = "";
    private SkeletalStage stage = null!;

    public override async void _Ready()
    {
        try
        {
            output = OS.GetEnvironment("IKEMEN_STAGE_EVIDENCE");
            Directory.CreateDirectory(output);
            stage = GD.Load<PackedScene>("res://SkeletalStage.tscn").Instantiate<SkeletalStage>();
            AddChild(stage);
            stage.SetPhysicsProcess(false);
            string turnTape = OS.GetEnvironment("IKEMEN_TURN_TAPE");
            if (string.IsNullOrEmpty(turnTape)) await CheckWalking();
            else await CheckTurn(CombatInputTape.Read(turnTape));
            File.WriteAllText(Path.Combine(output, "poses.json"), JsonSerializer.Serialize(observations,
                new JsonSerializerOptions { WriteIndented = true }) + "\n");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    private async Task WaitForDraw()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static Vector2 ScreenFoot(SkeletalFighterPresenter view) => view.Image.GetGlobalTransformWithCanvas().Origin;

    private static float StandingAnkleOffset(SkeletalFighterPresenter view) =>
        (view.ProjectBoneToCanvas("Foot.L").X + view.ProjectBoneToCanvas("Foot.R").X) / 2 - ScreenFoot(view).X;

    private async Task<string> Observe(string label, int slot)
    {
        await WaitForDraw();
        var model = stage.Model!;
        var f = stage.CurrentFrame!;
        var fighter = slot == 1 ? f.Player1 : f.Player2;
        using var texture = model.Image.Texture.GetImage();
        var size = texture.GetSize();
        Require(texture.GetPixel(0, 0).A == 0 && texture.GetPixel(size.X - 1, size.Y - 1).A == 0,
            "The puppet viewport must preserve transparent stage pixels.");
        int count = 0, bottom = -1;
        for (int y = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++)
                if (texture.GetPixel(x, y).A > 0.5f) { count++; bottom = y; }
        Require(count > 1000 && bottom < size.Y - 1, "Expected a visible, uncropped skeletal character.");
        var foot = ScreenFoot(model);
        var left = model.ProjectBoneToCanvas("Foot.L");
        var right = model.ProjectBoneToCanvas("Foot.R");
        var hash = Convert.ToHexString(SHA256.HashData(texture.GetData())).ToLowerInvariant();
        using var composite = GetViewport().GetTexture().GetImage();
        Require(composite.SavePng(Path.Combine(output, label + ".png")) == Error.Ok, "Save stage screenshot");
        observations.Add(new { label, slot, frame = f.Frame, tick = f.Tick, action = fighter.Action,
            element = fighter.Presented!.Value.ElementIndex, elementTick = fighter.Presented.Value.ElementTime,
            fighter.Facing, x = fighter.Position.X, y = fighter.Position.Y, clip = model.Clip, seconds = model.ClipSeconds,
            anchor = new[] { foot.X, foot.Y }, leftFootBone = new[] { left.X, left.Y },
            rightFootBone = new[] { right.X, right.Y }, opacityPixels = count, lastOpaqueRow = bottom,
            viewportSize = new[] { size.X, size.Y }, rgbaSha256 = hash });
        if (label == "idle")
        {
            Require(Math.Abs(bottom + model.Image.Offset.Y) < 3, "Idle sole must meet the viewport ground anchor.");
            Require(Math.Abs(left.Y - foot.Y) < 2 && Math.Abs(right.Y - foot.Y) < 2,
                "Both idle foot joints must project within two canvas pixels of the stage ground.");
        }
        return hash;
    }

    private async Task CheckWalking()
    {
        var idle = stage.Step(new(0, InputBits.None, InputBits.None));
        var idleHash = await Observe("idle", 1);
        var start1 = ScreenFoot(stage.Model!);
        stage.SetModelSlot(2);
        var start2 = ScreenFoot(stage.Model!);
        stage.SetModelSlot(1);

        CombatFrame walking = idle;
        for (int t = 1; t <= 7; t++)
            walking = stage.Step(new(t, t < 6 ? InputBits.None : InputBits.Right, t < 6 ? InputBits.None : InputBits.Left));
        var view = stage.Model!;
        var walkHash = await Observe("walking-right", 1);
        Require(walkHash != idleHash && view.Clip == "Walking" && Math.Abs(view.ClipSeconds - 0.0958333333) < 0.00001,
            "Walking must use the authored clip and drawn AIR element.");
        var end1 = ScreenFoot(view);
        var bones = new[] { view.ProjectBoneToCanvas("Foot.L"), view.ProjectBoneToCanvas("Foot.R") };
        stage.Present(walking);
        Require(await Observe("walking-repeat", 1) == walkHash, "Redrawing a battle tick must retain its RGBA pixels.");
        Require(bones[0].IsEqualApprox(view.ProjectBoneToCanvas("Foot.L")) && bones[1].IsEqualApprox(view.ProjectBoneToCanvas("Foot.R")),
            "Repeated draws must retain joint coordinates.");

        var extra = new SkeletalFighterPresenter(stage, RobotSkin.Load());
        extra.Present(walking.Player2);
        Require(await Observe("two-views", 1) == walkHash, "Another rig must not contribute to the first puppet's viewport.");
        Require(extra.Image.Texture.GetRid() != view.Image.Texture.GetRid(), "Two presenters require separate textures.");
        extra.Image.Free();

        stage.SetModelSlot(2);
        var leftHash = await Observe("walking-left", 2);
        var end2 = ScreenFoot(view);
        Require(walking.Player1.Position.X == -54.5f && walking.Player2.Position.X == 54.5f, "Original simultaneous coordinates.");
        Require((end1 - start1).DistanceTo(new Vector2(20.625f, 0)) < 0.01f
            && (end2 - start2).DistanceTo(new Vector2(-20.625f, 0)) < 0.01f, "5.5 stage units at 3.75 pixels per unit.");
        Require(leftHash != walkHash, "Opposing facing must rotate the model.");
        stage.SetModelSlot(1);
        stage.Present(idle);
        Require(await Observe("idle-rewind", 1) == idleHash, "Past idle pose must survive an intervening walk and orientation change.");
        stage.SetModelSlot(0);
        Require(stage.Model is null, "Removing the skin must release the optional presenter.");
        await WaitForDraw();
        using var pure = GetViewport().GetTexture().GetImage();
        Require(pure.SavePng(Path.Combine(output, "sprites-only.png")) == Error.Ok, "Save 2D comparison.");
        GD.Print("PASS idle, walk, repeated/rewound pixels, independent viewports, both foot projections and sprite-only display");
    }

    private async Task CheckTurn(CombatInputTape tape)
    {
        string? before = null, rightFacingTurn = null, turnHash = null;
        Vector2 foot = default;
        CombatFrame? turn = null;
        foreach (var input in tape.Frames)
        {
            var frame = stage.Step(input);
            if (frame.Frame == 18)
            {
                Require(frame.Player2.Facing == 1 && frame.Player2.Action == 5, "Expected the original P2 turn toward the right.");
                stage.SetModelSlot(2);
                rightFacingTurn = await Observe("p2-turn-right", 2);
                // This rig's Standing ankle midpoint rests five pixels behind its anchor in this view.
                var view = stage.Model!;
                Require(view.Clip == "Standing" && view.ClipSeconds == 0 && StandingAnkleOffset(view) < -3,
                    "P2 must sample the right-facing Standing pose.");
                stage.SetModelSlot(1);
            }
            else if (frame.Frame == 34)
            {
                Require(frame.Player1.Facing == 1 && frame.Player1.Action == 0, "Expected the original pre-turn frame.");
                before = await Observe("turn-before", 1);
                foot = ScreenFoot(stage.Model!);
            }
            else if (frame.Frame == 35)
            {
                Require(frame.Player1.Facing == -1 && frame.Player1.Action == 5 && frame.Player1.Position.X == 90,
                    "Expected the original P1 turn after the opponent crossover.");
                turnHash = await Observe("turn", 1);
                var view = stage.Model!;
                Require(before != turnHash && rightFacingTurn is not null && rightFacingTurn != turnHash
                    && ScreenFoot(view).IsEqualApprox(foot) && view.Clip == "Standing" && view.ClipSeconds == 0
                    && StandingAnkleOffset(view) > 3,
                    "Actual turnaround must retain the foot anchor and change the puppet.");
                turn = frame;
            }
        }
        Require(turn is not null, "The tape must include the actual player turnaround.");
        stage.Present(turn!);
        string restored = await Observe("turn-rewind", 1);
        stage.Present(turn!);
        Require(restored == turnHash && await Observe("turn-repeat", 1) == turnHash
            && ScreenFoot(stage.Model!).IsEqualApprox(foot), "Rewinding or redrawing the turnaround must restore its pose and feet.");
        GD.Print("PASS original grounded P1 turnaround on match frame 35");
    }
}
