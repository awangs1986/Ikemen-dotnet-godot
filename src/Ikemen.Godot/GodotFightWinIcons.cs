// Ikemen GO v1.0.0 fightscreen.go: FightScreenWinIcon.step, reset and draw.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Presents fight.def's victory slots, outcomes and overflow text from match frames.</summary>
public sealed class GodotFightWinIcons : IDisposable
{
    private readonly FightScreenWinIcons definition;
    private readonly GodotScreenpackSprite? art;
    private readonly GodotScreenpackText text;
    private readonly Side player1, player2;

    private GodotFightWinIcons(Node parent, DesktopStartupPlan startup, FightScreenWinIcons definition)
    {
        this.definition = definition;
        art = definition.Sprites is { } sprites ? new GodotScreenpackSprite(sprites, definition.Actions) : null;
        text = new GodotScreenpackText(startup);
        player1 = new(parent, definition.Player1, art, text);
        player2 = new(parent, definition.Player2, art, text);
    }

    public void Dispose()
    {
        art?.Dispose();
        text.Dispose();
    }

    public static GodotFightWinIcons? Load(Node parent, DesktopStartupPlan startup, MatchDefinition match) =>
        Load(parent, startup, new FightScreenContent(startup, match));

    public static GodotFightWinIcons? Load(Node parent, DesktopStartupPlan startup, FightScreenContent content) =>
        FightScreenWinIcons.Load(content) is { } icons ? new(parent, startup, icons) : null;

    public void Present(CombatFrame frame, Vector2 size)
    {
        if (size.X <= 0 || size.Y <= 0 || frame.Round.WinIcons is not { } icons) return;
        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        player1.Present(icons.Player1, frame, viewport, definition.IconLimit);
        player2.Present(icons.Player2, frame, viewport, definition.IconLimit);
    }

    private sealed class Side
    {
        private readonly Node2D group = new(), backgrounds = new(), icons = new(), tops = new();
        private readonly FightWinIconLayout layout;
        private readonly GodotScreenpackSprite? sprites;
        private readonly Counter? counter;
        private readonly List<Slot> slots = new();
        private readonly Vector2 position, spacing;

        internal Side(Node parent, FightWinIconLayout layout, GodotScreenpackSprite? sprites, GodotScreenpackText text)
        {
            this.layout = layout;
            this.sprites = sprites;
            position = new(layout.Position.X, layout.Position.Y);
            spacing = new(layout.IconOffset.X, layout.IconOffset.Y);
            parent.AddChild(group);
            group.AddChild(backgrounds);
            group.AddChild(icons);
            group.AddChild(tops);
            if (layout.Counter is { } format) counter = new(icons, text, format);
        }

        internal void Present(RoundWinIconSide side, CombatFrame frame, FightScreenViewport viewport, int limit)
        {
            group.Visible = !frame.HideHud && !frame.HideBars && !side.Hidden;
            if (!group.Visible) return;

            int wins = side.Wins.Length;
            bool overflow = wins > limit;
            if (overflow) counter?.Show(wins, viewport, position);
            else counter?.Hide();
            if (sprites is null) return;

            int backgroundCount = Math.Max(0, Math.Min(side.RequiredWins, limit));
            int iconCount = overflow ? 0 : wins;
            int visibleSlots = Math.Max(backgroundCount, iconCount);
            while (slots.Count < visibleSlots)
                slots.Add(new(new(backgrounds, sprites), new(icons, sprites), new(icons, sprites), new(tops, sprites)));

            RoundWinIcon? added = wins > 0 && side.Wins[^1].Round == frame.Round.Number ? side.Wins[^1] : null;
            // The original steps the newly awarded icon twice, including any older slot that shares its animation.
            int addedTick = added is { } latest ? 2 * (frame.Tick - latest.Tick) + 1 : frame.Tick;
            var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var anchor = viewport.At(position + spacing * i);
                Show(slot.Background, i < backgroundCount ? layout.Background : null, frame.Tick);
                Show(slot.Top, i < backgroundCount ? layout.Top : null, frame.Tick);
                if (i < iconCount)
                {
                    var win = side.Wins[i];
                    Show(slot.Method, layout.Methods.GetValueOrDefault(win.Method),
                        win.Method == added?.Method ? addedTick : frame.Tick);
                    var quality = win.Quality switch
                    {
                        RoundWinQuality.Perfect => layout.Perfect,
                        RoundWinQuality.Clutch => layout.Clutch,
                        _ => null
                    };
                    Show(slot.Quality, quality, win.Quality == added?.Quality ? addedTick : frame.Tick);
                }
                else
                {
                    slot.Method.Hide();
                    slot.Quality.Hide();
                }

                void Show(GodotFightArt layer, FightLifeBarArt? art, int tick) =>
                    layer.Show(art, viewport, anchor, viewport.Window(art?.Window), tick, Vector2.One, tint);
            }
        }
    }

    private sealed record Slot(GodotFightArt Background, GodotFightArt Method, GodotFightArt Quality, GodotFightArt Top);

    private sealed class Counter
    {
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        private readonly FightWinIconCounter format;
        private string value = "";
        private Vector2 anchor;
        private float scale;

        internal Counter(Node parent, GodotScreenpackText text, FightWinIconCounter format)
        {
            this.format = format;
            parent.AddChild(clip);
            clip.AddChild(canvas);
            GodotFightDrawOrder.PlaceHud(clip, format.Style.Layer);
            canvas.Draw += () => text.Draw(canvas, format.Style, value, anchor, scale);
        }

        internal void Hide() => clip.Hide();

        internal void Show(int count, FightScreenViewport viewport, Vector2 position)
        {
            var area = viewport.Screen.Intersection(viewport.Window(format.Style.Window));
            clip.Visible = area.HasArea();
            if (!clip.Visible) return;
            int marker = format.Format.IndexOf("%i", StringComparison.Ordinal);
            value = marker < 0 ? format.Format : format.Format[..marker]
                + count.ToString(CultureInfo.InvariantCulture) + format.Format[(marker + 2)..];
            clip.Position = area.Position;
            clip.Size = canvas.Size = area.Size;
            anchor = viewport.At(position) - area.Position;
            scale = viewport.Scale;
            canvas.QueueRedraw();
        }
    }
}
