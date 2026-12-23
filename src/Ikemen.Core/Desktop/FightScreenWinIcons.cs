// Ikemen GO v1.0.0 fightscreen.go: readFightScreenWinIcon and FightScreenWinIcon.draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

public sealed record FightWinIconCounter(string Format, ScreenpackTextStyle Style);

public sealed record FightWinIconLayout(Vector2 Position, Vector2 IconOffset, FightLifeBarArt? Background,
    IReadOnlyDictionary<RoundWinMethod, FightLifeBarArt> Methods, FightLifeBarArt? Perfect, FightLifeBarArt? Clutch,
    FightLifeBarArt? Top, FightWinIconCounter? Counter)
{
    internal bool HasSprites => Background is not null || Methods.Count > 0 || Perfect is not null
        || Clutch is not null || Top is not null;
}

/// <summary>The authored [WinIcon] layer, sprite and counter declarations for both sides.</summary>
public sealed record FightScreenWinIcons(Vector2 LocalSize, int IconLimit, IndexedSpriteArchive? Sprites, AirActionTable Actions,
    FightWinIconLayout Player1, FightWinIconLayout Player2)
{
    private static readonly (RoundWinMethod Method, string Key)[] MethodKeys =
    [
        (RoundWinMethod.Normal, "n"), (RoundWinMethod.Special, "s"), (RoundWinMethod.Hyper, "h"),
        (RoundWinMethod.Cheese, "c"), (RoundWinMethod.Time, "t"), (RoundWinMethod.Throw, "throw"),
        (RoundWinMethod.Suicide, "suicide"), (RoundWinMethod.Teammate, "teammate")
    ];

    public static FightScreenWinIcons? Load(DesktopStartupPlan startup, MatchDefinition match) =>
        Load(new FightScreenContent(startup, match));

    public static FightScreenWinIcons? Load(FightScreenContent content)
    {
        if (content.Section("winicon") is not { Values.Count: > 0 } section) return null;
        var first = ReadSide("p1");
        var second = ReadSide("p2");
        var sprites = first.HasSprites || second.HasSprites ? content.Sprites : null;
        if (sprites is null && first.Counter is null && second.Counter is null) return null;
        int limit = section.Get("useiconupto") is { } field ? CharacterIni.ReadInteger(field.Text) : 4;
        return new(content.LocalSize, limit, sprites, content.Actions, first, second);

        FightWinIconLayout ReadSide(string side)
        {
            string player = side + ".";
            var fields = content.PlayerSection("winicon", side) ?? section;
            var methods = new Dictionary<RoundWinMethod, FightLifeBarArt>();
            foreach (var (method, key) in MethodKeys)
                if (Art(key) is { } icon) methods.Add(method, icon);
            var style = content.ReadText(FightScreenContent.Fields(fields), player + "counter");
            var format = fields.Get(player + "counter.text")?.Text;
            var counter = style.Font.IsDisabled ? null : new FightWinIconCounter(
                format is null ? "%i" : CharacterIni.Unquote(format, files: false), style);
            return new(FightScreenLifeBars.IntegerVector(fields.Get(player + "pos"), Vector2.Zero),
                FightScreenLifeBars.IntegerVector(fields.Get(player + "iconoffset"), Vector2.Zero), Art("bg0"),
                new ReadOnlyDictionary<RoundWinMethod, FightLifeBarArt>(methods), Art("perfect"), Art("clutch"), Art("top"), counter);

            FightLifeBarArt? Art(string key) => FightScreenLifeBars.ReadArt(fields, player + key + ".", content.Actions);
        }
    }
}
