using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Godot;

public sealed record ImportedSpriteAction(string Name, AirAction Action, SpriteFrames Frames,
    IReadOnlyList<int> PaletteSlots)
{
    internal string? SpriteArchive { get; init; }
    internal IReadOnlySet<int>? MissingSpriteElements { get; init; }
}

internal readonly record struct GodotFighterCastSprite(Texture2D Texture, Vector2 Offset,
    AirFrameSample Sample, FighterCastArt? Replacement);

/// <summary>Imports a character action on the Godot main thread for preview or battle.</summary>
public sealed class SpriteActionImporter
{
    private const string TrueColor = "source_is_true_color";
    private readonly record struct TextureKey(IndexedSpriteArchive Archive, ReadOnlyMemory<byte> Pixels,
        int Width, int Height, int Palette);

    // A match can reach many actions that reuse the same images, including SFF links.
    private readonly Dictionary<TextureKey, ImageTexture> fightTextures = new();

    public Action<ulong, int>? FightTextureAllocated { get; set; }
    public int FightTextureCount => fightTextures.Count;

    public void DisposeFightTextures()
    {
        foreach (var texture in fightTextures.Values) texture.Dispose();
        fightTextures.Clear();
    }

    public ImportedSpriteAction? Current { get; private set; }

    public ImportedSpriteAction Reload(string root, string definition, string? config, int actionNumber, int paletteSlot)
        => Reload(root, definition, config, actionNumber, paletteSlot, null, null);

    public ImportedSpriteAction Reload(string root, string definition, string? config, int actionNumber, int paletteSlot,
        string? fightDefinition, string? motifDefinition)
        => Reload(root, definition, config, actionNumber, paletteSlot, fightDefinition, motifDefinition, null);

    public ImportedSpriteAction Reload(string root, string definition, string? config, int actionNumber, int paletteSlot,
        string? fightDefinition, string? motifDefinition, string? animationDefinition)
        => Reload(root, definition, config, actionNumber, paletteSlot, fightDefinition, motifDefinition, animationDefinition, null);

    public ImportedSpriteAction Reload(string root, string definition, string? config, int actionNumber, int paletteSlot,
        string? fightDefinition, string? motifDefinition, string? animationDefinition, SpritePaletteMap? remap)
        => Reload(root, definition, config, actionNumber, paletteSlot, fightDefinition, motifDefinition,
            animationDefinition, remap, allowMissingSprites: false);

    public ImportedSpriteAction ReloadForFight(string root, string definition, string? config, int actionNumber, int paletteSlot,
        string? fightDefinition, string? motifDefinition, string? animationDefinition, SpritePaletteMap? remap)
        => Reload(root, definition, config, actionNumber, paletteSlot, fightDefinition, motifDefinition,
            animationDefinition, remap, allowMissingSprites: true);

    /// <summary>Builds a Godot action from match data, with AIR supplied by the animation's owner.</summary>
    public ImportedSpriteAction ImportForFight(MatchFighterArt fighter, MatchFighterArt animationOwner,
        int actionNumber, int paletteSlot, SpritePaletteMap? remap)
    {
        var archive = fighter.Sprites ?? throw new InvalidDataException($"{fighter.DefinitionPath}: no SFF reference");
        return Import(fighter.Name, archive, animationOwner.DefinitionPath, animationOwner.LocalCoordinate,
            animationOwner.Actions, actionNumber, paletteSlot, remap, fightTextures, allowMissingSprites: true);
    }

    public void PresentForFight(Sprite2D target, FighterFrame fighter, Func<int, MatchFighterArt> artForSlot,
        Func<int, int> paletteForSlot, GodotFightSpriteWarnings warnings, float drawCameraScale = 1,
        FightEffectVisuals? fightFx = null)
    {
        if (fighter.FightFxArt)
        {
            PresentFighterElement(target, fightFx?.Sprites, fighter, 0, null, warnings, drawCameraScale);
            return;
        }
        int slot = fighter.ForeignSpriteSlot ?? fighter.Slot;
        PresentForFight(target, artForSlot(slot), fighter, paletteForSlot(slot), warnings, drawCameraScale);
    }

    /// <summary>Draws the element chosen by the combat clock, using the resolved sprite owner's SFF and palette context.</summary>
    public void PresentForFight(Sprite2D target, MatchFighterArt art, FighterFrame fighter, int paletteSlot,
        GodotFightSpriteWarnings warnings, float drawCameraScale = 1)
        => PresentFighterElement(target, art.Sprites, fighter, paletteSlot, fighter.PaletteRemap, warnings, drawCameraScale);

