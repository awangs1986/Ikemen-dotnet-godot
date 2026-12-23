using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Draws the authored stage frame, portrait and caption on the selection or VS screen.</summary>
public sealed class GodotScreenpackStagePreview
{
    private readonly Control surface;
    private readonly ScreenpackStagePreviewLayout layout;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly GodotScreenpackText text;
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly GodotScreenpackProjection projection = new();
    private readonly Dictionary<ScreenpackStagePortrait, GodotScreenpackSprite?> stages = new();
    private readonly List<Control> canvases = new();
    private ScreenpackStagePortrait? stage;
    private int tick, portraitTick, number;
    private bool selected, loading;

    public GodotScreenpackStagePreview(Control surface, DesktopStartupPlan startup,
        ScreenpackStagePreviewLayout layout, GodotScreenpackSprite motifSprites, ScreenpackSelectionAssets? selectionAssets = null)
    {
        this.surface = surface;
        this.layout = layout;
        this.motifSprites = motifSprites;
        this.selectionAssets = selectionAssets;
        text = new(startup);
        surface.TreeExiting += () =>
        {
            projection.Dispose();
            text.Dispose();
            foreach (var sprite in stages.Values) sprite?.Dispose();
            stages.Clear();
        };
        AddArt(layout.Background, (canvas, origin) => DrawMotif(canvas, origin, layout.Background));
        AddArt(layout.RandomPortrait, (canvas, origin) =>
        {
            if (stage is null) DrawMotif(canvas, origin, layout.RandomPortrait);
        });
        AddArt(layout.Portrait, DrawPortrait);
        if (selectionAssets is not null && layout.LoadingPortrait is { } placeholder)
            AddArt(placeholder, (canvas, origin) => { if (loading) DrawMotif(canvas, origin, placeholder); });
        AddPlane(layout.Text.Window, layout.Text.LocalSize, layout.Text.Layer, DrawCaption).Name = "ScreenpackStageCaption";
    }

    public void Present(int stageNumber, ScreenpackStagePortrait? portrait, bool done = false)
    {
        bool pending = portrait is not null && selectionAssets?.StagePending(portrait.Path) == true;
        if (number != stageNumber || stage != portrait || loading != pending) portraitTick = 0;
        else portraitTick++;
        number = stageNumber;
        stage = portrait;
        loading = pending;
        if (!pending && portrait is not null && !stages.ContainsKey(portrait))
        {
            var assets = selectionAssets?.Stage(portrait.Path) ?? portrait;
            var actions = layout.Portrait.Sprite.Animation >= 0 ? assets.Actions : null;
            stages.Add(portrait, assets.Sprites is { } sprites ? new(sprites, actions) : null);
        }
        selected = done;
        tick++;
        foreach (var canvas in canvases) canvas.QueueRedraw();
    }

    private void DrawMotif(Control canvas, Vector2 origin, ScreenpackSelectSpriteStyle art)
    {
        var viewport = new GodotScreenpackViewport(surface.Size, art.LocalSize);
        motifSprites.DrawLayer(projection, canvas, art.Sprite, viewport.At(Vector(layout.Position)) - origin,
            viewport.Scale, tick);
    }

    private void DrawPortrait(Control canvas, Vector2 origin)
    {
        if (stage is null || loading) return;
        if (!stages.TryGetValue(stage, out var drawing) || drawing is null) return;
        var art = layout.Portrait;
        var viewport = new GodotScreenpackViewport(surface.Size, art.LocalSize);
        var style = art.Sprite with { Scale = art.Sprite.Scale * (stage.PortraitScale * art.LocalSize.X / stage.LocalWidth) };
        drawing.DrawLayer(projection, canvas, style, viewport.At(Vector(layout.Position)) - origin, viewport.Scale, portraitTick);
    }

    private void DrawCaption(Control canvas, Vector2 origin)
    {
        var style = layout.CaptionStyleAt(tick, selected);
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        text.Draw(canvas, style, layout.Caption(number, stage), viewport.At(Vector(layout.Position)) - origin, viewport.Scale);
    }

    private void AddArt(ScreenpackSelectSpriteStyle art, Action<Control, Vector2> draw)
    {
        if (art.HasArt) AddPlane(art.Window, art.LocalSize, art.Layer, draw);
    }

    private Control AddPlane(ScreenpackMenuWindow? clip, MotifVector localSize, int layer, Action<Control, Vector2> draw)
    {
        var canvas = GodotScreenpackCanvas.Add(surface, surface, clip, localSize, layer, draw);
        canvases.Add(canvas);
        return canvas;
    }

    private static Vector2 Vector(MotifVector vector) => new(vector.X, vector.Y);
}
