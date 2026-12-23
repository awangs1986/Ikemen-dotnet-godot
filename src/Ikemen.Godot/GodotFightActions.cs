using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

namespace Ikemen.Godot;

/// <summary>Draws the authored Fight DEF action artwork at the positions resolved by the match.</summary>
public sealed class GodotFightActions : IDisposable
{
    private readonly Node host;
    private readonly FightScreenActions definition;
    private readonly GodotScreenpackSprite? sprites;
    private readonly Dictionary<MatchFighterArt, GodotScreenpackSprite> characterSprites = new();
    private readonly GodotScreenpackText? fonts;
    private readonly FightScreenContent? content;
    private readonly ScreenpackTextStyle? firstCaption, secondCaption;
    private readonly List<(GodotFightArt? Background, GodotFightArt? Front)> rows = new();
    private readonly List<CaptionCanvas?> captions = new();

    public void Dispose()
    {
        sprites?.Dispose();
        foreach (var sprite in characterSprites.Values) sprite.Dispose();
        characterSprites.Clear();
        fonts?.Dispose();
    }

    public GodotFightActions(Node host, FightScreenActions definition)
        : this(host, definition, null, null)
    {
        if (definition.Sprites is null)
            throw new ArgumentException("Fight actions require a sprite archive.", nameof(definition));
    }

    public GodotFightActions(Node host, FightScreenActions definition,
        DesktopStartupPlan? startup, FightScreenContent? content)
    {
        this.host = host;
        this.definition = definition;
        this.content = content;
        if (definition.Sprites is { } archive) sprites = new(archive, definition.Actions);
        firstCaption = content?.ReadActionCaption(1);
        secondCaption = content?.ReadActionCaption(2);
        if (startup is not null && (firstCaption is not null || secondCaption is not null)) fonts = new(startup);
    }

    public void Present(CombatFrame frame, Vector2 size)
    {
        if (size.X <= 0 || size.Y <= 0) return;
        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        var messages = frame.LifebarActions ?? [];
        for (int index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            var frontSource = FrontSource(message);
            if (index == rows.Count)
            {
                rows.Add((sprites is null ? null : new(host, sprites), frontSource is null ? null : new(host, frontSource)));
                captions.Add(fonts is null ? null : new(host, fonts));
            }
            var layout = message.Team == 1 ? definition.First : definition.Second;
            var position = viewport.At(new(message.X, message.Y));
            float artScale = message.UsesCharacterAnimation && message.CharacterArt is { } art
                ? definition.LocalSize.X / art.LocalCoordinate[0] : 1;
            var front = layout.Front with
            {
                Sprite = layout.Front.Sprite with
                {
                    Animation = message.Animation ?? -1,
                    Group = message.Group,
                    Number = message.Number,
                    Scale = layout.Front.Sprite.Scale * artScale,
                }
            };
            Show(rows[index].Background, layout.Background);
            var frontCanvas = rows[index].Front;
            if (frontSource is null) frontCanvas?.Hide();
            else
            {
                if (frontCanvas is null)
                {
                    frontCanvas = new(host, frontSource);
                    rows[index] = (rows[index].Background, frontCanvas);
                }
                else frontCanvas.SetSpriteSource(frontSource);
                Show(frontCanvas, front, transformAir: message.Animation.HasValue);
            }
            var captionLayout = message.Team == 1 ? firstCaption : secondCaption;
            captions[index]?.Show(message.Caption, content?.ResolveActionCaption(captionLayout, message.CaptionFont),
                viewport, position, tint, message.CaptionPalette);

            void Show(GodotFightArt? canvas, FightLifeBarArt? art, bool transformAir = false) =>
                canvas?.Show(art, viewport, position, viewport.Window(art?.Window), message.AnimationTick, Vector2.One, tint, transformAir: transformAir);
        }
        for (int index = messages.Count; index < rows.Count; index++)
        {
            rows[index].Background?.Hide();
            rows[index].Front?.Hide();
            captions[index]?.Hide();
        }
    }

    private GodotScreenpackSprite? FrontSource(LifebarActionFrame message)
    {
        if (!message.UsesCharacterAnimation) return sprites;
        if (message.CharacterArt is not { } art) return null;
        if (characterSprites.TryGetValue(art, out var existing)) return existing;
        if (art.Sprites is not { } archive) return null;
        var source = new GodotScreenpackSprite(archive, art.Actions);
        characterSprites.Add(art, source);
        return source;
    }

    // Only placement is new. Glyph format, font loading and rendering are the existing Fight HUD path.
    private sealed class CaptionCanvas
    {
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        };
        private readonly GodotScreenpackText fonts;
        private readonly GodotFighterPaletteEffect bitmapPalette;
        private readonly GodotTrueTypePaletteEffect trueTypePalette;
        private ScreenpackTextStyle? style;
        private string value = "";
        private Vector2 anchor;
        private float scale;

        internal CaptionCanvas(Node host, GodotScreenpackText fonts)
        {
            this.fonts = fonts;
            bitmapPalette = new(canvas);
            trueTypePalette = new(canvas);
            canvas.TreeExiting += bitmapPalette.Dispose;
            canvas.TreeExiting += trueTypePalette.Dispose;
            host.AddChild(clip);
            clip.AddChild(canvas);
            canvas.Draw += () =>
            {
                if (style is { } font) fonts.DrawFightName(canvas, font, value, anchor, scale, filterTrueColor: false);
            };
        }

        internal void Hide() => clip.Hide();

        internal void Show(string? text, ScreenpackTextStyle? layout, FightScreenViewport viewport, Vector2 position, Color tint,
            FighterPaletteEffect? palette)
        {
            if (string.IsNullOrEmpty(text) || layout is null || !fonts.CanDraw(layout))
            {
                Hide();
                return;
            }
            var area = viewport.Screen.Intersection(viewport.Window(layout.Window));
            if (!area.HasArea())
            {
                Hide();
                return;
            }
            style = layout;
            if (palette is { } effect && fonts.IsBitmap(layout))
            {
                trueTypePalette.Show(null);
                bitmapPalette.Show(effect);
            }
            else
            {
                bitmapPalette.Show(null);
                trueTypePalette.Show(palette);
            }
            (value, anchor, scale) = (text, position - area.Position, viewport.Scale);
            GodotFightDrawOrder.PlaceHud(clip, layout.Layer);
            clip.Position = area.Position;
            clip.Size = canvas.Size = area.Size;
            canvas.SelfModulate = tint;
            clip.Show();
            canvas.QueueRedraw();
        }
    }
}