    private void PresentFighterElement(Sprite2D target, IndexedSpriteArchive? archive, FighterFrame fighter,
        int paletteSlot, SpritePaletteMap? remap, GodotFightSpriteWarnings warnings, float drawCameraScale)
    {
        if (archive is null || fighter.Presented?.GetSpriteElement() is not { } element)
        {
            GodotFighterSpriteProjection.Clear(target);
            target.Texture = null;
            return;
        }
        var origin = fighter.SpriteOrigin;
        float scale = (fighter.SpriteStageScale ?? fighter.StageScale) * (fighter.DepthProjection?.Scale ?? 1);
        // The snapshot already contains the AIR element, including a foreign or paused animation.
        PresentFightSprite(target, archive, element, paletteSlot, remap, new(origin.X, origin.Y),
            fighter.Facing, scale, fighter.DrawScale, fighter.DrawAngles, fighter.SpriteAirOffsetScale, fighter.SpriteTransform, drawCameraScale, warnings);
    }

    public void PresentAfterImage(Sprite2D target, int fighterSlot, AfterImageFrame pose,
        Func<int, MatchFighterArt> artForSlot, Func<int, int> paletteForSlot, float drawCameraScale = 1,
        FightEffectVisuals? fightFx = null)
    {
        if (pose.FightFxArt)
        {
            if (fightFx is { } fx)
            {
                var action = ReadAction(fx.Actions, fx.Sprites.Source, pose.Action);
                PresentAfterImageElement(target, fx.Sprites, action.Elements[pose.Element], pose, 0, null, drawCameraScale);
            }
            else
            {
                GodotFighterSpriteProjection.Clear(target);
                target.Texture = null;
            }
            return;
        }
        int spriteSlot = pose.ForeignSpriteSlot ?? fighterSlot;
        PresentAfterImage(target, artForSlot(spriteSlot), artForSlot(pose.AnimationSlot), pose, paletteForSlot(spriteSlot), drawCameraScale);
    }

    /// <summary>Draws the recorded AIR element of an afterimage from the same texture cache as the fighter.</summary>
    public void PresentAfterImage(Sprite2D target, MatchFighterArt art, MatchFighterArt animationOwner,
        AfterImageFrame pose, int paletteSlot, float drawCameraScale = 1)
    {
        var action = ReadAction(animationOwner.Actions, animationOwner.DefinitionPath, pose.Action);
        var archive = art.Sprites ?? throw new InvalidDataException($"{art.DefinitionPath}: no SFF reference");
        PresentAfterImageElement(target, archive, action.Elements[pose.Element], pose, paletteSlot, pose.PaletteRemap, drawCameraScale);
    }

    private void PresentAfterImageElement(Sprite2D target, IndexedSpriteArchive archive, AirElement element,
        AfterImageFrame pose, int paletteSlot, SpritePaletteMap? remap, float drawCameraScale)
    {
        if (pose.SpriteRemap is { } sprite) element = element with { Group = sprite.Group, Number = sprite.Number };
        PresentFightSprite(target, archive, element, paletteSlot, remap,
            new(pose.Position.X, pose.Position.Y), pose.Facing, pose.SpriteStageScale, pose.DrawScale, pose.DrawAngles,
            pose.SpriteAirOffsetScale, pose.SpriteTransform, drawCameraScale);
    }

    private void PresentFightSprite(Sprite2D target, IndexedSpriteArchive archive, AirElement element, int paletteSlot,
        SpritePaletteMap? remap, Vector2 foot, int facing, float scale, FighterDrawScale? drawScale,
        FighterDrawAngles? drawAngles, FighterDrawScale? airOffsetScale, FighterSpriteTransform? spriteTransform,
        float drawCameraScale, GodotFightSpriteWarnings? warnings = null)
    {
        // Only the current element needs a texture. Later parts of the action may never be displayed.
        var sprite = FindSprite(archive, element);
        if (sprite is null) warnings?.Report(archive.Source, element);
        var texture = TextureFor(archive, sprite, paletteSlot, remap, fightTextures, FightTextureAllocated);
        float scaleX = scale * (drawScale?.X ?? 1), scaleY = scale * (drawScale?.Y ?? 1);
        PresentSprite(target, texture, new(sprite?.AxisX ?? 0, sprite?.AxisY ?? 0),
            new(element.OffsetX * (airOffsetScale?.X ?? 1), element.OffsetY * (airOffsetScale?.Y ?? 1)), foot,
            new((element.FlipX ? -1 : 1) * facing * scaleX, (element.FlipY ? -1 : 1) * scaleY), drawAngles, spriteTransform, scaleY, drawCameraScale);
    }

