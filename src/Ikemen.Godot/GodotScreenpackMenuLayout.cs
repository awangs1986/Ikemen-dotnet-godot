using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Lays out themed menu captions and keeps their Godot focus targets aligned with the text.</summary>
internal sealed class GodotScreenpackMenuLayout
{
    private readonly Control surface;
    private readonly ScreenpackMenu menu;
    private readonly ScreenpackMenuNavigation navigation;
    private readonly ScreenpackMenuStyle style;
    private readonly GodotScreenpackText text;
    private readonly Func<ScreenpackMenuItem, string?> value;
    private readonly Func<ScreenpackMenuItem, bool>? isConfiguredChoice;
    private readonly Caption title;
    private readonly Control rows;
    private readonly Dictionary<int, Row> visibleChoices = new();
    private readonly Cursor? cursor;
    private readonly Action? redrawCursor;
    private readonly ArrowClock? arrows;
    private readonly Control? upArrow, downArrow;
    private bool hideCursor;
    private int lastSelected = -1;

    public GodotScreenpackMenuLayout(Control surface, ScreenpackMenu menu, ScreenpackMenuNavigation navigation,
        ScreenpackMenuStyle style, GodotScreenpackText text, IReadOnlyDictionary<int, Button> choices,
        Func<ScreenpackMenuItem, string?> value, Cursor? cursor, Func<ScreenpackMenuItem, bool>? isConfiguredChoice,
        GodotScreenpackSprite sprites, ArrowClock? arrows)
    {
        this.surface = surface;
        this.menu = menu;
        this.navigation = navigation;
        this.style = style;
        this.text = text;
        this.value = value;
        this.isConfiguredChoice = isConfiguredChoice;
        this.cursor = cursor;
        this.arrows = arrows;

        var coordinates = style.BoxCoordinates;
        if (style.BoxBackground is { } panel && navigation.VisibleItemCount > 0)
        {
            var window = new ScreenpackMenuWindow(style.Position.X + coordinates.Left, style.Position.Y + coordinates.Top,
                style.Position.X + coordinates.Right + 1,
                style.Position.Y + coordinates.Bottom + 1 + (navigation.VisibleItemCount - 1) * style.ItemSpacing.Y);
            GodotScreenpackMenuFooter.AttachOverlay(surface, panel with { Window = window }, "ScreenpackMenuBox");
        }
        title = new(surface, text);
        rows = AddControl(surface);
        GodotScreenpackProjection? projection = style.HasRowBackgrounds ? new() : null;
        if (projection is not null) surface.TreeExiting += projection.Dispose;
        foreach (var (index, button) in choices)
        {
            var row = AddControl(rows);
            // At equal Z the background precedes its own captions; the active row moves last as a unit.
            var art = projection is null ? null : new RowBackground(row, sprites, projection);
            button.SelfModulate = Colors.Transparent;
            button.AddThemeFontSizeOverride("font_size", 1);
            row.AddChild(button);
            visibleChoices.Add(index, new(row, row.GetIndex(), art, button, new Caption(row, text), new Caption(row, text)));
        }
        if (cursor is not null)
            redrawCursor = GodotScreenpackMenuFooter.AttachAnimatedOverlay(surface, "ScreenpackMenuCursor", cursor.Style.Layer, CursorOverlay);
        if (arrows is not null)
        {
            upArrow = CreateArrow(style.ArrowUp, sprites, () => arrows.Up);
            downArrow = CreateArrow(style.ArrowDown, sprites, () => arrows.Down);
        }
        AdvanceCursor(entering: true);
        surface.Resized += Refresh;
        Refresh();
    }

    private Control? CreateArrow(ScreenpackMenuArrow? arrow, GodotScreenpackSprite sprites, Func<int> getTick)
    {
        if (arrow is null) return null;
        GodotScreenpackProjection? projection = arrow.Sprite.Rotation.IsRotated ? new() : null;
        if (projection is not null) surface.TreeExiting += projection.Dispose;
        return GodotScreenpackCanvas.Add(surface, surface, arrow.Window, arrow.LocalSize, arrow.Layer, (canvas, origin) =>
        {
            var coordinates = GodotScreenpackViewport.ForAnimation(surface.Size, arrow.LocalSize);
            var anchor = coordinates.At(AsGodot(style.Position)) - origin;
            if (projection is null) sprites.Draw(canvas, arrow.Sprite, anchor, coordinates.Scale, getTick());
            else sprites.DrawLayer(projection, canvas, arrow.Sprite, anchor, coordinates.Scale, getTick());
        });
    }

