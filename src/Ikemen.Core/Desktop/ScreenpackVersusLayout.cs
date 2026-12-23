// Ikemen GO v1.0.0: start.lua f_portraitsXCalc and drawPortraitLayer.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public readonly record struct ScreenpackVersusOrderArtwork(ScreenpackSpriteStyle Button,
    ScreenpackSpriteStyle DoneButton, ScreenpackSpriteStyle Filled, ScreenpackSpriteStyle Empty);

public sealed record ScreenpackVersusLoadingArtwork(ScreenpackSelectSpriteStyle Sprite, ScreenpackTextStyle Text, string Caption);

public sealed record ScreenpackVersusTimer(ScreenpackTextStyle Style, string Format, int Count, int FramesPerCount,
    int DisplayTime)
{
    // f_drawTimer reaches -1 after the last interval that rounds to zero.
    public int TimeoutFrame => (int)Math.Clamp((long)Count * FramesPerCount + FramesPerCount / 2L
        + DisplayTime + 1L, 0, int.MaxValue);

    public string? Caption(int frame)
    {
        if ((long)frame + 1 < DisplayTime) return null;
        var remaining = Math.Max(0, Math.Floor(((long)Count * FramesPerCount + DisplayTime - frame)
            / (double)FramesPerCount + .5));
        string value = remaining.ToString(CultureInfo.InvariantCulture);
        return Format.Replace("%i", value, StringComparison.Ordinal).Replace("%d", value, StringComparison.Ordinal);
    }
}

/// <summary>Ready character artwork behind a side's primary VS portraits, with its own seat layout.</summary>
public sealed record ScreenpackVersusSecondaryPortrait(ScreenpackSelectSpriteStyle Art, int Capacity,
    Vector2 Spacing, bool Padding, bool ApplyPalette)
{
    public ScreenpackSelectSpriteStyle MemberPortrait(int index, int count)
    {
        var shift = index * Spacing;
        if (Padding)
            shift.X = (2 * index + 1) * Spacing.X * Capacity / (2f * Math.Max(1, Math.Min(Capacity, count)));
        return Art with { Sprite = Art.Sprite with { Offset = Art.Sprite.Offset + shift } };
    }
}

public sealed record ScreenpackVersusPlayerLayout(ScreenpackSelectSpriteStyle Portrait,
    ScreenpackTextStyle Name, bool ApplyPalette)
{
    public ScreenpackVersusSecondaryPortrait? SecondaryPortrait { get; init; }
    public int PortraitCapacity { get; init; } = 1;
    public Vector2 PortraitSpacing { get; init; }
    public bool PortraitPadding { get; init; }
    public ScreenpackSelectSpriteStyle? LoadingPortrait { get; init; }
    public int NameCapacity { get; init; } = 1;
    public Vector2 NameSpacing { get; init; }
    public int ConfirmedAnimation { get; init; } = -1;
    public IReadOnlyList<ScreenpackVersusOrderArtwork> OrderArtwork { get; init; } = [];
    public Vector2 OrderValueSpacing { get; init; }

    public ScreenpackSelectSpriteStyle MemberPortrait(int index, int count, bool confirmed)
    {
        var positioned = PositionMember(Portrait, index, count);
        return confirmed && ConfirmedAnimation >= 0
            ? positioned with { Sprite = positioned.Sprite with { Animation = ConfirmedAnimation } } : positioned;
    }

    public ScreenpackSelectSpriteStyle? MemberLoadingPortrait(int index, int count) =>
        LoadingPortrait is { HasArt: true } loading ? PositionMember(loading, index, count) : null;

    private ScreenpackSelectSpriteStyle PositionMember(ScreenpackSelectSpriteStyle portrait, int index, int count)
    {
        var sprite = portrait.Sprite;
        var offset = sprite.Offset + index * PortraitSpacing;
        if (PortraitPadding)
        {
            // The stored first-member offset includes the spacing for a one-member team.
            float padding = PortraitSpacing.X * PortraitCapacity / 2;
            offset.X = sprite.Offset.X - padding + padding * (2 * index + 1) / Math.Max(1, Math.Min(PortraitCapacity, count));
        }
        return portrait with { Sprite = sprite with { Offset = offset } };
    }
}

