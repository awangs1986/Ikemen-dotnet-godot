// Ikemen GO v1.0.0 char.go getTarget, targetBind, updateBinding, tick and exitTarget.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal readonly record struct TargetLifeAdjustment(int Amount, bool Absolute, bool Kill, bool AdjustDizzy, bool AdjustRedLife);

public sealed partial class FighterStateMachine
{
    private List<FighterStateMachine> targets = new();
    private int lastHitId = -1;
    // GetHitVar exposes 0 for both an absent chain and a recovered raw ID of 0.
    internal int ScriptHitChainId => Math.Max(0, lastHitId);
    // Unlike a juggle budget, targetedBy is ordered by the latest contact or TargetAdd.
    private List<int> hitTargetOrder = new();

    internal bool AllowsHitChain(HitDefinition next, FighterStateMachine source)
    {
        if (next.ChainId >= 0 && next.ChainId != lastHitId) return false;
        return HitSourceId != source.ScriptId || !next.ExcludesChainFrom(lastHitId) ||
            !(HitShakeTime > 0 || hitTargetOrder.Count != 0 && hitTargetOrder[^1] == source.ScriptId);
    }

    private void MoveTargetSourceToEnd(int sourceId)
    {
        hitTargetOrder.Remove(sourceId);
        hitTargetOrder.Add(sourceId);
    }

    private void RemoveIncomingTarget(int sourceId)
    {
        jugglePointsByAttacker.Remove(sourceId);
        hitTargetOrder.Remove(sourceId);
    }
    private bool struckThisTick;
    private TargetBinding? targetBinding;
    private CombatVector bindingPositionAdd;
    internal Action<FighterStateMachine, TargetLifeAdjustment>? TargetLifeChange { private get; set; }

    private readonly record struct TargetBinding(FighterStateMachine Binder, CombatVector Offset, int Remaining, int Facing);

    internal bool IsTargetBound => targetBinding is { } binding && jugglePointsByAttacker.ContainsKey(binding.Binder.ScriptId);

    internal bool HasActiveTargetBinding => targetBinding is { Remaining: not 0 };
    internal int BinderId => targetBinding?.Binder.ScriptId ?? -1;
    internal int BindTime => targetBinding?.Remaining ?? 0;

    internal bool IsBoundTo(FighterStateMachine binder) => targetBinding?.Binder == binder;

    internal bool BindsTarget(FighterStateMachine target) => target.IsBoundTo(this) && targets.Contains(target);

    private void AddTargetMeter(string kind, int amount, bool absolute)
    {
        if (amount == 0) return;
        bool red = kind == "targetredlifeadd";
        bool dizzy = kind == "targetdizzypointsadd";
        var immunity = red ? MovementAssertion.NoRedLifeDamage :
            dizzy ? MovementAssertion.NoDizzyPointsDamage : MovementAssertion.NoGuardPointsDamage;
        if (assertions.HasFlag(immunity) || dizzy && Dizzy) return;
        int delta = ComputeDamage(amount, 1, absolute, kill: false, boundToLife: red);
        if (red) AddRedLife(delta, absolute: true);
        else AddStunPoints(dizzy, delta, absolute: true);
    }

    internal void ApplyTargetDamage(FighterStateMachine source, int damage, TargetLifeAdjustment adjustment)
    {
        ApplyLifeAddition(-(double)damage, kill: true, absolute: true);
        ReceivedKill = adjustment.Kill;
        bool super = (ReceivedHitAttributes & HitFilterDefinition.HyperHitMask) != 0;
        string category = super ? "super" : "default";
        if (adjustment.AdjustRedLife)
            AddRedLife(-(double)damage * source.ReadConstant(category + ".lifetoredlifemul", .75f), absolute: true);
        if (adjustment.AdjustDizzy && !Dizzy && !assertions.HasFlag(MovementAssertion.NoDizzyPointsDamage))
            AddStunPoints(dizzy: true, -(double)damage * source.ReadConstant(category + ".lifetodizzypointsmul", super ? 0 : 1.8f),
                absolute: true);
    }

    internal float CameraTrackingVelocityX(bool acted)
    {
        // Char.track follows the binder until the horizontal binding expires,
        // even when the target has already authored its launch velocity.
        if (acted && !PositionFrozen &&
            (targetBinding is not { Remaining: not 0 } active || float.IsNaN(active.Offset.X)))
            return VelocityX * LocalScale * Facing;
        return targetBinding is { } binding
            ? binding.Binder.VelocityX * binding.Binder.LocalScale * binding.Binder.Facing : 0;
    }

