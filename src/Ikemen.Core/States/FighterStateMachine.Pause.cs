// Ikemen GO v1.0.0 Pause.Run, SuperPause.Run and Char.actionPrepare.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private int pauseMoveTime, superMoveTime, ignoreDarkeningTime;
    private bool hadPauseMoveTime, hadSuperMoveTime;
    private float bufferedSuperDefense = 1;
    private float superDefenseFactor = 1;
    internal bool IgnoreSuperPauseDarkening => ignoreDarkeningTime > 0;

    internal MatchPause? ScriptedPause { get; set; }
    internal bool WaitsForPause => ScriptedPause is { IsActive: true } pause &&
        (pause.Super.IsActive ? superMoveTime : pauseMoveTime) == 0;
    internal bool PausedByController { get; private set; }
    internal int PauseTime => ScriptedPause is { } pause
        ? Math.Max(hadPauseMoveTime ? 0 : pause.Regular.Remaining, hadSuperMoveTime ? 0 : pause.Super.Remaining)
        : 0;

    private void PreparePause()
    {
        PausedByController = WaitsForPause;
        hadPauseMoveTime = pauseMoveTime > 0;
        hadSuperMoveTime = superMoveTime > 0;
        if (ignoreDarkeningTime > 0) ignoreDarkeningTime--;
        if (PausedByController || HitPauseTime > 0 || ScriptedPause is not { IsActive: true } pause) return;
        if (pause.Super.IsActive) superMoveTime--;
        else pauseMoveTime--;
    }

    private void ApplyPause(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ScriptedPause is not { } pause || ResolveControllerTarget(parameters) is not { } target) return;

        bool isSuper = controller.Kind == "superpause";
        PauseTimer timer = isSuper ? pause.Super : pause.Regular;
        int duration = Read("time", isSuper ? 30 : 0).Integer;
        int allowance = Read("movetime", 0).Integer;
        bool background = Read("pausebg", 1).Boolean;
        int commands = Read("endcmdbuftime", 0).Integer;
        if (isSuper) ApplySuperPauseEffects(target, pause, controller, duration);

        // A shorter request can override another slot only from a foreign
        // state bank. A helper reading its root or sibling is still at home.
        bool foreignState = target.StateOwner.PlayerNumber != target.PlayerNumber;
        timer.Request(target.playerSlot, foreignState, duration, background, commands);
        int movement = allowance > 0 && allowance <= duration ? allowance - (timer.IsActive ? 1 : 0) : 0;
        if (isSuper) target.superMoveTime = movement;
        else target.pauseMoveTime = movement;

        CnsValue Read(string key, int fallback) => parameters.TryGetValue(key, out var value) ? value(this) : new(fallback);
    }

    private void ApplySuperPauseEffects(FighterStateMachine target, MatchPause pause, StateController controller, int duration)
    {
        var parameters = controller.Parameters;
        float brightness = Read("darken", 1).Boolean ? 0.5f : 1;
        if (parameters.TryGetValue("brightness", out var value)) brightness = Math.Clamp(value(this).Single / 256, 0, 1);
        pause.SuperBrightness = brightness;
        int animation = Read("anim", 100).Integer;
        var offset = new CombatVector(Read("pos.x", 0).Single, Read("pos.y", 0).Single, Read("pos.z", 0).Single);
        float defense = Read("p2defmul", 0).Single;
        if (defense <= 0) defense = target.ReadConstant("super.targetdefencemul", 1.5f);
        if (defense != 1)
        {
            // Char.setSuperPauseTime buffers the multiplier on all characters on other teams.
            if (target.Roster is { } roster)
                foreach (var enemy in roster.CharactersOnOtherTeams(target))
                    enemy.bufferedSuperDefense *= defense;
            else if (target.Opponent is { } enemy)
                enemy.bufferedSuperDefense *= defense;
        }

        if (parameters.TryGetValue("poweradd", out var amount)) target.AddPower(amount(this).Integer);
        int effectTime = duration > 0 ? unchecked(duration + 1) : duration;
        if (Read("unhittable", 1).Boolean) target.UnhittableTime = effectTime;
        target.ignoreDarkeningTime = effectTime;
        if (parameters.TryGetValue("sound", out var sound))
        {
            int group = sound(this).Integer;
            int index = Read("number", 0).Integer;
            target.PlayEffectSound(controller.SoundPrefix, group, index, -1, 256, 0, false, 0);
        }

        SpawnSuperPauseFlash(animation, controller.AnimationPrefix, offset);

        CnsValue Read(string key, int fallback) => parameters.TryGetValue(key, out var expression) ? expression(this) : new(fallback);
    }

    internal void GrantPauseMoveTimeFromHit()
    {
        if (ScriptedPause?.Super.IsActive == true) superMoveTime = Math.Max(superMoveTime, HitShakeTime);
        else if (ScriptedPause?.Regular.IsActive == true) pauseMoveTime = Math.Max(pauseMoveTime, HitShakeTime);
    }

    internal void ClearExpiredPauseMoveTime()
    {
        if (MoveType == 'H' && ScriptedPause?.IsActive != true) pauseMoveTime = superMoveTime = 0;
    }

    private void ApplyBufferedSuperDefense()
    {
        if (MoveType == 'H') superDefenseFactor *= bufferedSuperDefense;
        bufferedSuperDefense = 1;
    }
}