    private ImportedSpriteAction Reload(string root, string definition, string? config, int actionNumber, int paletteSlot,
        string? fightDefinition, string? motifDefinition, string? animationDefinition, SpritePaletteMap? remap, bool allowMissingSprites)
    {
        var package = new CharacterPackageImporter(root, definition, config, motifDefinition, fightDefinition).Reload();
        var archive = IndexedSpriteArchive.LoadCharacter(root, package);
        var animationPackage = animationDefinition is null || animationDefinition == definition ? package
            : new CharacterPackageImporter(root, animationDefinition, config, motifDefinition, fightDefinition).Reload();
        var actions = AirActionTable.Load(root, animationPackage);
        return Import(package.Name, archive, animationPackage.Definition, animationPackage.LocalCoordinate,
            actions, actionNumber, paletteSlot, remap, new(), allowMissingSprites);
    }

    private ImportedSpriteAction Import(string name, IndexedSpriteArchive archive, string animationDefinition,
        IReadOnlyList<int> localCoordinate, AirActionTable actions, int actionNumber, int paletteSlot,
        SpritePaletteMap? remap, Dictionary<TextureKey, ImageTexture> textures, bool allowMissingSprites)
    {
        var action = ReadAction(actions, animationDefinition, actionNumber);
        var frames = new SpriteFrames();
        frames.SetAnimationSpeed("default", 60);
        frames.SetMeta("localcoord", new Vector2I(localCoordinate[0], localCoordinate[1]));
        frames.SetMeta("action", actionNumber);
        frames.SetMeta("palette_slot", paletteSlot);
        frames.SetMeta("loop_start", action.LoopStart);
        HashSet<int>? missing = null;
        for (int index = 0; index < action.Elements.Count; index++)
        {
            var element = action.Elements[index];
            var sprite = FindSprite(archive, element);
            if (sprite is null && !element.IsBlankSprite)
            {
                if (!allowMissingSprites)
                    throw new InvalidDataException($"{element.Source}:{element.SourceLine}: action {actionNumber} references missing sprite {element.Group},{element.Number} in {archive.Source}");
                (missing ??= new()).Add(index);
            }
            var texture = TextureFor(archive, sprite, paletteSlot, remap, textures,
                ReferenceEquals(textures, fightTextures) ? FightTextureAllocated : null);
            frames.SetMeta($"element_{index}", new int[] { element.Group, element.Number, sprite?.AxisX ?? 0, sprite?.AxisY ?? 0, element.OffsetX,
                element.OffsetY, element.FlipX ? -1 : 1, element.FlipY ? -1 : 1, element.Duration });
            frames.AddFrame("default", texture, Math.Max(1, element.Duration));
        }
        var imported = new ImportedSpriteAction(name, action, frames, archive.SelectablePalettes.ToArray())
        {
            SpriteArchive = archive.Source,
            MissingSpriteElements = missing,
        };
        Current = imported;
        return imported;
    }

    private static AirAction ReadAction(AirActionTable actions, string definition, int number)
    {
        try { return actions[number]; }
        catch (KeyNotFoundException)
        {
            throw new InvalidDataException($"{definition}: missing AIR action {number}");
        }
    }

    // Reuse the match texture cache, without changing the body Sprite2D or its animation.
    // An explicit blank or unavailable cast image is not a request to draw the body.
    internal GodotFighterCastSprite? ResolveCast(FighterFrame fighter, Sprite2D body, FighterCastArt? art)
    {
        if (!body.Visible) return null;
        if (art is null)
            return body.Texture is { } texture && fighter.Presented is { Element: not null } sample
                ? new(texture, body.Offset, sample, null) : null;
        var archive = art.EffectArt?.Sprites ?? art.CharacterArt?.Sprites;
        if (archive is null || art.Presented is not { } pose || pose.GetSpriteElement() is not { } element ||
            FindSprite(archive, element) is not { } sprite || art.AnimationScale == 0 ||
            element.Display.Scale.X == 0 || element.Display.Scale.Y == 0) return null;
        var image = TextureFor(archive, sprite, art.PaletteSlot, art.PaletteRemap, fightTextures, FightTextureAllocated);
        return image is null ? null : new(image, new(-sprite.AxisX, -sprite.AxisY), pose, art);
    }