    public void AdvanceArrows()
    {
        if (arrows is null) return;
        // The common menu advances each animation only on UI ticks that draw that arrow.
        if (upArrow is not null && style.ArrowUp!.Sprite.Animation >= 0 && navigation.HasItemsAbove)
        {
            arrows.Up++;
            upArrow.QueueRedraw();
        }
        if (downArrow is not null && style.ArrowDown!.Sprite.Animation >= 0 && navigation.HasItemsBelow)
        {
            arrows.Down++;
            downArrow.QueueRedraw();
        }
    }

    public void AdvanceCursor(bool entering = false, bool wrapped = false)
    {
        if (cursor is null || navigation.SelectedItem is null) return;
        float target = style.Position.Y + style.BoxCoordinates.Top + navigation.CursorRow * style.ItemSpacing.Y;
        cursor.Step(target, entering, wrapped, draw: !hideCursor);
        redrawCursor?.Invoke();
    }

    public void HideCursor(bool hidden)
    {
        if (hideCursor == hidden) return;
        hideCursor = hidden;
        redrawCursor?.Invoke();
    }

    private ScreenpackFooterOverlay? CursorOverlay()
    {
        if (hideCursor || cursor is null || navigation.SelectedItem is null) return null;
        var coordinates = style.BoxCoordinates;
        float x = style.Position.X + coordinates.Left + navigation.CursorRow * style.ItemSpacing.X;
        float y = (float)cursor.Top;
        var window = new ScreenpackMenuWindow(x, y, x + coordinates.Right - coordinates.Left + 1,
            y + coordinates.Bottom - coordinates.Top + 1);
        var paint = cursor.Style;
        return new(paint.LocalSize, window, paint.Red, paint.Green, paint.Blue,
            cursor.Alpha, (byte)(255 - cursor.Alpha), paint.Layer);
    }

    public void Refresh()
    {
        if (upArrow is not null) upArrow.Visible = navigation.HasItemsAbove;
        if (downArrow is not null) downArrow.Visible = navigation.HasItemsBelow;
        if (surface.Size.X <= 0 || surface.Size.Y <= 0) return;
        var screen = new Rect2(Vector2.Zero, surface.Size);
        UpdateCaption(title, menu.Title, style.Title, Vector2.Zero, null, screen);

        // The same row window is used by both the name and the displayed option value.
        var window = style.GetWindow();
        bool sliding = Math.Abs(navigation.ScrollOffset - navigation.TargetScrollOffset) >= 1;
        int first = sliding ? 0 : Math.Max(0, navigation.SelectedIndex - navigation.CursorRow);
        int end = style.WindowMarginsY == System.Numerics.Vector2.Zero
            ? Math.Min(menu.Items.Count, navigation.SelectedIndex + navigation.VisibleItemCount - navigation.CursorRow)
            : menu.Items.Count;
        foreach (var (index, row) in visibleChoices)
        {
            row.Host.Visible = index >= first && index < end;
            if (!row.Host.Visible) continue;
            bool active = index == navigation.SelectedIndex;
            row.Art?.Show(style.GetRowBackground(index, active, (float)navigation.ScrollOffset), screen);
            var item = menu.Items[index];
            var labelStyle = active && style.ActiveItem.Font.IsDeclared ? style.ActiveItem : style.Item;
            if (isConfiguredChoice?.Invoke(item) == true)
            {
                var configured = active ? style.ActiveSelectedItem : style.SelectedItem;
                if (configured.Font.IsDeclared) labelStyle = configured;
            }
            var valueStyle = active && style.ActiveValue.Font.IsDeclared ? style.ActiveValue : style.Value;
            var label = style.UppercaseItems ? UppercaseAscii(item.Label) : item.Label;
            var position = AsGodot(style.Position + style.ItemSpacing * index) - new Vector2(0, (float)navigation.ScrollOffset);
            var nameBounds = UpdateCaption(row.Label, label, labelStyle, position, window, screen);
            var valueBounds = UpdateCaption(row.Value, value(item) ?? "", valueStyle, position, window, screen);

            // A button with an explicitly hidden label can still take keyboard focus.
            var hit = nameBounds;
            if (valueBounds.HasArea()) hit = hit.HasArea() ? hit.Merge(valueBounds) : valueBounds;
            row.Button.MouseFilter = hit.HasArea() ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
            row.Button.Position = hit.Position;
            row.Button.Size = hit.Size;
        }

        if (lastSelected == navigation.SelectedIndex) return;
        if (visibleChoices.TryGetValue(lastSelected, out var old)) rows.MoveChild(old.Host, old.Order);
        if (visibleChoices.TryGetValue(navigation.SelectedIndex, out var current)) rows.MoveChild(current.Host, -1);
        lastSelected = navigation.SelectedIndex;
    }