    internal void RecordTargetContact(FighterStateMachine target, HitDefinition hit, bool reacts, bool addTarget, bool projectile)
    {
        if (addTarget)
        {
            // Char.targetDrop keeps the struck player ID before inheriting juggle
            // points. This path never draws a random target or requests state 5050.
            if (!projectile && hit.SingleHit && target.ScriptId > 0)
            {
                for (int i = targets.Count - 1; i >= 0; i--)
                {
                    var previous = targets[i];
                    if (previous.ScriptId == target.ScriptId) continue;
                    if (previous.IsTargetBound) previous.targetBinding = null;
                    previous.RemoveIncomingTarget(ScriptId);
                    targets.RemoveAt(i);
                }
            }
            if (JuggleOwner is { } owner)
            {
                if (!owner.targets.Contains(target)) owner.targets.Add(target);
                int limit = owner.program.JugglePointLimit;
                var points = target.jugglePointsByAttacker;
                int shared = Math.Min(limit, Math.Min(points.GetValueOrDefault(owner.ScriptId, limit),
                    points.GetValueOrDefault(ScriptId, limit)));
                points[owner.ScriptId] = unchecked(shared - juggleCost);
                target.MoveTargetSourceToEnd(owner.ScriptId);
            }
            if (!targets.Contains(target)) targets.Add(target);
            target.jugglePointsByAttacker.TryAdd(ScriptId, program.JugglePointLimit);
            target.MoveTargetSourceToEnd(ScriptId);
        }
        target.lastHitId = hit.HitId;
        target.struckThisTick |= reacts;
        if (target.targetBinding?.Binder == this && reacts) target.targetBinding = null;
    }

    private void DropRecoveredHitTargets()
    {
        // Char.actionPrepare prunes the attacker's target list before its scripts read it.
        if (KeepsReversalTargets) return;
        for (int index = 0; index < targets.Count;)
        {
            var target = targets[index];
            if (target.MoveType == 'H' || target.needsInitialization)
            {
                index++;
                continue;
            }

            targets[index] = targets[^1];
            targets.RemoveAt(targets.Count - 1);
            if (target.ReceivedHitType != GroundHitType.None) target.lastHitId = -1;
        }
    }

    private bool KeepsReversalTargets => ((ActiveHit?.Reversal.Attributes ?? 0) & int.MaxValue) != 0;

    internal void ClearRecoveredTargets()
    {
        if (MoveType == 'H' && StateNumber != 5150) return;
        ExitAttackerTargetLists();
    }

    private void ExitAttackerTargetLists()
    {
        // Reversal can keep the target relationship through both recovery and removal.
        if (collisionReaction == HitReactionPhase.Reversed) return;
        // Char.exitTarget follows targetedBy, including Helpers sharing their root's slot.
        foreach (int attackerId in jugglePointsByAttacker.Keys)
        {
            if (PlayerById(attackerId) is not { } attacker) continue;
            if (attacker.KeepsReversalTargets) lastHitId >>= 31;
            else attacker.targets.Remove(this);
        }
        if (IsTargetBound) targetBinding = null;
        jugglePointsByAttacker.Clear();
        hitTargetOrder.Clear();
    }

    internal void ClearStrikeMarker() => struckThisTick = receivedHitInCollisionPass = false;

    internal void AdvanceTargetBinding()
    {
        if (targetBinding is not { Remaining: > 0 } binding) return;
        if (!IsTargetBound)
        {
            if (!PausedByController)
                targetBinding = binding.Remaining == 1 ? null : binding with { Remaining = binding.Remaining - 1 };
            return;
        }
        if (binding.Binder.struckThisTick)
        {
            // Char.tick puts a released target back into its own falling state.
            RequestState(5050, this);
            targetBinding = null;
            return;
        }

        if (binding.Binder.PausedByController) return;
        // At zero retain the binder reference until its next action updates binding.
        // GetHitVar(isbound) still reads true on the frame the timer reaches zero.
        targetBinding = binding with { Remaining = binding.Remaining - 1 };
    }

    internal void RescaleTargetBinding(float ratio)
    {
        if (targetBinding is { } binding)
            targetBinding = binding with { Offset = ScaleOffset(binding.Offset, ratio) };
    }

    private static CombatVector ScaleOffset(CombatVector offset, float scale) =>
        new(offset.X * scale, offset.Y * scale, offset.Z * scale);

