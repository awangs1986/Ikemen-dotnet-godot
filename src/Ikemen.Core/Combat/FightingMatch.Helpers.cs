// Ikemen GO v1.0.0 char.go: CharList.action/update, newHelper and destroy.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>A live helper and the rendered fighter state shared with its owning player.</summary>
public sealed record HelperFrame(int Id, int ParentId, int HelperId, FighterFrame Fighter)
{
    internal int RootId { get; init; }
    internal HelperType Type { get; init; }
    internal int TeamSide { get; init; }
    internal bool CollisionProxy { get; init; }
    internal bool OwnCollisionScale { get; init; }
    internal int BinderId { get; init; }
    internal int BindTime { get; init; }
}

public sealed partial class FightingMatch
{
    private List<Actor> helpers = new();
    private List<Actor> characterRunOrder = new();
    private List<FighterStateMachine> retiredHelperEffects = new();
    private int lastCharacterId;

    private PendingHelper? BeginHelper(FighterStateMachine parent)
    {
        if (helpers.Count(actor => actor.State.PlayerNumber == parent.PlayerNumber) >= definition.HelperLimit) return null;
        var player = FindRoot(parent.PlayerNumber) ?? throw new InvalidOperationException("The helper owner is not active.");
        // Char.newHelper clears ss.no before evaluating spawn parameters. Only roots start at 5900.
        var helper = new Actor(player.Fighter,
            default, Stage, parent.PlayerNumber, definition.FightWidth, random, camera, sounds,
            definition.OpposingDirections, definition.FightVisuals, definition.ExplodLimit, definition.ProjectileLimit, 0,
            skipPositionReset: true, teamSide: parent.TeamSide, initialState: 0);
        var state = helper.State;
        do lastCharacterId++; while (roster.ContainsCharacterId(lastCharacterId));
        state.CharacterId = lastCharacterId;
        state.RegisterHelperParent(parent);
        ConnectScriptServices(state);
        helper.ConnectHelperRound(camera, OpposingLeader(player));
        roster.RegisterHelper(state);
        helpers.Add(helper);
        characterRunOrder.Add(helper);
        int runOrder = characterRunOrder.Count;
        return new PendingHelper(state, spawn =>
        {
            helper.InitializeHelper(spawn);
            roster.RegisterCollisionProxy(state);
            // helperInit prepares the new character before its same-tick actionRun.
            helper.Prepare(RoundState, runOrder, gameTime);
        });
    }

    private void SampleHelperInputs(TwoPlayerInputFrame input, PlayerSlotInput[]? partners, bool inputWait)
    {
        foreach (var helper in helpers)
        {
            if (!helper.State.HasHelperInputControl) continue;
            var sample = helper.Slot switch
            {
                1 => new(1, input.Player1, input.Analog1),
                2 => new(2, input.Player2, input.Analog2),
                _ => partners?.FirstOrDefault(sample => sample.Slot == helper.Slot) ?? default(PlayerSlotInput)
            };
            helper.State.MarkHelperInputSampled();
            helper.UpdateCommands(sample, RoundState, inputWait);
        }
    }

    private void PrepareCharacterActions()
    {
        characterRunOrder.Clear();
        characterRunOrder.AddRange(rootRunOrder);
        if (stageActors.Length != 0 || helpers.Count != 0)
        {
            characterRunOrder.AddRange(stageActors);
            characterRunOrder.AddRange(helpers);
            characterRunOrder.Sort(Actor.CompareRunOrder);
        }
        for (int i = 0; i < characterRunOrder.Count; i++) characterRunOrder[i].Prepare(RoundState, i + 1, gameTime);
    }

    private void RunCharacterActions(bool protectRoundLife)
    {
        // Helpers created by either root or an existing helper are appended to this run list.
        for (int index = 0; index < characterRunOrder.Count; index++)
        {
            var actor = characterRunOrder[index];
            if (actor.State.DestroyRequested || actor.ExecutionDisabled) continue;
            actor.State.ProtectRoundDamage = protectRoundLife;
            actor.Act(protectRoundLife, characterRunOrder);
            if (actor.State.DestroyRequested)
            {
                if (!actor.State.PausedByController)
                    actor.State.ClearBindingsAfterOwnRemoval();
                continue;
            }
            if (actor.State.IsRootCharacter)
            {
                foreach (var root in rootRunOrder)
                    if (root != actor) actor.ApplyTargetBinding(root);
            }

            foreach (var target in characterRunOrder)
                if (target != actor && !target.State.DestroyRequested &&
                    (actor.State.IsHelper || target.State.IsHelper) && target.State.IsBoundTo(actor.State))
                    actor.ApplyTargetBinding(target);
        }
    }