    private static IndexedSprite? FindSprite(IndexedSpriteArchive archive, AirElement element) =>
        element.IsBlankSprite ? null : archive.Find(unchecked((ushort)element.Group), unchecked((ushort)element.Number));

    private static ImageTexture? TextureFor(IndexedSpriteArchive archive, IndexedSprite? sprite, int paletteSlot,
        SpritePaletteMap? remap, Dictionary<TextureKey, ImageTexture> textures, Action<ulong, int>? onCreated = null)
    {
        if (sprite is null || sprite.PixelData.IsEmpty) return null;
        var key = new TextureKey(archive, sprite.PixelData, sprite.Width, sprite.Height,
            archive.PaletteFor(sprite, paletteSlot, remap));
        if (textures.TryGetValue(key, out var texture)) return texture;
        using var image = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8,
            archive.Rgba(sprite, paletteSlot, remap));
        texture = ImageTexture.CreateFromImage(image);
        if (sprite.IsTrueColor) texture.SetMeta(TrueColor, true);
        textures.Add(key, texture);
        onCreated?.Invoke(texture.GetInstanceId(), textures.Count);
        return texture;
    }

    internal static bool IsTrueColor(Texture2D texture) => texture.GetMeta(TrueColor, false).AsBool();

    // Animation.drawSub1/Draw: AIR stores the offset negated for an explicitly
    // flipped element. The flip is applied to that stored offset and the SFF axis.
    public static void Present(Sprite2D target, SpriteFrames frames, int elementIndex,
        Vector2 foot, int facing = 1, float pixelsPerLocalUnit = 1f)
    {
        var layout = frames.GetMeta($"element_{elementIndex}").AsInt32Array();
        PresentSprite(target, frames.GetFrameTexture("default", elementIndex), new(layout[2], layout[3]),
            new(layout[4], layout[5]), foot, new(layout[6] * facing * pixelsPerLocalUnit, layout[7] * pixelsPerLocalUnit));
    }

    private static void PresentSprite(Sprite2D target, Texture2D? texture, Vector2 axis, Vector2 offset, Vector2 foot,
        Vector2 scale, FighterDrawAngles? drawAngles = null, FighterSpriteTransform? spriteTransform = null, float unflippedScaleY = 1, float drawCameraScale = 1)
    {
        GodotFighterSpriteProjection.Clear(target);
        target.Texture = texture;
        target.Centered = false;
        target.Offset = -axis;
        target.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        var pivot = foot + scale * offset;
        // DrawList.draw and Animation.Draw apply the camera scale to the shear and its
        // axis correction before the quad is drawn under that same camera.
        float xShear = (spriteTransform?.XShear ?? 0) * drawCameraScale;
        if (drawAngles is not { } angles)
        {
            // renderSpriteQuad moves the bottom edge relative to the top edge.
            var vertical = new Vector2(-xShear * scale.Y, scale.Y);
            if (xShear != 0)
                pivot.X += (xShear * unflippedScaleY + vertical.X) * axis.Y;
            target.Transform = new Transform2D(new Vector2(scale.X, 0), vertical, pivot);
            return;
        }

        // The Go renderer rotates Z, then Y, then X. Its world Y points up, while Godot's points down.
        var rotation = new Basis(Vector3.Right, Mathf.DegToRad(angles.X)) *
            new Basis(Vector3.Up, Mathf.DegToRad(angles.Y)) * new Basis(Vector3.Back, Mathf.DegToRad(-angles.Z));
        // The rotated quad applies shear in screen axes after rotation.
        var horizontal = new Vector2(rotation.X.X, rotation.X.Y) * scale.X;
        var rotatedVertical = new Vector2(rotation.Y.X, rotation.Y.Y) * scale.Y;
        if (xShear != 0 && texture is not null)
        {
            horizontal.X += xShear * horizontal.Y;
            rotatedVertical.X += xShear * rotatedVertical.Y;
            pivot.X += xShear * (axis.Y * unflippedScaleY - scale.Y * texture.GetHeight());
        }
        target.Transform = new(horizontal, rotatedVertical, pivot);
        if (spriteTransform is { Projection: not FighterSpriteProjection.Orthographic } settings)
        {
            var center = foot + new Vector2(xShear * axis.Y * unflippedScaleY, 0);
            GodotFighterSpriteProjection.Set(target, settings, center, rotation, scale, axis);
        }
    }
}
