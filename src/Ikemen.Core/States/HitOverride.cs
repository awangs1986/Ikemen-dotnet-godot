// Ikemen GO v1.0.0 bytecode.go hitOverride.Run and char.go actionPrepare, hitResultCheck and tick.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.States;

internal readonly record struct HitOverrideSlot(HitAttributeFilter Filter, int State, int Time,
    bool ForceAir, bool ForceGuard, bool KeepState);

public sealed partial class FighterStateProgram
{
    private static HitAttributeFilter CompileHitOverrideFilter(Section section, int state)
    {
        int attributes = 0;
        if (section.Get("attr") is { } attribute)
        {
            try { attributes = HitFilterDefinition.ReadAttributes(attribute.Text); }
            catch (FormatException error)
            {
                throw new StateCompileException(new(attribute.Source, attribute.Line, state, "hitoverride",
                    attribute.Key, attribute.Text, error.Message));
            }
        }
        return new(attributes, OptionalGuard("guardflag"), OptionalGuard("guardflag.not"));

        HitFlags? OptionalGuard(string key) => section.Get(key) is { } field ? ReadHitFlags(field.Text) : null;
    }
}

public sealed partial class FighterStateMachine
{
    private HitOverrideSlot[] hitOverrides = new HitOverrideSlot[8];
    private HitOverrideSlot? pendingHitOverride;
    private bool hitOverrideKeepsState;

    private void SelectHitOverride(HitOverrideSlot slot)
    {
        pendingHitOverride = slot;
        // The latest slot supplies the state, but an earlier KeepState in
        // this collision tick is not undone by a later matching slot.
        hitOverrideKeepsState |= slot.KeepState;
        HitOverridden = true;
    }
    internal bool HitOverridden { get; private set; }
    // Any occupied slot permits overkill damage to be observed, even when its filter misses.
    internal bool BoundsHitDamageToLife => !Array.Exists(hitOverrides, static slot => slot.Time != 0);

    internal void ClearAppliedHitOverride() => HitOverridden = false;

    private void SetHitOverride(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } target) return;
        int slot = Math.Max(0, Number("slot", 0));
        if (slot >= target.hitOverrides.Length) slot = 0;
        int state = Number("stateno", -1);
        int time = Number("time", 1);
        if (time < -1 || time == 0) time = 1;
        bool forceAir = Flag("forceair"), keepState = Flag("keepstate"), forceGuard = Flag("forceguard");
        target.hitOverrides[slot] = new(controller.HitOverrideFilter, state, time, forceAir, forceGuard, keepState);

        int Number(string key, int fallback) =>
            parameters.TryGetValue(key, out var expression) ? expression(this).Integer : fallback;
        bool Flag(string key) => parameters.TryGetValue(key, out var expression) && expression(this).Boolean;
    }

    private void TickHitOverrides()
    {
        for (int i = 0; i < hitOverrides.Length; i++)
        {
            var slot = hitOverrides[i];
            if (slot.Time > 0) hitOverrides[i] = slot with { Time = slot.Time - 1 };
        }
    }

    internal HitOverrideSlot? FindHitOverride(HitDefinition incoming, char attackerPosture, bool projectile, bool unguardable)
    {
        int posture = projectile ? incoming.Attributes : HitFilterDefinition.Posture(attackerPosture);
        foreach (var slot in hitOverrides)
            if (slot.Time != 0 && slot.Filter.Matches(incoming, posture, unguardable)) return slot;
        return null;
    }

    internal int ApplyHitOverridePosture(HitDefinition hit, HitOverrideSlot slot, int result)
    {
        if (slot.ForceAir)
        {
            if ((result > 0 && hit.AirType == GroundHitType.None) ||
                (result < 0 && hit.GroundType == GroundHitType.None && hit.AirType != GroundHitType.None))
                result = -result;
            if (Math.Abs(result) == 1) StateType = 'A';
        }
        return result <= 0 ? result : slot.ForceGuard ? 2 : 1;
    }
}
