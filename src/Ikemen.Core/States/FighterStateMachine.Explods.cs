// Ikemen GO v1.0.0 bytecode.go Explod, ModifyExplod and RemoveExplod, char.go Explod.setPos/update/cueDraw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private static readonly AirAction BlankExplod = new([], 0);
    private List<ActiveExplod> activeExplods = new();
    private long nextExplod;
    private long dustSpacing;
    private FightEffectVisuals? fightVisuals;
    private int explodLimit = 512;
    private float effectStageScale = 1, effectScreenWidth = 320, effectGround;
    private CombatVector effectDrawOffset;
    internal float CameraLeftX { get; set; } = -160;
    internal float ScreenCameraLeftX => ScriptCamera is { } camera ? (camera.ScreenLeft - camera.OffsetX) / LocalScale : CameraLeftX;
    internal float ScreenPositionY => ScriptCamera is { } camera
        ? MatchPosition.Y - (camera.Vertical.ScreenPosition - camera.OffsetY) / LocalScale
        : MatchPosition.Y + effectGround;
    internal FighterStateMachine? Opponent { get; set; }
    public IReadOnlyList<ExplodFrame> Explods { get; private set; } = [];

    internal void ConfigureExplods(FightEffectVisuals? effects, int limit, float stageScale, float screenWidth,
        float ground, CombatVector drawOffset)
    {
        fightVisuals = effects;
        explodLimit = limit;
        (effectStageScale, effectScreenWidth, effectGround) = (stageScale, screenWidth, ground);
        effectDrawOffset = drawOffset;
    }

    internal int CountExplods(int id) => activeExplods.Count(effect => effect.MatchesScriptId(id));

    // ExplodVar indexes a character's script-visible instances in creation order.
    internal CnsValue ReadExplodVariable(CnsValue id, CnsValue index, string field, string axis,
        FighterStateMachine caller)
    {
        bool missingId = double.IsNaN(id.Value);
        var effect = missingId ? null : activeExplods.Where(e => e.MatchesScriptId(id.Integer))
            .ElementAtOrDefault(index.Integer);
        if (effect is not null && field is ("drawpal.group" or "drawpal.index"))
            return ReadEffectDrawPalette(field, effect.OwnPalette ? effect.PaletteAtSpawn : PaletteRemap);
        var value = effect?.ReadVariable(field, axis, PlayerNumber)
            ?? (missingId ? new(double.NaN) : field == "xshear" ? CnsValue.Float(0) : default);
        if (field is "pos" or "vel" or "accel")
        {
            float camera = field == "pos" && axis == "x" ? caller.CameraCenterX : 0;
            return CnsValue.Float(value.Single * (LocalScale / caller.LocalScale) - camera);
        }
        return value;
    }

    internal void SpawnImpactSpark(HitResource resource, CombatVector relative, float angle, CombatVector effectScale,
        int? facing = null) =>
        SpawnTemporaryEffect(resource, relative, facing ?? Facing, onTop: true, angle: angle, effectScale: effectScale);

    private void SpawnSuperPauseFlash(int animation, char prefix, CombatVector relative)
    {
        float ratio = HomeLocalScale / LocalScale;
        relative = relative with { X = (relative.X + effectDrawOffset.X * ratio) * Facing,
            Y = relative.Y + effectDrawOffset.Y * ratio };
        SpawnTemporaryEffect(new(prefix.ToString(), animation, 0), relative, Facing, onTop: false);
    }

    private void SpawnTemporaryEffect(HitResource resource, CombatVector relative, int facing, bool onTop,
        float angle = 0, CombatVector? effectScale = null)
    {
        if (resource.Group < 0 || activeExplods.Count >= explodLimit) return;
        string library = AnimationLibrary(resource.Library);
        bool shared = library.Length > 0;
        var visuals = ExplodVisuals(library);
        var action = ResolveExplodAction(resource.Group, library, visuals);
        if (action is null) return;

        float scale = ExplodAnimationScale(visuals);
        var authored = effectScale ?? new CombatVector(1, 1, 1);
        activeExplods.Add(new ActiveExplod(RootCharacter.nextExplod++, -1, resource.Group, shared, action.CreateCursor(),
            MatchPosition, relative, default, default, new(1, 1, 1), Facing, facing, 1, new(scale * authored.X, scale * authored.Y, 1),
            binding: this, bindTime: 1, removeTime: -2, ignoreHitPause: true,
            removeOnChangeState: false, layer: 1, priority: onTop ? int.MinValue : 0, spawnTick: sounds.Tick, onTop,
            pauseMoveTime: -1, superMoveTime: -1)
            { OwnPalette = true, PaletteAtSpawn = shared ? null : PaletteRemap, EffectLibrary = NamedExplodLibrary(library), Angle = angle });
    }

    internal void AdvanceDustSpacing() => dustSpacing++;

    private void MakeDust(MakeDustPositions positions, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        int spacing = parameters.TryGetValue("spacing", out var value) ? Math.Max(1, value(this).Integer) : 3;

        var first = Position(positions.First);
        CombatVector? second = positions.Second is { } secondPosition ? Position(secondPosition) : null;
        target.EmitDust(first, spacing);
        if (second is { } point) target.EmitDust(point, spacing);

        CombatVector Position(CnsExpression[] coordinates) => new(
            coordinates.Length > 0 ? coordinates[0](this).Single : 0,
            coordinates.Length > 1 ? coordinates[1](this).Single : 0,
            coordinates.Length > 2 ? coordinates[2](this).Single : 0);
    }

    private void EmitDust(CombatVector point, int spacing)
    {
        if (assertions.HasFlag(MovementAssertion.NoMakeDust) || dustSpacing < spacing) return;
        dustSpacing = 0;

        const int dustAction = 120;
        if (activeExplods.Count >= explodLimit) return;
        string library = AnimationLibrary("f");
        var visuals = ExplodVisuals(library);
        if (ResolveExplodAction(dustAction, library, visuals) is not { } action) return;
        float ratio = LocalScale / HomeLocalScale;
        float scale = ExplodAnimationScale(visuals) * ratio;
        var relative = new CombatVector((point.X - effectDrawOffset.X) * Facing,
            point.Y - effectDrawOffset.Y, point.Z);
        activeExplods.Add(new ActiveExplod(RootCharacter.nextExplod++, -1, dustAction, library.Length != 0, action.CreateCursor(),
            ExplodDrawOrigin(), Scale(relative, ratio), default, default, new(1, 1, 1), Facing, Facing, 1,
            new(scale, scale, 1), binding: this, bindTime: 1, removeTime: -2,
            ignoreHitPause: true, removeOnChangeState: false, layer: SpriteLayer, priority: int.MaxValue,
            spawnTick: sounds.Tick, onTop: false, pauseMoveTime: 0, superMoveTime: 0)
            {
                TrackCharacterDrawOrigin = true, OwnPalette = true,
                PaletteAtSpawn = library.Length == 0 ? PaletteRemap : null, EffectLibrary = NamedExplodLibrary(library)
            });
    }

    private CombatVector ExplodDrawOrigin() => Add(Scale(
        Add(MatchPosition, new(effectDrawOffset.X * Facing, effectDrawOffset.Y, 0)), LocalScale / HomeLocalScale),
        Scale(RuntimeOffset, 1 / HomeLocalScale));

    private void SpawnGameMakeAnimation(GameMakeAnimDefinition definition, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target || target.activeExplods.Count >= target.explodLimit) return;

        float redirectScale = LocalScale / target.LocalScale;
        var position = new CombatVector(Coordinate(0), Coordinate(1), Coordinate(2));
        position = OffsetExplodPosition(position, definition.Random, redirectScale);
        int layer = parameters.TryGetValue("under", out var under) && under(this).Boolean ? 0 : 1;

        int number = definition.Action(this).Integer;
        string library = definition.FightEffects ? target.AnimationLibrary("f") : "";
        var visuals = target.ExplodVisuals(library);
        var action = target.ResolveExplodAction(number, library, visuals);
        if (action is null) return;
        float scale = target.LocalScale / target.HomeLocalScale;
        float spriteScale = target.ExplodAnimationScale(visuals) * scale;
        var relative = new CombatVector((position.X - target.effectDrawOffset.X) * target.Facing,
            position.Y - target.effectDrawOffset.Y, position.Z);
        target.activeExplods.Add(new ActiveExplod(target.RootCharacter.nextExplod++, 0, number, library.Length != 0, action.CreateCursor(),
            target.ExplodDrawOrigin(), Scale(relative, scale), default, default, new(1, 1, 1), target.Facing, target.Facing, 1,
            new(spriteScale, spriteScale, 1), binding: target, bindTime: 1, removeTime: -2,
            ignoreHitPause: true, removeOnChangeState: false, layer, priority: int.MinValue,
            spawnTick: sounds.Tick, onTop: false, pauseMoveTime: 0, superMoveTime: 0)
            {
                TrackCharacterDrawOrigin = true, OwnPalette = true,
                PaletteAtSpawn = library.Length == 0 ? target.PaletteRemap : null,
                EffectLibrary = NamedExplodLibrary(library),
                Source = definition.FightEffects ? default(ExplodSlots) : null
            });

        float Coordinate(int axis) => definition.Position.Length > axis ? definition.Position[axis](this).Single * redirectScale : 0;
    }

    private CombatVector OffsetExplodPosition(CombatVector position, CnsExpression[] values, float redirectScale)
    {
        return new(values.Length > 0 ? position.X + Sample(0) : position.X,
            values.Length > 1 ? position.Y + Sample(1) : position.Y,
            values.Length > 2 ? position.Z + Sample(2) : position.Z);

        float Sample(int axis)
        {
            float half = values[axis](this).Single / 2 * redirectScale;
            return Random.SampleFloat(-half, half);
        }
    }

    private void SpawnExplod(StateController controller)
    {
        var definition = controller.Explod!;
        // Native redirect discovery scans either the leading redirect or the whole packet,
        // before checking the owner's Explod limit. Only allocation success evaluates operands.
        bool redirected = controller.Parameters.ContainsKey("redirectid");
        if (redirected) VisitScriptArgumentGroup(1);
        else VisitGroups();
        if (ResolveControllerTarget(controller.Parameters) is not { } owner ||
            owner.activeExplods.Count >= owner.explodLimit) return;
        if (redirected) VisitGroups();
        SpawnExplod(definition, owner);

        void VisitGroups()
        {
            foreach (int width in definition.ArgumentGroupWidths) VisitScriptArgumentGroup(width);
        }
    }

    private (int Group, int Number) ReadExplodRemap(CnsExpression[] values) =>
        (values[0](this).Integer, values.Length > 1 ? values[1](this).Integer : 0);

    private static CharacterPalFx NewExplodPalette()
    {
        var palette = new CharacterPalFx();
        palette.Replace(new CharacterPalFxDefinition { Color = 1, Multiply = new(256, 256, 256) });
        return palette;
    }

    private void SpawnExplod(ExplodDefinition definition, FighterStateMachine owner)
    {
        float redirectScale = LocalScale / owner.LocalScale;
        // Evaluate fields in the compiler's order, including RNG consumption when an action is invalid.
        // The selector precedes id and runs even if ownpal later evaluates false.
        var destination = definition.Arguments.TryGetValue("remappal", out var remap)
            ? ReadExplodRemap(remap) : (Group: -1, Number: 0);
        int id = Math.Max(0, Int("id", 0));
        int facing = Int("facing", 1) < 0 ? -1 : 1;
        int verticalFacing = Int("vfacing", 1) < 0 ? -1 : 1;
        var relative = Scale(Vector("pos", default), redirectScale);
        if (definition.Arguments.TryGetValue("random", out var ranges))
            relative = OffsetExplodPosition(relative, ranges, redirectScale);
        var velocity = Scale(Vector(definition.Arguments.ContainsKey("vel") ? "vel" : "velocity", default), redirectScale);
        var friction = Vector("friction", new(1, 1, 1));
        var acceleration = Scale(Vector("accel", default), redirectScale);
        var projection = (FighterSpriteProjection)Int("projection", (int)(owner.UsesMugen11StateRules
            ? FighterSpriteProjection.Perspective : FighterSpriteProjection.Orthographic));
        var scale = Vector("scale", new(1, 1, 1));
        int shaderTime = Int("shadertime", -1);
        CombatVector shaderParameters = default;
        foreach (var (index, parameter) in definition.ShaderParameters)
        {
            float value = parameter(this).Single;
            // The existing fragment only consumes p0–p2. Other operands still have script effects.
            shaderParameters = index switch
            {
                0 => shaderParameters with { X = value },
                1 => shaderParameters with { Y = value },
                2 => shaderParameters with { Z = value },
                _ => shaderParameters,
            };
        }
        int? bindId = ReadExplodBindingId(definition.Arguments, owner);
        int bindTime = Int("bindtime", 1);
        int removeTime = Int("removetime", -2);
        int superMoveTime = Int("supermovetime", Bool("supermove", false) ? -1 : 0);
        int pauseMoveTime = Int("pausemovetime", 0);
        int priority = Int("sprpriority", 0);
        bool hasOnTop = definition.Arguments.ContainsKey("ontop");
        bool onTop = Bool("ontop", false);
        int layer = hasOnTop ? (onTop ? 1 : 0) : owner.SpriteLayer;
        if (definition.Arguments.ContainsKey("layerno")) layer = Math.Clamp(Int("layerno", 0), -1, 1);
        if (onTop) priority = 0;
        int shadow = ReadShadow();
        int reflection = Int("reflection", -1);
        bool removeOnGetHit = Bool("removeongethit", false);
        bool removeOnChangeState = Bool("removeonchangestate", false);
        bool hideWithBars = Bool("hidewithbars", false);
        var transparency = ReadExplodTransparency(definition);
        // Common FightFX actions force ownpal after the script's ownpal expression is evaluated.
        bool ownPalette = Bool("ownpal", false) || definition.EffectLibrary.Length > 0;
        CharacterPalFx? localPalette = null;
        if (definition.PaletteFields.Length != 0)
        {
            // Spawn reads even discarded operands, unlike ModifyExplod.
            if (ownPalette) localPalette = NewExplodPalette();
            foreach (var read in definition.PaletteFields)
            {
                var edit = read(this);
                localPalette?.Amend(edit);
            }
            // commitExplod refreshes a newly created paused effect as well,
            // but does not advance its countdown until the first active tick.
            localPalette?.Refresh();
        }
        var window = definition.Arguments.TryGetValue("window", out var bounds) && bounds.Length == 4
            ? ReadExplodWindow(bounds, redirectScale) : default;
        int airSlot = Int("animplayerno", 0);
        int spriteSlot = Int("spriteplayerno", 0);
        int actionNumber = Int("anim", 0);
        int element = Int("animelem", 1), elapsed = Int("animelemtime", 0);
        bool freezeAnimation = Bool("animfreeze", false);
        float angle = Number("angle"), yaw = Number("yangle"), pitch = Number("xangle");
        float shear = Number("xshear"), focal = Number("focallength");
        if (ownPalette && definition.HasInterpolation) localPalette ??= NewExplodPalette();
        var interpolation = ReadExplodInterpolation(definition, removeTime, element, localPalette,
            new(default, scale with { Z = 1 }, new(angle, pitch, yaw), focal, shear,
                transparency?.SourceAlpha ?? -1, transparency?.DestinationAlpha ?? 0));
        bool ignoreHitPause = Bool("ignorehitpause", true);
        var source = owner.ExplodSource(airSlot, spriteSlot);
        var artwork = owner.ResolveExplodArt(actionNumber, definition.EffectLibrary, source, ownPalette);
        if (artwork is not { Action: { } action } art) return; // Bad slot or missing AIR: do not publish.

        // A character Explod starts with its owner's immutable map. A valid
        // spawn override forces all compatible slots; common FightFX have no map.
        bool copyPalette = ownPalette && art.Library.Length == 0;
        var palette = copyPalette ? owner.PaletteRemap : null;
        if (copyPalette && destination.Group >= 0 && destination.Number >= 0 && owner.program.PaletteArchive is { } archive)
            palette = archive.Value.RemapPalette(palette, (-1, 0), destination);
        var anchor = definition.Anchor == ExplodAnchor.Default
            ? stateOwner.program.Mugenversion11 ? ExplodAnchor.None : ExplodAnchor.Player : definition.Anchor;
        var effect = new ActiveExplod(owner.RootCharacter.nextExplod++, id, actionNumber,
            art.Library.Length > 0, action.CreateCursor(), default, relative, velocity, acceleration, friction,
            1, facing, verticalFacing, scale with { Z = 1 }, binding: null, bindTime, removeTime,
            ignoreHitPause, removeOnChangeState, layer, priority, sounds.Tick, onTop, pauseMoveTime, superMoveTime)
            {
                FreezeAnimation = freezeAnimation, LocalPalette = localPalette,
                ShadowColor = shadow, Reflection = reflection, Window = window,
                Projection = projection, XAngle = pitch, YAngle = yaw, XShear = shear, FocalLength = focal,
                RemoveOnGetHit = removeOnGetHit, HideWithBars = hideWithBars,
                OwnPalette = ownPalette,
                PaletteAtSpawn = palette,
                Angle = angle,
                Transparency = transparency,
                AnimationScale = art.Scale,
                Source = art.Source,
                ForeignSpriteSlot = art.ForeignSpriteSlot,
                EffectLibrary = NamedExplodLibrary(art.Library)
            };
        effect.SetAnimationPosition(element, elapsed);
        if (interpolation is not null) effect.StartInterpolation(interpolation);
        // Explod.setPos applies a P1/P2 anchor after the controller has read bindid.
        effect.Anchor = anchor;
        effect.Space = definition.Space;
        if (bindId is { } targetId) effect.SetBindingId(targetId);
        effect.Place(owner);
        effect.ConfigureShader(definition.Shader, shaderTime, shaderParameters);
        owner.activeExplods.Add(effect);

        int ReadShadow()
        {
            if (!definition.Arguments.TryGetValue("shadow", out var channels)) return 0;
            int red = channels[0](this).Integer;
            int green = channels.Length > 1 ? channels[1](this).Integer : 0;
            int blue = channels.Length > 2 ? channels[2](this).Integer : 0;
            return (red << 16) | ((green & 255) << 8) | (blue & 255);
        }

        float Number(string key) => definition.Arguments.TryGetValue(key, out var value) ? value[0](this).Single : 0;
        int Int(string key, int fallback) => definition.Arguments.TryGetValue(key, out var value) ? value[0](this).Integer : fallback;
        bool Bool(string key, bool fallback) => definition.Arguments.TryGetValue(key, out var value) ? value[0](this).Boolean : fallback;
        CombatVector Vector(string key, CombatVector fallback)
        {
            if (!definition.Arguments.TryGetValue(key, out var values)) return fallback;
            return new(values[0](this).Single, values.Length > 1 ? values[1](this).Single : fallback.Y,
                values.Length > 2 ? values[2](this).Single : fallback.Z);
        }
    }

    private FighterSpriteWindow ReadExplodWindow(CnsExpression[] bounds, float ratio) => new(
        bounds[0](this).Single * ratio, bounds[1](this).Single * ratio,
        bounds[2](this).Single * ratio, bounds[3](this).Single * ratio);

    private string AnimationLibrary(string prefix)
    {
        string library = program.ResolveFightEffectPrefix(prefix);
        return library == "s" ? "" : library;
    }

    private FightEffectVisuals? ExplodVisuals(string library) =>
        library == "f" ? fightVisuals : program.GetFightEffectPack(library)?.Visuals;

    private AirAction? ResolveExplodAction(int number, string library, FightEffectVisuals? visuals) =>
        number == -2 ? BlankExplod : library.Length == 0 ? program.Actions.Find(number) : visuals?.Actions.Find(number);

    private float ExplodAnimationScale(FightEffectVisuals? visuals) =>
        visuals is null ? 1 : visuals.Scale * program.LocalCoordRatio;

    private static string? NamedExplodLibrary(string library) => library is "" or "f" ? null : library;

    private readonly record struct ExplodSlots(int Air, int Sprite);
    private readonly record struct ExplodArt(AirAction? Action, ExplodSlots Source, int? ForeignSpriteSlot,
        float Scale, string Library);

    // char.go Explod.setAnim defaults both books to the recipient, independently.
    // Unlike shadows, an explicitly unavailable player aborts the change (not a fallback).
    private ExplodSlots ExplodSource(int airSlot, int spriteSlot) =>
        new(airSlot > 0 ? airSlot : PlayerNumber, spriteSlot > 0 ? spriteSlot : PlayerNumber);

    private ExplodArt? ResolveExplodArt(int number, string library, ExplodSlots source, bool ownPalette)
    {
        var air = ResolveAnimationSlot(source.Air);
        if (air.PlayerNumber != source.Air)
        {
            Warn($"Invalid Explod animPlayerNo: {source.Air}");
            return null;
        }
        var sprites = ResolveAnimationSlot(source.Sprite);
        if (sprites.PlayerNumber != source.Sprite)
        {
            Warn($"Invalid Explod spritePlayerNo: {source.Sprite}");
            return null;
        }
        // getAnim resolves F on the AIR donor. setAnim clears the script
        // owners using the original prefix, even if F selects a private SFF.
        var reported = library.Length > 0 ? default : source;
        string resolved = air.AnimationLibrary(library);
        var visuals = air.ExplodVisuals(resolved);
        var action = air.ResolveExplodAction(number, resolved, visuals);
        if (resolved.Length > 0)
            return new ExplodArt(action, reported, null, ExplodAnimationScale(visuals), resolved);

        int? foreign = sprites.PlayerNumber == PlayerNumber ? null : sprites.PlayerNumber;
        if (action is not null && foreign.HasValue && ownPalette) sprites.SelectBorrowedSpritePalette();
        return new ExplodArt(action, reported, foreign, sprites.HomeLocalScale / HomeLocalScale, resolved);
    }

    private int? ReadExplodBindingId(Dictionary<string, CnsExpression[]> fields, FighterStateMachine owner)
    {
        if (!fields.TryGetValue("bindid", out var expressions)) return null;
        int id = expressions[0](this).Integer;
        return id == -1 ? owner.ScriptId : id;
    }

    private AirDisplay? ReadExplodTransparency(ExplodDefinition definition)
    {
        if (definition.Blend is not { } blend) return null;
        var (source, destination) = definition.DefaultAlpha;
        if ((blend != AirBlend.Subtract || program.UsesIkemenVersion) &&
            definition.Arguments.TryGetValue("alpha", out var alpha))
        {
            source = Math.Clamp(alpha[0](this).Integer, 0, 255);
            if (alpha.Length > 1) destination = Math.Clamp(alpha[1](this).Integer, 0, 255);
        }
        return AirDisplay.Default with { Blend = blend, SourceAlpha = source, DestinationAlpha = destination };
    }

    private void ModifyExplods(ExplodDefinition definition, Dictionary<string, CnsExpression> parameters)
    {
        var widths = definition.ArgumentGroupWidths;
        bool redirected = parameters.ContainsKey("redirectid");
        if (redirected) VisitScriptArgumentGroup(1);
        else foreach (int width in widths) VisitScriptArgumentGroup(width);
        if (ResolveControllerTarget(parameters) is not { } owner) return;
        var fields = definition.Arguments;
        int next = redirected ? 1 : 0;
        int index = ReadSelector("index");
        (int Group, int Number)? destination = null;
        if (fields.TryGetValue("remappal", out var remap))
        {
            VisitScriptArgumentGroup(widths[next++]);
            destination = ReadExplodRemap(remap);
        }
        int id = ReadSelector("id");

        // Both owner selectors bypass native match discovery. If no payload
        // precedes them their expressions run even for an unmatched id.
        bool readArtFirst = next == definition.ArtSelectorGroup;
        int airSlot = readArtFirst ? ReadSelector("animplayerno") : -1;
        int spriteSlot = readArtFirst ? ReadSelector("spriteplayerno") : -1;

        // Native reaches the first payload before it discovers that no Explod matches.
        // Later payload is neither visited nor evaluated on a miss after explicit redirect.
        if (next == widths.Length) return;
        VisitScriptArgumentGroup(widths[next++]);
        var matches = owner.activeExplods.Where(effect => effect.MatchesScriptId(id));
        var effects = (index < 0 ? matches : matches.Skip(index).Take(1)).ToArray();
        if (effects.Length == 0) return;
        for (; next < widths.Length; next++) VisitScriptArgumentGroup(widths[next]);

        // ModifyExplod commits a selector only when a real payload discovers
        // matching instances. Unlike spawn, this changes only source (1,1).
        if (destination is { } target && owner.program.PaletteArchive is { } archive)
            foreach (var effect in effects)
                if (effect.OwnPalette)
                    effect.PaletteAtSpawn = archive.Value.RemapPalette(effect.PaletteAtSpawn, (1, 1), target);

        bool changeAnchor = definition.Anchor != ExplodAnchor.Default;
        bool legacy = !UsesIkemenStateRules;
        float redirectScale = LocalScale / owner.LocalScale;
        bool modifyPosition = !legacy || changeAnchor;
        foreach (var effect in effects)
        {
            if (changeAnchor && legacy) effect.ResetLegacyAnchor();
            if (changeAnchor) effect.Anchor = definition.Anchor;
            if (modifyPosition && definition.Space != ExplodSpace.Default) effect.Space = definition.Space;
        }
        if (modifyPosition)
        {
            if (fields.TryGetValue("facing", out var facingValue))
            {
                int direction = facingValue[0](this).Integer;
                foreach (var effect in effects) effect.ModifyFacing(direction, legacy);
            }
            if (fields.TryGetValue("vfacing", out var verticalValue))
            {
                int direction = verticalValue[0](this).Integer;
                foreach (var effect in effects) effect.ModifyVerticalFacing(direction, legacy);
            }
            ApplyCoordinates("pos", static (effect, axis, value) => effect.SetRelativeAxis(axis, value));
            if (fields.TryGetValue("random", out var ranges))
            {
                var translation = OffsetExplodPosition(default, ranges, redirectScale);
                foreach (var effect in effects) effect.Relative = Add(effect.Relative, translation);
            }
            ApplyCoordinates(fields.ContainsKey("vel") ? "vel" : "velocity",
                static (effect, axis, value) => effect.SetVelocityAxis(axis, value));
        }
        // Unlike velocity/acceleration, ModifyExplod.friction is not locked
        // behind legacy postype and does not scale with the redirect. All axes
        // are evaluated first, then the complete tuple replaces every match.
        if (fields.TryGetValue("friction", out var friction))
        {
            var factors = new CombatVector(friction[0](this).Single,
                friction.Length > 1 ? friction[1](this).Single : 0, friction.Length > 2 ? friction[2](this).Single : 0);
            foreach (var effect in effects) effect.SetFriction(factors);
        }
        if (modifyPosition)
            ApplyCoordinates("accel", static (effect, axis, value) => effect.SetAccelerationAxis(axis, value));
        if (fields.TryGetValue("projection", out var projection))
            foreach (var effect in effects) effect.Projection = (FighterSpriteProjection)projection[0](this).Integer;
        if (fields.TryGetValue("scale", out var scale))
        {
            float x = scale[0](this).Single;
            foreach (var effect in effects) effect.Scale = effect.Scale with { X = x };
            if (scale.Length > 1)
            {
                float y = scale[1](this).Single;
                foreach (var effect in effects) effect.Scale = effect.Scale with { Y = y };
            }
        }
        foreach (var (shaderIndex, expression) in definition.ShaderParameters)
        {
            float value = expression(this).Single;
            foreach (var effect in effects) effect.SetShaderParameter(shaderIndex, value);
        }
        if (ReadExplodBindingId(fields, owner) is { } targetId)
            foreach (var effect in effects) effect.SetBindingId(targetId);
        ApplyTimer("bindtime", static (effect, value) => effect.ModifyBindTime(value));
        ApplyTimer("removetime", static (effect, value) => effect.RemoveTime = value);
        ApplyFlag("supermove", static (effect, value) => effect.SuperMoveTime = value ? -1 : 0);
        ApplyTimer("supermovetime", static (effect, value) => effect.SuperMoveTime = value);
        ApplyTimer("pausemovetime", static (effect, value) => effect.PauseMoveTime = value);
        if (fields.TryGetValue("sprpriority", out var priorityValue))
        {
            int priority = priorityValue[0](this).Integer;
            foreach (var effect in effects) effect.Priority = priority;
        }
        ApplyFlag("ontop", static (effect, value) => effect.ModifyOnTop(value));
        if (fields.TryGetValue("layerno", out var layerValue))
        {
            int layer = Math.Sign(layerValue[0](this).Integer);
            foreach (var effect in effects) effect.Layer = layer;
        }
        if (fields.TryGetValue("shadow", out var shadow))
        {
            for (int i = 0; i < shadow.Length; i++)
            {
                int channel = shadow[i](this).Integer;
                foreach (var effect in effects) effect.SetShadowChannel(i, channel);
            }
        }
        if (fields.TryGetValue("reflection", out var reflection))
        {
            int value = reflection[0](this).Integer;
            foreach (var effect in effects) effect.Reflection = value;
        }
        ApplyFlag("removeongethit", static (effect, value) => effect.RemoveOnGetHit = value);
        ApplyFlag("removeonchangestate", static (effect, value) => effect.RemoveOnChangeState = value);
        ApplyFlag("hidewithbars", static (effect, value) => effect.HideWithBars = value);
        if (fields.ContainsKey("trans"))
        {
            var transparency = ReadExplodTransparency(definition);
            foreach (var effect in effects) effect.Transparency = transparency;
        }
        foreach (var read in definition.PaletteFields)
            foreach (var effect in effects)
                if (effect.OwnPalette)
                    (effect.LocalPalette ??= NewExplodPalette()).Amend(read(this));

        // Window expressions are inside the native per-instance callback.
        // Short packets neither evaluate operands nor erase an existing clip.
        if (fields.TryGetValue("window", out var bounds) && bounds.Length == 4)
            foreach (var effect in effects) effect.Window = ReadExplodWindow(bounds, redirectScale);
        if (!readArtFirst)
        {
            if (fields.TryGetValue("animplayerno", out var air)) airSlot = air[0](this).Integer;
            if (fields.TryGetValue("spriteplayerno", out var sprite)) spriteSlot = sprite[0](this).Integer;
        }
        if (!legacy && fields.TryGetValue("anim", out var actionValue))
        {
            int number = actionValue[0](this).Integer;
            var source = owner.ExplodSource(airSlot, spriteSlot);
            foreach (var effect in effects)
                effect.ReplaceAnimation(number, source,
                    owner.ResolveExplodArt(number, definition.EffectLibrary, source, effect.OwnPalette));
        }

        // Each packet evaluates once. Its updates on every selected instance are
        // already observable by ExplodVar in the following packet.
        if (fields.TryGetValue("animelem", out var elementValue))
        {
            int element = elementValue[0](this).Integer;
            foreach (var effect in effects) effect.SelectAnimationElement(element);
        }
        if (fields.TryGetValue("animelemtime", out var elapsedValue))
        {
            int elapsed = elapsedValue[0](this).Integer;
            foreach (var effect in effects) effect.SelectAnimationTime(elapsed);
        }
        ApplyFlag("animfreeze", static (effect, value) => effect.FreezeAnimation = value);
        ApplyNumber("angle", static (effect, value) => effect.Angle = value);
        ApplyNumber("yangle", static (effect, value) => effect.YAngle = value);
        ApplyNumber("xangle", static (effect, value) => effect.XAngle = value);
        ApplyNumber("xshear", static (effect, value) => effect.XShear = value);
        if (fields.TryGetValue("focallength", out var focal))
            foreach (var effect in effects) effect.FocalLength = focal[0](this).Single;
        ApplyFlag("ignorehitpause", static (effect, value) => effect.IgnoreHitPause = value);
        if (!legacy) ApplyFlag("interpolation", static (effect, value) => effect.ToggleInterpolation(value));
        if (changeAnchor)
            foreach (var effect in effects) effect.Place(owner);

        int ReadSelector(string key)
        {
            if (!fields.TryGetValue(key, out var field)) return -1;
            VisitScriptArgumentGroup(widths[next++]);
            return field[0](this).Integer;
        }

        void ApplyCoordinates(string field, Action<ActiveExplod, int, float> setAxis)
        {
            if (!fields.TryGetValue(field, out var values)) return;
            // The next expression can observe this write through ExplodVar.
            for (int axis = 0; axis < values.Length; axis++)
            {
                float value = values[axis](this).Single * redirectScale;
                foreach (var effect in effects) setAxis(effect, axis, value);
            }
        }

        void ApplyTimer(string field, Action<ActiveExplod, int> set)
        {
            if (!fields.TryGetValue(field, out var values)) return;
            int value = values[0](this).Integer;
            // ModifyExplod uses the recipient's state version, not the caller's.
            // Evaluate once, but calculate positive deadlines separately for each age.
            bool relative = owner.UsesIkemenStateRules && value > 0;
            foreach (var effect in effects)
                set(effect, relative ? unchecked(effect.Age + value) : value);
        }

        void ApplyNumber(string field, Action<ActiveExplod, float> set)
        {
            if (!fields.TryGetValue(field, out var values)) return;
            float value = values[0](this).Single;
            foreach (var effect in effects) set(effect, value);
        }

        void ApplyFlag(string field, Action<ActiveExplod, bool> set)
        {
            if (!fields.TryGetValue(field, out var values)) return;
            bool value = values[0](this).Boolean;
            foreach (var effect in effects) set(effect, value);
        }
    }

    private CombatVector ExplodAnchorPosition(FighterStateMachine target)
    {
        float ratio = target.effectStageScale / effectStageScale;
        var position = target.MatchPosition;
        return new(position.X * ratio + target.RuntimeOffset.X / HomeLocalScale,
            position.Y * ratio + target.RuntimeOffset.Y / HomeLocalScale,
            position.Z * ratio);
    }

    private void RemoveExplods(int id, int index)
    {
        if (index < 0)
        {
            activeExplods.RemoveAll(effect => effect.MatchesScriptId(id));
            return;
        }
        for (int i = 0; i < activeExplods.Count; i++)
        {
            if (!activeExplods[i].MatchesScriptId(id)) continue;
            if (index-- != 0) continue;
            activeExplods.RemoveAt(i);
            return;
        }
    }

    private void SetExplodBindTime(int id, int time)
    {
        foreach (var effect in activeExplods)
            if (effect.MatchesScriptId(id)) effect.BindTime = time;
    }

    // Consumed once. A retained effect without a live parent has no hitpause.
    private bool explodOwnerHitPaused;

    internal void SamplePausingExplods(float? fraction)
    {
        foreach (var effect in activeExplods) effect.SamplePendingPause(fraction);
    }

    internal void SamplePendingExplods(int presentedGameTime, float fraction)
    {
        if (activeExplods.Count == 0)
        {
            Explods = [];
            return;
        }
        var frames = new List<ExplodFrame>(activeExplods.Count);
        foreach (var effect in activeExplods)
        {
            // Deadlines are visible on the actor pass. A hit-dependent removal
            // must wait for collision, which has not happened on this pass.
            if (effect.Expired) continue;
            var at = effect.DrawPosition(this, effect.PendingPosition(this, fraction));
            frames.Add(CaptureExplod(effect, at, presentedGameTime, advance: false, barsHidden: false));
        }
        Explods = frames.AsReadOnly();
    }

    internal void AdvanceExplods(int presentedGameTime, bool barsHidden = false, float? firstFraction = null,
        float? lastPendingFraction = null)
    {
        bool ownerStopped = explodOwnerHitPaused && !DestroyRequested;
        explodOwnerHitPaused = false;
        if (activeExplods.Count == 0)
        {
            Explods = [];
            return;
        }
        bool struck = GetHitFrame && !InGuardState;
        // Explod.update checks numeric deadlines before this frame's draw, including age zero.
        // Keep the instance script-visible until here: ModifyExplod can still extend its lifetime.
        activeExplods.RemoveAll(effect => effect.Expired || struck && effect.RemoveOnGetHit);
        var frames = new List<ExplodFrame>(activeExplods.Count);
        foreach (var effect in activeExplods)
        {
            bool paused = effect.IsPaused(ScriptedPause) || !effect.IgnoreHitPause && ownerStopped;
            if (!paused)
            {
                effect.UpdateBindingPosition(this);
                effect.StepAnimation();
                effect.LocalPalette?.Step();
            }
            // update computes position before cueDraw samples the next interpolation pose.
            // On the collision pass, an active object reaches its endpoint.
            // A newly paused object holds the last non-terminal position instead.
            float? fraction = lastPendingFraction is null ? firstFraction : paused ? lastPendingFraction : null;
            var at = effect.DrawPosition(this, effect.SampleMotion(paused, fraction));
            effect.WasPaused = paused;
            frames.Add(CaptureExplod(effect, at, presentedGameTime, !paused, barsHidden));
            effect.HasPresented = true;
            if (!paused) effect.Advance();
        }
        Explods = frames.AsReadOnly();
    }

    private ExplodFrame CaptureExplod(ActiveExplod effect, CombatVector at, int presentedGameTime,
        bool advance, bool barsHidden)
    {
        var pose = effect.DrawTransform(advance && !(barsHidden && effect.HideWithBars));
        var palette = effect.OwnPalette ? effect.PaletteAtSpawn : PaletteRemap;
        if (effect.ForeignSpriteSlot is { } slot && palette is not { Indices.Count: > 0 })
            palette = ResolveAnimationSlot(slot).spriteArchivePalette ?? palette;
        return new(effect.Instance, playerSlot, effect.Id, effect.Action, effect.FightEffects,
            effect.Animation.Presented, at, effect.Facing, effect.VerticalFacing,
            new(pose.Scale.X * effect.AnimationScale, pose.Scale.Y * effect.AnimationScale, pose.Scale.Z), effectStageScale,
            effectScreenWidth, effect.Layer, effect.Priority, effect.Age, effect.SpawnTick, effect.OnTop)
            {
                InScreenSpace = effect.Screen, HideWithBars = effect.HideWithBars,
                InsertedOnTop = effect.InsertedOnTop,
                Shader = effect.SampleShader(presentedGameTime, advance),
                EffectLibrary = effect.EffectLibrary,
                ForeignSpriteSlot = effect.ForeignSpriteSlot,
                PaletteRemap = effect.FightEffects ? null : palette,
                PaletteEffect = effect.OwnPalette ? effect.LocalPalette?.Presented : PaletteEffect,
                Angle = pose.Angles.X, XAngle = pose.Angles.Y, YAngle = pose.Angles.Z,
                Projection = effect.Projection, FocalLength = pose.Focal,
                XShear = pose.Shear, Window = effect.Window,
                Reflects = effect.Reflection > 0 || effect.Reflection < 0 && effect.ShadowColor != 0,
                Transparency = effect.Transparency is { } display
                    ? display with { SourceAlpha = pose.SourceAlpha, DestinationAlpha = pose.DestinationAlpha } : null,
                ShadowColor = effect.ShadowColor,
                ShadowDestinationAlpha = effect.ShadowColor != 0
                    ? effect.Transparency is null ? effect.Animation.Presented.GetVisualPose().Display.DestinationAlpha
                        : pose.DestinationAlpha
                    : 0
            };
    }

    private static CombatVector Add(CombatVector a, CombatVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    private sealed partial class ActiveExplod(long instance, int id, int action, bool fightEffects, AirCursor animation,
        CombatVector position, CombatVector relative, CombatVector velocity, CombatVector acceleration,
        CombatVector friction, int movementFacing, int facing, int verticalFacing, CombatVector scale,
        FighterStateMachine? binding, int bindTime, int removeTime, bool ignoreHitPause, bool removeOnChangeState,
        int layer, int priority, long spawnTick, bool onTop, int pauseMoveTime, int superMoveTime)
    {
        public long Instance { get; } = instance;
        public int Id { get; } = id;
        private int anchorFacing = movementFacing;
        private int relativeFacing = facing * movementFacing;
        private CombatVector speed = velocity;
        private CombatVector accel = acceleration;
        private CombatVector positionBeforeMovement = position;
        private CombatVector anchorOffset;
        private int? explicitBindingId;
        private SpriteShaderKind? shader;
        private int shaderTime;
        private CombatVector shaderParameters;
        public int Action { get; private set; } = action;
        public ExplodSlots? Source { get; set; }
        public int? ForeignSpriteSlot { get; set; }
        public bool FightEffects { get; private set; } = fightEffects;
        public string? EffectLibrary { get; set; }
        public AirCursor Animation { get; private set; } = animation;
        public bool HasValidAnimation { get; private set; } = true;
        private int selectedElement = 1, selectedElapsed;
        public bool FreezeAnimation { get; set; }
        public CombatVector Position { get; set; } = position;
        public CombatVector Relative { get; set; } = relative;
        public int Facing => anchorFacing * relativeFacing;
        public int VerticalFacing { get; private set; } = verticalFacing;
        public CombatVector Scale { get; set; } = scale;
        public float AnimationScale { get; set; } = 1;
        public float Angle { get; set; }
        public float XAngle { get; set; }
        public float YAngle { get; set; }
        public float XShear { get; set; }
        public float FocalLength { get; set; }
        public FighterSpriteProjection Projection { get; set; }
        public FighterSpriteWindow Window { get; set; }
        public int Reflection { get; set; } = -1;
        public AirDisplay? Transparency { get; set; }
        public ExplodSpace Space { get; set; } = ExplodSpace.Stage;
        public ExplodAnchor Anchor { get; set; }
        public bool Screen => Space == ExplodSpace.Screen;
        private FighterStateMachine? Binding { get; set; } = binding;

        internal ActiveExplod Copy()
        {
            var copy = (ActiveExplod)MemberwiseClone();
            copy.Animation = Animation.Copy();
            copy.LocalPalette = LocalPalette?.Copy();
            return copy;
        }

        internal void Rebind(Func<FighterStateMachine, FighterStateMachine> copyCharacter)
        {
            if (Binding is { } character) Binding = copyCharacter(character);
        }
        public int BindTime { get; set; } = bindTime;
        public int RemoveTime { get; set; } = removeTime;
        public int PauseMoveTime { get; set; } = pauseMoveTime;
        public int SuperMoveTime { get; set; } = superMoveTime;
        public bool IgnoreHitPause { get; set; } = ignoreHitPause;
        public bool RemoveOnChangeState { get; set; } = removeOnChangeState;
        public bool RemoveOnGetHit { get; set; }
        public bool HideWithBars { get; set; }
        public int Layer { get; set; } = layer;
        public int Priority { get; set; } = priority;
        public long SpawnTick { get; } = spawnTick;
        public bool InsertedOnTop { get; } = onTop;
        public bool OnTop { get; private set; } = onTop;
        public int ShadowColor { get; set; }
        public bool OwnPalette { get; init; }
        public SpritePaletteMap? PaletteAtSpawn { get; set; }
        public CharacterPalFx? LocalPalette { get; set; }
        public bool TrackCharacterDrawOrigin { get; set; }
        public bool HasPresented { get; set; }
        public bool WasPaused { get; set; }
        public bool Expired => !HasValidAnimation || RemoveTime >= 0 && Age >= RemoveTime ||
            HasPresented && RemoveTime < -1 && Animation.State.LoopEnd;
        public int Age { get; private set; }

        public bool IsPaused(MatchPause? pause)
        {
            if (pause?.IsActive != true) return false;
            int allowance = pause.Super.IsActive ? SuperMoveTime : PauseMoveTime;
            return allowance < -2 || allowance >= 0 && Age >= allowance;
        }

        public bool MatchesScriptId(int id) => Id >= 0 && (id < 0 || Id == id);

        public CnsValue ReadVariable(string field, string axis, int ownerSlot) => field switch
        {
            "anim" => new(Action),
            "animplayerno" => new(Source?.Air ?? (FightEffects ? 0 : ownerSlot)),
            "spriteplayerno" => new(Source?.Sprite ?? (FightEffects ? 0 : ownerSlot)),
            "animelem" => new(Animation.State.ElementIndex + 1),
            "animelemtime" => new(Animation.State.ElementTime),
            "animtime" => new(Animation.State.AnimTime),
            "angle" => CnsValue.Float(axis switch { "x" => ScriptAngles.Y, "y" => ScriptAngles.Z, _ => ScriptAngles.X }),
            "xshear" => CnsValue.Float(XShear),
            "time" => new(Age),
            "id" => new(Id),
            "bindid" => new(explicitBindingId ?? Binding?.ScriptId ?? -2),
            "bindtime" => new(BindTime),
            "facing" => new(Facing),
            "ignorehitpause" => CnsValue.Bool(IgnoreHitPause),
            "layerno" => new(Layer),
            "sprpriority" => new(Priority),
            "pausemovetime" => new(PauseMoveTime),
            "removetime" => new(RemoveTime),
            "pos" => Component(Add(Add(Add(positionBeforeMovement, anchorOffset), Relative), sampled.Offset), axis),
            "vel" => Component(speed, axis),
            "accel" => Component(accel, axis),
            "friction" => Component(friction, axis),
            "scale" => Component(ScriptScale, axis),
            _ => throw new InvalidOperationException($"Unknown ExplodVar field '{field}'.")
        };

        // The script sees the authored offset. Stage edge zoom and the viewport origin
        // are applied only when generating the draw position (Explod.update).
        public CombatVector DrawPosition(FighterStateMachine owner, CombatVector sampledPosition)
        {
            var origin = Add(sampledPosition, anchorOffset);
            var offset = Relative;
            if (Screen)
                origin = origin with { X = origin.X + owner.effectScreenWidth / 2 };
            else if (Anchor is ExplodAnchor.Left or ExplodAnchor.Right)
                offset = offset with { X = (offset.X + (Anchor == ExplodAnchor.Right ? owner.gameWidth : 0)) / owner.CameraZoom };
            return Add(Add(origin, offset), sampled.Offset);
        }

        private static CnsValue Component(CombatVector vector, string axis) => CnsValue.Float(axis switch
        {
            "x" => vector.X, "y" => vector.Y, "z" => vector.Z,
            _ => throw new InvalidOperationException($"Unknown ExplodVar axis '{axis}'.")
        });

        // The MUGEN compatibility check uses each existing effect's actual
        // facing before the final postype placement, not the caller's facing.
        public void ModifyFacing(int value, bool legacy)
        {
            if (!legacy || Facing >= 0) relativeFacing = value;
        }

        public void ModifyVerticalFacing(int value, bool legacy)
        {
            if (!legacy || VerticalFacing >= 0) VerticalFacing = value;
        }

        public void SetFriction(CombatVector factors) => friction = factors;

        public void ModifyOnTop(bool value)
        {
            if (value)
            {
                Layer = 1;
                Priority = 0;
            }
            else if (OnTop) Layer = 0;
            OnTop = value;
        }

        public void SetShadowChannel(int axis, int value) => ShadowColor = axis switch
        {
            0 => (ShadowColor & 0xffff) | (value << 16),
            1 => (ShadowColor & ~0xff00) | ((value & 255) << 8),
            _ => (ShadowColor & ~0xff) | (value & 255),
        };

        public void ResetLegacyAnchor()
        {
            Position = Relative = speed = accel = positionBeforeMovement = default;
            Binding = null;
            explicitBindingId = null;
            Space = ExplodSpace.Default;
            anchorOffset = default;
            if (BindTime == 0) BindTime = 1;
            if (Facing >= 0) relativeFacing = 1;
            if (VerticalFacing >= 0) VerticalFacing = 1;
        }

        // setPos runs after bindid and motion parameters, both on creation and on
        // an explicit change of postype. Edge offsets do not erase accumulated motion.
        public void Place(FighterStateMachine owner)
        {
            bool edge = Anchor is ExplodAnchor.Front or ExplodAnchor.Back or ExplodAnchor.Left or ExplodAnchor.Right;
            if (Space == ExplodSpace.Default) Space = edge ? ExplodSpace.Screen : ExplodSpace.Stage;

            if (Anchor is ExplodAnchor.Player or ExplodAnchor.Opponent)
            {
                var fighter = Anchor == ExplodAnchor.Player ? owner : owner.ActiveOpponent;
                if (fighter is null) return;
                Binding = fighter;
                explicitBindingId = null;
                TrackCharacterDrawOrigin = false;
                anchorFacing = fighter.Facing;
                Relative = Relative with { X = Relative.X * anchorFacing };
                var origin = owner.ExplodAnchorPosition(fighter);
                if (Screen) anchorOffset = new(origin.X, owner.effectGround + origin.Y, 0);
                else Position = positionBeforeMovement = origin;
                return;
            }

            if (Anchor is ExplodAnchor.Front or ExplodAnchor.Back)
            {
                bool right = Anchor == ExplodAnchor.Front ? owner.Facing > 0 : owner.Facing < 0;
                if (Anchor == ExplodAnchor.Back)
                {
                    anchorFacing = owner.Facing;
                    if (right) Relative = Relative with { X = -Relative.X };
                }
                Anchor = right ? ExplodAnchor.Right : ExplodAnchor.Left;
            }
            if (edge)
                anchorOffset = anchorOffset with { X = Screen
                    ? (Anchor == ExplodAnchor.Right ? 0.5f : -0.5f) * owner.effectScreenWidth : owner.CameraLeftX };
            else if (Screen && Anchor == ExplodAnchor.None)
                anchorOffset = anchorOffset with { X = -owner.effectScreenWidth / 2 };
        }

        public void SetRelativeAxis(int axis, float value) => Relative = WithAxis(Relative, axis, value);

        public void SetVelocityAxis(int axis, float value) => speed = WithAxis(speed, axis, value);

        public void SetAccelerationAxis(int axis, float value) => accel = WithAxis(accel, axis, value);

        private static CombatVector WithAxis(CombatVector vector, int axis, float value) => axis switch
        {
            0 => vector with { X = value },
            1 => vector with { Y = value },
            _ => vector with { Z = value },
        };

        // Both endpoints are value types: a mid-pass fork keeps its own pending span.
        private readonly record struct Motion(CombatVector Previous, CombatVector Next)
        {
            public CombatVector At(float fraction)
            {
                // char.go Explod.update: preserve the order of float32 operations.
                float Axis(float a, float b) => b - (b - a) * (1 - fraction);
                return new(Axis(Previous.X, Next.X), Axis(Previous.Y, Next.Y), Axis(Previous.Z, Next.Z));
            }
        }

        private Motion? pendingPause;

        public CombatVector PendingPosition(FighterStateMachine owner, float fraction)
        {
            // The pause flag changes only on the collision pass (Explod.update).
            if (WasPaused) return positionBeforeMovement;
            if (BindTime != 0) return BindingPosition(owner);
            return new Motion(positionBeforeMovement, Position).At(fraction);
        }

        public CombatVector SampleMotion(bool paused, float? firstFraction)
        {
            pendingPause = null;
            if (firstFraction is { } fraction && HasPresented && BindTime == 0 && Position != positionBeforeMovement)
            {
                var motion = new Motion(positionBeforeMovement, Position);
                var at = motion.At(fraction);
                // Normal movement is a draw sample only. On entry to pause the
                // last real non-terminal sample also becomes the script position.
                if (paused)
                {
                    pendingPause = motion;
                    Position = positionBeforeMovement = at;
                }
                return at;
            }
            if (paused) DiscardPredictedPosition();
            return Position;
        }

        public void SamplePendingPause(float? fraction)
        {
            if (pendingPause is not { } motion) return;
            if (fraction is { } progress)
                Position = positionBeforeMovement = motion.At(progress);
            else
                pendingPause = null; // Tail freezes the last sample; do not resample at one.
        }

        // Advance predicts the next tick, but a paused Explod keeps its last
        // sampled position. Drop that prediction before drawing and on resume;
        // do not rewind the velocity already advanced by the previous tick.
        public void DiscardPredictedPosition() => Position = positionBeforeMovement;

        public void ModifyBindTime(int time)
        {
            BindTime = time;
            DiscardPredictedPosition();
        }

        public void SetBindingId(int id)
        {
            if (Screen && Anchor is (ExplodAnchor.Player or ExplodAnchor.Opponent)) return;
            Binding = null;
            explicitBindingId = id;
        }

        public void UpdateBindingPosition(FighterStateMachine owner) => Position = BindingPosition(owner);

        private CombatVector BindingPosition(FighterStateMachine owner)
        {
            if (BindTime == 0 || (Screen && owner.RootCharacter.program.Mugenversion11 &&
                Anchor is not (ExplodAnchor.Player or ExplodAnchor.Opponent))) return Position;
            if (explicitBindingId is { } id)
            {
                // An unresolved ID keeps the last position and leaves the binding timer running.
                return owner.PlayerById(id) is { } target ? Follow(target) : positionBeforeMovement;
            }
            if (Binding is { } bound)
            {
                // A retired instance is no longer a valid binding target, even if a new P2 is nearby.
                return !bound.DestroyRequested && !bound.ExecutionDisabled ? Follow(bound) : positionBeforeMovement;
            }
            return Position;

            CombatVector Follow(FighterStateMachine target) =>
                TrackCharacterDrawOrigin ? target.ExplodDrawOrigin() : owner.ExplodAnchorPosition(target);
        }

        public void ReplaceAnimation(int number, ExplodSlots requested, ExplodArt? replacement)
        {
            Action = number;
            Source = requested;
            // ModifyExplod writes the requested fields before setAnim validates
            // slots. A bad slot keeps the previous drawable, reset to element 1;
            // a valid slot with a missing action instead invalidates the effect.
            if (replacement is { } art)
            {
                Source = art.Source;
                ForeignSpriteSlot = art.ForeignSpriteSlot;
                FightEffects = art.Library.Length > 0;
                EffectLibrary = NamedExplodLibrary(art.Library);
                AnimationScale = art.Scale;
                HasValidAnimation = art.Action is not null;
                if (art.Action is { } next) Animation = next.CreateCursor();
            }
            SetAnimationPosition(1, 0);
        }

        public void SetAnimationPosition(int element, int elapsed)
        {
            selectedElement = element;
            selectedElapsed = elapsed;
            if (HasValidAnimation) Animation.SetExplodElement(ref selectedElement, ref selectedElapsed);
        }

        public void SelectAnimationElement(int element)
        {
            // modifyExplod calls Action before seeking; the loop boundary can
            // affect UpdateSprite. A bare animelem also clears the previous time.
            if (HasValidAnimation) Animation.Advance();
            SetAnimationPosition(element, 0);
        }

        public void SelectAnimationTime(int elapsed) => SetAnimationPosition(selectedElement, elapsed);

        public void StepAnimation()
        {
            // Unlike a pause, animfreeze still allows movement, shader time,
            // binding and the Explod's own lifetime to advance.
            if (FreezeAnimation || InterpolatingElements) SetAnimationPosition(selectedElement, selectedElapsed);
            else Animation.Advance();
        }

        public void ConfigureShader(SpriteShaderKind? kind, int duration, CombatVector parameters)
        {
            if (kind is null || duration == 0) return;
            shader = kind;
            shaderTime = duration;
            shaderParameters = parameters;
        }

        public void SetShaderParameter(int index, float value)
        {
            shaderParameters = index switch
            {
                0 => shaderParameters with { X = value },
                1 => shaderParameters with { Y = value },
                2 => shaderParameters with { Z = value },
                _ => shaderParameters
            };
        }

        public SpriteShaderFrame? SampleShader(int gameTime, bool advance)
        {
            // Ikemen updates shader lifetime before the Explod queues its draw.
            if (shader is not null && advance && shaderTime > 0 && --shaderTime == 0) shader = null;
            return shader is { } kind ? new(kind, shaderParameters, gameTime / 60f) : null;
        }

        public void Advance()
        {
            Age++;
            if (BindTime > 0) BindTime--;
            positionBeforeMovement = Position;
            Position = Add(Position, new(speed.X * anchorFacing, speed.Y, speed.Z));
            speed = new(Decelerate(speed.X, friction.X, accel.X),
                Decelerate(speed.Y, friction.Y, accel.Y), Decelerate(speed.Z, friction.Z, accel.Z));
        }

        private static float Decelerate(float speed, float friction, float acceleration)
        {
            float next = speed * friction + acceleration;
            return Math.Abs(next) < .1f && Math.Abs(friction) < 1 ? 0 : next;
        }
    }
}
