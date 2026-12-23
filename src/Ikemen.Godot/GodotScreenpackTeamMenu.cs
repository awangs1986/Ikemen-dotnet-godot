using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Screenpack drawing for the team choice on a character selection screen.</summary>
public sealed class GodotScreenpackTeamMenu
{
    private readonly ScreenpackTeamMenu menu;
    private readonly Control canvas;
    private readonly Control? projectedHeader;
    private readonly int[] memberCounts;
    private readonly GodotScreenpackProjection projection = new();
    private int index;
    private long tick;

    public GodotScreenpackTeamMenu(Control surface, DesktopStartupPlan startup, ScreenpackTeamMenu menu,
        GodotScreenpackSprite sprites, string name = "TeamModeMenu")
    {
        this.menu = menu;
        memberCounts = new int[menu.Modes.Count];
        for (int row = 0; row < menu.Modes.Count; row++)
            memberCounts[row] = Math.Min(menu.Modes[row].Maximum, Math.Max(menu.Modes[row].Id == "single" ? 1 : 2, menu.Modes[row].Minimum));
        var text = new GodotScreenpackText(startup);
        surface.TreeExiting += () =>
        {
            projection.Dispose();
            text.Dispose();
        };
        if (menu.HeaderRotation.IsRotated)
            projectedHeader = GodotScreenpackCanvas.Add(surface, surface, menu.Header.Window, menu.Header.LocalSize,
                menu.Header.Layer, DrawHeader);
        canvas = GodotScreenpackCanvas.Add(surface, surface, null, menu.LocalSize, menu.Item.Layer, Draw);
        canvas.Name = name;

        void DrawHeader(Control target, Vector2 origin)
        {
            var viewport = new GodotScreenpackViewport(surface.Size, menu.Header.LocalSize);
            var anchor = viewport.At(new Vector2(menu.Position.X, menu.Position.Y)) - origin;
            if (!text.DrawProjectedBitmapLine(target, menu.Header, menu.HeaderText, anchor, viewport.Scale,
                menu.HeaderRotation, projection))
                text.Draw(target, menu.Header, menu.HeaderText, anchor, viewport.Scale);
        }

        void Draw(Control target, Vector2 origin)
        {
            var viewport = new GodotScreenpackViewport(surface.Size, menu.LocalSize);
            Vector2 At(MotifVector offset) => viewport.At(new Vector2(offset.X, offset.Y)) - origin;

            if (projectedHeader is null)
                text.Draw(target, menu.Header, menu.HeaderText, At(menu.Position), viewport.Scale);
            int animationTick = unchecked((int)tick);
            sprites.DrawLayer(projection, target, menu.Cursor, At(menu.Position + menu.Item.Offset + index * menu.ItemSpacing),
                viewport.Scale, animationTick);
            for (int i = 0; i < menu.Modes.Count; i++)
            {
                var position = menu.Position + i * menu.ItemSpacing;
                var row = menu.Modes[i];
                var style = i != index ? menu.Item : menu.ActiveAt(tick);
                text.Draw(target, style, row.Label, At(position), viewport.Scale);
                if (row.Id == "single") continue;
                for (int slot = 0; slot < row.Maximum; slot++)
                {
                    var art = slot < memberCounts[i] ? menu.Filled : menu.Empty;
                    sprites.DrawLayer(projection, target, art,
                        At(position + menu.Item.Offset + slot * menu.IconSpacing), viewport.Scale, animationTick);
                }
            }
        }
    }

    public ScreenpackTeamMode Selected => menu.Modes[index];
    public int SelectedSize => memberCounts[index];

    public IReadOnlyDictionary<string, int> CaptureSizes()
    {
        var sizes = new Dictionary<string, int>(menu.Modes.Count, StringComparer.Ordinal);
        for (int row = 0; row < menu.Modes.Count; row++)
            sizes[menu.Modes[row].Id] = memberCounts[row];
        return sizes;
    }

    public void RestoreSizes(IReadOnlyDictionary<string, int> sizes)
    {
        for (int row = 0; row < menu.Modes.Count; row++)
        {
            var mode = menu.Modes[row];
            if (sizes.TryGetValue(mode.Id, out int count))
                memberCounts[row] = Math.Clamp(count, mode.Minimum, mode.Maximum);
        }
        canvas.QueueRedraw();
    }

    public void Restore(string mode, int size)
    {
        for (int row = 0; row < menu.Modes.Count; row++)
        {
            var option = menu.Modes[row];
            if (option.Id != mode) continue;
            index = row;
            memberCounts[row] = Math.Clamp(size, option.Minimum, option.Maximum);
            canvas.QueueRedraw();
            return;
        }
    }

    public bool Move(int direction)
    {
        int next = index + direction;
        if (menu.Wrap) next = (next + menu.Modes.Count) % menu.Modes.Count;
        next = Math.Clamp(next, 0, menu.Modes.Count - 1);
        if (next == index) return false;
        index = next;
        canvas.QueueRedraw();
        return true;
    }

    public bool AdjustSize(int direction)
    {
        var mode = Selected;
        if (mode.Id == "single") return false;
        int count = Math.Clamp(memberCounts[index] + direction, mode.Minimum, mode.Maximum);
        if (count == memberCounts[index]) return false;
        memberCounts[index] = count;
        canvas.QueueRedraw();
        return true;
    }

    public void Advance()
    {
        tick++;
        canvas.QueueRedraw();
    }

    public void Close()
    {
        projectedHeader?.Hide();
        projectedHeader?.QueueFree();
        canvas.Hide();
        canvas.QueueFree();
    }
}
