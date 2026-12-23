using System;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Draws the Screenpack's continue elements over the completed match.</summary>
public sealed class GodotScreenpackContinue
{
    private readonly ContinuePlayback playback;
    private readonly ColorRect fade;
    private readonly Action? redrawText;
    private readonly Control? counterCanvas;

    /// <summary>Use the presenter's own motif bank for the two fade clocks, not the fighter pose length.</summary>
    public static ContinuePlayback CreatePlayback(ScreenpackContinue layout, int credits, GodotScreenpackSprite sprites) =>
        new(layout, credits, sprites.AnimationLength);

    public GodotScreenpackContinue(Control surface, DesktopStartupPlan startup, ScreenpackContinue layout,
        ContinuePlayback playback, GodotScreenpackSprite sprites)
    {
        this.playback = playback;
        surface.ZIndex = GodotFightDrawOrder.Hud + 16;
        var overlay = new Control { ZIndex = -3, MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        GodotScreenpackMenuFooter.AttachOverlay(overlay, layout.Overlay, "ContinueOverlay");

        var text = new GodotScreenpackText(startup);
        Action? refresh = null;
        if (layout.Legacy)
        {
            DrawText(layout.Prompt, "ContinuePrompt");
            DrawText(layout.Yes, "ContinueYes", () => !playback.YesSelected ? layout.Yes.Text : "");
            DrawText(layout.ActiveYes, "ContinueActiveYes", () => playback.YesSelected ? layout.ActiveYes.Text : "");
            DrawText(layout.No, "ContinueNo", () => playback.YesSelected ? layout.No.Text : "");
            DrawText(layout.ActiveNo, "ContinueActiveNo", () => !playback.YesSelected ? layout.ActiveNo.Text : "");
        }
        else
        {
            var projection = new GodotScreenpackProjection();
            surface.TreeExiting += projection.Dispose;
            var counter = layout.Counter;
            var counterSprites = sprites.ForSingleAnimation(surface);
            counterCanvas = GodotScreenpackCanvas.Add(surface, surface, counter.Window, counter.LocalSize, counter.Layer,
                (canvas, origin) =>
                {
                    if (!playback.ShowCounter) return;
                    var viewport = GodotScreenpackViewport.ForAnimation(surface.Size, counter.LocalSize);
                    counterSprites.DrawLayer(projection, canvas, counter.Sprite, viewport.At(Vector2.Zero) - origin,
                        viewport.Scale, playback.CounterTick, airTransform: true);
                });
            counterCanvas.Name = "ContinueCounter";
        }

        DrawText(layout.CreditLabel, "ContinueCredits", () => playback.ShowCredits ? layout.CreditsCaption(playback.Credits) : "");
        fade = new() { Name = "ContinueFade", ZIndex = 4096, ZAsRelative = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        fade.Draw += () =>
        {
            if (playback.FadeAnimationTick is not { } tick || fade.Size.X <= 0 || fade.Size.Y <= 0) return;
            var style = playback.FadeStyle;
            var viewport = GodotScreenpackViewport.ForAnimation(fade.Size, style.AnimationLocalSize);
            sprites.DrawAnimation(fade, style.Animation, viewport.At(Vector2.Zero), viewport.Scale, tick);
        };
        surface.AddChild(fade);
        fade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        redrawText = refresh;
        Present();

        void DrawText(ScreenpackFooterText caption, string name, Func<string>? content = null) =>
            refresh += GodotScreenpackMenuFooter.AttachText(surface, caption, text, name, content);
    }

    public void Present()
    {
        redrawText?.Invoke();
        counterCanvas?.QueueRedraw();
        var style = playback.FadeStyle;
        fade.Color = Color.Color8(style.Red, style.Green, style.Blue, playback.FadeAlpha);
        fade.QueueRedraw();
    }
}
