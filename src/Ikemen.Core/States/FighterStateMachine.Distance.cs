// Ikemen GO v1.0.0 char.go distX/Y, bodyDistX/Y/Z and p2BodyDistX/Y/Z.
using System;
using Ikemen.Core.Animation;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal Func<AirBox?>? BodyBoxForTriggers { private get; set; }
    internal Func<(float Left, float Right)>? ScreenLimitsForTriggers { private get; set; }
    internal Func<(float Left, float Right)>? StageLimitsForTriggers { private get; set; }

    internal CnsValue ReadScreenEdgeDistance(bool front, bool body, float scale)
    {
        float distance = DistanceToEdge(front, ScreenLimitsForTriggers?.Invoke() ?? default);
        if (body)
        {
            float offset = ExecutingStateOwner.program.UsesIkemenVersion ? 0 :
                StateType switch { 'A' => .5f / LocalScale, 'L' => 1f / LocalScale, _ => 0 };
            distance -= front ? EdgeWidth.Front : EdgeWidth.Back;
            distance -= offset;
        }
        return new(unchecked((int)(distance * scale)));
    }

    internal CnsValue ReadStageEdgeDistance(bool front, float scale) => StageLimitsForTriggers is { } limits
        ? new(unchecked((int)(DistanceToEdge(front, limits()) * scale))) : new(double.NaN);

    private float DistanceToEdge(bool front, (float Left, float Right) limits) =>
        front == (Facing > 0) ? limits.Right - MatchPosition.X : MatchPosition.X - limits.Left;

    internal float ReadGameExtent(bool forWidth)
    {
        float screen = forWidth ? ScreenWidth : ScreenHeight;
        if (ExecutingStateOwner.MugenVersion == (1, 0) && ReadConstant("default.legacygamedistancespec", 0) == 1)
            return screen;
        return screen / CameraZoom;
    }

    internal float ReadAbsoluteScreenEdge(string edge)
    {
        float left = ScreenCameraLeftX;
        float top = MatchPosition.Y - ScreenPositionY;
        // Unlike GameWidth/GameHeight, edge queries do not use the old 1.0 zoom exception.
        return edge switch
        {
            "leftedge" => left,
            "rightedge" => left + ScreenWidth / CameraZoom,
            "frontedge" => Facing > 0 ? left + ScreenWidth / CameraZoom : left,
            "backedge" => Facing < 0 ? left + ScreenWidth / CameraZoom : left,
            "topedge" => top,
            "bottomedge" => top + ScreenHeight / CameraZoom,
            _ => throw new ArgumentOutOfRangeException(nameof(edge))
        };
    }

    private int lastActiveOpponentId = -1;

    internal FighterStateMachine? ActiveOpponent
    {
        get
        {
            var opponent = Roster is { } roster ? roster.NearestOpponent(this)
                : Opponent is { Standby: false, OverKo: false, ExecutionDisabled: false } other ? other : null;
            if (opponent is not null) lastActiveOpponentId = opponent.ScriptId;
            return opponent;
        }
    }

    // Char.shouldFaceP2 keeps the last valid opponent for turning after a knockout.
    // P2 triggers still only resolve to an eligible opponent.
    internal FighterStateMachine? FacingOpponent => ActiveOpponent ??
        (Roster?.PlayerById(lastActiveOpponentId) is { TeamSide: > 0 } last && last.TeamSide != TeamSide ? last : null);

    internal CnsValue ReadP2Distance(char axis, float originScale)
    {
        return ReadRedirectedDistance(ActiveOpponent, axis, originScale);
    }

    internal CnsValue ReadAncestorDistance(bool parent, char axis, float originScale) =>
        ReadRedirectedDistance(ReadAncestor(parent), axis, originScale);

    private CnsValue ReadRedirectedDistance(FighterStateMachine? other, char axis, float originScale)
    {
        if (other is null) return new(double.NaN);
        var version = ExecutingStateOwner.program;
        float distance = axis switch
        {
            'x' => Facing * OpponentDistanceX(other, originScale, version.UsesIkemenVersion),
            'y' => OpponentDistanceY(other, originScale, version.UsesIkemenVersion),
            _ => (other.MatchPosition.Z * other.LocalScale - MatchPosition.Z * LocalScale) / originScale,
        };
        if (axis != 'z' && version.RoundsOpponentDistance) distance = (int)distance;
        return CnsValue.Float(distance);
    }

    internal CnsValue ReadP2BodyDistX(float originScale)
    {
        if (ActiveOpponent is not { } other || other.BodyBoxForTriggers?.Invoke() is not { } box ||
            BodyBoxForTriggers?.Invoke() is not { } ownBox) return new(double.NaN);

        var version = ExecutingStateOwner.program;
        float distance = OpponentDistanceX(other, originScale, version.UsesIkemenVersion);
        float ownFront = ownBox.Right * Facing * (LocalScale / originScale);
        bool useFront = (distance * Facing >= 0) == (Facing != other.Facing);
        float otherEdge = (useFront ? box.Right : box.Left) * other.Facing * (other.LocalScale / originScale);
        float bodyDistance = Facing * (distance - ownFront + otherEdge);
        return CnsValue.Float(version.RoundsOpponentDistance ? (int)bodyDistance : bodyDistance);
    }

    private float OpponentDistanceX(FighterStateMachine other, float originScale, bool usesIkemen)
    {
        float ownWorldX = MatchPosition.X * LocalScale;
        // M.U.G.E.N characters query a bound position using the binder's current coordinates.
        if (!usesIkemen && targetBinding is { } binding && !float.IsNaN(binding.Offset.X))
        {
            var binder = binding.Binder;
            ownWorldX = binder.MatchPosition.X * binder.LocalScale +
                binder.Facing * (binding.Offset.X + bindingPositionAdd.X) * LocalScale;
        }

        float distance = (other.MatchPosition.X * other.LocalScale - ownWorldX) / originScale;
        return Math.Abs(distance) < .0001f ? 0 : distance;
    }

    internal float EnemyDistance(FighterStateMachine enemy, bool forP2)
    {
        float x = OpponentDistanceX(enemy, LocalScale, UsesIkemenStateRules) * Facing;
        if (ScriptCamera?.DepthEnabled != true) return Math.Abs(forP2 && x < 0 ? x - 30 : x);
        float z = (enemy.MatchPosition.Z * enemy.LocalScale - MatchPosition.Z * LocalScale) / LocalScale * (forP2 ? 16 : 4);
        return (float)Math.Sqrt((double)x * x + (double)z * z);
    }

    internal CnsValue ReadP2BodyDistY(FighterStateMachine origin)
    {
        if (ActiveOpponent is not { } other) return new(double.NaN);
        if (!origin.stateOwner.program.UsesIkemenVersion)
        {
            var version = stateOwner.program;
            float distance = OpponentDistanceY(other, origin.LocalScale, version.UsesIkemenVersion);
            return CnsValue.Float(version.RoundsOpponentDistance ? (int)distance : distance);
        }

        if (BodyBoxForTriggers?.Invoke() is not { } own || other.BodyBoxForTriggers?.Invoke() is not { } opposing)
            return new(double.NaN);
        float ownTop = (MatchPosition.Y + own.Top) * LocalScale;
        float ownBottom = (MatchPosition.Y + own.Bottom) * LocalScale;
        float otherTop = (other.MatchPosition.Y + opposing.Top) * other.LocalScale;
        float otherBottom = (other.MatchPosition.Y + opposing.Bottom) * other.LocalScale;
        return CnsValue.Float(SignedGap(ownTop, ownBottom, otherTop, otherBottom) / origin.LocalScale);
    }

    private float OpponentDistanceY(FighterStateMachine other, float originScale, bool usesIkemen)
    {
        float ownWorldY = MatchPosition.Y * LocalScale;
        // The legacy distance checks whether X is bound before reading the binder's live Y.
        if (!usesIkemen && targetBinding is { } binding &&
            binding.Binder.CharacterId is > 0 && !float.IsNaN(binding.Offset.X))
        {
            var binder = binding.Binder;
            ownWorldY = binder.MatchPosition.Y * binder.LocalScale + (binding.Offset.Y + bindingPositionAdd.Y) * LocalScale;
        }
        return (other.MatchPosition.Y * other.LocalScale - ownWorldY) / originScale;
    }

    internal CnsValue ReadP2BodyDistZ(float originScale)
    {
        if (ActiveOpponent is not { } other) return new(double.NaN);
        var own = BodyDepth;
        var opposing = other.BodyDepth;
        float ownTop = (MatchPosition.Z - own.Top) * LocalScale;
        float ownBottom = (MatchPosition.Z + own.Bottom) * LocalScale;
        float otherTop = (other.MatchPosition.Z - opposing.Top) * other.LocalScale;
        float otherBottom = (other.MatchPosition.Z + opposing.Bottom) * other.LocalScale;
        return CnsValue.Float(SignedGap(ownTop, ownBottom, otherTop, otherBottom) / originScale);
    }

    private static float SignedGap(float top, float bottom, float otherTop, float otherBottom)
    {
        if (bottom < otherTop) return otherTop - bottom;
        if (top > otherBottom) return otherBottom - top;
        return 0;
    }
}
