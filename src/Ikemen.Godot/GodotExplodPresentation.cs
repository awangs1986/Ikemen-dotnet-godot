using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;
using BlendMode = Godot.CanvasItemMaterial.BlendModeEnum;

namespace Ikemen.Godot;

/// <summary>Draws published Explods and projectiles from character or FightFX sprites.</summary>
public sealed class GodotExplodPresentation : IDisposable
{
    private readonly Node2D layer;
    private readonly MatchDefinition match;
    private readonly Lazy<IndexedSpriteArchive>[]? characterOverrides;
    private readonly int[] palettes;
    private readonly GodotFightSpriteWarnings spriteWarnings;
    private readonly Dictionary<(int Slot, long Instance, bool Projectile), Effect> shown = new();
    private readonly Dictionary<(ReadOnlyMemory<byte> Pixels, int Width, int Height, int Palette), ImageTexture> textures = new();
    private readonly CanvasItemMaterial add = new() { BlendMode = BlendMode.Add };
    private readonly CanvasItemMaterial subtract = new() { BlendMode = BlendMode.Sub };
    private GodotFightShadows? standaloneShadows;
    private GodotFightReflection? standaloneReflection;
    private bool disposed;

    public int TextureCount => textures.Count;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var effect in shown.Values) effect.Remove();
        shown.Clear();
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
        add.Dispose();
        subtract.Dispose();
        standaloneReflection?.Dispose();
        standaloneReflection = null;
        standaloneShadows?.Dispose();
        standaloneShadows = null;
    }

    public GodotExplodPresentation(Node2D layer, string root, MatchDefinition match, int firstPalette, int secondPalette)
        : this(layer, root, match, firstPalette, secondPalette, new())
    {
    }

    public GodotExplodPresentation(Node2D layer, string root, MatchDefinition match, int firstPalette, int secondPalette,
        GodotFightSpriteWarnings spriteWarnings)
        : this(layer, match, firstPalette, secondPalette, spriteWarnings)
    {
        characterOverrides = [new(() => Load(match.Setup.Player1)), new(() => Load(match.Setup.Player2))];

        IndexedSpriteArchive Load(string definition)
        {
            var package = new CharacterPackageImporter(root, definition, match.Setup.Config, match.Setup.Motif, match.Setup.Fight).Reload();
            return IndexedSpriteArchive.LoadCharacter(root, package);
        }
    }

    /// <summary>Uses the character archives already prepared by the match.</summary>
    public GodotExplodPresentation(Node2D layer, MatchDefinition match, int firstPalette, int secondPalette,
        GodotFightSpriteWarnings spriteWarnings)
    {
        this.layer = layer;
        this.match = match;
        this.spriteWarnings = spriteWarnings;
        palettes = [firstPalette, secondPalette];
    }

    public void Present(IReadOnlyList<ExplodFrame> effects, Vector2 screen) => Present(effects, [], screen);

    public void Present(IReadOnlyList<ExplodFrame> effects, IReadOnlyList<ProjectileFrame> projectiles, Vector2 screen) =>
        PresentStandalone(effects, projectiles, screen, null);

    public void Present(CombatFrame frame, Vector2 screen) =>
        PresentStandalone(frame.Explods, frame.Projectiles, screen, frame);

    public void Present(CombatFrame frame, Vector2 screen, GodotFightShadows shadows,
        GodotFightReflection? reflection = null, bool hudSuppressed = false) =>
        Present(frame.Explods, frame.Projectiles, screen, frame, shadows, reflection, hudSuppressed);

    private void PresentStandalone(IReadOnlyList<ExplodFrame> effects, IReadOnlyList<ProjectileFrame> projectiles,
        Vector2 screen, CombatFrame? frame)
    {
        var shadows = standaloneShadows ??= new(layer, match.Stage.Shadow);
        if (match.Stage.Reflection.Intensity != 0 &&
            (projectiles.Any(projectile => projectile.Reflects) || effects.Any(effect => effect.Reflects)))
            standaloneReflection ??= new(layer, match.Stage.Reflection);
        Present(effects, projectiles, screen, frame, shadows, standaloneReflection);
        standaloneReflection?.Present(Array.Empty<(FighterFrame, Sprite2D)>(), frame?.SuperPauseBrightness ?? 1,
            frame?.HideShadows == true, frame?.AllPalette);
        shadows.Present();
    }

    private void Present(IReadOnlyList<ExplodFrame> effects, IReadOnlyList<ProjectileFrame> projectiles, Vector2 screen,
        CombatFrame? battle, GodotFightShadows shadows, GodotFightReflection? reflection, bool hudSuppressed = false)
    {
        if (effects.Count == 0 && projectiles.Count == 0 && shown.Count == 0) return;
        var visible = new HashSet<(int Slot, long Instance, bool Projectile)>();
        int projectileLayerIndex = 0;
        // Projectiles queue before fighters; Explods queue after. Canvas Z still orders different priorities.
        foreach (var frame in projectiles)
            if (Show((frame.OwnerSlot, frame.Instance, true), frame.Presented, frame.FightEffects,
                frame.Position, frame.StageScale, frame.Scale, frame.Facing, 1, frame.Layer, frame.DrawPriority,
                screenWidth: null, projectileLayerIndex, shadowColor: frame.ShadowColor, shadowAlpha: 0,
                paletteRemap: frame.PaletteRemap, paletteEffect: frame.PaletteEffect,
                angle: frame.Angle, library: frame.EffectLibrary, xAngle: frame.XAngle, yAngle: frame.YAngle,
                projection: frame.Projection, focalLength: frame.FocalLength, xShear: frame.XShear, window: frame.Window, shadowGround: frame.ShadowGround, reflects: frame.Reflects,
                depthProjection: frame.DepthProjection))
                projectileLayerIndex++;

        // Normal effects draw in insertion order. Newer ontop effects go behind older ones.
        bool barsHidden = hudSuppressed || battle?.HideHud == true || battle?.HideBars == true;
        foreach (var frame in effects.Where(effect => effect.IsVisible(barsHidden))
                     .OrderBy(f => f.InsertedOnTop ? -f.SpawnTick : f.SpawnTick)
                     .ThenBy(f => f.OwnerSlot).ThenBy(f => f.InsertedOnTop ? -f.Instance : f.Instance))
            Show((frame.OwnerSlot, frame.Instance, false), frame.Presented, frame.FightEffects,
                frame.Position, frame.StageScale, frame.Scale, frame.Facing, frame.VerticalFacing, frame.Layer, frame.DrawPriority,
                frame.InScreenSpace ? frame.ScreenWidth : null, childIndex: -1, frame.ShadowColor, frame.ShadowDestinationAlpha,
                frame.Angle, frame.Transparency, frame.PaletteRemap, frame.PaletteEffect, frame.EffectLibrary, frame.Shader,
                xAngle: frame.XAngle, yAngle: frame.YAngle, projection: frame.Projection, focalLength: frame.FocalLength,
                xShear: frame.XShear, window: frame.Window, shadowGround: frame.ShadowGround, reflects: frame.Reflects,
                depthProjection: frame.DepthProjection, foreignSpriteSlot: frame.ForeignSpriteSlot);

        bool Show((int Slot, long Instance, bool Projectile) key, AirFrameSample? sample, bool fightEffect, CombatVector at,
            float units, CombatVector size, int facing, int verticalFacing, int drawLayer, int priority,
            float? screenWidth, int childIndex, int shadowColor, int shadowAlpha, float angle = 0,
            AirDisplay? transparency = null, SpritePaletteMap? paletteRemap = null,
            FighterPaletteEffect? paletteEffect = null, string? library = null, SpriteShaderFrame? shader = null,
            float xAngle = 0, float yAngle = 0, FighterSpriteProjection projection = FighterSpriteProjection.Orthographic,
            float focalLength = 0, float xShear = 0, FighterSpriteWindow window = default, float shadowGround = 0, bool reflects = false,
            FighterDepthProjection? depthProjection = null, int? foreignSpriteSlot = null)
        {
            if (!GodotFightDrawOrder.IsSpriteLayer(drawLayer) || sample is not { } drawn ||
                drawn.GetSpriteElement() is not { IsBlankSprite: false } art)
                return false;
            var fighter = battle?.FindPlayer(key.Slot);
            // Keep the instance key and SuperPause brightness on the effect owner.
            // Only the archive, palette slot and Turns member follow spriteplayerno.
            int spriteSlot = foreignSpriteSlot ?? key.Slot;
            int member = (foreignSpriteSlot.HasValue ? battle?.FindPlayer(spriteSlot) : fighter)?.Team?.MemberIndex ?? 0;
            var sprites = fightEffect ? match.GetFightVisuals(library ?? "f")?.Sprites
                : spriteSlot > 2 ? match.GetFighterArt(spriteSlot).Sprites
                : member == 0 && characterOverrides is not null ? characterOverrides[spriteSlot - 1].Value
                : match.GetFighterArt(spriteSlot, member).Sprites;
            if (sprites is null) return false;
            var sprite = sprites.Find(unchecked((ushort)art.Group), unchecked((ushort)art.Number));
            if (sprite is null)
            {
                spriteWarnings.Report(sprites.Source, art);
                return false;
            }
            if (sprite.PixelData.IsEmpty) return false;
            if (!shown.TryGetValue(key, out var effect))
            {
                effect = new(layer, add, subtract);
                shown.Add(key, effect);
            }
            visible.Add(key);
            layer.MoveChild(effect.Node, childIndex);
            var position = depthProjection is { } depthAnchor ? new Vector2(depthAnchor.X, depthAnchor.Y) : new Vector2(at.X, at.Y) * units;
            if (screenWidth is { } width)
            {
                float screenScale = screen.X / width;
                float stageZoom = layer.Scale.X;
                position = (new Vector2(at.X, at.Y) * screenScale - layer.Position) / stageZoom;
                units = screenScale / stageZoom;
            }
            var pose = drawn.GetVisualPose();
            float drawUnits = units * (depthProjection?.Scale ?? 1);
            var baseScale = new Vector2(drawUnits * size.X * facing * (art.FlipX ? -1 : 1),
                drawUnits * size.Y * verticalFacing * (art.FlipY ? -1 : 1));
            // The AIR scale multiplies the sprite around its axis. AIR offsets use the controller scale.
            var pivot = position + new Vector2(pose.Offset.X, pose.Offset.Y) * baseScale;
            var xAxis = new Vector2(baseScale.X * pose.Display.Scale.X, 0);
            var yAxis = new Vector2(0, baseScale.Y * pose.Display.Scale.Y);
            var shadowPose = new Transform2D(xAxis, yAxis, pivot);
            float drawAngle = ((facing < 0) != (verticalFacing < 0) ? angle : -angle) - pose.Display.Angle * facing;
            Vector2 depth = default;
            if (xAngle != 0 || yAngle != 0)
            {
                // Explods reverse both yaw and roll if exactly one of facing
                // and vfacing is negative. Projectiles always have vfacing = 1.
                var plane = new Basis(Vector3.Right, Mathf.DegToRad(xAngle)) *
                    new Basis(Vector3.Up, Mathf.DegToRad(yAngle * facing * verticalFacing)) *
                    new Basis(Vector3.Back, Mathf.DegToRad(drawAngle));
                depth = new(plane.X.Z * xAxis.X, plane.Y.Z * yAxis.Y);
                xAxis = new Vector2(plane.X.X, plane.X.Y) * xAxis.X;
                yAxis = new Vector2(plane.Y.X, plane.Y.Y) * yAxis.Y;
            }
            else if (drawAngle != 0)
            {
                float radians = Mathf.DegToRad(drawAngle);
                xAxis = xAxis.Rotated(radians);
                yAxis = yAxis.Rotated(radians);
            }
            var projectionOrigin = position;
            if (xShear != 0)
            {
                // Match the sprite renderer: scale the shear with camera zoom, preserve the
                // SFF Y anchor correction, and shear rotated geometry in screen X.
                float shear = xShear * (battle?.DrawCamera.WorldScale ?? 1);
                float unflippedY = drawUnits * size.Y * verticalFacing;
                float authoredY = unflippedY * pose.Display.Scale.Y;
                float displayedY = art.FlipY ? -authoredY : authoredY;
                float correction = shear * sprite.AxisY * unflippedY;
                projectionOrigin.X += correction;
                if (drawAngle != 0 || xAngle != 0 || yAngle != 0 || projection != FighterSpriteProjection.Orthographic)
                {
                    xAxis.X += shear * xAxis.Y;
                    yAxis.X += shear * yAxis.Y;
                    pivot.X += correction - shear * displayedY * sprite.Height;
                }
                else
                {
                    yAxis.X = -shear * yAxis.Y;
                    pivot.X += correction + yAxis.X * sprite.AxisY;
                }
            }
            var origin = pivot - sprite.AxisX * xAxis - sprite.AxisY * yAxis;
            int palette = fightEffect ? 0 : spriteSlot > 2 ? match.GetFighterSource(spriteSlot).Palette ?? 1
                : member == 0 ? palettes[spriteSlot - 1] : match.GetFighterSource(spriteSlot, member).Palette ?? 1;
            var texture = Texture(sprites, sprite, palette, paletteRemap);
            GodotFighterSpriteProjection? projected = null;
            if (projection != FighterSpriteProjection.Orthographic)
                projected = GodotFighterSpriteProjection.Build(layer, new(xAxis, yAxis, pivot), texture.GetSize(),
                    new(sprite.AxisX, sprite.AxisY), new(default, 0, (focalLength > 0 ? focalLength : 2048) * units, projection),
                    projectionOrigin, depth);
            // Window follows the draw anchor and facing, not the controller
            // scale, transformed sprite or AIR frame.
            Rect2? clip = window == default ? null : GodotFighterSpriteWindow.ScreenRect(layer, position,
                new(window.Left * drawUnits * facing, window.Top * drawUnits * verticalFacing,
                    window.Right * drawUnits * facing, window.Bottom * drawUnits * verticalFacing));
            float brightness = fighter?.IgnoreSuperPauseDarkening == true ? 1 : battle?.SuperPauseBrightness ?? 1;
            effect.Present(texture, new(xAxis, yAxis, origin),
                GodotFightDrawOrder.Sprite(drawLayer, priority), transparency ?? pose.Display, brightness, paletteEffect,
                shader, screen.X / screen.Y, battle?.AllPalette, projected, clip);
            if (reflects && battle?.HideShadows != true)
                reflection?.QueueEffect(texture, new(xAxis, yAxis, pivot), new(-sprite.AxisX, -sprite.AxisY),
                    position, new(pose.Display.Blend, pose.Display.SourceAlpha, pose.Display.DestinationAlpha),
                    shadowGround, priority, sprite.IsTrueColor, brightness);
            if (shadowColor != 0 && screenWidth is null && battle?.HideShadows != true)
            {
                // A depth-projected anchor already includes the Z displacement on screen.
                bool anchorIncludesGround = depthProjection is not null && match.Stage.TopBound != match.Stage.BottomBound;
                var groundOffset = new Vector2(0, anchorIncludesGround ? 0 : shadowGround);
                shadowPose.Origin += groundOffset;
                shadows.QueueEffect(texture, shadowPose, new(-sprite.AxisX, -sprite.AxisY), position + groundOffset,
                    shadowColor, 255 - (key.Projectile ? pose.Display.DestinationAlpha : shadowAlpha),
                    priority, sprite.IsTrueColor, shadowGround);
            }
            return true;
        }

        foreach (var key in shown.Keys.Where(key => !visible.Contains(key)).ToArray())
        {
            shown[key].Remove();
            shown.Remove(key);
        }
    }

    private ImageTexture Texture(IndexedSpriteArchive archive, IndexedSprite sprite, int slot, SpritePaletteMap? remap)
    {
        var key = (sprite.PixelData, sprite.Width, sprite.Height, archive.PaletteFor(sprite, slot, remap));
        if (textures.TryGetValue(key, out var texture)) return texture;
        using var image = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, archive.Rgba(sprite, slot, remap));
        texture = ImageTexture.CreateFromImage(image);
        textures.Add(key, texture);
        return texture;
    }

    private sealed class Effect
    {
        private static readonly FighterPaletteEffect Grayscale = new(default, new(256, 256, 256), 0, 0, false);
        public Node2D Node { get; } = new() { TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        private readonly Node2D destination = new(), source = new();
        private readonly CanvasItemMaterial add, subtract;
        private readonly GodotFighterPaletteEffect destinationPalette, sourcePalette;
        private Texture2D? texture;
        private GodotExplodShader? shaderPass;

        public Effect(Node2D parent, CanvasItemMaterial add, CanvasItemMaterial subtract)
        {
            this.add = add;
            this.subtract = subtract;
            parent.AddChild(Node);
            Node.AddChild(destination);
            Node.AddChild(source);
            destination.Draw += () => Draw(destination);
            source.Draw += () => Draw(source);
            destinationPalette = new(destination);
            sourcePalette = new(source);
        }

        public void Present(Texture2D next, Transform2D transform, int drawOrder, AirDisplay display, float brightness,
            FighterPaletteEffect? paletteEffect, SpriteShaderFrame? shader, float fightAspect, FighterPaletteEffect? all,
            GodotFighterSpriteProjection? projected, Rect2? clip)
        {
            (Node.Transform, Node.ZIndex) = (transform, drawOrder);
            sourcePalette.Projection = destinationPalette.Projection = projected;
            sourcePalette.Clip = destinationPalette.Clip = clip;
            if (texture != next)
            {
                texture = next;
                source.QueueRedraw();
                destination.QueueRedraw();
            }
            if (shader is { } custom)
            {
                if (display.Blend != AirBlend.Opaque)
                    throw new InvalidOperationException("Explod screen shaders require a supported opaque blend.");
                destination.Hide();
                sourcePalette.Show(null);
                source.Show();
                source.SelfModulate = Colors.White;
                (shaderPass ??= new(Node, source)).Present(custom, fightAspect);
                return;
            }

            shaderPass?.Hide();
            int targetAlpha = display.SourceAlpha + display.DestinationAlpha == 256
                ? 255 - display.SourceAlpha : display.DestinationAlpha;
            int sourceAlpha = GodotFightBrightness.SourceAlpha(display.SourceAlpha, brightness);
            destinationPalette.Show(null);
            paletteEffect = FighterPaletteEffect.WithAll(paletteEffect, all, display.Blend == AirBlend.Subtract,
                display.Blend != AirBlend.Opaque);

            if (display.Blend == AirBlend.Opaque || (display.Blend == AirBlend.Add && targetAlpha == 0 && sourceAlpha == 255))
            {
                destination.Hide();
                source.Show();
                sourcePalette.Show(paletteEffect);
                if (paletteEffect is null && projected is null && clip is null) source.Material = null;
                source.SelfModulate = GodotFightBrightness.OpaqueTint(display.SourceAlpha, brightness);
                return;
            }

            source.Visible = sourceAlpha > 0;
            bool subtracts = display.Blend == AirBlend.Subtract;
            if (all.HasValue && paletteEffect is { InvertBlend: >= 1 } blended && (subtracts || targetAlpha == 255))
            {
                subtracts = !subtracts;
                if (display.Blend == AirBlend.Subtract || sourceAlpha == 255 || blended.InvertBlend >= 2)
                {
                    var add = blended.Add;
                    paletteEffect = blended with { Add = new(-add.Red, -add.Green, -add.Blue),
                        Invert = blended.InvertBlend != 3 && blended.Invert };
                }
            }
            sourcePalette.Show(paletteEffect, subtracts ? BlendMode.Sub : BlendMode.Add);
            if (paletteEffect is null && projected is null && clip is null) source.Material = subtracts ? subtract : add;
            source.SelfModulate = new(1, 1, 1, sourceAlpha / 255f);
            if (display.Blend == AirBlend.SubtractAdd)
            {
                destination.Visible = targetAlpha > 0;
                destination.SelfModulate = new(1, 1, 1, targetAlpha / 255f);
                destinationPalette.Show(Grayscale, BlendMode.Sub);
                return;
            }

            destination.Visible = targetAlpha < 255;
            destination.SelfModulate = new(0, 0, 0, (255 - targetAlpha) / 255f);
        }

        private void Draw(CanvasItem pass)
        {
            if (texture is not null) pass.DrawTexture(texture, Vector2.Zero);
        }

        public void Remove()
        {
            destinationPalette.Dispose();
            sourcePalette.Dispose();
            shaderPass?.Dispose();
            Node.Hide();
            Node.QueueFree();
        }
    }
}
