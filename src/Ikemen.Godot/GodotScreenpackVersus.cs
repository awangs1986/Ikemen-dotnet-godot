using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

public sealed record ScreenpackVersusFighter(SelectRosterCharacter Character, SelectPortraits? Portraits, int Palette);

public readonly record struct ScreenpackVersusOrderState(int Members, int Confirmed, bool? ButtonHintsDone);

/// <summary>Renders the picked fighters and stage over the authored pre-match background.</summary>
public sealed class GodotScreenpackVersus
{
    private readonly Control surface;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackStagePreview stagePreview;
    private readonly GodotScreenpackProjection projection = new();
    private readonly List<Control> portraits = new();
    private readonly List<GodotScreenpackSprite> fighterSprites = new();
    private readonly Control fighterLayers;
    private readonly ScreenpackStagePortrait stage;
    private readonly int stageNumber;
    private readonly ScreenpackVersusLayout layout;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly bool filterTrueColor;
    private Control? orderCanvas, timerCanvas;
    private ScreenpackVersusOrderState firstOrder, secondOrder;
    private int? timerFrame;
    private int tick;
    private bool disposed;

    public GodotScreenpackVersus(Control surface, DesktopStartupPlan startup, ScreenpackVersusLayout layout,
        SelectRosterCharacter first, SelectPortraits firstArt, int firstPalette,
        SelectRosterCharacter second, SelectPortraits secondArt, int secondPalette,
        ScreenpackStagePortrait stage, GodotScreenpackSprite motifSprites, int stageNumber = 0, int? matchNumber = null,
        ScreenpackSelectionAssets? selectionAssets = null)
        : this(surface, startup, layout, [new(first, firstArt, firstPalette)], [new(second, secondArt, secondPalette)],
            stage, motifSprites, stageNumber, matchNumber, selectionAssets)
    {
    }

    public GodotScreenpackVersus(Control surface, DesktopStartupPlan startup, ScreenpackVersusLayout layout,
        IReadOnlyList<ScreenpackVersusFighter> first, IReadOnlyList<ScreenpackVersusFighter> second,
        ScreenpackStagePortrait stage, GodotScreenpackSprite motifSprites, int stageNumber = 0, int? matchNumber = null,
        ScreenpackSelectionAssets? selectionAssets = null)
    {
        this.surface = surface;
        this.layout = layout;
        this.stage = stage;
        this.stageNumber = stageNumber;
        this.motifSprites = motifSprites;
        this.selectionAssets = selectionAssets;
        filterTrueColor = startup.Configuration.FilterTrueColorSprites;
        text = new(startup);
        surface.TreeExiting += () =>
        {
            if (disposed) return;
            disposed = true;
            foreach (var canvas in portraits)
                if (GodotObject.IsInstanceValid(canvas)) projection.ClearMaterial(canvas);
            if (orderCanvas is not null && GodotObject.IsInstanceValid(orderCanvas)) projection.ClearMaterial(orderCanvas);
            projection.Dispose();
            foreach (var sprite in fighterSprites) sprite.Dispose();
            fighterSprites.Clear();
            text.Dispose();
        };
        fighterLayers = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(fighterLayers);
        fighterLayers.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        stagePreview = new(surface, startup, layout.Stage, motifSprites, selectionAssets);
        selectionAssets?.PrioritizeStage(stage.Path);
        PresentTeams(first, second);
        stagePreview.Present(stageNumber, stage, done: true);
        if (matchNumber is { } number && layout.Match is { } match)
            AddText(match, layout.MatchCaption(number));
    }

