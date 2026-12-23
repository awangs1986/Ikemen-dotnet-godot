using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

/// <summary>The actual projectile collision transform and world bounds at the sampled boundary.</summary>
public readonly record struct ProjectileCollisionShape(CombatBoxTransform Transform, IReadOnlyList<AirBox> WorldBounds);

/// <summary>A detached observation, keyed by physical instance rather than non-unique script ID.</summary>
public readonly record struct ProjectileCollisionObservation(int OwnerSlot, int OwnerId, long Instance, int Id,
    ProjectileStatus Status, int Hits, int PriorityPoints, bool CanHit, bool CanClash, CombatVector Position,
    CombatVector Velocity, ProjectileCollisionShape Attack, ProjectileCollisionShape Hurt);

public sealed partial class FightingMatch
{
    /// <summary>
    /// Call synchronously inside StepWithCollisionObservation to associate live geometry with that exact boundary.
    /// HitCheck is after projectile trades and before character hits. World bounds are diagnostic AABBs,
    /// not a replacement for rotation-aware collision tests or the resulting contact records.
    /// </summary>
    public IReadOnlyList<ProjectileCollisionObservation> CaptureProjectileCollisions()
    {
        List<ProjectileCollisionObservation>? result = null;
        foreach (var root in roots)
        {
            if (root.ExecutionDisabled) continue;
            foreach (var projectile in root.State.Projectiles)
            {
                result ??= new();
                result.Add(new(projectile.OwnerSlot, projectile.OwnerId, projectile.Instance, projectile.Id,
                    projectile.Status, projectile.Hits, projectile.PriorityPoints, projectile.CanHit, projectile.CanClash,
                    projectile.Position, projectile.Velocity, Copy(projectile.Boxes(true)), Copy(projectile.Boxes(false))));
            }
        }
        return result is null ? Array.Empty<ProjectileCollisionObservation>() : result.AsReadOnly();

        static ProjectileCollisionShape Copy(CollisionBoxSample sample) => new(sample.Transform, sample.WorldBounds());
    }
}
