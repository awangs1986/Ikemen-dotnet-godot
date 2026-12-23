// Ikemen GO v1.0.0 compiler_functions.go hitBySub, bytecode.go hitBy.runSub
// and char.go checkHitByAllSlots. See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal readonly record struct HitFilterDefinition(int Attributes, int? LegacySlot)
{
    internal const int PostureMask = 63;
    private const int NormalAttack = 1 << 6;
    private const int SpecialAttack = 1 << 9;
    private const int HyperAttack = 1 << 12;
    internal const int SpecialHitMask = 7 * SpecialAttack;
    internal const int HyperHitMask = 7 * HyperAttack;
    private const int AnyAttack = NormalAttack | SpecialAttack | HyperAttack;
    internal const int Throws = AnyAttack << 1;
    internal const int ProjectileAttacks = AnyAttack << 2;

    internal static int Posture(char value) => value switch
    {
        's' or 'S' => 1,
        'c' or 'C' => 2,
        'a' or 'A' => 4,
        _ => 0
    };

    internal static int ReadAttributes(string text, bool lastPostureOnly = false)
    {
        var fields = text.Split(',', StringSplitOptions.TrimEntries);
        int mask = 0;
        foreach (char value in fields[0])
        {
            int posture = Posture(value);
            if (posture == 0) throw new FormatException($"Invalid hit filter posture '{value}'.");
            mask = lastPostureOnly ? posture : mask | posture;
        }
        for (int i = 1; i < fields.Length; i++)
        {
            int attack = AttackAttributes(fields[i]);
            if (attack == 0) throw new FormatException($"Invalid hit filter attack attribute '{fields[i]}'.");
            mask |= attack;
        }
        return mask;
    }

    // GetHitVarSet uses attr(text, false): all stances are kept, and only CNS permits partial masks.
    internal static int ReadGetHitVarSetAttributes(string text, bool strict, out string? ignored)
    {
        ignored = null;
        var fields = text.Split(',', StringSplitOptions.TrimEntries);
        int mask = 0;
        foreach (char value in fields[0])
        {
            int posture = Posture(value);
            if (posture == 0)
            {
                if (!strict && char.IsAscii(value) && !char.IsAsciiLetter(value)) return mask;
                throw new FormatException($"Invalid attr value: {value}");
            }
            mask |= posture;
        }
        for (int i = 1; i < fields.Length; i++)
        {
            string field = fields[i];
            string prefix = !strict && field.Length >= 2 ? field[..2].Trim() : field;
            int attack = AttackAttributes(prefix);
            if (attack == 0)
            {
                if (strict) throw new FormatException($"Invalid attr value: {prefix}");
                ignored = prefix;
                return mask;
            }
            mask |= attack;
            if (field.Length > 2) break;
        }
        return mask;
    }

    internal static int AttackAttributes(string text) => text.ToLowerInvariant() switch
    {
        "na" => NormalAttack, "nt" => NormalAttack << 1, "np" => NormalAttack << 2,
        "sa" => SpecialAttack, "st" => SpecialAttack << 1, "sp" => SpecialAttack << 2,
        "ha" => HyperAttack, "ht" => HyperAttack << 1, "hp" => HyperAttack << 2,
        "aa" => AnyAttack, "at" => Throws, "ap" => ProjectileAttacks,
        "n" => 7 << 6, "s" => SpecialHitMask, "h" or "a" => HyperHitMask,
        _ => 0
    };
}

public sealed partial class FighterStateMachine
{
    private HitFilterSlot[] hitFilters = new HitFilterSlot[8];

    private readonly record struct HitFilterSlot(int Attributes, int Time, int PlayerIndex, int PlayerId, bool Stack, bool Invert)
    {
        internal bool Accepts(int attackerIndex, int attackerId, int attack, int posture)
        {
            bool checkAttributes = Attributes >= 0;
            bool postureMatches = (Attributes & posture) != 0;
            bool attackMatches = (Attributes & attack & ~HitFilterDefinition.PostureMask) != 0;
            bool playerMatches = attackerIndex == PlayerIndex;
            bool idMatches = attackerId == PlayerId;
            if (Invert)
                return !(checkAttributes && (postureMatches || attackMatches) ||
                    PlayerIndex >= 0 && playerMatches || PlayerId >= 0 && idMatches);
            return (!checkAttributes || postureMatches && attackMatches) &&
                (PlayerIndex < 0 || playerMatches) && (PlayerId < 0 || idMatches);
        }
    }

    // Char.cueDebugDraw summarizes restrictions for display. This is not the
    // per-attacker acceptance predicate used to resolve actual contacts.
    internal DebugCollisionKind DebugHurtBoxKind()
    {
        if (Standby) return DebugCollisionKind.Standby;
        if (UnhittableTime > 0) return DebugCollisionKind.Invincible;
        const int postures = 0b111;
        const int attacks = 0b111_111_111 << 6;
        const int all = postures | attacks;
        int mask = all;
        foreach (var slot in hitFilters)
        {
            if (slot.Time == 0) continue;
            if (slot.Stack && mask != all || slot.PlayerIndex >= 0 || slot.PlayerId >= 0)
                return DebugCollisionKind.Partial;
            if (slot.Attributes >= 0) mask &= slot.Invert ? ~slot.Attributes : slot.Attributes;
        }
        if ((mask & postures) == 0 || (mask & attacks) == 0) return DebugCollisionKind.Invincible;
        if (mask != all) return DebugCollisionKind.Partial;
        return InGuardDistance && Guarding ? DebugCollisionKind.Guard : DebugCollisionKind.Hurt;
    }

