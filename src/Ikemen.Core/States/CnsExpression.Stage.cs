// Ikemen GO v1.0.0 StageVar, StageConst and their bytecode.go read operations.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadStageVariable()
    {
        if (!Take("(")) throw Error("Expected StageVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected ')' after StageVar field");
        if (field == "info.name") return ReadNameComparison("stage", fighter => fighter.ScriptStage?.ScriptNames.Name);
        if (field == "info.displayname") return ReadNameComparison("stage display", fighter => fighter.ScriptStage?.ScriptNames.DisplayName);
        if (field == "info.author") return ReadNameComparison("stage author", fighter => fighter.ScriptStage?.ScriptNames.Author);
        Func<MatchStage, FighterStateMachine, CnsValue> read = field switch
        {
            "stageinfo.xscale" => (stage, _) => CnsValue.Float(stage.XScale),
            "stageinfo.yscale" => (stage, _) => CnsValue.Float(stage.YScale),
            "stageinfo.resetbg" => (stage, _) => CnsValue.Bool(stage.ResetBackground),
            "stageinfo.autoturn" => (stage, _) => CnsValue.Bool(stage.AutoTurn),
            "stageinfo.localcoord.x" => (stage, _) => new(stage.Width),
            "stageinfo.localcoord.y" => (stage, _) => new(stage.Height),
            "camera.boundleft" => InCallerUnits(stage => stage.CameraLeft),
            "camera.boundright" => InCallerUnits(stage => stage.CameraRight),
            "camera.tension" => InCallerUnits(stage => stage.CameraTension),
            "camera.tensionvel" => (stage, _) => CnsValue.Float(stage.CameraTensionVelocity),
            "camera.autocenter" => (stage, _) => CnsValue.Bool(stage.CameraAutoCenter),
            "camera.cuthigh" => (stage, _) => new(stage.CutHigh),
            "camera.cutlow" => (stage, _) => new(stage.CutLow),
            "info.ikemenversion.major" => (stage, _) => new(stage.IkemenVersion.Major),
            "info.ikemenversion.minor" => (stage, _) => new(stage.IkemenVersion.Minor),
            "info.ikemenversion.patch" => (stage, _) => new(stage.IkemenVersion.Patch),
            "info.mugenversion.major" => (stage, _) => new(stage.MugenVersion.Major),
            "info.mugenversion.minor" => (stage, _) => new(stage.MugenVersion.Minor),
            "camera.boundhigh" => InCallerUnits(stage => stage.VerticalCamera.BoundHigh),
            "camera.boundlow" => InCallerUnits(stage => stage.VerticalCamera.BoundLow),
            "camera.verticalfollow" => (stage, _) => CnsValue.Float(stage.VerticalCamera.Follow),
            "camera.floortension" => InCallerUnits(stage => stage.VerticalCamera.FloorTension),
            "camera.tensionhigh" => InCallerUnits(stage => stage.VerticalCamera.TensionHigh),
            "camera.tensionlow" => InCallerUnits(stage => stage.VerticalCamera.TensionLow),
            "camera.startzoom" => (stage, _) => CnsValue.Float(stage.CameraStartZoom),
            "camera.zoomout" => (stage, _) => CnsValue.Float(stage.CameraZoomOut),
            "camera.zoomin" => (stage, _) => CnsValue.Float(stage.CameraZoomIn),
            "camera.zoomindelay" => (stage, _) => CnsValue.Float(stage.CameraZoomInDelay),
            "camera.zoominspeed" => (stage, _) => CnsValue.Float(stage.CameraZoomInSpeed),
            "camera.zoomoutspeed" => (stage, _) => CnsValue.Float(stage.CameraZoomOutSpeed),
            "camera.yscrollspeed" => (stage, _) => CnsValue.Float(stage.VerticalCamera.ScrollSpeed),
            "camera.ytension.enable" => (stage, _) => CnsValue.Bool(stage.VerticalCamera.TensionEnabled),
            "camera.lowestcap" => (stage, _) => CnsValue.Bool(stage.VerticalCamera.LowestCap),
            "playerinfo.leftbound" => FloatInCallerUnits(stage => stage.LeftBound),
            "playerinfo.rightbound" => FloatInCallerUnits(stage => stage.RightBound),
            "playerinfo.topbound" => FloatInCallerUnits(stage => stage.TopBound),
            "playerinfo.botbound" => FloatInCallerUnits(stage => stage.BottomBound),
            "playerinfo.p1startx" => InCallerUnits(stage => (int)stage.Player1.Position.X),
            "playerinfo.p2startx" => InCallerUnits(stage => (int)stage.Player2.Position.X),
            "playerinfo.p1starty" => InCallerUnits(stage => (int)stage.Player1.Position.Y),
            "playerinfo.p2starty" => InCallerUnits(stage => (int)stage.Player2.Position.Y),
            "playerinfo.p1startz" => InCallerUnits(stage => (int)stage.Player1.Position.Z),
            "playerinfo.p2startz" => InCallerUnits(stage => (int)stage.Player2.Position.Z),
            // Even facing is converted from stage coordinates to the original caller's units.
            "playerinfo.p1facing" => InCallerUnits(stage => stage.StartFacings.First),
            "playerinfo.p2facing" => InCallerUnits(stage => stage.StartFacings.Second),
            "scaling.topz" => (stage, _) => CnsValue.Float(stage.DepthPerspective.TopZ),
            "scaling.botz" => (stage, _) => CnsValue.Float(stage.DepthPerspective.BottomZ),
            "scaling.topscale" => (stage, _) => CnsValue.Float(stage.DepthPerspective.TopScale),
            "scaling.botscale" => (stage, _) => CnsValue.Float(stage.DepthPerspective.BottomScale),
            "bound.screenleft" => InCallerUnits(stage => stage.ScreenLeft),
            "bound.screenright" => InCallerUnits(stage => stage.ScreenRight),
            "stageinfo.zoffset" => InCallerUnits(stage => stage.GroundLine),
            "stageinfo.zoffsetlink" => (stage, _) => new(stage.GroundOffsetLink),
            "shadow.intensity" => (stage, _) => new(stage.Shadow.Intensity),
            "shadow.color.r" => (stage, _) => new(stage.Shadow.Color >> 16 & 255),
            "shadow.color.g" => (stage, _) => new(stage.Shadow.Color >> 8 & 255),
            "shadow.color.b" => (stage, _) => new(stage.Shadow.Color & 255),
            "shadow.yscale" => (stage, _) => CnsValue.Float(stage.Shadow.ScaleY),
            // The pinned compiler emits the YScale opcode for shadow.ydelta (not reflection.ydelta).
            "shadow.ydelta" => (stage, _) => CnsValue.Float(stage.Shadow.ScaleY),
            "shadow.fade.range.begin" => InCallerUnits(stage => (int)stage.Shadow.FadeBegin),
            "shadow.fade.range.end" => InCallerUnits(stage => (int)stage.Shadow.FadeEnd),
            "shadow.xshear" => (stage, _) => CnsValue.Float(stage.Shadow.ShearX),
            "shadow.offset.x" => FloatInCallerUnits(stage => stage.Shadow.OffsetX),
            "shadow.offset.y" => FloatInCallerUnits(stage => stage.Shadow.OffsetY),
            "reflection.intensity" => (stage, _) => new(stage.Reflection.Intensity),
            "reflection.yscale" => (stage, _) => CnsValue.Float(stage.Reflection.ScaleY),
            "reflection.ydelta" => (stage, _) => CnsValue.Float(stage.Reflection.YDelta),
            "reflection.fade.range.begin" => InCallerUnits(stage => stage.Reflection.FadeBegin),
            "reflection.fade.range.end" => InCallerUnits(stage => stage.Reflection.FadeEnd),
            "reflection.offset.x" => FloatInCallerUnits(stage => stage.Reflection.OffsetX),
            "reflection.offset.y" => FloatInCallerUnits(stage => stage.Reflection.OffsetY),
            "reflection.xshear" => (stage, _) => CnsValue.Float(stage.Reflection.Transform.XShear),
            "reflection.color.r" => (stage, _) => new(stage.Reflection.Color >> 16 & 255),
            "reflection.color.g" => (stage, _) => new(stage.Reflection.Color >> 8 & 255),
            "reflection.color.b" => (stage, _) => new(stage.Reflection.Color & 255),
            _ => throw Error($"Unsupported StageVar field '{field}'"),
        };
        return ReadStageValue(read);
    }

    private Operand ReadStageBackgroundVariable()
    {
        if (!Take("(")) throw Error("Expected StageBGVar argument list");
        var id = Expression(1);
        if (!Take(",")) throw Error("Expected StageBGVar background index");
        var index = Expression(1);
        if (!Take(",")) throw Error("Expected StageBGVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected ')' after StageBGVar field");
        Func<StageBackgroundLayer, FighterStateMachine, CnsValue> read = field switch
        {
            "actionno" => (layer, _) => new(layer.ActionNumber),
            "delta.x" => (layer, _) => CnsValue.Float(layer.Delta.X),
            "delta.y" => (layer, _) => CnsValue.Float(layer.Delta.Y),
            "id" => (layer, _) => new(layer.Id),
            "layerno" => (layer, _) => new(layer.LayerNumber),
            "tile.x" => (layer, _) => new(layer.TileX),
            "tile.y" => (layer, _) => new(layer.TileY),
            "pos.x" => Coordinate(layer => layer.Position.X),
            "pos.y" => Coordinate(layer => layer.Position.Y),
            "start.x" => Coordinate(layer => layer.Start.X),
            "start.y" => Coordinate(layer => layer.Start.Y),
            "velocity.x" => Coordinate(layer => layer.Velocity.X),
            "velocity.y" => Coordinate(layer => layer.Velocity.Y),
            _ => throw Error($"Unsupported StageBGVar field '{field}'"),
        };
        return Contextual(context =>
        {
            var origin = context.Origin;
            if (origin.ScriptBackgrounds is not { } backgrounds) return new(double.NaN);
            var caller = context.AtOrigin;
            int backgroundId = id(caller).Integer;
            int backgroundIndex = index(caller).Integer;
            if (backgrounds.Find(backgroundId, backgroundIndex) is { } found) return read(found, origin);
            origin.ReportMissingStageBackground(backgroundId, backgroundIndex);
            return new(double.NaN);
        });

        static Func<StageBackgroundLayer, FighterStateMachine, CnsValue> Coordinate(Func<StageBackgroundLayer, float> get) =>
            (layer, caller) => caller.ScriptStage is { } stage
                ? CnsValue.Float(caller.ReadStageCoordinate(get(layer), stage.Width)) : new(double.NaN);
    }

    private Operand ReadStageConstant()
    {
        if (!Take("(")) throw Error("Expected StageConst name");
        string key = Identifier();
        if (!Take(")")) throw Error("Expected ')' after StageConst name");
        internString?.Invoke(key);
        return ReadStageValue((stage, _) => CnsValue.Float(stage.ReadConstant(key)));
    }

    // These are properties of the match stage. Redirection retains the caller's coordinate space.
    private Operand ReadStageValue(Func<MatchStage, FighterStateMachine, CnsValue> read) =>
        Contextual(context => context.Origin.ScriptStage is { } stage
            ? read(stage, context.Origin) : new(double.NaN));

    private static Func<MatchStage, FighterStateMachine, CnsValue> FloatInCallerUnits(Func<MatchStage, float> select) =>
        (stage, caller) => CnsValue.Float(caller.ReadStageCoordinate(select(stage), stage.Width));

    private static Func<MatchStage, FighterStateMachine, CnsValue> InCallerUnits(Func<MatchStage, int> select) =>
        (stage, caller) => new(caller.ReadStageDistance(select(stage), stage.Width));
}
