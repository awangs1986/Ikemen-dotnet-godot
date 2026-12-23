// Ikemen GO v1.0.0 fightscreen.go: readFightScreenFace and readFightScreenName.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

public sealed record FightScreenFace(Vector2 Position, IReadOnlyList<FightLifeBarArt> Background,
    FightLifeBarArt? Portrait, FightLifeBarArt? Knockout, FightLifeBarArt? Top,
    bool SharePalette, bool SharePaletteEffect, bool ShareDarkening);

public sealed record FightScreenName(Vector2 Position, ScreenpackTextStyle? Text, FightLifeBarArt? Background,
    FightLifeBarArt? Top);

public sealed record FightScreenTeammates<TStyle>(int Slot, TStyle Style, Vector2 Spacing, bool HideDefeated);

/// <summary>Loads the face and name layouts for each side's selected mode.</summary>
public sealed record FightScreenIdentity(Vector2 LocalSize, IndexedSpriteArchive? Sprites, AirActionTable Actions,
    bool FilterTrueColor, FightScreenFace? Player1Face, FightScreenFace? Player2Face,
    FightScreenName? Player1Name, FightScreenName? Player2Name)
{
    public IReadOnlyList<(int Slot, FightScreenFace Style)> Faces { get; init; } = [];
    public IReadOnlyList<(int Slot, FightScreenName Style)> Names { get; init; } = [];
    public IReadOnlyList<FightScreenTeammates<FightScreenFace>> TurnsFaces { get; init; } = [];
    public IReadOnlyList<FightScreenTeammates<FightScreenName>> TurnsNames { get; init; } = [];

    public static FightScreenIdentity? Load(FightScreenContent content)
    {
        float fontScale = FightScreenContent.Fields(content.Section("info")).Flag("doubleres") ? .5f : 1;
        var faces = content.HudSlots("face").Select(slot => (Slot: slot, Style: ReadFace(slot)))
            .Where(face => face.Style is not null).Select(face => (face.Slot, face.Style!)).ToArray();
        var names = content.HudSlots("name").Select(slot => (Slot: slot, Style: ReadName(slot)))
            .Where(name => name.Style is not null).Select(name => (name.Slot, name.Style!)).ToArray();
        var turnsFaces = ReadTurnsLayouts<FightScreenFace>("face", ReadFace);
        var turnsNames = ReadTurnsLayouts<FightScreenName>("name", ReadName);
        if (faces.Length == 0 && names.Length == 0 && turnsFaces.Count == 0 && turnsNames.Count == 0) return null;
        return new(content.LocalSize, content.Sprites, content.Actions,
            content.Startup.Configuration.FilterTrueColorSprites,
            faces.FirstOrDefault(face => face.Slot == 1).Item2, faces.FirstOrDefault(face => face.Slot == 2).Item2,
            names.FirstOrDefault(name => name.Slot == 1).Item2, names.FirstOrDefault(name => name.Slot == 2).Item2)
        {
            Faces = Array.AsReadOnly(faces),
            Names = Array.AsReadOnly(names),
            TurnsFaces = turnsFaces,
            TurnsNames = turnsNames,
        };

        IReadOnlyList<FightScreenTeammates<TStyle>> ReadTurnsLayouts<TStyle>(string section, Func<int, bool, TStyle?> read)
            where TStyle : class
        {
            var layouts = new List<FightScreenTeammates<TStyle>>(2);
            for (int slot = 1; slot <= 2; slot++)
            {
                var reserves = slot == 1 ? content.Match.Setup.Player1TurnsReserves : content.Match.Setup.Player2TurnsReserves;
                if (reserves is not { Count: > 0 } || read(slot, true) is not { } style) continue;
                var fields = FightScreenContent.Fields(content.TeamPlayerSection(section, slot));
                var spacing = fields.IntegerVector($"p{slot}.teammate.spacing", Vector2.Zero);
                layouts.Add(new(slot, style, spacing, fields.Flag($"p{slot}.teammate.ko.hide")));
            }
            return layouts.AsReadOnly();
        }

        FightScreenFace? ReadFace(int slot, bool teammate = false)
        {
            var player = content.TeamPlayerSection("face", slot);
            if (player is null) return null;
            string prefix = teammate ? $"p{slot}.teammate." : $"p{slot}.";
            FightLifeBarArt? Artwork(string key) => Art(player, prefix + key + ".");
            var position = FightScreenLifeBars.IntegerVector(player.Get(prefix + "pos"), Vector2.Zero);
            var backgrounds = new[] { Artwork("bg"), Artwork("bg0"), Artwork("bg1"), Artwork("bg2") }
                .OfType<FightLifeBarArt>().ToArray();
            var pair = FightScreenLifeBars.IntegerVector(player.Get(prefix + "face.spr"), new(-1, 0));
            var portrait = Art(player, prefix + "face.", ((int)pair.X, (int)pair.Y));
            var top = Artwork("top");
            var knockout = Artwork("ko");
            if (backgrounds.Length == 0 && portrait is null && top is null && (!teammate || knockout is null)) return null;
            var layout = FightScreenContent.Fields(player);
            string palette = prefix + "face.palshare";
            return new(position, Array.AsReadOnly(backgrounds), portrait, knockout, top,
                !layout.Contains(palette) || layout.Flag(palette), layout.Flag(prefix + "face.palfxshare"),
                layout.Flag(prefix + "face.darkenshare"));
        }

        FightScreenName? ReadName(int slot, bool teammate = false)
        {
            var player = content.TeamPlayerSection("name", slot);
            if (player is null) return null;
            string prefix = teammate ? $"p{slot}.teammate." : $"p{slot}.";
            var settings = FightScreenContent.Fields(player);
            string key = prefix + "name";
            var style = content.ReadText(settings, key);
            var facing = new Vector2(settings.Integer(key + ".facing", 1) < 0 ? -1 : 1,
                settings.Integer(key + ".vfacing", 1) < 0 ? -1 : 1);
            var text = !style.Font.IsDisabled && style.Layer >= -1
                ? style with
                {
                    Offset = style.Offset + new Vector2(facing.X < 0 ? fontScale : 0, facing.Y < 0 ? fontScale : 0),
                    Scale = style.Scale * facing * fontScale,
                    Layer = Math.Min(style.Layer, 2),
                    Window = Normalized(style.Window)
                }
                : null;
            if (teammate && text is not null && settings.Parts(key + ".palfx.mul") is { Length: >= 3 } color)
            {
                var font = text.Font;
                text = text with { Font = font with
                {
                    Red = Multiply(font.Red, color[0]),
                    Green = Multiply(font.Green, color[1]),
                    Blue = Multiply(font.Blue, color[2]),
                } };
            }
            var background = Art(player, prefix + "bg.");
            var top = teammate ? null : Art(player, prefix + "top.");
            return text is null && background is null && top is null ? null
                : new(FightScreenLifeBars.IntegerVector(player.Get(prefix + "pos"), Vector2.Zero), text, background, top);
        }

        static int Multiply(int channel, string setting) =>
            Math.Min(255, (int)(((long)channel * Math.Max(0, CharacterIni.ReadInteger(setting)) + 255) / 256));

        FightLifeBarArt? Art(CharacterSection section, string prefix, (int Group, int Number)? sprite = null)
        {
            var art = FightScreenLifeBars.ReadArt(section, prefix, content.Actions, spriteOverride: sprite);
            if (art is null || art.Layer < -1) return null;
            if (fontScale == 1) return art;
            var flip = new Vector2(art.Sprite.Facing < 0 ? 1 : 0,
                CharacterIni.ReadInteger(section.Get(prefix + "vfacing")?.Text ?? "") < 0 ? 1 : 0);
            return art with { Sprite = art.Sprite with { Offset = art.Sprite.Offset + flip * (fontScale - 1) } };
        }
    }

    private static ScreenpackMenuWindow? Normalized(ScreenpackMenuWindow? window) => window is { } bounds
        ? new(Math.Min(bounds.Left, bounds.Right), Math.Min(bounds.Top, bounds.Bottom),
            Math.Max(bounds.Left, bounds.Right), Math.Max(bounds.Top, bounds.Bottom)) : null;
}
