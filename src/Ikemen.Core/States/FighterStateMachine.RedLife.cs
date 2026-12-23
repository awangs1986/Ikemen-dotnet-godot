// Ikemen GO v1.0.0 char.go lifeSet, redLifeSet and actionRun.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private int life;
    internal int Life
    {
        get => life;
        set
        {
            life = value == 0 && immortalHelper && (!IsPlayerType || TeamSide == 0) ? 1 : value;
            if (value == 0 && Alive && !IsHelper && TeamSide > 0) RecordDefeatMethod();
            if (!ScriptOptions.RedLifeEnabled) RedLife = life;
            else if (value == 0) RedLife = 0;
            Roster?.RecordLastHitter(this);
            Roster?.ShareLife(this, life: life);
        }
    }

    internal int RedLife { get; private set; }
    internal int PendingRedLifeDamage { get; private set; }

    internal void RestoreFullLife() => SetStartingLife(LifeMax);

    // System.runNextRound assigns the authored value directly, without clipping
    // to the scaled match maximum or overwriting the red-life value.
    internal void RestoreAuthoredPostMatchLife() => life = Math.Max(1, AuthoredLife);

    internal void SetStartingLife(int amount) => life = RedLife = Math.Clamp(amount, 0, LifeMax);

    internal void ReceiveSharedLife(int? current, int? red)
    {
        if (current is { } sharedLife) life = sharedLife;
        if (red is { } sharedRed) RedLife = sharedRed;
    }

    internal void CarryRoundLife(int current, int red)
    {
        life = current;
        RedLife = red;
    }

    internal void RecordRedLifeDamage(int damage)
    {
        if (!assertions.HasFlag(MovementAssertion.NoRedLifeDamage))
            PendingRedLifeDamage = unchecked(PendingRedLifeDamage + damage);
    }

    internal void ApplyPendingRedLifeDamage()
    {
        if (AppliesPendingHitDamage) AddRedLife(-(double)PendingRedLifeDamage, absolute: true);
        PendingRedLifeDamage = 0;
    }

    private void ApplyRedLifeController(string kind, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters, kind == "redlifeadd" ? "RedLifeAdd" : "RedLifeSet", scriptConsole: true) is not { } target) return;
        bool absolute = parameters.TryGetValue("absolute", out var flag) && flag(this).Boolean;
        int value = parameters["value"](this).Integer;
        if (kind == "redlifeset") target.SetRedLife(value);
        else target.AddRedLife(value, absolute);
    }

    private void AddRedLife(double amount, bool absolute)
    {
        if (amount == 0) return;
        if (!absolute) amount /= FinalDefense;
        double total = RedLife + Math.Round(amount, MidpointRounding.AwayFromZero);
        int next = double.IsNaN(total) ? int.MinValue : (int)Math.Clamp(total, int.MinValue, int.MaxValue);
        SetRedLife(next);
    }

    private void SetRedLife(int amount) => SetRedLife(amount, ProtectRoundDamage);

    private void SetRedLife(int amount, bool protectRound)
    {
        if (!Alive) RedLife = 0;
        else if (ScriptOptions.RedLifeEnabled && !protectRound)
        {
            // Life sharing copies the writer's raw life, even above this root's
            // own cap. Ikemen's Clamp checks the lower bound first in that case.
            RedLife = amount < Life ? Life : amount > LifeMax ? LifeMax : amount;
        }
        Roster?.ShareLife(this, redLife: RedLife);
    }
}