    private Rect2 UpdateCaption(Caption caption, string content, ScreenpackTextStyle properties,
        Vector2 position, ScreenpackMenuWindow? defaultWindow, Rect2 screen)
    {
        if (content.Length == 0 || properties.Font.IsDisabled)
        {
            caption.Hide();
            return default;
        }
        var coordinates = new GodotScreenpackViewport(screen.Size, properties.LocalSize);
        // The upstream menu scripts assign their row window to the item and value text sprites.
        var window = defaultWindow ?? properties.Window;
        var clip = window is { } bounds ? coordinates.Clip(bounds).Intersection(screen) : screen;
        var anchor = coordinates.At(position);
        caption.Show(content, properties, anchor, coordinates.Scale, clip);
        if (!clip.HasArea()) return default;

        var offset = anchor + AsGodot(properties.Offset) * coordinates.Scale;
        float width = text.Measure(properties, content, coordinates.Scale) ?? FallbackWidth(properties, content, coordinates.Scale);
        float left = offset.X - AlignmentShift(properties.Font.Alignment, width);
        float height = Math.Max(1, Math.Abs(style.ItemSpacing.Y * coordinates.Scale));
        return new Rect2(left, offset.Y - height, Math.Max(width, 1), height + 1).Intersection(clip);
    }

    private static Control AddControl(Control parent)
    {
        var control = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(control);
        return control;
    }

    private static Vector2 AsGodot(System.Numerics.Vector2 vector) => new(vector.X, vector.Y);

    private static string UppercaseAscii(string value) => string.Create(value.Length, value, static (output, input) =>
    {
        for (int i = 0; i < output.Length; i++)
            output[i] = input[i] is >= 'a' and <= 'z' ? (char)(input[i] - ('a' - 'A')) : input[i];
    });

    private static float AlignmentShift(int alignment, float width) => alignment switch
    {
        < 0 => width,
        0 => width / 2,
        _ => 0
    };

    private static float FallbackWidth(ScreenpackTextStyle properties, string content, float scale) =>
        ThemeDB.FallbackFont.GetStringSize(content, fontSize: ThemeDB.FallbackFontSize).X * Math.Abs(properties.Scale.X) * scale;

    private sealed record Row(Control Host, int Order, RowBackground? Art, Button Button, Caption Label, Caption Value);

    private sealed class RowBackground
    {
        private readonly Control clip, canvas;
        private readonly GodotScreenpackSprite sprites;
        private readonly GodotScreenpackProjection projection;
        private GodotScreenpackViewport viewport;
        public ScreenpackMenuRowBackground? Current { get; private set; }

        public RowBackground(Control parent, GodotScreenpackSprite sprites, GodotScreenpackProjection projection)
        {
            this.sprites = sprites;
            this.projection = projection;
            clip = AddControl(parent);
            clip.ClipContents = true;
            canvas = AddControl(clip);
            canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            canvas.Draw += Draw;
        }

