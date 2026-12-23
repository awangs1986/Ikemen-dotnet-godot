using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>An in-memory checkpoint of a fight, including a pending local action.</summary>
public sealed class FightingMatchSnapshot
{
    private readonly FightingMatch saved;

    internal FightingMatchSnapshot(FightingMatch saved) => this.saved = saved;

    /// <summary>The numbered frame in progress or the next numbered frame after restoration.</summary>
    public long NextFrame => saved.NextFrame;

    /// <summary>Starts an independent continuation through the saved match phase.</summary>
    public FightingMatch Restore() => saved.Fork();
}

public sealed partial class FightingMatch
{
    /// <summary>Captures this match between simulation calls, including opening and result progress.</summary>
    public FightingMatchSnapshot CaptureSnapshot() => new(Fork());

    /// <summary>Copies this match's live state. The branch shares its authored definitions and owns its runtime state.</summary>
    /// <remarks>Call on the match's simulation thread. A pending action resumes through AdvancePendingLocalAction.</remarks>
    public FightingMatch Fork() => CopyMatch();

    private FightingMatch CopyMatch(CombatRandom? retainedRandom = null, MatchSoundChannels? retainedSounds = null,
        TrainingDummy? retainedDummy = null, FightingMatch? restoreTarget = null)
    {
        // Retain the value state and authored definitions, then detach the mutable owners.
        var copy = (FightingMatch)MemberwiseClone();
        copy.PhaseObserved = null;
        copy.MotifActivity = MotifActivity.Copy();
        copy.camera = camera.Copy();
        copy.announcements = announcements.Copy();
        copy.pause = pause.Copy();
        copy.random = retainedRandom ?? new(random.State);
        copy.firstCpu = firstCpu?.Copy();
        copy.secondCpu = secondCpu?.Copy();
        copy.partnerCpus = partnerCpus.Select(cpu => cpu?.Copy()).ToArray();
        copy.sounds = retainedSounds ?? sounds.Copy();
        copy.dialogue = dialogue.Copy(copy.random);
        copy.lifebarActions = lifebarActions?.Copy();
        copy.firstCombo = firstCombo?.Copy();
        copy.secondCombo = secondCombo?.Copy();
        copy.environmentShake = environmentShake.Copy();
        copy.cameraZoomEffect = cameraZoomEffect.Copy();
        copy.stagePalette = stagePalette.Copy();
        copy.stageBackgrounds = stageBackgrounds.Copy();
        copy.fightStoryboard = fightStoryboard?.Copy();
        copy.score = score.Copy();
        copy.feedback = new(feedback);
        copy.fightTexts = fightTexts.Copy();
        // Fork observations, but AdoptScriptCheckpoint keeps the live receiver's history.
        copy.consoleHistory = new(consoleHistory);
        copy.trainingDummy = retainedDummy ?? trainingDummy?.Copy();
        copy.roundAssertions = roundAssertions.Copy();
        copy.musicSelections = new(musicSelections, musicSelections.Comparer);
        copy.musicCommands = new(musicCommands);

        var characters = new Dictionary<FighterStateMachine, FighterStateMachine>(ReferenceEqualityComparer.Instance);
        var palettes = new Dictionary<CharacterPalFx, CharacterPalFx>(ReferenceEqualityComparer.Instance);
        var remapTables = new Dictionary<SpriteNumberRemaps, SpriteNumberRemaps>(ReferenceEqualityComparer.Instance);
        var actors = new Dictionary<Actor, Actor>(ReferenceEqualityComparer.Instance);
        copy.first = CopyActor(first);
        copy.second = CopyActor(second);
        copy.roots = roots.Select(CopyActor).ToArray();
        copy.stageActors = stageActors.Select(CopyActor).ToArray();
        copy.rootRunOrder = pendingLocalAction.HasValue
            ? rootRunOrder.Select(CopyActor).ToArray()
            : new Actor[roots.Length];
        copy.collisionActors = new();
        copy.collisionOrder = new();
        copy.helpers = helpers.ConvertAll(CopyActor);
        copy.characterRunOrder = characterRunOrder.ConvertAll(CopyActor);
        copy.retiredHelperEffects = retiredHelperEffects.ConvertAll(CopyCharacter);
        copy.roster = roster.Copy(CopyCharacter);
        if (camera.FollowTarget is { } target) copy.camera.FollowTarget = CopyCharacter(target);

        // A script load keeps the public match instance held by the battle host.
        restoreTarget?.AdoptScriptCheckpoint(copy);
        var owner = restoreTarget ?? copy;
        copy.dialogue.LiveDisplayName = owner.DisplayNameForDialogue;
        foreach (var character in characters.Values)
        {
            character.Roster = copy.roster;
            owner.RebindScriptServices(character);
        }
        foreach (var actor in actors.Values)
            actor.BindOpponentFacing();
        return copy;

        Actor CopyActor(Actor original)
        {
            if (actors.TryGetValue(original, out var actor)) return actor;
            actor = original.Copy(CopyCharacter(original.State), copy.camera, copy.trainingDummy);
            actors.Add(original, actor);
            return actor;
        }

        FighterStateMachine CopyCharacter(FighterStateMachine original)
        {
            if (characters.TryGetValue(original, out var character)) return character;
            character = original.CopyForMatch(copy.random, copy.sounds, CopyPalette, CopySpriteRemaps);
            // Register before rewiring: opponents, helpers and targets can refer back to this character.
            characters.Add(original, character);
            character.RebindCharacterReferences(CopyCharacter);
            return character;
        }

        CharacterPalFx CopyPalette(CharacterPalFx original)
        {
            if (palettes.TryGetValue(original, out var palette)) return palette;
            palette = original.Copy();
            palettes.Add(original, palette);
            return palette;
        }

        SpriteNumberRemaps? CopySpriteRemaps(SpriteNumberRemaps? original)
        {
            if (original is null) return null;
            if (remapTables.TryGetValue(original, out var remaps)) return remaps;
            remaps = original.Copy();
            remapTables.Add(original, remaps);
            return remaps;
        }
    }

    private sealed partial class Actor
    {
        internal Actor Copy(FighterStateMachine state, HorizontalMatchCamera newCamera, TrainingDummy? newDummy)
        {
            var copy = (Actor)MemberwiseClone();
            copy.Consumption = null;
            copy.State = state;
            copy.camera = newCamera;
            if (trainingOpponent is not null) copy.trainingOpponent = newDummy;
            copy.BindScriptGeometry();
            return copy;
        }
    }
}
