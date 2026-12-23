// Ikemen GO v1.0.0 char.go: cueDebugDraw and Projectile.cueDraw; system.go: drawTop.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

/// <summary>Ordered by System.drawTop, not by the order used to resolve attacks.</summary>
public enum DebugCollisionKind { Hit, Reversal, Inactive, Hurt, Partial, Invincible, Guard, Standby, Size, Origin }

/// <summary>The original local rectangle and its stage-space transform, before camera zoom and rotation.</summary>
public readonly record struct DebugCollisionBox(DebugCollisionKind Kind, AirBox Local, CombatBoxTransform Transform);

public sealed partial class FightingMatch
{
    /// <summary>Sample the displayed pose on demand, never the hit test's expanded world AABB.</summary>
    public IReadOnlyList<DebugCollisionBox> CaptureDebugCollisions()
    {
        if (!DebugCollisionDisplay) return [];
        var boxes = new List<DebugCollisionBox>();
        foreach (var actor in AllRootActors().Concat(helpers))
        {
            if (actor.ExecutionDisabled || actor.State.DestroyRequested) continue;
            actor.AddDebugBoxes(boxes);
            foreach (var projectile in actor.State.Projectiles)
                projectile.AddDebugBoxes(boxes);
        }
        for (int i = 0; i < boxes.Count; i++)
        {
            var t = boxes[i].Transform;
            boxes[i] = boxes[i] with { Transform = t with
            {
                X = t.X / stageScale, Y = t.Y / stageScale,
                ScaleX = t.ScaleX / stageScale, ScaleY = t.ScaleY / stageScale,
            } };
        }
        boxes.Sort(static (a, b) => a.Kind.CompareTo(b.Kind));
        return boxes;
    }

    private sealed partial class Actor
    {
        internal void AddDebugBoxes(List<DebugCollisionBox> boxes)
        {
            var origin = new CombatBoxTransform(position.X * charScale, position.Y * charScale, 1, 1, 1);
            if (State.CommittedCollisionElement is { } current)
            {
                if (!State.Standby)
                {
                    var kind = State.ActiveHit is { IsReversal: true } ? DebugCollisionKind.Reversal :
                        State.ActiveHit is { Attributes: > 0 } && State.MoveType != 'I' ? DebugCollisionKind.Hit :
                        DebugCollisionKind.Inactive;
                    foreach (var box in State.ApplyBoxOverrides(CollisionBoxKind.Attack, current.AttackBoxes))
                        boxes.Add(new(kind, box, CollisionTransform));
                }
                var hurtKind = State.DebugHurtBoxKind();
                foreach (var box in State.ApplyBoxOverrides(CollisionBoxKind.Hurt, current.HurtBoxes))
                    boxes.Add(new(hurtKind, box, CollisionTransform));
                if (State.PlayerPush)
                {
                    // Width, height and origin are not transformed by sprite offsets or ClsnScale.
                    var size = origin with { ScaleX = charScale, ScaleY = charScale, Facing = Facing };
                    foreach (var box in State.ApplyBoxOverrides(CollisionBoxKind.Size, [ScaleSizeBox()]))
                        boxes.Add(new(DebugCollisionKind.Size, box, size));
                }
            }
            boxes.Add(new(DebugCollisionKind.Origin, new(-1, -1, 1, 1), origin));
        }
    }
}