    public void PresentTeams(IReadOnlyList<ScreenpackVersusFighter> first, IReadOnlyList<ScreenpackVersusFighter> second,
        bool firstConfirmed = false, bool secondConfirmed = false)
    {
        foreach (var layer in fighterLayers.GetChildren())
        {
            fighterLayers.RemoveChild(layer);
            layer.QueueFree();
        }
        foreach (var canvas in portraits)
            if (GodotObject.IsInstanceValid(canvas)) projection.ClearMaterial(canvas);
        portraits.Clear();
        foreach (var sprite in fighterSprites) sprite.Dispose();
        fighterSprites.Clear();
        if (selectionAssets is { } assets)
        {
            foreach (var fighter in first)
                if (fighter.Character.DefinitionPath is { } path) assets.PrioritizeCharacter(path);
            foreach (var fighter in second)
                if (fighter.Character.DefinitionPath is { } path) assets.PrioritizeCharacter(path);
        }
        AddTeam(layout.Player1, first, firstConfirmed);
        AddTeam(layout.Player2, second, secondConfirmed);
    }

    public void PresentOrder(ScreenpackVersusOrderState first, ScreenpackVersusOrderState second, int? elapsedTicks)
    {
        firstOrder = first;
        secondOrder = second;
        timerFrame = elapsedTicks;
        if (orderCanvas is null)
        {
            orderCanvas = GodotScreenpackCanvas.Add(surface, surface, null, layout.Player1.Portrait.LocalSize, 0, DrawOrder);
            orderCanvas.Name = "ScreenpackVersusOrder";
        }
        orderCanvas.QueueRedraw();
        if (layout.OrderTimer is { } timer)
        {
            if (timerCanvas is null)
            {
                timerCanvas = GodotScreenpackCanvas.Add(surface, surface, timer.Style.Window,
                    timer.Style.LocalSize, timer.Style.Layer, DrawTimer);
                timerCanvas.Name = "ScreenpackVersusOrderTimer";
            }
            timerCanvas.QueueRedraw();
        }
    }

    public void Advance()
    {
        tick++;
        foreach (var portrait in portraits) portrait.QueueRedraw();
        stagePreview.Present(stageNumber, stage, done: true);
        orderCanvas?.QueueRedraw();
    }

    private void DrawOrder(Control canvas, Vector2 origin)
    {
        DrawSide(layout.Player1, firstOrder);
        DrawSide(layout.Player2, secondOrder);

        void DrawSide(ScreenpackVersusPlayerLayout appearance, ScreenpackVersusOrderState order)
        {
            if (order.Members == 0 || appearance.OrderArtwork.Count == 0) return;
            var viewport = new GodotScreenpackViewport(surface.Size, appearance.Portrait.LocalSize);
            var anchor = viewport.At(Vector2.Zero) - origin;
            int count = Math.Min(appearance.PortraitCapacity, order.Members);
            for (int index = 0; index < count; index++)
            {
                var art = appearance.OrderArtwork[index < appearance.OrderArtwork.Count ? index : 0];
                var value = index < order.Confirmed ? art.Filled : art.Empty;
                motifSprites.DrawLayer(projection, canvas, value with { Offset = value.Offset + index * appearance.OrderValueSpacing },
                    anchor, viewport.Scale, tick);
                if (order.ButtonHintsDone is { } done)
                {
                    var button = done ? art.DoneButton : art.Button;
                    var seat = appearance.MemberPortrait(index, order.Members, done).Sprite.Offset;
                    motifSprites.DrawLayer(projection, canvas, button with { Offset = button.Offset + seat },
                        anchor, viewport.Scale, tick);
                }
            }
        }
    }

    private void DrawTimer(Control canvas, Vector2 origin)
    {
        if (timerFrame is not { } elapsed || layout.OrderTimer is not { } timer || timer.Caption(elapsed) is not { } caption)
            return;
        var viewport = new GodotScreenpackViewport(surface.Size, timer.Style.LocalSize);
        text.Draw(canvas, timer.Style, caption, viewport.At(Vector2.Zero) - origin, viewport.Scale);
    }