/// <summary>Presentation and ordering on the Screenpack's pre-match Versus page.</summary>
public sealed record ScreenpackVersusLayout(ScreenpackVersusPlayerLayout Player1, ScreenpackVersusPlayerLayout Player2,
    ScreenpackStagePreviewLayout Stage, int Time)
{
    public ScreenpackTextStyle? Match { get; init; }
    public string MatchText { get; init; } = "Match %i";
    public bool OrderSelection { get; init; }
    public ScreenpackVersusTimer? OrderTimer { get; init; }
    public int OrderTicks { get; init; } = -1;
    public int DoneTime { get; init; } = 60;
    public ScreenpackVersusLoadingArtwork? Loading { get; init; }
    public ScreenpackVersusLoadingArtwork? Loaded { get; init; }
    public ScreenpackVersusLoadingArtwork? LoadingWait { get; init; }
    public string? LoadingStoryboard { get; init; }
    public string MatchCaption(int number)
    {
        string value = number.ToString(CultureInfo.InvariantCulture);
        return MatchText.Replace("%i", value, StringComparison.Ordinal)
            .Replace("%d", value, StringComparison.Ordinal);
    }

    public static ScreenpackVersusLayout Load(DesktopStartupPlan startup)
    {
        const string section = "VS Screen";
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var local = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        int count = fields.Integer("timer.count", -1);
        int framesPerCount = Math.Max(1, fields.Integer("timer.framespercount", 6));
        int displayTime = fields.Integer("timer.displaytime", 0);
        return new(Player(1, 1), Player(2, -1), ScreenpackStagePreviewLayout.Load(startup, section),
            fields.Integer("time", 150))
        {
            Match = ScreenpackMenuStyle.ReadText(fields, files, "match", local),
            MatchText = fields.Value("match.text") ?? "Match %i",
            OrderSelection = fields.Flag("orderselect.enabled"),
            OrderTimer = count < 0 ? null : new(ScreenpackMenuStyle.ReadText(fields, files, "timer", local),
                fields.Value("timer.text") ?? "%i", count, framesPerCount, Math.Max(0, displayTime)),
            OrderTicks = count < 0 ? -1 : (int)Math.Clamp((long)count * framesPerCount + displayTime, 1, int.MaxValue),
            DoneTime = Math.Max(0, fields.Integer("done.time", 60)),
            Loading = ReadLoading("loading", "LOADING..."),
            Loaded = ReadLoading("loading.done", "READY!"),
            LoadingWait = ReadLoading("loading.wait", "LOADING..."),
            LoadingStoryboard = ScreenpackAssets.ResolveBeside(startup.ContentRoot, startup.MotifPath,
                fields.Value("loading.storyboard") ?? ""),
        };

        ScreenpackVersusLoadingArtwork ReadLoading(string prefix, string caption)
        {
            var sprite = ScreenpackSelectLayout.ReadSprite(fields, prefix,
                new(-1, -1, 0, Vector2.Zero, Vector2.One));
            var text = ScreenpackMenuStyle.ReadText(fields, files, prefix, local);
            if (!fields.Contains(prefix + ".font"))
                text = text with { Font = text.Font with { IsDeclared = true, Index = -1 } };
            return new(new(sprite, text.LocalSize, text.Layer, text.Window), text,
                Content.CharacterIni.Unquote(fields.Value(prefix + ".text") ?? caption, files: false));
        }

        ScreenpackVersusPlayerLayout Player(int side, int facing)
        {
            string prefix = $"p{side}";
            var portrait = ScreenpackSelectLayout.ReadSprite(fields, prefix,
                new(-1, 9000, 1, Vector2.Zero, Vector2.One, facing));
            var position = fields.Vector(prefix + ".pos", Vector2.Zero);
            var offset = position + portrait.Offset;
            // f_portraitsXCalc aligns a single fighter within the side's authored portrait capacity.
            int capacity = Math.Max(0, fields.Integer(prefix + ".num", 1));
            var spacing = fields.Vector(prefix + ".spacing", Vector2.Zero);
            bool padding = fields.Flag(prefix + ".padding");
            if (padding) position.X += spacing.X * capacity / 2;
            string loading = prefix + ".loading";
            var loadingSprite = ScreenpackSelectLayout.ReadSprite(fields, loading,
                portrait with { Animation = -1, Group = -1, Number = 0 });
            loadingSprite = loadingSprite with { Offset = position + loadingSprite.Offset };
            if (padding) offset.X += spacing.X * capacity / 2;
            portrait = portrait with { Offset = offset };
            var art = new ScreenpackSelectSpriteStyle(portrait,
                ScreenpackMenuStyle.PositiveSize(fields.IntegerVector(prefix + ".localcoord", local), local),
                fields.Integer(prefix + ".layerno", 0), fields.Window(prefix + ".window"));
            var name = ScreenpackMenuStyle.ReadText(fields, files, prefix + ".name", local);
            return new(art, name, fields.Flag(prefix + ".applypal"))
            {
                SecondaryPortrait = ReadSecondary(prefix + ".face2", facing),
                PortraitCapacity = capacity, PortraitSpacing = spacing, PortraitPadding = padding,
                LoadingPortrait = new(loadingSprite,
                    ScreenpackMenuStyle.PositiveSize(fields.IntegerVector(loading + ".localcoord", art.LocalSize), art.LocalSize),
                    fields.Integer(loading + ".layerno", art.Layer), fields.Window(loading + ".window") ?? art.Window),
                NameCapacity = Math.Max(0, fields.Integer(prefix + ".name.num", 1)),
                NameSpacing = fields.Vector(prefix + ".name.spacing", Vector2.Zero),
                ConfirmedAnimation = fields.Integer(prefix + ".done.anim", -1),
                OrderArtwork = ReadOrderArtwork(side, capacity),
                OrderValueSpacing = fields.Vector(prefix + ".value.icon.spacing", Vector2.Zero),
            };
        }

        ScreenpackVersusSecondaryPortrait? ReadSecondary(string prefix, int facing)
        {
            int capacity = fields.Integer(prefix + ".num", 1);
            if (capacity <= 0) return null;
            var sprite = ScreenpackSelectLayout.ReadSprite(fields, prefix,
                new(-1, -1, 0, Vector2.Zero, Vector2.One, facing)
                {
                    Rotation = new(0, 0, 0, ScreenpackProjection.Orthographic, 2048),
                });
            // start.f_animGet uses motif.info.localcoord for character data, not the motif sprite plane.
            var art = new ScreenpackSelectSpriteStyle(
                sprite with { Offset = fields.Vector(prefix + ".pos", Vector2.Zero) + sprite.Offset },
                local, fields.Integer(prefix + ".layerno", 0),
                ScreenpackSelectLayout.ReadFaceWindow(fields.Window(prefix + ".window")));
            return art.HasArt ? new(art, capacity, fields.Vector(prefix + ".spacing", Vector2.Zero),
                fields.Flag(prefix + ".padding"), fields.Flag(prefix + ".applypal")) : null;
        }

        IReadOnlyList<ScreenpackVersusOrderArtwork> ReadOrderArtwork(int side, int capacity)
        {
            var art = new ScreenpackVersusOrderArtwork[Math.Min(4, capacity)];
            var none = new ScreenpackSpriteStyle(-1, -1, 0, Vector2.Zero, Vector2.One);
            var first = $"p{side}";
            for (int member = 0; member < art.Length; member++)
            {
                string slot = $"p{member * 2 + side}";
                art[member] = new(Sprite(".icon"), Sprite(".icon.done"), Sprite(".value.icon"), Sprite(".value.empty.icon"));

                ScreenpackSpriteStyle Sprite(string suffix)
                {
                    var fallback = ScreenpackSelectLayout.ReadSprite(fields, first + suffix, none);
                    return member == 0 ? fallback : ScreenpackSelectLayout.ReadSprite(fields, slot + suffix, fallback);
                }
            }
            return Array.AsReadOnly(art);
        }
    }
}
