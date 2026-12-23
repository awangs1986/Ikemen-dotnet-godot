// Ikemen GO v1.0.0 bytecode.go overrideClsn.Run and char.go getClsn.
using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private readonly record struct BoxOverride(CollisionBoxKind Group, int Index, AirBox Rectangle);
    private List<BoxOverride>? boxOverrides;
    internal bool HasSizeBoxOverrides { get; private set; }
    internal AirElement? CommittedCollisionElement { get; set; }

    internal float CollisionBaseScaleX => animationUsesFightFx ? 1 : CollisionScaleOwner.ScaleX;
    internal float CollisionBaseScaleY => animationUsesFightFx ? 1 : CollisionScaleOwner.ScaleY;

    private FighterSize CollisionScaleOwner => OwnCollisionScale && PlayerNumber == animationOwner.PlayerNumber
        ? AuthoredSize : animationOwner.RootCharacter.AuthoredSize;

    internal CollisionBoxSample? ScriptBoxes(CollisionBoxKind group, FighterStateMachine? origin) =>
        CollisionBoxesForTriggers?.Invoke(group, origin is not null && (ReferenceEquals(this, origin) || executingStateOwner is not null));

    private List<FighterStateMachine>? CollisionBranch(CollisionBoxKind group) =>
        group == CollisionBoxKind.Size ? null : Roster?.ExpandCollisionProxies(this);

    private bool HasRequiredBox(CollisionBoxKind kind, FighterStateMachine? origin) =>
        kind is not (CollisionBoxKind.Attack or CollisionBoxKind.Hurt) || ScriptBoxes(kind, origin) is { Boxes.Count: > 0 };

    internal HitCheckBoxes? FindCharacterContact(CollisionBoxKind first, FighterStateMachine target, CollisionBoxKind second,
        FighterStateMachine? origin = null)
    {
        if (IsCollisionProxy || target.IsCollisionProxy || Animation is null || target.Animation is null) return null;
        var attackers = CollisionBranch(first);
        var defenders = target.CollisionBranch(second);
        for (int i = 0; i < (attackers?.Count ?? 1); i++)
        {
            var attacker = attackers?[i] ?? this;
            if (attacker.Standby || attacker.ExecutionDisabled || attacker.Animation is null) continue;
            for (int j = 0; j < (defenders?.Count ?? 1); j++)
            {
                var defender = defenders?[j] ?? target;
                if (defender.Standby || defender.ExecutionDisabled || defender.Animation is null ||
                    !defender.HasRequiredBox(attacker.ActiveHit?.RequiredBox ?? CollisionBoxKind.None, origin)) continue;
                bool projectileTrade = attacker.ProjectileTypeCollision && defender.ProjectileTypeCollision;
                if (attacker.ScriptBoxes(projectileTrade ? CollisionBoxKind.Hurt : first, origin) is { } attack &&
                    defender.ScriptBoxes(projectileTrade ? CollisionBoxKind.Hurt : second, origin) is { } hurt && attack.Touch(hurt))
                    return new(attack, hurt);
            }
        }
        return null;
    }

    internal HitCheckBoxes? FindProjectileContact(ActiveProjectile projectile, CollisionBoxKind group, bool attack,
        FighterStateMachine? origin = null)
    {
        if (IsCollisionProxy || CommittedCollisionElement is null || Standby || ExecutionDisabled) return null;
        var defenders = CollisionBranch(group);
        for (int i = 0; i < (defenders?.Count ?? 1); i++)
        {
            var defender = defenders?[i] ?? this;
            if (defender.Standby || defender.ExecutionDisabled || !defender.HasRequiredBox(projectile.Hit.RequiredBox, origin))
                continue;
            var shot = projectile.Boxes(attack && !defender.ProjectileTypeCollision);
            if (defender.ScriptBoxes(defender.ProjectileTypeCollision ? CollisionBoxKind.Hurt : group, origin) is { } boxes && shot.Touch(boxes))
                return new(shot, boxes);
        }
        return null;
    }

    private void ClearBoxOverrides()
    {
        boxOverrides?.Clear();
        HasSizeBoxOverrides = false;
    }

    private void OverrideCollisionBox(StateController controller)
    {
        if (ResolveControllerTarget(controller.Parameters) is not { } target) return;
        float ratio = LocalScale / target.LocalScale;
        int index = controller.Parameters.TryGetValue("index", out var select) ? select(this).Integer : 0;
        float Axis(int axis) => axis < controller.Rectangle.Length ? controller.Rectangle[axis](this).Single * ratio : 0;
        float x1 = Axis(0), y1 = Axis(1), x2 = Axis(2), y2 = Axis(3);
        if (controller.BoxGroup == CollisionBoxKind.None)
        {
            target.ClearBoxOverrides();
            return;
        }
        var rect = new AirBox(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
        (target.boxOverrides ??= []).Add(new(controller.BoxGroup, index, rect));
        target.HasSizeBoxOverrides |= controller.BoxGroup == CollisionBoxKind.Size;
    }

    internal IReadOnlyList<AirBox> ApplyBoxOverrides(CollisionBoxKind group, IReadOnlyList<AirBox> original)
    {
        if (boxOverrides is not { Count: > 0 }) return original;
        List<AirBox>? result = null;
        foreach (var change in boxOverrides)
        {
            if (change.Group != group) continue;
            result ??= new(original);
            int index = change.Index;
            if (change.Rectangle == default)
            {
                if (index == -1) result.Clear();
                else if (index >= 0 && index < result.Count) result.RemoveAt(index);
            }
            else if (index == -1)
            {
                for (int i = 0; i < result.Count; i++) result[i] = change.Rectangle;
            }
            else if (index >= result.Count) result.Add(change.Rectangle);
            else result[index] = change.Rectangle;
        }
        return result is null ? original : result;
    }
}