    private void AddTeam(ScreenpackVersusPlayerLayout appearance, IReadOnlyList<ScreenpackVersusFighter> members,
        bool confirmed)
    {
        // start.f_drawPortraits submits face2 first, even when the primary capacity is zero.
        if (appearance.SecondaryPortrait is { } secondary)
        {
            for (int member = Math.Min(secondary.Capacity, members.Count) - 1; member >= 0; member--)
                AddPortrait(secondary.MemberPortrait(member, members.Count), null, members[member], secondary.ApplyPalette);
        }
        for (int member = Math.Min(appearance.PortraitCapacity, members.Count) - 1; member >= 0; member--)
            AddPortrait(appearance.MemberPortrait(member, members.Count, confirmed),
                appearance.MemberLoadingPortrait(member, members.Count), members[member], appearance.ApplyPalette);
        for (int member = 0; member < Math.Min(appearance.NameCapacity, members.Count); member++)
        {
            var style = appearance.Name;
            var fighter = members[member].Character;
            AddText(style with { Offset = style.Offset + member * appearance.NameSpacing },
                fighter.Hidden == 2 ? "" : fighter.DisplayName, belongsToFighter: true);
        }
    }

    private void AddPortrait(ScreenpackSelectSpriteStyle portrait, ScreenpackSelectSpriteStyle? loading,
        ScreenpackVersusFighter member, bool applyPalette)
    {
        var art = member.Portraits;
        string? path = member.Character.DefinitionPath;
        var style = portrait.Sprite;
        GodotScreenpackSprite? picture = null;
        int firstReadyTick = 0;
        if (art is not null) UseArtwork(art);
        else if (loading is { } placeholder && path is not null)
        {
            AddLayer(placeholder.Window, placeholder.LocalSize, placeholder.Layer, (canvas, origin) =>
            {
                if (art is not null || selectionAssets?.Character(path) is not null) return;
                var viewport = GodotScreenpackViewport.ForAnimation(surface.Size, placeholder.LocalSize);
                motifSprites.DrawLayer(projection, canvas, placeholder.Sprite, viewport.At(Vector2.Zero) - origin,
                    viewport.Scale, tick, filterTrueColor: filterTrueColor);
            }, animate: true, belongsToFighter: true);
        }

        if (picture is null && (art is not null || path is null || selectionAssets is null)) return;
        AddLayer(portrait.Window, portrait.LocalSize, portrait.Layer, (canvas, origin) =>
        {
            if (art is null && path is not null && selectionAssets?.Character(path) is { } ready)
            {
                art = ready;
                firstReadyTick = tick;
                UseArtwork(ready);
            }
            if (picture is null) return;
            var viewport = new GodotScreenpackViewport(surface.Size, portrait.LocalSize);
            picture.DrawLayer(projection, canvas, style, viewport.At(Vector2.Zero) - origin,
                viewport.Scale, tick - firstReadyTick, applyPalette ? member.Palette : 0);
        }, animate: true, belongsToFighter: true);

        void UseArtwork(SelectPortraits ready)
        {
            if (ready.GetPreviewArchive(applyPalette) is not { } sprites) return;
            picture = new(sprites, ready.Actions);
            fighterSprites.Add(picture);
            var size = portrait.Sprite.Scale * (ready.PortraitScale * portrait.LocalSize.X / ready.LocalWidth);
            if (portrait.Sprite.Animation >= 0 && ready.HasAction(portrait.Sprite.Animation)) size *= ready.AnimationScale;
            style = style with { Scale = size };
        }
    }

    private void AddText(ScreenpackTextStyle style, string content, bool belongsToFighter = false)
    {
        AddLayer(style.Window, style.LocalSize, style.Layer, (canvas, origin) =>
        {
            var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
            text.Draw(canvas, style, content, viewport.At(Vector2.Zero) - origin, viewport.Scale);
        }, animate: false, belongsToFighter);
    }

    private void AddLayer(ScreenpackMenuWindow? clip, MotifVector localSize, int layer, Action<Control, Vector2> draw,
        bool animate, bool belongsToFighter)
    {
        var parent = belongsToFighter ? fighterLayers : surface;
        var canvas = GodotScreenpackCanvas.Add(surface, parent, clip, localSize, layer, draw);
        if (animate) portraits.Add(canvas);
    }
}
