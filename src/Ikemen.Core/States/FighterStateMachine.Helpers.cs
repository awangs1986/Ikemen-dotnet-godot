// Ikemen GO v1.0.0 char.go: newHelper, helperInit, helperTrigger, numHelper and destroySelf.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

[Flags]
internal enum HelperKeyControl
{
    None = 0,
    PlayerInput = 1,
    CommonState = 2,
    OwnState = 4
}

// The upstream projectile helper is a character with a distinct type ID. It is not a Projectile controller.
internal enum HelperType { Normal = 1, Player, Projectile }

// newHelper registers the actor before helper.Run evaluates its packets.
// helperInit applies only the pending placement, palette and entry state.
internal readonly record struct PendingHelper(FighterStateMachine State, Action<HelperSpawn> Finish);
internal readonly record struct HelperSpawn(int State, CombatVector Position, int Facing, int PaletteGroup, int PaletteNumber);

public sealed partial class FighterStateMachine
{
    private FighterStateMachine? parent;
    private FighterStateMachine? root;
    private FighterSize? helperSize;
    private bool immortalHelper;
    // Native root characters opt in; an actual helper gets its own authored flag.
    private bool usesKoVelocity = true;
    private HelperKeyControl helperKeyControl;
    private bool helperInputSampled;
    private bool ownsPalette = true;
    private bool ownsProjectile;
    private int inheritChannels;
    private int inheritJuggle;
    private FighterStateMachine? JuggleOwner => inheritJuggle switch
    {
        1 => Parent is { DestroyRequested: false } owner ? owner : null,
        2 => root,
        _ => null
    };
    private SpritePaletteMap? paletteRemap;
    internal FighterStateMachine? Parent => parent;
    internal FighterStateMachine RootCharacter => root ?? this;
    internal bool IsHelper => root is not null;
    internal HelperType SpawnType { get; private set; } = HelperType.Normal;
    internal bool IsPlayerType => !IsHelper || SpawnType == HelperType.Player;
    internal bool OwnsPalette => ownsPalette;
    internal bool OwnsProjectile => ownsProjectile;
    internal bool IsCollisionProxy { get; private set; }
    internal bool OwnCollisionScale { get; private set; }
    internal int HelperId { get; private set; }
    internal string? HelperName { get; private set; }
    internal bool DestroyRequested { get; private set; }
    internal bool PreserveHelper { get; private set; }
    internal bool HasHelperInputControl => helperKeyControl.HasFlag(HelperKeyControl.PlayerInput);
    internal bool CanReadCommandInput => !IsHelper || HasHelperInputControl && helperInputSampled;
    internal void MarkHelperInputSampled() => helperInputSampled = true;
    internal Func<FighterStateMachine, PendingHelper?>? BeginHelper { get; set; }

    internal FighterStateMachine? ReadAncestor(bool toParent)
    {
        var ancestor = toParent ? Parent : root;
        if (ancestor is not null) return ancestor;
        if (!toParent) AppendScriptWarning("has no root");
        else AppendScriptWarning(IsHelper ? "parent has already been destroyed" : "has no parent");
        return null;
    }

    internal CnsValue CountHelpers(CnsValue id) => double.IsNaN(id.Value) ? id :
        new(Roster?.Helpers(this, id.Integer, matchZeroId: false).Count() ?? 0);

    internal FighterStateMachine? FindHelper(int id, int index) => index < 0 ? null :
        Roster?.Helpers(this, id, matchZeroId: false).ElementAtOrDefault(index);

    internal FighterStateMachine? HelperAtIndex(int index) =>
        index <= 0 ? this : Roster?.HelperInChain(this, index);

    internal bool MatchesHelper(int id, int index)
    {
        // A pending deletion reached through HelperIndex still identifies
        // itself. Only the indexed IsHelper form searches the filtered list.
        if (!IsHelper) return false;
        if (id < 0 && id != int.MinValue && index == int.MinValue && !stateOwner.UsesIkemenStateRules) return false;
        if (index < 0) return id < 0 || HelperId == id;
        return ReferenceEquals(Roster?.Helpers(this, id, matchZeroId: true).ElementAtOrDefault(index), this);
    }

