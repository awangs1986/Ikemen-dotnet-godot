// Ikemen GO v1.0.0 system.go drawDebugText and external/script/debug.lua debug hotkeys.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Numerics = System.Numerics;

namespace Ikemen.Godot;

/// <summary>Draws the selected fighter's authored clipboard in the desktop match debug display.</summary>
public sealed class GodotFightClipboard
{
    private readonly Control surface = new();
    private readonly GodotScreenpackText text;
    private readonly DesktopDebugDisplaySettings settings;
    private readonly ScreenpackTextStyle style;
    private CombatFrame? frame;
    private readonly DesktopDebugClipboardSelection selection;
    private float pixel = 1;

    public bool Visible => settings.Enabled && selection.Visible;

    /// <summary>Optional provider for the debug <c>engineInfo()</c> line (debug.lua:206).</summary>
    public System.Func<string>? EngineInfo { get; set; }

    public GodotFightClipboard(Node parent, DesktopStartupPlan startup, DesktopDebugClipboardSelection? selection = null)
    {
        this.selection = selection ?? new();
        settings = DesktopDebugDisplaySettings.Load(startup);
        text = new(startup);
        style = new(new(true, -1, settings.Font, 0, 1, 255, 255, 255, 255, -1),
            Numerics.Vector2.Zero, new(settings.FontScale), new(320, 240), 0, null);
        surface.MouseFilter = Control.MouseFilterEnum.Ignore;
        surface.ZIndex = GodotFightDrawOrder.Hud + 1;
        surface.Draw += Draw;
        parent.AddChild(surface);
    }

    public void Present(CombatFrame next, Vector2 size, float canvasScale)
    {
        frame = next;
        surface.Size = size;
        pixel = 1 / canvasScale;
        if (selection.Visible) surface.QueueRedraw();
    }

    public bool HandleInput(InputEvent input)
    {
        if (!settings.Enabled || input is not InputEventKey { Pressed: true, Echo: false, AltPressed: false, MetaPressed: false } key ||
            key.PhysicalKeycode != Key.D && key.Keycode != Key.D) return false;
        if (key.CtrlPressed) selection.Cycle(frame, key.ShiftPressed);
        else if (key.ShiftPressed) selection.Toggle();
        else return false;
        surface.QueueRedraw();
        return true;
    }

    private void Draw()
    {
        if (!selection.Visible || settings.ClipboardRows <= 0 || string.IsNullOrWhiteSpace(settings.Font)) return;
        string? header = EngineInfo?.Invoke();
        var rows = selection.Current(frame)?.DebugClipboard;
        if (header is null && rows is null) return;
        float step = text.FontHeight(style) * settings.FontScale * pixel;
        int extraRows = header is null ? 0 : 1;
        float y = surface.Size.Y - pixel - (settings.ClipboardRows - 1 + extraRows) * step;
        if (header is not null)
        {
            text.Draw(surface, style, header, new(pixel, y), pixel);
            y += step;
        }
        if (rows is null) return;
        foreach (string row in rows)
        {
            text.Draw(surface, style, row, new(pixel, y), pixel);
            y += step;
        }
    }
}