        public void Show(ScreenpackMenuRowBackground? draw, Rect2 screen)
        {
            Current = draw;
            if (draw is not { } art)
            {
                clip.Hide();
                return;
            }
            viewport = GodotScreenpackViewport.ForAnimation(screen.Size, art.LocalSize);
            var area = new GodotScreenpackViewport(screen.Size, art.LocalSize).Clip(art.Window).Intersection(screen);
            clip.ZIndex = Math.Clamp(art.Layer, -4095, 4095);
            clip.Position = area.Position;
            clip.Size = area.Size;
            clip.Visible = area.HasArea();
            canvas.QueueRedraw();
        }

        private void Draw()
        {
            if (Current is not { } art) return;
            sprites.DrawLayer(projection, canvas, art.Sprite, viewport.At(AsGodot(art.Anchor)) - clip.Position,
                viewport.Scale, 0);
        }
    }

    /// <summary>Each arrow resumes its AIR animation when the menu section shows it again.</summary>
    internal sealed class ArrowClock
    {
        public int Up { get; set; } = -1;
        public int Down { get; set; } = -1;
    }

    /// <summary>The original menu section retains the focus tween and pulse when switching pages.</summary>
    internal sealed class Cursor(ScreenpackMenuCursorStyle style)
    {
        private readonly float phaseStep = style.PulsePeriod > 0 && style.PulseAmplitude > 0
            ? (float)(2 * Math.PI / style.PulsePeriod) : 0;
        private float phase;
        private bool initialized;
        public ScreenpackMenuCursorStyle Style { get; } = style;
        public double Top { get; private set; }
        public byte Alpha { get; private set; } = 255;

        public void Step(float target, bool entering, bool wrapped, bool draw)
        {
            if (!initialized || entering && Style.SnapOnOpen || wrapped && Style.SnapOnWrap || Style.TweenFactor <= 0)
                Top = target;
            else
            {
                Top += (target - Top) * Math.Min(Style.TweenFactor, 1);
                if (Math.Abs(Top - target) < 1) Top = target;
            }
            initialized = true;
            if (!draw || phaseStep == 0) return;
            phase += phaseStep;
            float opacity = Style.PulseMidpoint + Style.PulseAmplitude * (float)Math.Sin(phase);
            Alpha = (byte)Math.Clamp(Math.Round(opacity, MidpointRounding.AwayFromZero), 0, 255);
        }
    }

    private sealed class Caption
    {
        private readonly Control clip;
        private readonly Control canvas;
        private readonly GodotScreenpackText text;
        private ScreenpackTextStyle? style;
        private string content = "";
        private Vector2 anchor;
        private float scale;

        public Caption(Control parent, GodotScreenpackText text)
        {
            this.text = text;
            clip = AddControl(parent);
            clip.ClipContents = true;
            canvas = AddControl(clip);
            canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            canvas.Draw += Draw;
        }

        public void Hide() => clip.Hide();

        public void Show(string content, ScreenpackTextStyle style, Vector2 anchor, float scale, Rect2 window)
        {
            this.content = content;
            this.style = style;
            this.anchor = anchor - window.Position;
            this.scale = scale;
            clip.ZIndex = Math.Clamp(style.Layer, -4095, 4095);
            clip.Position = window.Position;
            clip.Size = window.Size;
            clip.Visible = window.HasArea();
            canvas.QueueRedraw();
        }

        private void Draw()
        {
            if (style is not { } properties || text.Draw(canvas, properties, content, anchor, scale)) return;
            var font = properties.Font;
            var origin = anchor + AsGodot(properties.Offset) * scale;
            origin.X -= AlignmentShift(font.Alignment, FallbackWidth(properties, content, scale));
            canvas.DrawSetTransform(origin, scale: AsGodot(properties.Scale) * scale);
            canvas.DrawString(ThemeDB.FallbackFont, Vector2.Zero, content, fontSize: ThemeDB.FallbackFontSize,
                modulate: new Color(font.Red / 255f, font.Green / 255f, font.Blue / 255f, font.Alpha / 255f));
        }
    }
}
