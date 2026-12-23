using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Draws the demo's global Screenpack fade above the live battlefield.</summary>
internal sealed class DemoMatchPresentation
{
    private readonly Node host;
    private readonly GodotScreenpackMenu menu;
    private readonly ScreenpackDemoTiming timing;
    private ColorRect? overlay;
    private bool cancel;
    private readonly BehaviorAcceptanceRun? acceptance;

    public DemoMatchPresentation(Node host, ScreenpackDemoSettings settings, GodotScreenpackMenu menu,
        BehaviorAcceptanceRun? acceptance)
    {
        this.acceptance = acceptance;
        this.host = host;
        this.menu = menu;
        timing = new(settings, menu.FadeAnimationLength);
    }

    public bool Active => timing.Active;

    public void RequestCancellation() => cancel = true;

    public bool Advance()
    {
        bool ended = timing.Advance(cancel);
        acceptance?.ObserveDemoUiAction();
        cancel = false;
        if (timing.Sound is { } sound) menu.PlayCue(sound);
        if (ended || (timing.Alpha == 0 && timing.AnimationTick is null))
        {
            overlay?.Hide();
            return ended;
        }
        if (overlay is null)
        {
            overlay = new ColorRect
            {
                Name = "DemoFade", ZIndex = 4096, ZAsRelative = false,
                MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            overlay.Draw += DrawAnimation;
            host.AddChild(overlay);
            overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        var style = timing.Style;
        overlay.Color = Color.Color8(style.Red, style.Green, style.Blue, timing.Alpha);
        overlay.Show();
        overlay.QueueRedraw();
        return false;
    }

    private void DrawAnimation()
    {
        if (timing.AnimationTick is { } tick && overlay is { } cover)
            menu.DrawThemeFade(cover, timing.Style, tick);
    }

    public void Dispose()
    {
        overlay?.Hide();
        overlay?.QueueFree();
    }
}
