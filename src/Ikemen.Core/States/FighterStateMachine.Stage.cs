// Ikemen GO v1.0.0 compiler_functions.go and bytecode.go ModifyStageVar. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    // StageBGVar uses the original evaluation caller's debug ring, not stdout.
    internal void ReportMissingStageBackground(int id, int index)
    {
        if (AppendConsoleLine is null) return;
        string message = index < 0
            ? "stage BG element index cannot be negative"
            : FormattableString.Invariant($"found no stage BG element with ID {id} and index {index}");
        AppendScriptWarning(message);
    }

    private void ModifyBackgroundControl(Dictionary<string, CnsExpression> parameters, bool model)
    {
        int id = parameters["id"](this).Integer;
        var time = (Component("time.0"), Component("time.1"), Component("time.2"));
        int? value = Component("value.0");
        // Evaluate the remaining components in order even for the types that use only v[0].
        int? period = Component("value.1");
        int? offset = Component("value.2");
        if (model) ScriptBackgrounds?.Model?.Modify(id, time, value);
        else
        {
            float x = parameters.TryGetValue("x", out var readX) ? readX(this).Single : float.NaN;
            float y = parameters.TryGetValue("y", out var readY) ? readY(this).Single : float.NaN;
            var palette = new StagePaletteEdit(
                (Component("source.0"), Component("source.1")), (Component("dest.0"), Component("dest.1")),
                (Component("add.0"), Component("add.1"), Component("add.2")),
                (Component("mul.0"), Component("mul.1"), Component("mul.2")),
                (Component("sinadd.0"), Component("sinadd.1"), Component("sinadd.2"), Component("sinadd.3")),
                (Component("sinmul.0"), Component("sinmul.1"), Component("sinmul.2"), Component("sinmul.3")),
                (Component("sincolor.0"), Component("sincolor.1")), (Component("sinhue.0"), Component("sinhue.1")),
                Component("invertall"), Component("invertblend"), Scalar("color"), Scalar("hue"));
            ScriptBackgrounds?.ModifyControl(id, time, value, period, offset, x, y, palette);
        }

        float? Scalar(string key)
        {
            if (!parameters.TryGetValue(key, out var read)) return null;
            float component = read(this).Single;
            return float.IsNaN(component) ? null : component;
        }

        int? Component(string key)
        {
            if (!parameters.TryGetValue(key, out var read)) return null;
            int component = read(this).Integer;
            return component == int.MinValue ? null : component;
        }
    }

    private void ModifyStageVariables(Dictionary<string, CnsExpression> parameters)
    {
        if (ScriptCamera is not { } camera) return;
        float toStage = LocalScale / (gameWidth / camera.Stage.Width);
        // Compile order, not INI key order. StageVar in a later operand sees the
        // preceding write. Rebuild derived camera bounds only after the packet.
        var before = camera.Stage;
        if (parameters.TryGetValue("camera.boundleft", out var left))
            camera.Stage = camera.Stage with { CameraLeft = (int)(left(this).Single * toStage) };
        if (parameters.TryGetValue("camera.boundright", out var right))
            camera.Stage = camera.Stage with { CameraRight = (int)(right(this).Single * toStage) };
        if (parameters.TryGetValue("camera.boundhigh", out var high))
            Vertical(camera.Stage.VerticalCamera with { BoundHigh = (int)(high(this).Single * toStage) });
        if (parameters.TryGetValue("camera.boundlow", out var low))
            Vertical(camera.Stage.VerticalCamera with { BoundLow = (int)(low(this).Single * toStage) });
        if (parameters.TryGetValue("camera.verticalfollow", out var follow))
            Vertical(camera.Stage.VerticalCamera with { Follow = follow(this).Single });
        if (parameters.TryGetValue("camera.floortension", out var floor))
            Vertical(camera.Stage.VerticalCamera with { FloorTension = (int)(floor(this).Single * toStage) });
        if (parameters.TryGetValue("camera.tensionhigh", out var upper))
            Vertical(camera.Stage.VerticalCamera with { TensionHigh = (int)(upper(this).Single * toStage) });
        if (parameters.TryGetValue("camera.tensionlow", out var lower))
            Vertical(camera.Stage.VerticalCamera with { TensionLow = (int)(lower(this).Single * toStage) });
        if (parameters.TryGetValue("camera.tension", out var tension))
            camera.Stage = camera.Stage with { CameraTension = (int)(tension(this).Single * toStage) };
        if (parameters.TryGetValue("camera.tensionvel", out var speed))
            camera.Stage = camera.Stage with { CameraTensionVelocity = speed(this).Single };
        // Cut values are read back as stage integers, unlike the other camera
        // distances. Keep the compiler's high-before-low order within a packet.
        if (parameters.TryGetValue("camera.cuthigh", out var cutHigh))
            camera.Stage = camera.Stage with { CutHigh = (int)(cutHigh(this).Single * toStage) };
        if (parameters.TryGetValue("camera.cutlow", out var cutLow))
            camera.Stage = camera.Stage with { CutLow = (int)(cutLow(this).Single * toStage) };
        if (parameters.TryGetValue("camera.startzoom", out var startZoom))
            camera.Stage = camera.Stage with { CameraStartZoom = startZoom(this).Single };
        if (parameters.TryGetValue("camera.zoomout", out var zoomOut))
            camera.Stage = camera.Stage with { CameraZoomOut = zoomOut(this).Single };
        if (parameters.TryGetValue("camera.zoomin", out var zoomIn))
            camera.Stage = camera.Stage with { CameraZoomIn = zoomIn(this).Single };
        if (parameters.TryGetValue("camera.zoomindelay", out var delay))
            camera.Stage = camera.Stage with { CameraZoomInDelay = delay(this).Single };
        if (parameters.TryGetValue("camera.zoominspeed", out var approach))
            camera.Stage = camera.Stage with { CameraZoomInSpeed = approach(this).Single };
        if (parameters.TryGetValue("camera.zoomoutspeed", out var retreat))
            camera.Stage = camera.Stage with { CameraZoomOutSpeed = retreat(this).Single };
        if (parameters.TryGetValue("camera.yscrollspeed", out var scroll))
            Vertical(camera.Stage.VerticalCamera with { ScrollSpeed = scroll(this).Single });
        if (parameters.TryGetValue("camera.ytension.enable", out var enable))
            Vertical(camera.Stage.VerticalCamera with { TensionEnabled = enable(this).Boolean });
        if (parameters.TryGetValue("camera.autocenter", out var center))
            camera.Stage = camera.Stage with { CameraAutoCenter = center(this).Boolean };
        if (parameters.TryGetValue("camera.lowestcap", out var cap))
            Vertical(camera.Stage.VerticalCamera with { LowestCap = cap(this).Boolean });
        bool reset = !ReferenceEquals(before, camera.Stage);
        if (parameters.TryGetValue("playerinfo.leftbound", out var playerLeft))
            camera.Stage = camera.Stage with { LeftBound = playerLeft(this).Single * toStage };
        if (parameters.TryGetValue("playerinfo.rightbound", out var playerRight))
            camera.Stage = camera.Stage with { RightBound = playerRight(this).Single * toStage };
        if (parameters.TryGetValue("playerinfo.topbound", out var top))
            camera.Stage = camera.Stage with { TopBound = top(this).Single * toStage };
        if (parameters.TryGetValue("playerinfo.botbound", out var bottom))
            camera.Stage = camera.Stage with { BottomBound = bottom(this).Single * toStage };
        // Unlike player bounds, spawn positions are raw stage integers, not
        // caller distances. They take effect at the next position reset.
        SetOrigin("playerinfo.p1startx", 1, 'x');
        SetOrigin("playerinfo.p1starty", 1, 'y');
        SetOrigin("playerinfo.p2startx", 2, 'x');
        SetOrigin("playerinfo.p2starty", 2, 'y');
        SetOrigin("playerinfo.p1startz", 1, 'z');
        SetOrigin("playerinfo.p2startz", 2, 'z');
        if (parameters.TryGetValue("playerinfo.p1facing", out var firstFacing))
        {
            int value = firstFacing(this).Integer;
            camera.Stage = camera.Stage with
            {
                Player1 = camera.Stage.Player1 with { Facing = value },
                StartFacings = (value, camera.Stage.StartFacings.Second)
            };
        }
        if (parameters.TryGetValue("playerinfo.p2facing", out var secondFacing))
        {
            int value = secondFacing(this).Integer;
            camera.Stage = camera.Stage with
            {
                Player2 = camera.Stage.Player2 with { Facing = value },
                StartFacings = (camera.Stage.StartFacings.First, value)
            };
        }
        // The scaling group uses raw values and does not request Camera.Reset.
        if (parameters.TryGetValue("scaling.topz", out var topZ))
            camera.Stage = camera.Stage with { DepthPerspective = camera.Stage.DepthPerspective with { TopZ = topZ(this).Single } };
        if (parameters.TryGetValue("scaling.botz", out var bottomZ))
            camera.Stage = camera.Stage with { DepthPerspective = camera.Stage.DepthPerspective with { BottomZ = bottomZ(this).Single } };
        if (parameters.TryGetValue("scaling.topscale", out var topScale))
            camera.Stage = camera.Stage with { DepthPerspective = camera.Stage.DepthPerspective with { TopScale = topScale(this).Single } };
        if (parameters.TryGetValue("scaling.botscale", out var bottomScale))
            camera.Stage = camera.Stage with { DepthPerspective = camera.Stage.DepthPerspective with { BottomScale = bottomScale(this).Single } };
        before = camera.Stage;
        if (parameters.TryGetValue("bound.screenleft", out var screenLeft))
            camera.Stage = camera.Stage with { ScreenLeft = (int)(screenLeft(this).Single * toStage) };
        if (parameters.TryGetValue("bound.screenright", out var screenRight))
            camera.Stage = camera.Stage with { ScreenRight = (int)(screenRight(this).Single * toStage) };
        reset |= !ReferenceEquals(before, camera.Stage);
        if (parameters.TryGetValue("stageinfo.autoturn", out var turn))
            camera.Stage = camera.Stage with { AutoTurn = turn(this).Boolean };
        if (parameters.TryGetValue("stageinfo.resetbg", out var rewind))
            camera.Stage = camera.Stage with { ResetBackground = rewind(this).Boolean };
        if (parameters.TryGetValue("stageinfo.zoffset", out var ground))
        {
            // Resolve the new stage-local ground before zoffsetlink's operand is evaluated.
            // Even writing the same value requests the packet's one camera reset.
            camera.Stage = camera.Stage with { GroundLine = (int)(ground(this).Single * toStage) };
            reset = true;
        }
        if (parameters.TryGetValue("stageinfo.zoffsetlink", out var link))
        {
            int id = link(this).Integer;
            camera.Stage = camera.Stage with { GroundOffsetLink = id };
            // The authored start was folded into zoffset at load, not on retarget.
            ScriptBackgrounds?.SetGroundLink(id);
        }
        if (reset) camera.ApplyStageBounds();

        void Vertical(StageVerticalCameraSettings settings) =>
            camera.Stage = camera.Stage with { VerticalCamera = settings };

        void SetOrigin(string key, int slot, char axis)
        {
            if (!parameters.TryGetValue(key, out var read)) return;
            int value = read(this).Integer;
            var player = camera.Stage.Spawn(slot);
            var origin = player.Position;
            player = player with
            {
                Position = axis switch
                {
                    'x' => origin with { X = value },
                    'y' => origin with { Y = value },
                    _ => origin with { Z = value },
                }
            };
            camera.Stage = slot == 1 ? camera.Stage with { Player1 = player } : camera.Stage with { Player2 = player };
        }
    }
}
