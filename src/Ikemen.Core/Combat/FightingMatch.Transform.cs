// Ikemen GO v1.0.0 char.go Char.updateClsnScale, offsetX/Y and clsnCheckSingle.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

internal enum CollisionBoxKind { None, Attack, Hurt, Size }

internal static class CollisionBoxGroups
{
    internal static CollisionBoxKind? Parse(string name) => name.ToLowerInvariant() switch
    {
        "none" => CollisionBoxKind.None, "clsn1" => CollisionBoxKind.Attack,
        "clsn2" => CollisionBoxKind.Hurt, "size" => CollisionBoxKind.Size, _ => null
    };
}

internal readonly record struct HitCheckBoxes(CollisionBoxSample Attack, CollisionBoxSample Hurt);

internal readonly record struct CollisionBoxSample(IReadOnlyList<AirBox> Boxes, CombatBoxTransform Transform)
{
    internal bool Touch(CollisionBoxSample other)
    {
        foreach (var left in Boxes)
            foreach (var right in other.Boxes)
                if (Transform.Touch(left, other.Transform, right)) return true;
        return false;
    }

    internal IReadOnlyList<AirBox> WorldBounds()
    {
        if (Boxes.Count == 0) return [];
        var bounds = new AirBox[Boxes.Count];
        for (int i = 0; i < bounds.Length; i++) bounds[i] = Transform.ToWorld(Boxes[i]);
        return Array.AsReadOnly(bounds);
    }
}

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        // Char.clsnCheckSingle uses the current state's local scale even when
        // a throw keeps the victim's animation. Offset is already in match units.
        private float CollisionAxis(float position, float draw, float offset)
        {
            float scale = charScale;
            // Invalid widths can still enter through legacy DEF files. Don't
            // introduce a new division or reinterpret those malformed inputs.
            if (!(scale > 0 && float.IsFinite(scale) && bodyScale > 0 && float.IsFinite(bodyScale)))
                return position * scale + draw * bodyScale + offset;
            return position * scale + (draw + offset / scale) * scale;
        }

        internal CombatBoxTransform CollisionTransform => new(
            CollisionAxis(position.X, definition.Size.DrawX * Facing, State.RuntimeOffset.X),
            CollisionAxis(position.Y, definition.Size.DrawY, State.RuntimeOffset.Y),
            State.CollisionBaseScaleX * State.AppliedCollisionScale.X * State.AnimationLocalScale,
            State.CollisionBaseScaleY * State.AppliedCollisionScale.Y * State.AnimationLocalScale, Facing)
            { AngleDegrees = State.CollisionAngle };

        private CollisionBoxSample ReadCollisionBoxesForTriggers(CollisionBoxKind kind, bool runningScript)
        {
            var transform = CollisionTransform;
            if (kind == CollisionBoxKind.None) return new([], transform);
            if (kind == CollisionBoxKind.Size)
                return new(State.ApplyBoxOverrides(kind, [ScaleSizeBox()]), transform with { ScaleX = charScale, ScaleY = charScale, AngleDegrees = 0 });

            // The actor running its state sees the current animation element. Other slots expose committed boxes.
            var element = runningScript ? State.Animation?.State.Element : State.CommittedCollisionElement;
            var boxes = kind == CollisionBoxKind.Attack ? element?.AttackBoxes : element?.HurtBoxes;
            return new(State.ApplyBoxOverrides(kind, boxes ?? []), transform);
        }

        private AirBox? FirstSizeBox()
        {
            var original = ScaleSizeBox();
            if (!State.HasSizeBoxOverrides) return original;
            var boxes = State.ApplyBoxOverrides(CollisionBoxKind.Size, [original]);
            return boxes.Count == 0 ? null : boxes[0];
        }
    }
}
