// Ikemen GO v1.0.0 fightscreen.go: FightScreenFace and FightScreenName.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Displays the active fighters and Turns teammates in the authored fight screen layout.</summary>
public sealed class GodotFightIdentity : IDisposable
{
    private readonly MotifVector localSize;
    private readonly Dictionary<int, FaceView> faces = new();
    private readonly Dictionary<int, NameView> names = new();
    private readonly List<TurnsGroup<FaceView>> turnsFaces = new();
    private readonly List<TurnsGroup<NameView>> turnsNames = new();
    private readonly MatchDefinition match;
    private readonly GodotScreenpackSprite? sprites;
    private readonly GodotScreenpackText text;
    private long lastFrame = long.MinValue;
    private int lastTick, round, animationTick = -1;

    private GodotFightIdentity(Node parent, DesktopStartupPlan startup, MatchDefinition match,
        FightScreenIdentity definition, int firstPalette, int secondPalette)
    {
        this.match = match;
        localSize = definition.LocalSize;
        sprites = definition.Sprites is { } archive ? new GodotScreenpackSprite(archive, definition.Actions) : null;
        text = new GodotScreenpackText(startup);
        // The engine draws both faces before either name on a shared layer.
        bool filter = definition.FilterTrueColor;
        foreach (int slot in definition.Faces.Select(face => face.Slot).Concat(definition.TurnsFaces.Select(team => team.Slot)).Distinct())
        {
            if (definition.TurnsFaces.FirstOrDefault(team => team.Slot == slot) is { } team)
                turnsFaces.Add(new(slot, team.Spacing, team.HideDefeated, CreatePositions(slot, () =>
                    new FaceView(parent, team.Style, sprites, match, slot, firstPalette, secondPalette, localSize.X, filter, teammate: true))));
            if (definition.Faces.FirstOrDefault(face => face.Slot == slot).Style is { } style)
                faces.Add(slot, new(parent, style, sprites, match, slot, firstPalette, secondPalette, localSize.X, filter));
        }
        foreach (int slot in definition.Names.Select(name => name.Slot).Concat(definition.TurnsNames.Select(team => team.Slot)).Distinct())
        {
            if (definition.TurnsNames.FirstOrDefault(team => team.Slot == slot) is { } team)
                turnsNames.Add(new(slot, team.Spacing, team.HideDefeated, CreatePositions(slot, () =>
                    new NameView(parent, team.Style, sprites, text, filter))));
            if (definition.Names.FirstOrDefault(name => name.Slot == slot).Style is { } style)
                names.Add(slot, new(parent, style, sprites, text, filter));
        }

        TView[] CreatePositions<TView>(int slot, Func<TView> create)
        {
            var reserves = slot == 1 ? match.Setup.Player1TurnsReserves : match.Setup.Player2TurnsReserves;
            var positions = new TView[reserves!.Count];
            // The outermost teammate draws first when its art overlaps the next slot.
            for (int i = positions.Length - 1; i >= 0; i--)
                positions[i] = create();
            return positions;
        }
    }

    public void Dispose()
    {
        foreach (var face in faces.Values) face.Dispose();
        foreach (var team in turnsFaces)
            foreach (var view in team.Views) view.Dispose();
        sprites?.Dispose();
        text.Dispose();
    }

    public static GodotFightIdentity? Load(Node parent, DesktopStartupPlan startup, MatchDefinition match,
        int firstPalette, int secondPalette) =>
        Load(parent, startup, match, new FightScreenContent(startup, match), firstPalette, secondPalette);

    public static GodotFightIdentity? Load(Node parent, DesktopStartupPlan startup, MatchDefinition match,
        FightScreenContent content, int firstPalette, int secondPalette) =>
        FightScreenIdentity.Load(content) is { } definition
            ? new(parent, startup, match, definition, firstPalette, secondPalette) : null;