    internal void UpdateNonTargetBinding()
    {
        if (PausedByController || targetBinding is not { } binding || IsTargetBound) return;
        if (binding.Binder.DestroyRequested) targetBinding = null;
        else ApplyBindingFrom(binding.Binder, copyVelocity: false);
    }

    internal void ApplyBindingFrom(FighterStateMachine binder, bool copyVelocity)
    {
        if (targetBinding is not { } binding || binding.Binder != binder) return;
        if (binding.Remaining == 0)
        {
            targetBinding = null;
            return;
        }

        var at = binder.MatchPosition;
        var offset = binding.Offset;
        bool x = !float.IsNaN(offset.X), y = !float.IsNaN(offset.Y), z = !float.IsNaN(offset.Z);
        MatchPosition = new(x ? at.X * binder.LocalScale / LocalScale + binder.Facing * (offset.X + bindingPositionAdd.X) : MatchPosition.X,
            y ? at.Y * binder.LocalScale / LocalScale + (offset.Y + bindingPositionAdd.Y) : MatchPosition.Y,
            z ? at.Z * binder.LocalScale / LocalScale + (offset.Z + bindingPositionAdd.Z) : MatchPosition.Z);
        HitPositionOffset = new(x ? 0 : HitPositionOffset.X, y ? 0 : HitPositionOffset.Y, z ? 0 : HitPositionOffset.Z);
        if (copyVelocity && binder.targets.Contains(this))
        {
            if (x) VelocityX = Facing * binder.Facing * binder.VelocityX;
            if (y) VelocityY = binder.VelocityY;
            if (z) VelocityZ = binder.VelocityZ;
        }
        if (binding.Facing != 0) SetFacing(binding.Facing * binder.Facing);
    }

    private void WriteBindingPositionAdd(char axis, float value)
    {
        if (targetBinding is not { } binding || binding.Binder.CharacterId is not (> 0) ||
            PlayerById(binding.Binder.ScriptId) != binding.Binder) return;

        // Each controller replaces the current axis offset; it does not extend the bind.
        bindingPositionAdd = axis switch
        {
            'x' when !float.IsNaN(binding.Offset.X) => bindingPositionAdd with { X = value },
            'y' when !float.IsNaN(binding.Offset.Y) => bindingPositionAdd with { Y = value },
            'z' when !float.IsNaN(binding.Offset.Z) => bindingPositionAdd with { Z = value },
            _ => bindingPositionAdd,
        };
    }

    internal void ClearBindingPositionAdd() => bindingPositionAdd = default;

    internal void ApplyPositionOnUnboundAxes(CombatVector next)
    {
        if (targetBinding is not { Remaining: not 0 } binding)
        {
            MatchPosition = next;
            return;
        }

        var offset = binding.Offset;
        MatchPosition = new(float.IsNaN(offset.X) ? next.X : MatchPosition.X,
            float.IsNaN(offset.Y) ? next.Y : MatchPosition.Y, float.IsNaN(offset.Z) ? next.Z : MatchPosition.Z);
    }

    private void BindToTarget(FighterStateMachine binder, CombatVector offset, int remaining, int facing = 0)
    {
        targetBinding = remaining == 0 ? null : new(binder, offset, remaining, facing);
        if (binder.targetBinding?.Binder == this) binder.targetBinding = null;
    }