    private bool RunsHelperNegativeState(int state) => state switch
    {
        -4 => true,
        -3 => IsPlayerType || helperKeyControl.HasFlag(HelperKeyControl.OwnState),
        -2 => IsPlayerType || helperKeyControl.HasFlag(HelperKeyControl.CommonState),
        -1 => HasHelperInputControl,
        _ => false
    };

    internal void RegisterHelperParent(FighterStateMachine owner)
    {
        parent = owner;
        root = owner.RootCharacter;
        LifeMax = owner.LifeMax;
        RestoreFullLife();
        // Char.newHelper snapshots the parent's current limits, not the
        // depleted meters. Neither later ModifyPlayer nor rollback can alias them.
        scriptDizzyPointsMax = owner.DizzyPointsMax;
        scriptGuardPointsMax = owner.GuardPointsMax;
        RestoreStunMeters(DizzyPointsMax, GuardPointsMax);
        ConfigurePowerMax(owner.PowerMax);
        characterMap.Clear(); // A newly created helper has no DEF map defaults of its own.
        HelperName = (owner.HelperName ?? owner.program.CharacterName) + "'s helper";
        RequestedPalette = owner.RequestedPalette;
        // Resource lookup follows the owning roster member. Char.memberNo
        // itself is not copied into a helper; the script trigger stays at 1.
        MemberIndex = owner.MemberIndex;
    }

    internal void InitializeHelper(HelperSpawn spawn)
    {
        var owner = parent!;
        MatchPosition = spawn.Position;
        SetFacing(spawn.Facing);
        if (ownsPalette)
        {
            // SpritePaletteMap is immutable, so a later change on the parent
            // cannot overwrite the copy retained by an independent helper.
            paletteRemap = owner.PaletteRemap;
            if (spawn.PaletteGroup >= 0 && spawn.PaletteNumber >= 0 && owner.program.PaletteArchive is { } archive)
                paletteRemap = archive.Value.RemapPalette(paletteRemap, (-1, 0), (spawn.PaletteGroup, spawn.PaletteNumber));
        }
        else paletteEffect = owner.paletteEffect;
        if (HelperId < 0)
        {
            Warn("has negative Helper ID");
            HelperId = 0;
        }
        Control = true;
        RequestState(spawn.State);
    }