    public void Present(CombatFrame frame, Vector2 size)
    {
        if (size.X <= 0 || size.Y <= 0) return;
        if (frame.Frame != lastFrame || frame.Tick != lastTick || frame.Round.Number != round)
        {
            animationTick = frame.Round.Number == round ? animationTick + 1 : 0;
            (lastFrame, lastTick, round) = (frame.Frame, frame.Tick, frame.Round.Number);
        }

        var viewport = new FightScreenViewport(localSize, size, frame.AllPalette);
        float brightness = frame.SuperPauseBrightness ?? 1;
        bool visible = !frame.HideBars && !frame.HideHud;
        foreach (var team in turnsFaces)
        {
            var lead = team.Slot == 1 ? frame.Player1 : frame.Player2;
            int knockedOut = match.GetTurnsHudKnockoutCount(team.Slot, lead.Team?.MemberIndex ?? 0);
            for (int position = 0; position < team.Views.Length; position++)
            {
                int member = team.MemberAt(position, knockedOut);
                team.Views[position].PresentTeammate(team.Slot, member, member < knockedOut, position * team.Spacing,
                    viewport, animationTick, brightness, visible && !lead.HideFace && member >= 0);
            }
        }
        foreach (var team in turnsNames)
        {
            var lead = team.Slot == 1 ? frame.Player1 : frame.Player2;
            int knockedOut = match.GetTurnsHudKnockoutCount(team.Slot, lead.Team?.MemberIndex ?? 0);
            for (int position = 0; position < team.Views.Length; position++)
            {
                int member = team.MemberAt(position, knockedOut);
                string name = member < 0 ? "" : match.GetHudFighter(team.Slot, member).Name;
                team.Views[position].Present(name, position * team.Spacing,
                    viewport, animationTick, brightness, visible && !lead.HideName && member >= 0);
            }
        }
        foreach (var (slot, face) in faces)
            if (GodotFightTeamOrder.FighterAt(frame, slot) is { } fighter)
                face.Present(fighter, viewport, animationTick, brightness, visible);
        foreach (var (slot, name) in names)
            if (GodotFightTeamOrder.FighterAt(frame, slot) is { } fighter)
            {
                var identity = fighter.Slot > 2 || fighter.Tag.HasValue ? match.GetHudFighter(fighter.Slot)
                    : match.GetHudFighter(fighter.Slot, fighter.Team?.MemberIndex ?? 0);
                name.Present(fighter, fighter.LiveLifebarName ?? identity.Name, viewport, animationTick, brightness, visible);
            }
    }

    private sealed record TurnsGroup<TView>(int Slot, MotifVector Spacing, bool HideDefeated, TView[] Views)
    {
        // Start after the active member, then wrap to the defeated members.
        public int MemberAt(int position, int knockedOut) =>
            HideDefeated && position >= Views.Length - knockedOut ? -1 : (position + knockedOut + 1) % (Views.Length + 1);
    }

    private sealed class FaceView : IDisposable
    {
        private readonly Node2D container = new();
        private readonly FightScreenFace style;
        private readonly List<Artwork> backgrounds = new();
        private sealed record Portrait(GodotFightArt Canvas, GodotScreenpackSprite Sprite, int Palette, float Ratio);
        private readonly Dictionary<(int Slot, int Reserve), Portrait> portraits = new();
        private readonly Artwork? knockout, top;
        private Portrait? shownPortrait;

        public FaceView(Node parent, FightScreenFace style, GodotScreenpackSprite? sprites, MatchDefinition match,
            int slot, int firstPalette, int secondPalette, float localWidth, bool filter, bool teammate = false)
        {
            this.style = style;
            parent.AddChild(container);
            foreach (var background in style.Background)
                if (Artwork.Create(container, sprites, background, filter) is { } art) backgrounds.Add(art);
            if (style.Portrait is { } face)
            {
                int side = slot % 2;
                bool tag = (side == 1 ? match.Setup.Player1TagPartners : match.Setup.Player2TagPartners) is not null;
                IEnumerable<int> candidates = tag ? match.ActivePlayerSlots.Where(candidate => candidate % 2 == side) : [slot];
                foreach (int candidate in candidates)
                {
                    var reserves = candidate switch
                    {
                        1 => match.Setup.Player1TurnsReserves,
                        2 => match.Setup.Player2TurnsReserves,
                        _ => null
                    };
                    int palette = candidate switch { 1 => firstPalette, 2 => secondPalette, _ => match.GetFighterSource(candidate).Palette ?? 1 };
                    for (int index = 0; index <= (reserves?.Count ?? 0); index++)
                    {
                        var fighter = candidate > 2 ? match.GetHudFighter(candidate) : match.GetHudFighter(candidate, index);
                        if (fighter.Sprites is not { } character ||
                            character.Find(unchecked((ushort)face.Sprite.Group), unchecked((ushort)face.Sprite.Number)) is null)
                            continue;
                        var portraitSprites = new GodotScreenpackSprite(character);
                        var canvas = new GodotFightArt(container, portraitSprites, filter);
                        portraits.Add((candidate, index), new(canvas, portraitSprites, index == 0 ? palette : reserves![index - 1].Palette ?? 1,
                            fighter.PortraitScale * localWidth / 320));
                    }
                }
                if (!teammate) knockout = Artwork.Create(container, sprites, style.Knockout, filter);
            }
            top = Artwork.Create(container, sprites, style.Top, filter);
            if (teammate) knockout = Artwork.Create(container, sprites, style.Knockout, filter);
        }

        public void Dispose()
        {
            foreach (var portrait in portraits.Values) portrait.Sprite.Dispose();
            portraits.Clear();
        }