    private void BindToAncestor(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } subject) return;
        int time = parameters.TryGetValue("time", out var duration) ? duration(this).Integer : 1;
        int facing = parameters.TryGetValue("facing", out var direction) ? Math.Sign(direction(this).Integer) : 0;
        if (facing == 0) facing = subject.targetBinding?.Facing ?? 0;
        float scale = LocalScale / subject.LocalScale;
        var args = controller.TargetBindPosition;
        float Axis(int index) => index < args.Length ? args[index](this).Single * scale : 0;
        var offset = new CombatVector(Axis(0), Axis(1), Axis(2));
        if (subject.ReadAncestor(toParent: controller.Kind == "bindtoparent") is { } ancestor)
            subject.BindToTarget(ancestor, offset, time, facing);
    }

    internal TargetBindingFrame? SampleTargetBinding() => targetBinding is { } binding && IsTargetBound
        ? new(binding.Binder.CharacterId!.Value, binding.Remaining) : null;

    internal IReadOnlyList<int>? SampleTargetIds() => targets.Count == 0 ? null
        : Array.AsReadOnly(targets.Select(target => target.CharacterId!.Value).ToArray());

    internal int TargetHitAttributes()
    {
        int attributes = 0;
        // Resolve like System.playerID: a removed/disabled target no longer contributes.
        foreach (var target in targets)
            if (PlayerById(target.ScriptId) is { } live) attributes |= live.ReceivedHitAttributes;
        return attributes;
    }

    internal int ReadJugglePoints(int characterId)
    {
        int limit = program.JugglePointLimit;
        var target = targets.Find(fighter => fighter.CharacterId == characterId);
        return target?.jugglePointsByAttacker.GetValueOrDefault(ScriptId, limit) ?? limit;
    }

    internal CnsValue CountTargets(CnsValue hitId) => double.IsNaN(hitId.Value)
        ? hitId : new(hitId.Integer < 0 ? targets.Count : SelectTargets(hitId.Integer, -1).Count());

    internal FighterStateMachine? TargetForExpression(int hitId, int index) =>
        index < 0 ? null : SelectTargets(hitId, index).FirstOrDefault();

    private IEnumerable<FighterStateMachine> SelectTargets(int id, int index)
    {
        int filteredIndex = 0;
        foreach (var target in targets)
        {
            if (target.DestroyRequested || target.ExecutionDisabled) continue;
            if (id >= 0 && target.lastHitId != id) continue;
            if (index < 0 || filteredIndex == index) yield return target;
            if (filteredIndex++ == index) yield break;
        }
    }

    private void AddScriptTarget(int playerId)
    {
        if (PlayerById(playerId) is not { } target)
        {
            Warn($"Invalid player ID for TargetAdd: {playerId}");
            return;
        }
        if (!targets.Contains(target)) targets.Add(target);
        target.jugglePointsByAttacker.TryAdd(ScriptId, program.JugglePointLimit);
        target.MoveTargetSourceToEnd(ScriptId);
    }

    private void DropScriptTargets(int excludeId, bool keepOne)
    {
        if (targets.Count == 0) return;
        // ExcludeID keeps a hit ID, not a character ID. KeepOne consumes a random
        // draw even when just one matching target remains.
        var retained = new List<FighterStateMachine>(targets.Count);
        foreach (var target in targets)
        {
            if (target.DestroyRequested) continue;
            if (excludeId < 0 || target.lastHitId == excludeId) retained.Add(target);
            else Release(target, recover: false);
        }
        if ((keepOne || excludeId < 0) && retained.Count > 0)
        {
            int keep = keepOne && excludeId >= 0 ? Random.Range(0, retained.Count - 1) : -1;
            for (int i = 0; i < retained.Count; i++)
                if (i != keep) Release(retained[i], recover: true);
            targets = keep < 0 ? [] : [retained[keep]];
        }
        else targets = retained;

        void Release(FighterStateMachine target, bool recover)
        {
            if (target.IsTargetBound)
            {
                if (recover && GetHitFrame) target.RequestState(5050, target);
                target.targetBinding = null;
            }
            target.RemoveIncomingTarget(ScriptId);
        }
    }

    private void RunTargetController(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } subject) return;
        int Number(string key, int fallback = 0) =>
            parameters.TryGetValue(key, out var value) ? value(this).Integer : fallback;
        bool Flag(string key, bool fallback) =>
            parameters.TryGetValue(key, out var value) ? value(this).Boolean : fallback;

        int id = Number("id", -1), index = Number("index", controller.Kind == "bindtotarget" ? 0 : -1);
        var selected = subject.SelectTargets(id, index);
        switch (controller.Kind)
        {
            case "targetadd":
                subject.AddScriptTarget(Number("playerid"));
                break;
            case "targetdrop":
                subject.DropScriptTargets(Number("excludeid", -1), Flag("keepone", true));
                break;
            case "targetbind":
                int remaining = Number("time", 1);
                float redirectScale = LocalScale / subject.LocalScale;
                CnsExpression[] args = controller.TargetBindPosition;
                float Axis(int axis) => axis < args.Length ? args[axis](this).Single * redirectScale : 0;
                var offset = new CombatVector(Axis(0), Axis(1), Axis(2));
                foreach (var target in selected)
                {
                    offset = ScaleOffset(offset, subject.LocalScale / target.LocalScale);
                    target.BindToTarget(subject, offset, remaining);
                }
                break;
            case "bindtotarget":
                int duration = Number("time", 1);
                float scale = LocalScale / subject.LocalScale;
                var coords = controller.TargetBindPosition;
                float dx = coords.Length > 0 ? coords[0](this).Single * scale : 0;
                float dy = coords.Length > 1 ? coords[1](this).Single * scale : float.NaN;
                float dz = parameters.TryGetValue("posz", out var posZ) ? posZ(this).Single * scale : float.NaN;
                if (selected.FirstOrDefault() is { } anchor)
                    subject.BindAtTarget(anchor, duration, dx, dy, dz, controller.TargetBindAnchor);
                break;
            case "targetfacing":
                int facing = Math.Sign(Number("value")) * subject.Facing;
                if (facing != 0)
                    foreach (var target in selected) target.SetFacing(facing);
                break;
            case "targetstate":
                int state = Number("value", -1);
                if (state >= 0)
                {
                    // TargetState runs on the redirected subject. Its target list
                    // and its current phase can both differ from the caller's.
                    var owner = subject.inHomeStatePhase ? subject : subject.StateOwner;
                    foreach (var target in selected) target.RequestTargetState(state, owner);
                }
                break;
            case "targetlifeadd":
                bool absolute = Flag("absolute", false), kill = Flag("kill", true);
                bool dizzy = Flag("dizzy", true), redLife = Flag("redlife", true);
                var adjustment = new TargetLifeAdjustment(Number("value"), absolute, kill, dizzy, redLife);
                foreach (var target in selected) target.TargetLifeChange?.Invoke(subject, adjustment);
                break;
            case "targetpoweradd":
                int power = Number("value");
                foreach (var target in selected)
                    if (target.IsPlayerType) target.AddPower(power);
                break;
            case "targetscoreadd":
                float score = parameters["value"](this).Single;
                foreach (var target in selected)
                    if (target.IsPlayerType) target.AddScore(score);
                break;
            case "targetdizzypointsadd" or "targetguardpointsadd" or "targetredlifeadd":
                bool absoluteMeter = Flag("absolute", false);
                int amount = Number("value");
                // The live caller chooses legacy healing, not the redirected
                // subject or the author of a block continued after SelfState.
                if (controller.Kind == "targetredlifeadd" && amount > 0 &&
                    !(executingPositiveState ? stateOwner : this).program.UsesIkemenVersion)
                    absoluteMeter = true;
                foreach (var target in selected) target.AddTargetMeter(controller.Kind, amount, absoluteMeter);
                break;
            case "targetvelset" or "targetveladd":
                float? ReadAxis(string axis) => parameters.TryGetValue(axis, out var expression)
                    ? expression(this).Single * (LocalScale / subject.LocalScale) : null;
                float? x = ReadAxis("x"), y = ReadAxis("y"), z = ReadAxis("z");
                bool add = controller.Kind == "targetveladd";
                foreach (var target in selected)
                {
                    // The upstream loop scales the running value again for each selected target.
                    float ratio = subject.LocalScale / target.LocalScale;
                    x *= ratio;
                    y *= ratio;
                    z *= ratio;
                    if (x is { } vx) target.VelocityX = add ? target.VelocityX + vx : vx;
                    if (y is { } vy) target.VelocityY = add ? target.VelocityY + vy : vy;
                    if (z is { } vz) target.VelocityZ = add ? target.VelocityZ + vz : vz;
                }
                break;
        }
    }

    private void BindAtTarget(FighterStateMachine target, int duration, float x, float y, float z, char anchor)
    {
        if (anchor is 'h' or 'm')
        {
            var point = anchor == 'h' ? target.AuthoredSize.HeadPosition : target.AuthoredSize.MidPosition;
            x += point.X * (target.HomeLocalScale / LocalScale);
            y += point.Y * (target.HomeLocalScale / LocalScale);
        }
        float toCaller = target.LocalScale / LocalScale;
        float toTarget = LocalScale / target.LocalScale;
        var at = target.MatchPosition;
        // The controller first repositions its caller, then binds the chosen victim back to it.
        var pos = MatchPosition;
        if (!float.IsNaN(x)) pos = pos with { X = at.X * toCaller + x * target.Facing };
        if (!float.IsNaN(y))
        {
            pos = pos with { Y = at.Y * toCaller + y };
            ScriptedCameraY = pos.Y * LocalScale;
        }
        if (!float.IsNaN(z)) pos = pos with { Z = at.Z * toCaller + z };
        MatchPosition = pos;
        var offset = new CombatVector(Facing * OpponentDistanceX(target, LocalScale, ExecutingStateOwner.program.UsesIkemenVersion),
            at.Y * toCaller - pos.Y * toTarget, at.Z * toCaller - pos.Z * toTarget);
        target.BindToTarget(this, ScaleOffset(offset, toTarget), duration);
    }
}
