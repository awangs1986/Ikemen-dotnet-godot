// Ikemen GO v1.0.0 char.go CharList.pushDetection, Char.clsnCheckSingle and Char.xScreenBound.
using System;
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        internal AirBox SizeBox { get; private set; }
        private AirBox? WorldSize
        {
            get
            {
                if (FirstSizeBox() is not { } box) return null;
                float x = position.X * charScale;
                // pushDetection scales X and the box separately; it adds local Y before scaling.
                return new((Facing < 0 ? -box.Right : box.Left) * charScale + x, (position.Y + box.Top) * charScale,
                    (Facing < 0 ? -box.Left : box.Right) * charScale + x, (position.Y + box.Bottom) * charScale);
            }
        }

        private bool HurtBoxesTouch(Actor other)
        {
            return State.FindCharacterContact(CollisionBoxKind.Hurt, other.State, CollisionBoxKind.Hurt) is not null;
        }

        internal void PushAgainst(Actor other)
        {
            if (!State.PlayerPush || !other.State.PlayerPush || State.Standby || other.State.Standby) return;
            // CharList.pushDetection compares current alliances, including two neutral actors.
            // One opt-in is enough for partners. Either side can veto an enemy push.
            if (State.TeamSide == other.State.TeamSide
                ? State.PushAffectTeam > 0 && other.State.PushAffectTeam > 0
                : State.PushAffectTeam < 0 || other.State.PushAffectTeam < 0) return;
            if (WorldSize is not { } a || other.WorldSize is not { } b) return;
            if (Math.Min(a.Bottom, b.Bottom) < Math.Max(a.Top, b.Top)) return;
            float overlap = PushOverlap(a.Left, a.Right, b.Left, b.Right);
            if (overlap < 0) return;

            float ownZ = position.Z * charScale, otherZ = other.position.Z * other.charScale;
            float overlapZ = 0, zSize = 0;
            if (camera.DepthEnabled)
            {
                var ownDepth = State.BodyDepth.Scale(charScale);
                var otherDepth = other.State.BodyDepth.Scale(other.charScale);
                float ownTop = ownZ - ownDepth.Top, ownBottom = ownZ + ownDepth.Bottom;
                float otherTop = otherZ - otherDepth.Top, otherBottom = otherZ + otherDepth.Bottom;
                overlapZ = PushOverlap(ownTop, ownBottom, otherTop, otherBottom);
                zSize = Math.Abs(otherTop - otherBottom) + Math.Abs(ownTop - ownBottom);
            }
            if (overlapZ < 0 || (overlap == 0 && overlapZ == 0) || (!other.State.SizePushOnly && !HurtBoxesTouch(other)))
                return;

            bool pushX = true, pushZ = false;
            if (camera.DepthEnabled && ownZ != otherZ)
            {
                float distanceX = Math.Abs(other.position.X * other.charScale - position.X * charScale);
                float distanceZ = Math.Abs(otherZ - ownZ);
                float xSize = Math.Abs(b.Left - b.Right) + Math.Abs(a.Left - a.Right);
                if (zSize != 0) distanceZ *= xSize / zSize;
                const float similar = .75f;
                float ratio = distanceZ != 0 ? distanceX / distanceZ : 0;
                bool similarDistances = ratio > similar && ratio < 1 / similar;
                pushX = similarDistances || distanceX >= distanceZ;
                pushZ = similarDistances || distanceX < distanceZ;
            }

            pushed = other.pushed = true;
            var ownSize = State.AuthoredSize;
            var otherSize = other.State.AuthoredSize;
            int priority = State.PushPriority.CompareTo(other.State.PushPriority);
            float ownFactor, otherFactor;
            if (priority > 0) (ownFactor, otherFactor) = (0, otherSize.PushFactor);
            else if (priority < 0) (ownFactor, otherFactor) = (ownSize.PushFactor, 0);
            else
            {
                float factor = (otherSize.PushFactor + ownSize.PushFactor) / 2;
                float total = otherSize.Weight + ownSize.Weight;
                otherFactor = ownSize.Weight / total * factor;
                ownFactor = otherSize.Weight / total * factor;
            }
            if (pushX) PushAcrossWidth(other, overlap, ownFactor, otherFactor, priority);
            if (pushZ)
            {
                float direction = otherZ > ownZ ? 1 : -1;
                State.SetPushPosition(position with { Z = position.Z - direction * overlapZ * ownFactor / charScale });
                other.State.SetPushPosition(other.position with { Z = other.position.Z + direction * overlapZ * otherFactor / other.charScale });
                ApplyDepthBounds();
                other.ApplyDepthBounds();
            }
        }

        private static float PushOverlap(float left, float right, float otherLeft, float otherRight)
        {
            float overlap = Math.Min(right, otherRight) - Math.Max(left, otherLeft);
            if (overlap != 0 || left != right && otherLeft != otherRight) return overlap;
            return ((right - left) * .5f + (otherRight - otherLeft) * .5f)
                - Math.Abs((right + left) * .5f - (otherRight + otherLeft) * .5f);
        }

        private void PushAcrossWidth(Actor other, float overlap, float ownFactor, float otherFactor, int priority)
        {
            float distance = (other.position.X * other.charScale - position.X * charScale) / charScale;
            if (Math.Abs(distance) < .0001f)
            {
                // With identical X, the lower priority fighter yields toward the stage center.
                if (priority < 0) distance = other.position.X >= 0 ? 1 : -1;
                else if (priority > 0) distance = position.X >= 0 ? -1 : 1;
                else if (other.State.MoveType == 'H' && State.MoveType != 'H') distance = -other.Facing;
                else if (other.State.MoveType != 'H' && State.MoveType == 'H') distance = Facing;
                else if (other.State.MoveType == 'A' && State.MoveType != 'A') distance = Facing;
                else if (other.State.MoveType != 'A' && State.MoveType == 'A') distance = -other.Facing;
                else if (other.position.Y * other.charScale < position.Y * charScale) distance = Facing;
                else distance = -other.Facing;
            }
            float ownDisplacement = overlap * ownFactor / charScale;
            float otherDisplacement = overlap * otherFactor / other.charScale;
            State.SetPushPosition(position with { X = distance > 0 ? position.X - ownDisplacement : position.X + ownDisplacement });
            other.State.SetPushPosition(other.position with { X = distance > 0 ? other.position.X + otherDisplacement : other.position.X - otherDisplacement });
            other.ApplyStageBounds();
            ApplyStageBounds();
            // Push resolution resets the interpolation reference even when no stage clamp occurs.
            SnapHorizontalTracking();
            other.SnapHorizontalTracking();
        }
    }
}
