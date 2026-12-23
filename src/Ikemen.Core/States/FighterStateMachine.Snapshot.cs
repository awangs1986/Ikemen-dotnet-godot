using System;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal FighterStateMachine CopyForMatch(CombatRandom random, MatchSoundChannels channels,
        Func<CharacterPalFx, CharacterPalFx> copyPalette,
        Func<SpriteNumberRemaps?, SpriteNumberRemaps?> copySpriteRemaps)
    {
        var copy = (FighterStateMachine)MemberwiseClone();
        copy.Random = random;
        copy.sounds = channels;
        copy.paletteEffect = copyPalette(paletteEffect);
        copy.spriteRemaps = copySpriteRemaps(spriteRemaps);
        copy.Variables = Variables.Copy();
        copy.Commands = Commands.Copy();
        copy.foreignCommandBanks = CopyForeignCommandBanks();
        copy.scriptCpu = scriptCpu?.Copy();
        copy.inputShift = inputShift is null ? null : new(inputShift);
        copy.Animation = Animation?.Copy();
        copy.characterMap = new(characterMap, characterMap.Comparer);
        copy.persistent = new(persistent, persistent.Comparer);
        copy.stateLocals = (CnsValue[])stateLocals.Clone();
        copy.hitFilters = (HitFilterSlot[])hitFilters.Clone();
        copy.hitOverrides = (HitOverrideSlot[])hitOverrides.Clone();
        copy.boxOverrides = boxOverrides is null ? null : new(boxOverrides);
        copy.ActiveHit = ActiveHit?.Copy();
        copy.jugglePointsByAttacker = new(jugglePointsByAttacker);
        copy.hitTargetOrder = new(hitTargetOrder);
        copy.targets = new(targets);
        copy.Projectiles = Projectiles.ConvertAll(projectile => projectile.Copy(copySpriteRemaps));
        copy.activeExplods = activeExplods.ConvertAll(explod => explod.Copy());
        copy.debugClipboard = new(debugClipboard);
        copy.afterImage = afterImage?.Copy();

        // Actor callbacks and external observers belong to the original match.
        copy.ControllerExecuted = null;
        copy.ShouldFaceOpponent = null;
        copy.TargetLifeChange = null;
        copy.BodyBoxForTriggers = null;
        copy.ScreenLimitsForTriggers = null;
        return copy;
    }

    internal void RebindCharacterReferences(Func<FighterStateMachine, FighterStateMachine> resolveCharacter)
    {
        stateOwner = resolveCharacter(stateOwner);
        animationOwner = resolveCharacter(animationOwner);
        spriteOwner = resolveCharacter(spriteOwner);
        executingStateOwner = ResolveOptional(executingStateOwner);
        requestedHitOwner = ResolveOptional(requestedHitOwner);
        parent = ResolveOptional(parent);
        root = ResolveOptional(root);
        Opponent = ResolveOptional(Opponent);
        if (pausedDrawing is { } drawing)
            pausedDrawing = (drawing.Action, drawing.Frame, resolveCharacter(drawing.AnimationOwner),
                resolveCharacter(drawing.SpriteOwner), drawing.FightFx);
        if (targetBinding is { } binding)
            targetBinding = binding with { Binder = resolveCharacter(binding.Binder) };
        if (ActiveHit is { } hit) hit.StateOwner = resolveCharacter(hit.StateOwner);
        foreach (var projectile in Projectiles) projectile.Hit.StateOwner = resolveCharacter(projectile.Hit.StateOwner);
        for (int i = 0; i < targets.Count; i++) targets[i] = resolveCharacter(targets[i]);
        foreach (var explod in activeExplods) explod.Rebind(resolveCharacter);

        FighterStateMachine? ResolveOptional(FighterStateMachine? character)
            => character is null ? null : resolveCharacter(character);
    }
}
