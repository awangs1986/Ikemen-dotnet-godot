// Ikemen GO v1.0.0 char.go Char.ctrl, setDizzy and setGuardBreak.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal bool Dizzy { get; private set; }
    internal bool GuardBroken { get; private set; }
    internal int DizzyPoints { get; private set; }
    internal int GuardPoints { get; private set; }
    private int? scriptDizzyPointsMax, scriptGuardPointsMax;
    internal int AuthoredDizzyPoints => program.DizzyPointsMax;
    internal int AuthoredGuardPoints => program.GuardPointsMax;
    internal int DizzyPointsMax => scriptDizzyPointsMax ?? AuthoredDizzyPoints;
    internal int GuardPointsMax => scriptGuardPointsMax ?? AuthoredGuardPoints;
    internal bool ProtectRoundDamage { get; set; }
    internal int PendingDizzyDamage { get; private set; }
    internal int PendingGuardDamage { get; private set; }

    // SetupCharRoundStart writes positive starting points directly. Ordinary rounds retain them.
    internal void RestoreStunMeters(int? dizzy, int? guard)
    {
        if (dizzy.HasValue) DizzyPoints = dizzy.Value;
        if (guard.HasValue) GuardPoints = guard.Value;
    }

    internal FighterMeterFrame? SampleStunMeter() => ScriptOptions.DizzyEnabled
        ? new(DizzyPoints, DizzyPointsMax, assertions.HasFlag(MovementAssertion.NoStunBarDisplay)) : null;

    internal FighterMeterFrame? SampleGuardMeter() => ScriptOptions.GuardBreakEnabled
        ? new(GuardPoints, GuardPointsMax, assertions.HasFlag(MovementAssertion.NoGuardBarDisplay)) : null;

    internal void RecordStunDamage(bool guarded, int damage)
    {
        if (guarded)
        {
            if (!assertions.HasFlag(MovementAssertion.NoGuardPointsDamage)) PendingGuardDamage += damage;
        }
        else if (!Dizzy && !assertions.HasFlag(MovementAssertion.NoDizzyPointsDamage))
            PendingDizzyDamage += damage;
    }

    internal void ApplyPendingStunDamage()
    {
        if (AppliesPendingHitDamage)
        {
            AddStunPoints(dizzy: true, -(double)PendingDizzyDamage, absolute: true);
            AddStunPoints(dizzy: false, -(double)PendingGuardDamage, absolute: true);
        }
        PendingDizzyDamage = PendingGuardDamage = 0;
    }

    private void SetStunFlag(bool dizzy, Dictionary<string, CnsExpression> parameters)
    {
        string name = dizzy ? "DizzySet" : "GuardBreakSet";
        if (ResolveControllerTarget(parameters, name, scriptConsole: true) is not { } target) return;
        bool enabled = parameters["value"](this).Boolean;
        if (dizzy) target.Dizzy = enabled;
        else target.GuardBroken = enabled;
    }

    private void ApplyStunMeterController(string kind, Dictionary<string, CnsExpression> parameters)
    {
        string name = kind switch
        {
            "dizzypointsset" => "DizzyPointsSet",
            "dizzypointsadd" => "DizzyPointsAdd",
            "guardpointsset" => "GuardPointsSet",
            _ => "GuardPointsAdd",
        };
        if (ResolveControllerTarget(parameters, name, scriptConsole: true) is not { } target) return;
        bool dizzy = kind is "dizzypointsset" or "dizzypointsadd";
        bool absolute = parameters.TryGetValue("absolute", out var expression) && expression(this).Boolean;
        int value = parameters["value"](this).Integer;
        if (kind is "dizzypointsadd" or "guardpointsadd") target.AddStunPoints(dizzy, value, absolute);
        else target.SetStunPoints(dizzy, value);
    }

    private void AddStunPoints(bool dizzy, double value, bool absolute)
    {
        if (value == 0) return;
        if (!absolute) value /= FinalDefense;
        double next = (dizzy ? DizzyPoints : GuardPoints) + Math.Round(value, MidpointRounding.AwayFromZero);
        SetStunPoints(dizzy, (int)Math.Clamp(next, int.MinValue, int.MaxValue));
    }

    private void SetStunPoints(bool dizzy, int value) => SetStunPoints(dizzy, value, ProtectRoundDamage);

    private void SetStunPoints(bool dizzy, int value, bool protectRound)
    {
        if (protectRound || !(dizzy ? ScriptOptions.DizzyEnabled : ScriptOptions.GuardBreakEnabled)) return;
        int maximum = dizzy ? DizzyPointsMax : GuardPointsMax;
        int points = value < 0 ? 0 : Math.Min(value, maximum);
        if (dizzy) DizzyPoints = points;
        else GuardPoints = points;
    }
}