        public void Present(FighterFrame fighter, FightScreenViewport viewport, int tick, float brightness, bool visible)
        {
            container.Visible = visible && !fighter.HideFace;
            if (!container.Visible) return;
            var anchor = viewport.At(new(style.Position.X, style.Position.Y));
            var tint = GodotFightBrightness.OpaqueTint(brightness);
            foreach (var background in backgrounds) background.Present(viewport, anchor, tick, tint);
            int reserve = fighter.Slot > 2 || fighter.Tag.HasValue ? 0 : fighter.Team?.MemberIndex ?? 0;
            var remap = style.SharePalette ? fighter.PaletteRemap : SpritePaletteMap.Native;
            var palfx = style.SharePaletteEffect ? fighter.PaletteEffect : null;
            var portraitTint = style.ShareDarkening && fighter.IgnoreSuperPauseDarkening ? Colors.White : tint;
            if (ShowPortrait(fighter.Slot, reserve, viewport, anchor, remap, palfx, portraitTint) && !fighter.Recovery.Alive)
                knockout?.Present(viewport, anchor, tick, portraitTint);
            else knockout?.Canvas.Hide();
            top?.Present(viewport, anchor, tick, tint);
        }

        public void PresentTeammate(int slot, int member, bool defeated, MotifVector offset,
            FightScreenViewport viewport, int tick, float brightness, bool visible)
        {
            container.Visible = visible;
            if (!visible) return;
            var anchor = viewport.At(new(style.Position.X + offset.X, style.Position.Y + offset.Y));
            var tint = GodotFightBrightness.OpaqueTint(brightness);
            foreach (var background in backgrounds) background.Present(viewport, anchor, tick, tint);
            ShowPortrait(slot, member, viewport, anchor, style.SharePalette ? null : SpritePaletteMap.Native, null, tint);
            top?.Present(viewport, anchor, tick, tint);
            if (defeated) knockout?.Present(viewport, anchor, tick, tint);
            else knockout?.Canvas.Hide();
        }

        private bool ShowPortrait(int slot, int member, FightScreenViewport viewport, Vector2 anchor,
            SpritePaletteMap? remap, FighterPaletteEffect? effect, Color tint)
        {
            var portrait = portraits.GetValueOrDefault((slot, member));
            if (shownPortrait != portrait) shownPortrait?.Canvas.Hide();
            shownPortrait = portrait;
            if (portrait is null || style.Portrait is not { } face) return false;
            portrait.Canvas.ShowPortrait(face, viewport, anchor, portrait.Ratio, portrait.Palette, remap, effect, tint);
            return true;
        }
    }

    private sealed class NameView
    {
        private readonly Node2D container = new();
        private readonly FightScreenName style;
        private readonly Artwork? background, top;
        private readonly Control? clip, canvas;
        private Vector2 anchor;
        private float scale;
        private string name = "";

        public NameView(Node parent, FightScreenName style, GodotScreenpackSprite? sprites, GodotScreenpackText fonts,
            bool filter)
        {
            this.style = style;
            parent.AddChild(container);
            background = Artwork.Create(container, sprites, style.Background, filter);
            if (style.Text is { } text)
            {
                clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
                GodotFightDrawOrder.PlaceHud(clip, text.Layer);
                canvas = new() { MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
                container.AddChild(clip);
                clip.AddChild(canvas);
                if (filter && fonts.IsBitmap(text))
                {
                    CanvasItemMaterial? material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };
                    canvas.Material = material;
                    canvas.TreeExiting += () =>
                    {
                        if (GodotObject.IsInstanceValid(canvas)) canvas.Material = null;
                        var owned = material;
                        material = null;
                        owned?.Dispose();
                    };
                }
                canvas.Draw += () => fonts.DrawFightName(canvas, text, name, anchor, scale, filter);
            }
            top = Artwork.Create(container, sprites, style.Top, filter);
        }

        public void Present(FighterFrame fighter, string activeName, FightScreenViewport viewport, int tick, float brightness, bool visible) =>
            Present(activeName, MotifVector.Zero, viewport, tick, brightness, visible && !fighter.HideName);

        public void Present(string activeName, MotifVector offset, FightScreenViewport viewport, int tick, float brightness, bool visible)
        {
            name = activeName;
            container.Visible = visible;
            if (!container.Visible) return;
            var position = viewport.At(new(style.Position.X + offset.X, style.Position.Y + offset.Y));
            var tint = GodotFightBrightness.OpaqueTint(brightness);
            background?.Present(viewport, position, tick, tint);
            if (clip is not null && canvas is not null && style.Text is { } text)
            {
                var area = viewport.Screen.Intersection(viewport.Window(text.Window));
                clip.Visible = area.HasArea();
                clip.Position = area.Position;
                clip.Size = canvas.Size = area.Size;
                (anchor, scale) = (position - area.Position, viewport.Scale);
                canvas.QueueRedraw();
            }
            top?.Present(viewport, position, tick, tint);
        }
    }

    private sealed record Artwork(GodotFightArt Canvas, FightLifeBarArt Style)
    {
        public static Artwork? Create(Node parent, GodotScreenpackSprite? sprites, FightLifeBarArt? art, bool filter) =>
            sprites is not null && art is not null ? new(new(parent, sprites, filter), art) : null;

        public void Present(FightScreenViewport viewport, Vector2 anchor, int tick, Color tint) =>
            Canvas.Show(Style, viewport, anchor, viewport.Window(Style.Window), tick, Vector2.One, tint);
    }
}
