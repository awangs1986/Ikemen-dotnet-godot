// Ikemen GO v1.0.0 system.go: projectileUpdate/globalCollision/globalTick and char.go: hitDetectionProjectile.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private IReadOnlyList<ProjectileFrame> projectileFrames = [];

    private void MoveProjectiles(bool completesTick = true)
    {
        if (roots.All(actor => actor.State.Projectiles.Count == 0)) return;
        float stageLeft = Stage.CameraLeft * stageScale - definition.FightWidth / 2f;
        float stageRight = Stage.CameraRight * stageScale + definition.FightWidth / 2f;
        float stageTop = camera.DepthBounds.Top;
        float stageBottom = camera.DepthBounds.Bottom;
        foreach (var actor in roots) Move(actor);

        void Move(Actor owner)
        {
            if (owner.ExecutionDisabled) return;
            var list = owner.State.Projectiles;
            foreach (var projectile in list)
            {
                var warning = projectile.Move(camera.ViewLeft, camera.ViewRight, stageLeft, stageRight,
                    stageTop, stageBottom, pause, completesTick);
                if (warning is not null)
                    (roster.PlayerById(projectile.OwnerId) ?? owner.State).AppendScriptWarning(warning);
            }
            // ModifyProjectile can rename a shot back to a valid ID during
            // the same action. Prune only here, after motion and before contacts.
            list.RemoveAll(projectile => projectile.Finished || projectile.Id < 0);
        }
    }

    private void CompleteProjectileMovement()
    {
        foreach (var owner in roots)
            if (!owner.ExecutionDisabled)
                foreach (var projectile in owner.State.Projectiles)
                    projectile.CompleteMovement(pause);
    }

    private void ResolveProjectileClashes()
    {
        for (int leftIndex = 0; leftIndex < roots.Length; leftIndex++)
        {
            var leftOwner = roots[leftIndex];
            if (leftOwner.ExecutionDisabled) continue;
            var leftList = leftOwner.State.Projectiles;
            for (int slotIndex = 0; slotIndex < leftList.Count; slotIndex++)
            {
                var left = leftList[slotIndex];
                if (!left.CanClash) continue;
                var hurt = left.Boxes(attack: false);
                if (hurt.Boxes.Count == 0) continue;
                for (int rightIndex = leftIndex; rightIndex < roots.Length && left.Hits >= 0; rightIndex++)
                {
                    var rightOwner = roots[rightIndex];
                    if (rightOwner.ExecutionDisabled) continue;
                    var rightList = rightOwner.State.Projectiles;
                    // The current slot starts after the initiating projectile; later slots start at zero.
                    for (int index = rightIndex == leftIndex ? slotIndex + 1 : 0; index < rightList.Count; index++)
                    {
                        var right = rightList[index];
                        if (!right.CanClash || right.Id < 0 || !CanTrade(left, right, leftOwner, rightOwner) ||
                            (camera.DepthEnabled && !left.Hit.AttackDepth.Touch(left.Position.Z, left.GameScale,
                                right.Hit.AttackDepth, right.Position.Z, right.GameScale)) ||
                            !hurt.Touch(right.Boxes(attack: false))) continue;
                        left.Clash(right);
                        right.Clash(left);
                        if (left.Status == ProjectileStatus.Cancelled)
                            ProjectileOwner(leftOwner, left)?.State.RecordProjectileContact(left.Id, ProjectileContactKind.Cancelled);
                        if (right.Status == ProjectileStatus.Cancelled)
                            ProjectileOwner(rightOwner, right)?.State.RecordProjectileContact(right.Id, ProjectileContactKind.Cancelled);
                        // Go lets this initiating projectile finish its sweep at exactly zero hits.
                        if (left.Hits < 0) break;
                    }
                }
            }
        }

        static bool CanTrade(ActiveProjectile left, ActiveProjectile right, Actor leftOwner, Actor rightOwner)
        {
            int first = left.Hit.AffectTeam, second = right.Hit.AffectTeam;
            bool friendly = (left.Hit.TeamSide ?? leftOwner.State.TeamSide) ==
                (right.Hit.TeamSide ?? rightOwner.State.TeamSide);
            // Only matching restrictions on both projectiles exclude a pair.
            return friendly ? first <= 0 || second <= 0 : first >= 0 || second >= 0;
        }
    }

    private Actor? ProjectileOwner(Actor slot, ActiveProjectile projectile) =>
        projectile.OwnerId == slot.State.ScriptId ? slot :
            helpers.Find(helper => helper.State.ScriptId == projectile.OwnerId);

    private void ResolveProjectileHits()
    {
        if (roots.All(actor => actor.State.Projectiles.Count == 0)) return;
        List<HitContact>? events = null;
        foreach (var target in collisionActors)
            if (!target.ExecutionDisabled)
                foreach (var owner in roots)
                    if (!owner.ExecutionDisabled) TryHit(owner, target);
        if (events is not null) contacts = events.AsReadOnly();

        void TryHit(Actor slot, Actor target)
        {
            if (target.State.Standby) return;
            bool reachedByProjectile = false;
            foreach (var projectile in slot.State.Projectiles)
            {
                var owner = ProjectileOwner(slot, projectile);
                // An orphan keeps moving and can clash, but has no character to resolve hits for it.
                if (owner is null || owner.ExecutionDisabled) continue;
                var hit = projectile.Hit;
                // The original only protects the owning root while the hit definition is on its side.
                if (slot == target && (hit.TeamSide ?? owner.State.TeamSide) == target.State.TeamSide) continue;
                if (!hit.Affects(owner.State.TeamSide, target.State.TeamSide)) continue;
                if (target.WithinProjectileGuardDistance(projectile)) target.State.InGuardDistance = true;
                bool projectileAttribute = (hit.Attributes & HitFilterDefinition.ProjectileAttacks) != 0;
                if (RoundState is <= 0 or >= 4 || !projectile.CanHit || target.BlocksProjectileContact ||
                    reachedByProjectile && projectileAttribute || !owner.ContactAllowed(hit, target, projectile: true)) continue;
                if (!target.WithinAttackDepth(hit.AttackDepth, projectile.Position.Z, projectile.GameScale) ||
                    target.State.FindProjectileContact(projectile, hit.TargetBox, attack: true) is not { } boxes) continue;
                // The original counts a projectile overlap once per target and owner, even if hit result evaluation rejects it.
                reachedByProjectile |= projectileAttribute;
                if (owner.ApplyStrike(target, hit, boxes, projectile.Facing, projectile) is not { } contact)
                    continue;
                projectile.Contact(contact.Guarded);
                owner.State.RecordProjectileContact(projectile.Id,
                    contact.Guarded ? ProjectileContactKind.Guarded : ProjectileContactKind.Hit);
                (events ??= contacts.ToList()).Add(contact);
            }
        }
    }

    private void FinishProjectiles() => SampleProjectiles(beforeCollision: false);

    private void SampleProjectiles(bool beforeCollision)
    {
        if (roots.All(actor => actor.State.Projectiles.Count == 0))
        {
            projectileFrames = [];
            return;
        }
        var visible = roots.SelectMany(VisibleProjectiles)
            .Select(projectile =>
            {
                var frame = beforeCollision
                    ? projectile.SampleDrawFrame(cameraInterpolation)
                    : projectile.FinishTick();
                float gameDepth = frame.Position.Z * projectile.GameScale;
                var paletteOwner = roster.PlayerById(projectile.OwnerId);
                var palette = projectile.OwnPalette ? projectile.PaletteAtSpawn :
                    paletteOwner is not null ? paletteOwner.PaletteRemap : projectile.PaletteAtSpawn;
                return frame with
                {
                    ShadowGround = gameDepth * Stage.DepthPerspective.DepthToScreen / stageScale,
                    DepthPriorityOffset = (int)gameDepth,
                    StageDepthScale = Stage.DepthPerspective.ScaleAt(frame.Position.Z, projectile.GameScale),
                    PaletteRemap = !frame.FightEffects && palette is { Indices.Count: > 0 } ? palette : null,
                    PaletteEffect = projectile.OwnPalette ? null : paletteOwner?.PaletteEffect,
                };
            }).ToArray();
        projectileFrames = Array.AsReadOnly(visible);

        static IEnumerable<ActiveProjectile> VisibleProjectiles(Actor actor) =>
            actor.ExecutionDisabled ? [] : actor.State.Projectiles;
    }

    // Projection is a draw sample, using the camera after its tick update. Neither movement,
    // script-visible position nor the projectile's collision scale is changed here.
    private IReadOnlyList<ProjectileFrame> SampleProjectileDrawFrames()
    {
        if (projectileFrames.Count == 0 || !camera.DepthEnabled && projectileFrames.All(frame => frame.StageDepthScale == 1))
            return projectileFrames;
        return Array.AsReadOnly(projectileFrames.Select(frame =>
        {
            float scale = frame.StageDepthScale;
            float x = frame.Position.X * frame.StageScale;
            float y = frame.Position.Y * frame.StageScale;
            if (camera.DepthEnabled)
            {
                float center = camera.Center / stageScale;
                x = (x - center) * scale + center;
                y = y * scale + frame.ShadowGround;
            }
            return frame with { DepthProjection = new(x, y, scale, frame.DrawPriority) };
        }).ToArray());
    }

    private sealed partial class Actor
    {
        // A normal strike queues its reaction for after collision. A custom hit state is already pending initialization.
        internal bool BlocksProjectileContact => State.HasUninitializedState && (State.GetHitFrame || actedBeforeCollisions);

        internal bool WithinProjectileGuardDistance(ActiveProjectile projectile) => projectile.WithinGuardDistance(
            position.X * charScale, position.Y * charScale, position.Z * charScale);
    }
}