    private void ApplyRepeatedFallHitFilter()
    {
        // The original overwrites only the lifetime and attribute mask. A negative
        // mask bypasses attribute matching and leaves the slot's player restrictions active.
        hitFilters[0] = hitFilters[0] with { Attributes = ~0b111, Time = 180 };
    }

    private void TickHitFilters()
    {
        for (int index = 0; index < hitFilters.Length; index++)
        {
            var filter = hitFilters[index];
            if (filter.Time > 0)
                hitFilters[index] = filter.Time == 1 ? default : filter with { Time = filter.Time - 1 };
        }
    }

    private void SetHitFilter(StateController controller)
    {
        var parameters = controller.Parameters;
        bool invert = controller.Kind == "nothitby";
        // bytecode.go hitBy.runSub: resolve first, evaluate the remaining expressions
        // on the caller, then install the slot on the selected character only.
        if (ResolveControllerTarget(parameters, invert ? "NotHitBy" : "HitBy") is not { } target) return;
        var filter = controller.HitFilter!.Value;
        int player = parameters.TryGetValue("playerno", out var playerNumber) ? playerNumber(this).Integer : -1;
        int playerId = parameters.TryGetValue("playerid", out var id) ? id(this).Integer : -1;
        int slot = parameters.TryGetValue("slot", out var slotNumber) ? Math.Max(0, slotNumber(this).Integer) : -1;
        bool stack = parameters.TryGetValue("stack", out var stackValue) && stackValue(this).Boolean;
        int time = parameters.TryGetValue("time", out var timeValue) ? timeValue(this).Integer : 1;
        slot = filter.LegacySlot ?? slot;
        if (slot < 0) return;
        if (slot >= target.hitFilters.Length) slot = 0;
        target.hitFilters[slot] = new(filter.Attributes, time, player > 0 ? player - 1 : -1, playerId, stack, invert);
    }

    internal bool AllowsHitFrom(int attackerSlot, int attack, FighterStateMachine attacker, bool projectile)
    {
        // Projectiles carry their own HitDef posture even when their legacy owner does not.
        int posture = projectile || attacker.program.UsesIkemenVersion
            ? attack & HitFilterDefinition.PostureMask
            : HitFilterDefinition.Posture(attacker.StateType);
        return AllowsHitAttributes(attackerSlot - 1, attacker.ScriptId, attack, posture);
    }

    internal bool MatchesHitByAttributes(int attributes) =>
        UnhittableTime <= 0 && AllowsHitAttributes(-1, -1, attributes, attributes & HitFilterDefinition.PostureMask);

    private bool AllowsHitAttributes(int attackerIndex, int attackerId, int attack, int posture)
    {
        bool hasStacked = false, allowedByStack = false;
        foreach (var filter in hitFilters)
        {
            if (filter.Time == 0) continue;
            bool allowed = filter.Accepts(attackerIndex, attackerId, attack, posture);
            if (!filter.Stack)
            {
                if (!allowed) return false;
            }
            else
            {
                hasStacked = true;
                allowedByStack |= allowed;
            }
        }
        return !hasStacked || allowedByStack;
    }
}

public sealed partial class FighterStateProgram
{
    private static HitFilterDefinition CompileHitFilter(Section section, int number, string kind, bool zss)
    {
        var current = section.Get("attr");
        bool hasPlayer = section.Get("playerno") is not null || section.Get("playerid") is not null;
        var legacy = section.Get("value");
        int? legacySlot = legacy is null ? null : 0;
        if (section.Get("value2") is { } second)
        {
            if (current is null && !hasPlayer && legacy is null)
            {
                legacy = second;
                legacySlot = 1;
            }
            else if (zss)
            {
                throw Error(second, "Unused ZSS hit filter field.");
            }
        }
        if (current is null && !hasPlayer && legacy is null)
            throw Error(section.Get("type")!, $"No {kind} parameters specified.");
        if (zss && legacy is not null &&
            (current is not null || hasPlayer || section.Get("slot") is not null || section.Get("stack") is not null))
            throw Error(legacy, "Cannot mix legacy and current hit filter fields.");

        int attributes = -1;
        if (current is not null) attributes = Read(current);
        if (legacy is not null) attributes = Read(legacy);
        return new(attributes, legacySlot);

        int Read(IniValue field)
        {
            try { return HitFilterDefinition.ReadAttributes(field.Text); }
            catch (FormatException error) { throw Error(field, error.Message); }
        }

        StateCompileException Error(IniValue field, string message) =>
            new(new(field.Source, field.Line, number, kind, field.Key, field.Text, message));
    }
}