    private void CreateHelper(StateController controller)
    {
        var parameters = controller.Parameters;
        bool redirected = parameters.ContainsKey("redirectid");
        if (redirected) VisitScriptArgumentGroup(1);
        else foreach (int width in controller.HelperArgumentWidths) VisitScriptArgumentGroup(width);
        if (ResolveControllerTarget(parameters) is not { } owner) return;
        if (BeginHelper is null) throw new InvalidOperationException("Helper requires a registered match character.");
        if (BeginHelper(owner) is not { } pending) return;
        if (redirected)
            foreach (int width in controller.HelperArgumentWidths) VisitScriptArgumentGroup(width);

        var helper = pending.State;
        helper.SpawnType = controller.SpawnType;
        helper.IsCollisionProxy = Read("clsnproxy", 0).Boolean;
        if (controller.HelperName is { } name) helper.HelperName = name;
        helper.ownsPalette = Read("ownpal", 0).Boolean;
        var size = ReadHelperSize(owner.AuthoredSize, parameters);
        helper.helperSize = size;
        helper.ConfigureCollisionSize(size);
        int state = Read("stateno", 0).Integer;
        foreach (var expression in controller.HelperKeyControlValues)
        {
            // Slot 4 is enabled on all original helpers and needs no extra dispatch.
            int slot = expression(this).Integer;
            if (slot is >= 1 and <= 3) helper.helperKeyControl |= (HelperKeyControl)(1 << (slot - 1));
        }
        helper.HelperId = Read("id", 0).Integer;
        // Helper.Run evaluates offsets against the redirected actor's current
        // scale, then advances the new helper into its own first state. During
        // -4, -2 and the post state the new helper starts at its home scale;
        // a retained foreign state on the parent must not rescale those offsets.
        float spawnScale = owner.inHomeStatePhase ? owner.HomeLocalScale : owner.LocalScale;
        float ratio = (LocalScale / owner.LocalScale) * (spawnScale / owner.HomeLocalScale);
        var position = new CombatVector(Read("pos.x", 0).Single * ratio, Read("pos.y", 0).Single * ratio,
            Read("pos.z", 0).Single * ratio);
        int relativeFacing = Read("facing", 1).Integer < 0 ? -1 : 1;
        helper.pauseMoveTime = Read("pausemovetime", 0).Integer;
        helper.superMoveTime = Read("supermovetime", 0).Integer;
        // Evaluate the pair even for a shared palette. Only helperInit decides whether to use it.
        int paletteGroup = Read("remappal", -1).Integer, paletteNumber = Read("remappal.number", 0).Integer;
        if (Read("extendsmap", 0).Boolean)
            foreach (var (key, value) in owner.characterMap) helper.characterMap[key] = value;
        helper.inheritJuggle = Read("inheritjuggle", 0).Integer;
        helper.inheritChannels = Read("inheritchannels", 0).Integer;
        helper.immortalHelper = Read("immortal", 0).Boolean;
        helper.usesKoVelocity = Read("kovelocity", 0).Boolean;
        helper.PreserveHelper = Read("preserve", 0).Boolean;
        helper.Standby = Read("standby", 0).Boolean;
        helper.OwnCollisionScale = Read("ownclsnscale", 0).Boolean;
        helper.ownsProjectile = Read("ownprojectile", 0).Boolean;
        // Every RHS runs on the caller, including for redirectid. The helper is
        // already addressable by ID, so publish each map value immediately.
        foreach (var (key, expression) in controller.HelperMaps)
            helper.characterMap[key] = expression(this).Single;

        var point = controller.HelperPosition;
        var anchor = point == ExplodAnchor.Opponent ? owner.ActiveOpponent : owner;
        int facing = relativeFacing;
        if (point is ExplodAnchor.Player or ExplodAnchor.Opponent)
        {
            if (anchor is { } subject)
            {
                float toLocal = subject.LocalScale / owner.HomeLocalScale;
                position = new(subject.MatchPosition.X * toLocal + position.X * subject.Facing,
                    subject.MatchPosition.Y * toLocal + position.Y, subject.MatchPosition.Z * toLocal + position.Z);
                facing *= subject.Facing;
            }
            else position = default;
        }
        else if (point is ExplodAnchor.Front or ExplodAnchor.Back or ExplodAnchor.Left or ExplodAnchor.Right)
        {
            bool relativeEdge = point is ExplodAnchor.Front or ExplodAnchor.Back;
            bool right = relativeEdge ? (point == ExplodAnchor.Front) == (owner.Facing > 0)
                : point == ExplodAnchor.Right;
            if (owner.ScreenLimitsForTriggers?.Invoke() is { } bounds)
                position = position with
                {
                    X = (right ? bounds.Right : bounds.Left) * (owner.LocalScale / owner.HomeLocalScale)
                        + position.X * (relativeEdge ? owner.Facing : 1)
                };
            if (relativeEdge) facing *= owner.Facing;
        }
        pending.Finish(new(state, position, facing, paletteGroup, paletteNumber));

        CnsValue Read(string key, int fallback) => parameters.TryGetValue(key, out var value) ? value(this) : new(fallback);
    }

