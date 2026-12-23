using System;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Draws the authored result screen over the settled fight on the motif clock.</summary>
public sealed class GodotScreenpackResults
{
    private readonly ScreenpackMatchResults layout;
    private readonly GodotScreenpackSprite sprites;
    private readonly Action<ScreenpackSoundCue> playCue;
    private readonly ColorRect fadeCover;
    private readonly CanvasItem? caption;
    private ScreenpackColorFade fade;

    public GodotScreenpackResults(Control surface, ScreenpackAssets assets, ScreenpackMatchResults layout,
        Action<ScreenpackSoundCue> playCue)
    {
        this.layout = layout;
        this.playCue = playCue;
        sprites = new(assets);

        surface.ZIndex = GodotFightDrawOrder.Hud + 16;
        GodotScreenpackMenuFooter.AttachOverlay(surface, layout.Overlay, "ResultsOverlay");
        GodotScreenpackMenuFooter.AttachText(surface, layout.Caption, new(assets.Startup), "ScreenpackResultsText");
        caption = surface.GetNodeOrNull<CanvasItem>("ScreenpackResultsText");
        fadeCover = new() { Name = "ResultsFade", ZIndex = 4096, ZAsRelative = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        fadeCover.Draw += DrawFadeAnimation;
        surface.AddChild(fadeCover);
        fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        fade = CreateFade(layout.Fades.Enter, entering: true);
        Present();
    }

    public int Tick { get; private set; }
    private ScreenpackFadeStyle Style => fade.IsEntering ? layout.Fades.Enter : layout.Fades.Leave;

    public bool Advance(bool cancel)
    {
        if (fade.IsEntering && (cancel || Tick == layout.ShowTime))
        {
            fade = CreateFade(layout.Fades.Leave, entering: false);
        }
        else
        {
            fade.Advance();
        }
        if (!fade.IsEntering && !fade.IsFading) return true;
        Tick++;
        Present();
        return false;
    }

    private ScreenpackColorFade CreateFade(ScreenpackFadeStyle style, bool entering)
    {
        var effect = new ScreenpackColorFade(style, entering, style.Animation < 0 ? 0 : sprites.AnimationLength(style.Animation));
        if (effect.IsActive) playCue(style.Sound);
        return effect;
    }

    private void Present()
    {
        if (caption is not null && Tick < layout.CaptionTime) caption.Hide();
        else caption?.Show();
        var style = Style;
        fadeCover.Color = Color.Color8(style.Red, style.Green, style.Blue, fade.Alpha);
        fadeCover.QueueRedraw();
    }

    private void DrawFadeAnimation()
    {
        if (fade.AnimationTick is not { } tick || !fadeCover.Size.IsFinite() || fadeCover.Size.X <= 0 || fadeCover.Size.Y <= 0) return;
        var localSize = Style.AnimationLocalSize;
        if (localSize.X <= 0 || localSize.Y <= 0) localSize = layout.Caption.Style.LocalSize;
        var viewport = GodotScreenpackViewport.ForAnimation(fadeCover.Size, localSize);
        sprites.DrawAnimation(fadeCover, Style.Animation, viewport.At(Vector2.Zero), viewport.Scale, tick);
    }
}
