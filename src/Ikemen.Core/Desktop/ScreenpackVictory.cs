// Ikemen GO v1.0.0 motif.go: VictoryScreenProperties and MotifVictory.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Content;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public sealed record ScreenpackVictoryPortrait(ScreenpackSelectSpriteStyle Art, Vector2 Spacing,
    bool ApplyPalette, int LoserAnimation, int LoserGroup, int LoserSprite, int LoserBrightness,
    Vector2 Velocity, Vector2 Acceleration, Vector2 Friction, Vector2 MaxDistance)
{
    public ScreenpackSpriteStyle Sprite(bool lost, int member)
    {
        var sprite = Art.Sprite with { Offset = Art.Sprite.Offset + Spacing * member };
        if (!lost) return sprite;
        if (LoserAnimation >= 0) sprite = sprite with { Animation = LoserAnimation };
        if (LoserGroup >= 0) sprite = sprite with { Group = LoserGroup, Number = LoserSprite };
        return sprite;
    }

    public float Brightness(bool lost) => lost && LoserBrightness is > 0 and < 256 ? LoserBrightness / 256f : 1;
}

public sealed record ScreenpackVictorySlot(ScreenpackVictoryPortrait Portrait, ScreenpackVictoryPortrait Face2,
    ScreenpackTextStyle Name, int DrawOrder);

/// <summary>Authored theme fields for the winner and loser portraits, quote and Victory Screen timing.</summary>
public sealed record ScreenpackVictory(bool Enabled, bool CpuEnabled, bool VersusEnabled, bool KeepSides,
    bool CharacterSounds, bool IncludeKnockedOut, ScreenpackTitleFades Fades, int ShowTime,
    string SkipKeys, string CancelKeys, ScreenpackFooterOverlay Overlay, Vector2 LocalSize,
    ScreenpackFooterText Quote, ScreenpackTextStyle WinnerName, int QuoteDelay, int QuoteDisplayTime,
    Vector2 QuoteSpacing, bool WrapQuote, IReadOnlyList<ScreenpackVictorySlot> FirstSide,
    IReadOnlyList<ScreenpackVictorySlot> SecondSide)
{
    public IReadOnlyList<IReadOnlyList<int>> FirstSideStates { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<int>> SecondSideStates { get; init; } = [];

    public bool ShowsWinner(int winnerTeam, string? mode) => Enabled && winnerTeam is 1 or 2 &&
        (winnerTeam != 2 || CpuEnabled) && (mode is not ("versus" or "netplayversus") || VersusEnabled);

    public static ScreenpackVictory Load(DesktopStartupPlan startup)
    {
        const string section = "Victory Screen";
        var data = new Fields(null, startup.Motif, section, startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var local = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        var fades = ScreenpackTitleFades.Load(startup, section);
        if (!data.Contains("fadeout.time")) fades = fades with { Leave = fades.Leave with { Time = 15 } };
        var color = data.IntegerVector("overlay.col", Vector2.Zero);
        string[] colors = data.Parts("overlay.col");
        byte blue = colors.Length >= 3 ? Channel(CharacterIni.ReadInteger(colors[2])) : (byte)0;
        var alpha = data.IntegerVector("overlay.alpha", new(0, 128));
        var overlaySize = ScreenpackMenuStyle.PositiveSize(data.IntegerVector("overlay.localcoord", local), local);
        var overlay = new ScreenpackFooterOverlay(overlaySize, Window("overlay"), Channel(color.X), Channel(color.Y), blue,
            Channel(alpha.X), Channel(alpha.Y), data.Integer("overlay.layerno", 1));
        return new(data.Flag("enabled"), Flag("cpu.enabled", true), Flag("vs.enabled", true), data.Flag("keepside.enabled"),
            data.Flag("sounds.enabled"), data.Flag("winner.teamko.enabled"), fades, data.Integer("time", 300),
            data.Value("skip.key") ?? "a", data.Value("cancel.key") ?? "b, c, x, y, z, s", overlay, local,
            new(data.Value("winquote.text") ?? "Winner!", Text("winquote")), Text("winname"),
            Math.Max(0, data.Integer("winquote.textdelay", 2)), data.Integer("winquote.displaytime", 0),
            data.Vector("winquote.textspacing", Vector2.Zero), data.Value("winquote.textwrap") is null or "w" or "1",
            Slots(1), Slots(2))
        {
            FirstSideStates = States(1),
            SecondSideStates = States(2),
        };

        bool Flag(string key, bool fallback) => data.Contains(key) ? data.Flag(key) : fallback;
        static byte Channel(float n) => (byte)Math.Clamp(n, 0, 255);

        ScreenpackMenuWindow? Window(string key) => data.Window(key + ".window") is { } window &&
            window.Right > window.Left && window.Bottom > window.Top ? window : null;

        ScreenpackTextStyle Text(string prefix)
        {
            var disabled = new ScreenpackMenuFont(true, -1, null, 0, 1, 255, 255, 255, 255, -1);
            return ScreenpackMenuStyle.ReadText(data, files, prefix, local, defaultFont: disabled)
                with { Layer = data.Integer(prefix + ".layerno", 2), Window = Window(prefix) };
        }

        IReadOnlyList<ScreenpackVictorySlot> Slots(int side)
        {
            int count = Math.Clamp(data.Integer($"p{side}.num", 1), 0, 4);
            return Enumerable.Range(0, count).Select(member =>
            {
                string slot = $"p{side + member * 2}";
                var pos = data.Vector(slot + ".pos", Vector2.Zero);
                return new ScreenpackVictorySlot(Portrait(slot, side, member == 0, pos),
                    Portrait(slot + ".face2", side, false, pos), Text(slot + ".name"),
                    data.Integer(slot + ".draworder", 3 - member));
            }).ToArray();
        }

        IReadOnlyList<IReadOnlyList<int>> States(int side) =>
            Enumerable.Range(0, 4).Select(member => (IReadOnlyList<int>)data.Parts($"p{side + member * 2}.state")
                .Where(part => part.Length > 0).Select(CharacterIni.ReadInteger).ToArray()).ToArray();

        ScreenpackVictoryPortrait Portrait(string prefix, int side, bool defaultPicture, Vector2 pos)
        {
            int facing = side == 1 ? 1 : -1;
            var sprite = ScreenpackSelectLayout.ReadSprite(data, prefix,
                new(-1, defaultPicture && side == 1 ? 9000 : -1, defaultPicture && side == 1 ? 2 : 0,
                    Vector2.Zero, Vector2.One, facing));
            var size = ScreenpackMenuStyle.PositiveSize(data.IntegerVector(prefix + ".localcoord", local), local);
            var art = new ScreenpackSelectSpriteStyle(sprite with { Offset = sprite.Offset + pos }, size,
                data.Integer(prefix + ".layerno", 2), Window(prefix));
            var loser = data.IntegerVector(prefix + ".lose.spr", new(-1, 0));
            return new(art, data.Vector(prefix + ".spacing", Vector2.Zero), data.Flag(prefix + ".applypal"),
                data.Integer(prefix + ".lose.anim", -1), (int)loser.X, (int)loser.Y, data.Integer(prefix + ".lose.brightness", 256),
                data.Vector(prefix + ".velocity", Vector2.Zero), data.Vector(prefix + ".accel", Vector2.Zero),
                data.Vector(prefix + ".friction", Vector2.One), data.Vector(prefix + ".maxdist", Vector2.Zero));
        }
    }
}