    private FighterSize ReadHelperSize(FighterSize parentSize, Dictionary<string, CnsExpression> parameters)
    {
        float Read(string key, float fallback) => parameters.TryGetValue(key, out var expr) ? expr(this).Single : fallback;
        int Int(string key, int fallback) => parameters.TryGetValue(key, out var expr) ? expr(this).Integer : fallback;
        var stand = parentSize.Stand;
        var air = parentSize.Air;
        float scaleX = Read("size.xscale", parentSize.ScaleX), scaleY = Read("size.yscale", parentSize.ScaleY);
        stand = stand with { Left = -Read("size.ground.back", -stand.Left), Right = Read("size.ground.front", stand.Right) };
        air = air with { Left = -Read("size.air.back", -air.Left), Right = Read("size.air.front", air.Right) };
        stand = stand with { Top = -Read("size.height", -stand.Top) };
        return parentSize with
        {
            ScaleX = scaleX, ScaleY = scaleY, Stand = stand, Air = air,
            ProjectileScaleFlag = Int("size.proj.doscale", parentSize.ProjectileScaleFlag),
            HeadPosition = (Read("size.head.pos", parentSize.HeadPosition.X), Read("size.head.pos.y", parentSize.HeadPosition.Y)),
            MidPosition = (Read("size.mid.pos", parentSize.MidPosition.X), Read("size.mid.pos.y", parentSize.MidPosition.Y)),
            ShadowOffset = Read("size.shadowoffset", parentSize.ShadowOffset),
            BodyDepth = new(Read("size.depth", parentSize.BodyDepth.Top), Read("size.depth.y", parentSize.BodyDepth.Bottom)),
            Weight = Int("size.weight", parentSize.Weight), PushFactor = Read("size.pushfactor", parentSize.PushFactor)
        };
    }

    private bool DestroyHelper(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } subject) return false;
        bool recursive = Read("recursive"), explods = Read("removeexplods"), texts = Read("removetexts");
        return subject.MarkHelperForRemoval(recursive, explods, texts) && ReferenceEquals(this, subject);

        bool Read(string key) => parameters.TryGetValue(key, out var value) && value(this).Boolean;
    }

    private bool MarkHelperForRemoval(bool recursive, bool removeExplods, bool removeTexts)
    {
        if (!IsHelper || DestroyRequested || assertions.HasFlag(MovementAssertion.NoDestroySelf)) return false;
        DestroyRequested = true;
        if (IsPlayerType) Roster?.InvalidateP2(this);
        if (removeExplods)
        {
            activeExplods.Clear();
            Explods = [];
        }
        if (removeTexts) FightTexts?.Remove(PlayerNumber, ScriptId, -1, -1);
        if (recursive && Roster is { } owner)
            foreach (var child in owner.DirectHelpers(this))
                child.MarkHelperForRemoval(recursive, removeExplods, removeTexts);
        return true;
    }

    internal void RebindPreservedHelper(Func<FighterStateMachine, FighterStateMachine> rebindCharacter)
    {
        RebindCharacterReferences(rebindCharacter);
        if (!ownsPalette) paletteEffect = Parent?.paletteEffect ?? new();
    }

    internal bool KeepsEffects => activeExplods.Count != 0;

    internal void ClearBindingsAfterOwnRemoval()
    {
        // Char.actionRun still updates its targets after DestroySelf. The
        // binder no longer resolves at that point, so updateBinding clears it
        // without replacing the target's state before CharList prunes it.
        foreach (var target in targets)
            if (!target.DestroyRequested && !target.ExecutionDisabled && target.IsBoundTo(this))
                target.targetBinding = null;
    }

    internal void UnlinkHelper()
    {
        // Char.destroy exits incoming relationships before releasing any
        // targets this helper was binding. Observers must not retain a dead ID.
        ExitAttackerTargetLists();
        foreach (var target in targets)
        {
            if (target.DestroyRequested || target.ExecutionDisabled) continue;
            if (target.IsBoundTo(this))
            {
                // A binding that survived actionRun (for example the helper was
                // destroyed externally before it ran) follows Char.destroy.
                target.RequestState(5050);
                if (target.IsTargetBound) target.targetBinding = null;
            }
            target.RemoveIncomingTarget(ScriptId);
        }
        targets.Clear();
        if (Roster is { } roster)
            foreach (var child in roster.DirectHelpers(this))
                child.parent = null;
        parent = null;
    }
}
