// Ikemen GO v1.0.0 fightscreen.go: FightScreenRound.draw uses the call timers from the simulation.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Renders the round calls, fight, finish and result artwork from the selected fight screen.</summary>
public sealed class GodotFightRound : IDisposable
{
    private readonly Node parent;
    private readonly FightScreenRound definition;
    private readonly GodotScreenpackSprite? sprites;
    private readonly GodotScreenpackText fonts;
    private readonly List<RoundLayer> layers = new();
    private readonly GodotScreenpackFade roundFade;
    private readonly bool darkenCollisions;
    private GodotScreenpackFade? pausedExitFade;
    private ScreenpackColorFade? pausedExitClock;

    public GodotFightRound(Node parent, DesktopStartupPlan startup, FightScreenRound definition)
    {
        this.parent = parent;
        this.definition = definition;
        darkenCollisions = startup.Configuration.DarkenDebugCollisions;
        fonts = new(startup);
        if (definition.Sprites is { } archive) sprites = new GodotScreenpackSprite(archive, definition.Actions);
        roundFade = new(parent, GodotFightDrawOrder.RoundFade, sprites, new(320, 240));
    }

    public void Dispose()
    {
        sprites?.Dispose();
        fonts.Dispose();
    }

    public void Present(CombatFrame frame, Vector2 size, bool collisions = false)
    {
        if (size.X <= 0 || size.Y <= 0) return;
        if (pausedExitClock is null)
        {
            var next = definition.FadeOutAt(frame) ?? (frame.Round.Over ? null : definition.FadeInAt(frame));
            if (next is { } fade)
            {
                // rect.go Fade.drawRect attenuates the destination during Clsn view even while fading.
                byte alpha = collisions ? (byte)(128 + (fade.Alpha >> 1)) : fade.Alpha;
                roundFade.Present(fade.Style, alpha, fade.AnimationTick, size);
            }
            else if (collisions && darkenCollisions) roundFade.Present(default, 128, null, size);
            else roundFade.Clear();
        }
        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        var anchor = viewport.At(new(definition.Position.X, definition.Position.Y));
        int count = 0;
        if (!frame.Round.Over)
        {
            foreach (var layer in definition.LayersAt(frame))
            {
                if (count == layers.Count) layers.Add(new(parent, fonts, sprites, definition.FilterTrueColor));
                layers[count++].Show(layer, viewport, anchor);
            }
        }
        for (; count < layers.Count; count++) layers[count].Hide();
    }

    public bool BeginPausedExit(Node overlay, int depth, Vector2 size)
    {
        var style = definition.FadeOutStyle;
        roundFade.Clear();
        pausedExitClock = new(style, entering: false, style.Animation < 0 ? 0 : style.Time);
        if (!pausedExitClock.IsActive) return false;
        pausedExitFade = new(overlay, depth, sprites, new(320, 240));
        pausedExitFade.Present(style, pausedExitClock.Alpha, pausedExitClock.AnimationTick, size);
        return true;
    }

    public bool AdvancePausedExit(Vector2 size, Action<ScreenpackSoundCue> play)
    {
        if (pausedExitClock is not { IsActive: true } clock) return false;
        var style = definition.FadeOutStyle;
        if (clock.IsFirstFrame) play(style.Sound);
        clock.Advance();
        pausedExitFade!.Present(style, clock.Alpha, clock.AnimationTick, size);
        return clock.IsActive;
    }

    private sealed class RoundLayer
    {
        private readonly Node2D parent = new();
        private readonly GodotFightArt? pictures;
        private readonly GodotScreenpackText fonts;
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        };
        private readonly bool filterTrueColor;
        private CanvasItemMaterial? bitmapBlend;
        private ScreenpackTextStyle? text;
        private string caption = "";
        private Vector2 position;
        private float scale;

        public RoundLayer(Node host, GodotScreenpackText fonts, GodotScreenpackSprite? sprites, bool filterTrueColor)
        {
            this.fonts = fonts;
            this.filterTrueColor = filterTrueColor;
            host.AddChild(parent);
            if (sprites is not null) pictures = new(parent, sprites, filterTrueColor);
            parent.AddChild(clip);
            clip.AddChild(canvas);
            canvas.Draw += Draw;
            canvas.TreeExiting += () => bitmapBlend?.Dispose();
        }

        public void Hide() => parent.Hide();

        public void Show(FightRoundLayer sample, FightScreenViewport viewport, Vector2 anchor)
        {
            int layer = sample.Art?.Layer ?? sample.Font?.Layer ?? -1;
            if (layer < -1)
            {
                Hide();
                return;
            }
            parent.Show();
            if (sample.Art is { } art)
            {
                clip.Hide();
                pictures?.Show(art, viewport, anchor,
                    viewport.Window(art.Window), sample.Tick, Vector2.One, Colors.White, transformAir: true);
                return;
            }
            pictures?.Hide();
            if (sample.Font is not { } style)
            {
                clip.Hide();
                return;
            }

            var area = viewport.Screen.Intersection(viewport.Window(style.Window));
            clip.Visible = area.HasArea();
            if (!clip.Visible) return;
            GodotFightDrawOrder.PlaceHud(clip, layer);
            clip.Position = area.Position;
            clip.Size = canvas.Size = area.Size;
            canvas.Material = filterTrueColor && fonts.IsBitmap(style)
                ? bitmapBlend ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }
                : null;
            (text, caption, position, scale) = (style, sample.Caption, anchor - area.Position, viewport.Scale);
            canvas.QueueRedraw();
        }

        private void Draw()
        {
            if (text is not null) fonts.DrawFightName(canvas, text, caption, position, scale, filterTrueColor);
        }
    }
}