    private void FinishHelperActions()
    {
        for (int index = helpers.Count - 1; index >= 0; index--)
        {
            var helper = helpers[index];
            var state = helper.State;
            if (state.DestroyRequested)
            {
                roster.UnregisterHelper(state);
                if (state.KeepsEffects) retiredHelperEffects.Add(state);
                helpers.RemoveAt(index);
                continue;
            }
            if (helper.ExecutionDisabled) continue;
            FinishActions(helper);
            UpdateActor(helper);
        }
    }

    private void AdvanceHelperEffects(int effectGameTime)
    {
        foreach (var helper in helpers) AdvanceActorEffects(helper, effectGameTime);
        for (int i = retiredHelperEffects.Count - 1; i >= 0; i--)
        {
            var state = retiredHelperEffects[i];
            if (roster.Player(state.PlayerNumber)?.ExecutionDisabled == true) continue;
            state.AdvanceExplods(effectGameTime, ExplodBarsHidden, firstExplodFraction,
                pendingLocalAction?.LastExplodFraction);
            if (!state.KeepsEffects && state.Explods.Count == 0) retiredHelperEffects.RemoveAt(i);
        }
    }

    private IReadOnlyList<HelperFrame>? CaptureHelpers() => helpers.Count == 0 ? null :
        Array.AsReadOnly(helpers.Select(helper => new HelperFrame(helper.State.ScriptId,
            helper.State.Parent?.ScriptId ?? -1, helper.State.HelperId, helper.Sample())
        {
            RootId = helper.State.RootCharacter.ScriptId, Type = helper.State.SpawnType,
            TeamSide = helper.State.TeamSide, CollisionProxy = helper.State.IsCollisionProxy, OwnCollisionScale = helper.State.OwnCollisionScale,
            BinderId = helper.State.BinderId, BindTime = helper.State.BindTime
        }).ToArray());

    private IEnumerable<FighterStateMachine> HelperEffectOwners() =>
        helpers.Select(helper => helper.State).Concat(retiredHelperEffects)
            .Where(state => roster.Player(state.PlayerNumber)?.ExecutionDisabled != true);

    private void ConnectPreservedHelpers()
    {
        foreach (var helper in helpers)
        {
            var state = helper.State;
            var owner = FindRoot(state.PlayerNumber)!;
            state.RebindPreservedHelper(RebindRoot);
            helper.ConnectHelperRound(camera, OpposingLeader(owner));
            ConnectScriptServices(state);
            roster.RegisterHelper(state);
            roster.RegisterCollisionProxy(state);
        }

        FighterStateMachine RebindRoot(FighterStateMachine previous) => previous.IsRootCharacter &&
            FindRoot(previous.PlayerNumber) is { } current && current.State.ScriptId == previous.ScriptId
            ? current.State : previous;
    }

    private sealed partial class Actor
    {
        internal void ConnectHelperRound(HorizontalMatchCamera currentCamera, Actor opponent)
        {
            camera = currentCamera;
            TrackOpponent(opponent);
            State.StageAutoTurn = false;
        }

        internal void InitializeHelper(HelperSpawn spawn)
        {
            State.InitializeHelper(spawn);
            SizeBox = State.AuthoredSize.At(State.StateType);
        }
    }

    private void ResetHelpers(bool keepPreserved)
    {
        for (int index = helpers.Count - 1; index >= 0; index--)
        {
            var state = helpers[index].State;
            // The original retains the helper only while its owning fighter remains in the lineup.
            if (keepPreserved && state.PreserveHelper && !state.DestroyRequested &&
                FindRoot(state.PlayerNumber)?.State.ScriptId == state.RootCharacter.ScriptId)
            {
                state.ClearRoundAttackEffects();
                continue;
            }
            roster.UnregisterHelper(state);
            helpers.RemoveAt(index);
        }
        characterRunOrder.Clear();
        retiredHelperEffects.Clear();
    }
}
