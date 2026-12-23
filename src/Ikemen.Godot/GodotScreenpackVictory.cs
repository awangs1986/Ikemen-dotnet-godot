// Ikemen GO v1.0.0 motif.go: MotifVictory.step, draw and victoryPortraitAnim.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>The Screenpack's winner and loser presentation on the post-match clock.</summary>
public sealed class GodotScreenpackVictory
{
    private readonly Control surface;
    private readonly ScreenpackVictory style;
    private readonly GodotScreenpackText fonts;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly GodotScreenpackProjection projection = new();
    private readonly List<Control> redraw = new();
    private readonly List<GodotScreenpackSprite> portraitSprites = new();
    private readonly List<PortraitMotion> portraits = new();
    private readonly Dictionary<string, SelectPortraits> characterArt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<ScreenpackSoundCue> playCue;
    private readonly ColorRect fadeCover;
    private readonly string quote;
    private ScreenpackColorFade fade;
    private int tick, quoteIndex, delay;
    private string typed = "";
    private bool fullyTyped, disposed;

    public GodotScreenpackVictory(Control surface, ScreenpackAssets assets, GodotScreenpackBackdrop backdrop,
        ScreenpackVictory style,
        IReadOnlyList<VictoryFighter> winners, IReadOnlyList<VictoryFighter> losers, bool reverse, string quote,
        Action<ScreenpackSoundCue> playCue)
    {
        this.surface = surface;
        this.style = style;
        this.quote = quote;
        this.playCue = playCue;
        fonts = new(assets.Startup);
        motifSprites = new(assets);
        surface.TreeExiting += () =>
        {
            if (disposed) return;
            disposed = true;
            foreach (var canvas in redraw)
                if (GodotObject.IsInstanceValid(canvas)) projection.ClearMaterial(canvas);
            projection.Dispose();
            foreach (var painter in portraitSprites) painter.Dispose();
            portraitSprites.Clear();
            characterArt.Clear();
            motifSprites.Dispose();
            fonts.Dispose();
        };

        GodotScreenpackMenuFooter.AttachOverlay(surface, style.Overlay with { Layer = Layer(style.Overlay.Layer, 0) },
            "VictoryOverlay");
        backdrop.Attach(surface, "victorybg", reset: true, layerOrder: layer => Layer(layer, layer <= 1 ? 1 : 3));
        var entries = Entries(winners, reverse ? style.SecondSide : style.FirstSide, lost: false)
            .Concat(Entries(losers, reverse ? style.FirstSide : style.SecondSide, lost: true))
            .OrderBy(entry => entry.Style.DrawOrder).ThenBy(entry => entry.Order).ToArray();
        foreach (var entry in entries) AddPortrait(entry, entry.Style.Face2, assets.Startup);
        foreach (var entry in entries) AddPortrait(entry, entry.Style.Portrait, assets.Startup);
        // MotifVictory.draw applies draworder only to portraits; names follow visual slots P1..P8.
        foreach (var entry in entries.OrderBy(entry => entry.Order))
            AddText(entry.Style.Name, () => entry.Fighter.DisplayName);
        AddText(style.WinnerName, () => winners.FirstOrDefault()?.DisplayName ?? "");
        AddText(style.Quote.Style, () => typed, updating: true);

        fadeCover = new ColorRect { Name = "VictoryFade", ZIndex = 4096, ZAsRelative = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        fadeCover.Draw += DrawFade;
        surface.AddChild(fadeCover);
        fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        fade = CreateFade(style.Fades.Enter, entering: true);
        PresentFade();

        IEnumerable<(VictoryFighter Fighter, ScreenpackVictorySlot Style, bool Lost, int Order)> Entries(
            IReadOnlyList<VictoryFighter> fighters, IReadOnlyList<ScreenpackVictorySlot> slots, bool lost) =>
            fighters.Zip(slots, (fighter, slot) => (fighter, slot)).Select((entry, index) =>
                (entry.fighter, entry.slot, lost, index * 2 + ((lost ^ reverse) ? 1 : 0)));
    }

    public bool Advance(bool skip, bool cancel)
    {
        bool previouslyTyped = fullyTyped;
        if (style.QuoteDisplayTime <= 0 || tick > style.QuoteDisplayTime)
        {
            if (!fullyTyped)
            {
                if (skip || style.QuoteDelay <= 0) quoteIndex = quote.Length;
                else if (delay > 0) delay--;
                else if (quoteIndex < quote.Length)
                {
                    Rune.DecodeFromUtf16(quote.AsSpan(quoteIndex), out _, out int consumed);
                    quoteIndex += Math.Max(1, consumed);
                    delay = style.QuoteDelay - 1;
                }
                fullyTyped = quoteIndex >= quote.Length;
                typed = quote[..quoteIndex];
            }
        }

        if (fade.IsEntering && (cancel || skip && previouslyTyped || fullyTyped && tick >= style.ShowTime))
            fade = CreateFade(style.Fades.Leave, entering: false);
        else fade.Advance();
        if (!fade.IsEntering && !fade.IsFading) return true;

        tick++;
        foreach (var portrait in portraits) portrait.Step();
        foreach (var canvas in redraw) canvas.QueueRedraw();
        PresentFade();
        return false;
    }

    private static int Layer(int authored, int drawOrder) => Math.Clamp(authored, 0, 2) * 4 + drawOrder;

    private void AddPortrait((VictoryFighter Fighter, ScreenpackVictorySlot Style, bool Lost, int Order) entry,
        ScreenpackVictoryPortrait picture, DesktopStartupPlan startup)
    {
        var fighter = entry.Fighter;
        var sprite = picture.Sprite(entry.Lost, fighter.MemberIndex);
        if (sprite.Animation < 0 && sprite.Group < 0) return;
        if (!characterArt.TryGetValue(fighter.Definition, out var asset))
            characterArt.Add(fighter.Definition, asset = SelectPortraits.Load(startup, fighter.Definition));
        var archive = asset.GetPreviewArchive(picture.ApplyPalette || !fighter.Active);
        var preferred = archive is not null ? new GodotScreenpackSprite(archive, asset.Actions) : null;
        var loaded = fighter.Sprites is { } sprites && !ReferenceEquals(archive, sprites)
            ? new GodotScreenpackSprite(sprites, asset.Actions) : null;
        if (preferred is not null) portraitSprites.Add(preferred);
        if (loaded is not null) portraitSprites.Add(loaded);
        if (preferred is null && loaded is null) return;

        var position = new PortraitMotion(picture);
        portraits.Add(position);
        float size = style.LocalSize.X / asset.LocalWidth * asset.PortraitScale;
        sprite = sprite with { Scale = sprite.Scale * size };
        int palette = picture.ApplyPalette || !fighter.Active ? fighter.Palette : 0;
        var art = picture.Art;
        var canvas = GodotScreenpackCanvas.Add(surface, surface, art.Window, art.LocalSize, Layer(art.Layer, 2), (draw, origin) =>
        {
            var viewport = new GodotScreenpackViewport(surface.Size, art.LocalSize);
            var originAt = viewport.At(Vector2.Zero) - origin;
            var placed = sprite with { Offset = sprite.Offset + position.Offset };
            if (Draw(preferred, placed) || Draw(loaded, placed)) return;
            var fallback = placed with { Animation = -1, Group = 9000, Number = 1 };
            if (!Draw(preferred, fallback)) Draw(loaded, fallback);

            bool Draw(GodotScreenpackSprite? painter, ScreenpackSpriteStyle appearance) =>
                painter?.DrawLayer(projection, draw, appearance, originAt, viewport.Scale, tick, palette, airTransform: true) == true;
        });
        float brightness = picture.Brightness(entry.Lost);
        canvas.SelfModulate = new Color(brightness, brightness, brightness);
        redraw.Add(canvas);
    }

    private void AddText(ScreenpackTextStyle text, Func<string> content, bool updating = false)
    {
        if (text.Font.IsDisabled) return;
        var canvas = GodotScreenpackCanvas.Add(surface, surface, text.Window, text.LocalSize, Layer(text.Layer, 2), (draw, origin) =>
        {
            var viewport = new GodotScreenpackViewport(surface.Size, text.LocalSize);
            string value = content();
            if (updating && style.WrapQuote && text.Window is { } bounds && value.Length > 0)
                value = WrapQuote(value, text, bounds);
            var anchor = viewport.At(Vector2.Zero) - origin;
            if (updating)
                fonts.DrawSpaced(draw, text, value, anchor, viewport.Scale, new(style.QuoteSpacing.X, style.QuoteSpacing.Y));
            else fonts.Draw(draw, text, value, anchor, viewport.Scale);
        });
        if (updating) redraw.Add(canvas);
    }

    private string WrapQuote(string visible, ScreenpackTextStyle text, ScreenpackMenuWindow window)
    {
        if (text.Font.Alignment != 1) return visible;
        float available = window.Right - Math.Max(text.Offset.X, window.Left);
        if (fonts.Measure(text, quote, 1, style.QuoteSpacing.X) is not { } width || width <= available) return visible;
        // Choose the line break from the complete next word even while that word is still typing.
        var result = new StringBuilder(visible.Length);
        int lineStart = 0;
        for (int index = 0; index < visible.Length; index++)
        {
            char next = visible[index];
            if (next == '\n') lineStart = index + 1;
            if (next == ' ')
            {
                int nextSpace = quote.IndexOfAny([' ', '\n'], index + 1);
                int end = nextSpace >= 0 ? nextSpace : quote.Length;
                if (index > lineStart && fonts.Measure(text, quote[lineStart..end], 1, style.QuoteSpacing.X) > available)
                {
                    next = '\n';
                    lineStart = index + 1;
                }
            }
            result.Append(next);
        }
        return result.ToString();
    }

    private ScreenpackFadeStyle FadeStyle => fade.IsEntering ? style.Fades.Enter : style.Fades.Leave;

    private ScreenpackColorFade CreateFade(ScreenpackFadeStyle appearance, bool entering)
    {
        var result = new ScreenpackColorFade(appearance, entering,
            appearance.Animation >= 0 ? motifSprites.AnimationLength(appearance.Animation) : 0);
        if (result.IsActive) playCue(appearance.Sound);
        return result;
    }

    private void PresentFade()
    {
        var appearance = FadeStyle;
        fadeCover.Color = Color.Color8(appearance.Red, appearance.Green, appearance.Blue, fade.Alpha);
        fadeCover.QueueRedraw();
    }

    private void DrawFade()
    {
        if (fade.AnimationTick is not { } frame || fadeCover.Size.X <= 0 || fadeCover.Size.Y <= 0) return;
        var appearance = FadeStyle;
        var size = appearance.AnimationLocalSize;
        if (size.X <= 0 || size.Y <= 0) size = style.LocalSize;
        var viewport = GodotScreenpackViewport.ForAnimation(fadeCover.Size, size);
        motifSprites.DrawAnimation(fadeCover, appearance.Animation, viewport.At(Vector2.Zero), viewport.Scale, frame);
    }

    private sealed class PortraitMotion(ScreenpackVictoryPortrait picture)
    {
        private MotifVector velocity = picture.Velocity;
        public MotifVector Offset { get; private set; }

        public void Step()
        {
            var next = Offset + velocity;
            var speed = velocity * picture.Friction + picture.Acceleration;
            (float x, float vx) = Clamp(next.X, speed.X, picture.MaxDistance.X);
            (float y, float vy) = Clamp(next.Y, speed.Y, picture.MaxDistance.Y);
            Offset = new(x, y);
            velocity = new(vx, vy);
        }

        private static (float Offset, float Speed) Clamp(float offset, float speed, float limit) =>
            limit > 0 && offset >= limit || limit < 0 && offset <= limit ? (limit, 0) : (offset, speed);
    }
}
