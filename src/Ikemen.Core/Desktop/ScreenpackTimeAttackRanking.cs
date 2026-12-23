// Ikemen GO v1.0.0 motif.go: MotifHiscore and formatTimeText. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>The layout and text formats of the authored hiscore screen.</summary>
public sealed class ScreenpackTimeAttackRanking
{
    public sealed record Column(ScreenpackTextStyle Normal, ScreenpackTextStyle Active, ScreenpackTextStyle Alternate,
        Vector2 Spacing, int SwitchTime, bool Uppercase);
    public sealed record Inputs(string Previous, string Next, string Done, string Cancel,
        ScreenpackSoundCue MoveSound, ScreenpackSoundCue DoneSound, ScreenpackSoundCue CancelSound);
    public sealed record Counter(ScreenpackFooterText Caption, int Count, int FramesPerCount);
    public sealed record FaceLayout(ScreenpackMenuArrow Face, ScreenpackMenuArrow Background, ScreenpackMenuArrow Unknown,
        Vector2 Spacing, int Count);

    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly Regex Field = new(@"%%|%([0-9]*)([diIus])", RegexOptions.CultureInvariant);
    private static readonly Regex NameWidth = new(@"%([0-9]+)s", RegexOptions.CultureInvariant);
    private readonly Fields fields;
    private readonly string nameFormat, rankingType;

    public bool Enabled { get; }
    public Vector2 LocalSize { get; }
    public Vector2 ItemPosition { get; }
    public Vector2 ItemSpacing { get; }
    public int VisibleRows { get; }
    public Column Rank { get; }
    public Column Result { get; }
    public Column Name { get; }
    public ScreenpackFooterText[] Headings { get; }
    public ScreenpackFooterOverlay Overlay { get; }
    public FaceLayout Faces { get; }
    public Counter Timer { get; }
    public ScreenpackTitleFades Fades { get; }
    public Inputs Keys { get; }
    public string[] Glyphs { get; }
    public int InitialsWidth { get; }
    public string Mode { get; }
    public int ShowTime { get; }
    public int DoneTime { get; }

    public ScreenpackTimeAttackRanking(DesktopStartupPlan startup) : this(startup, "timeattack", "time") { }

    public ScreenpackTimeAttackRanking(DesktopStartupPlan startup, string mode, string defaultRanking)
    {
        Mode = mode;
        const string section = "Hiscore Info";
        fields = new(null, startup.Motif, section, startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var standard = new Vector2(320, 240);
        LocalSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", standard), standard);
        var position = fields.Vector("pos", Vector2.Zero);
        ItemPosition = position + fields.Vector("item.offset", Vector2.Zero);
        ItemSpacing = fields.Vector("item.spacing", Vector2.Zero);
        Enabled = fields.Flag("enabled");
        VisibleRows = fields.Integer("window.visibleitems", 10);
        ShowTime = fields.Integer("time", 360);
        DoneTime = fields.Integer("done.time", 30);
        Glyphs = fields.Contains("glyphs") ? fields.Parts("glyphs") :
            "A,B,C,D,E,F,G,H,I,J,K,L,M,N,O,P,Q,R,S,T,U,V,W,X,Y,Z,0,1,2,3,4,5,6,7,8,9,!,?,.,<,>".Split(',');
        nameFormat = fields.Value("item.name.text") ?? "%s";
        var width = NameWidth.Match(nameFormat);
        InitialsWidth = width.Success && int.TryParse(width.Groups[1].Value, Culture, out int count) && count > 0 ? count : 3;

        var font = new ScreenpackMenuFont(true, -1, "f-6x9.def", 0, 0, 255, 255, 255, 255, -1);
        rankingType = (fields.Value("ranking." + mode) ?? defaultRanking).Trim().ToLowerInvariant();
        string title = fields.Value("title." + mode + ".text") ?? (mode == "arcade" ? "Ranking Arcade" : "Ranking Time Attack");
        Headings = [Heading("title", Case(title, fields.Flag("title.uppercase"))),
            Heading("title.rank", "Rank", useAuthored: true), Heading("title.result", "Result", useAuthored: true),
            Heading("title.name", "Name", useAuthored: true), Heading("title.face", "Character", useAuthored: true)];
        Rank = ReadColumn("item.rank");
        Result = ReadColumn("item.result");
        Name = ReadColumn("item.name");
        var alpha = fields.IntegerVector("overlay.alpha", new(0, 128));
        var color = fields.Parts("overlay.col");
        Overlay = new(Local("overlay"), fields.Window("overlay.window"), Channel(0), Channel(1), Channel(2),
            Alpha(alpha.X), Alpha(alpha.Y), fields.Integer("overlay.layerno", 1));
        Faces = new(Art("item.face", 9000), Art("item.face.bg", -1), Art("item.face.unknown", -1),
            fields.Vector("item.face.spacing", Vector2.Zero), fields.Integer("item.face.num", 0));
        Timer = new(Heading("timer", "%s", useAuthored: true), fields.Integer("timer.count", 99),
            fields.Integer("timer.framespercount", 60));
        Fades = ScreenpackTitleFades.Load(startup, section, defaultTime: 50);
        Keys = new(fields.Value("previous.key") ?? "U", fields.Value("next.key") ?? "D",
            fields.Value("done.key") ?? "a, b, c, x, y, z", fields.Value("cancel.key") ?? "m",
            Cue("move", 0), Cue("done", 1), Cue("cancel", 2));

        ScreenpackTextStyle Text(string key, ScreenpackTextStyle? inherited = null)
        {
            var style = ScreenpackMenuStyle.ReadText(fields, files, key, inherited?.LocalSize ?? LocalSize,
                defaultOffset: inherited?.Offset ?? Vector2.Zero, defaultFont: inherited?.Font ?? font);
            return style with
            {
                Scale = fields.Contains(key + ".scale") ? style.Scale : inherited?.Scale ?? Vector2.One,
                Layer = fields.Integer(key + ".layerno", inherited?.Layer ?? 2),
                Window = fields.Contains(key + ".window") ? style.Window : inherited?.Window,
            };
        }

        ScreenpackFooterText Heading(string key, string defaultText, bool useAuthored = false)
        {
            var style = Text(key);
            return new(useAuthored ? fields.Value(key + ".text") ?? defaultText : defaultText,
                style with { Offset = style.Offset + position });
        }

        Column ReadColumn(string key)
        {
            var normal = Text(key);
            return new(normal, Text(key + ".active", normal), Text(key + ".active2", normal),
                fields.Vector(key + ".spacing", Vector2.Zero), fields.Integer(key + ".active.switchtime", 3),
                fields.Flag(key + ".uppercase"));
        }

        ScreenpackMenuArrow Art(string key, int group) => new(ScreenpackSelectLayout.ReadSprite(fields, key,
            new(-1, group, 0, Vector2.Zero, Vector2.One)), Local(key), fields.Integer(key + ".layerno", 2),
            fields.Window(key + ".window"));

        Vector2 Local(string key) => ScreenpackMenuStyle.PositiveSize(fields.IntegerVector(key + ".localcoord", LocalSize), LocalSize);

        ScreenpackSoundCue Cue(string key, int order)
        {
            var cue = fields.IntegerVector(key + ".snd", new(100, order));
            return new((int)cue.X, (int)cue.Y);
        }

        byte Channel(int index) => index < color.Length && int.TryParse(color[index], Culture, out int value) ? Alpha(value) : (byte)0;
    }

    public string FormatRank(int rank)
    {
        string number = rank.ToString(Culture);
        string? format = fields.Value($"item.rank.{number}.text");
        if (string.IsNullOrEmpty(format))
            format = rank switch { 1 => "%dst", 2 => "%dnd", 3 => "%drd", _ => fields.Value("item.rank.text") ?? "%dth" };
        return Case(Substitute(format, number), Rank.Uppercase);
    }

    public string FormatResult(double totalSeconds)
    {
        string format = fields.Value("item.result.time.text") ?? "%m'%s''%x";
        int seconds = (int)totalSeconds;
        string text = format.Replace("%h", (seconds / 3600).ToString(Culture), StringComparison.Ordinal)
            .Replace("%m", (seconds / 60 % 60).ToString("D2", Culture), StringComparison.Ordinal)
            .Replace("%s", (seconds % 60).ToString("D2", Culture), StringComparison.Ordinal)
            .Replace("%x", ((int)((totalSeconds - seconds) * 100)).ToString("D2", Culture), StringComparison.Ordinal);
        return Case(text, Result.Uppercase);
    }

    public string FormatResult(double totalSeconds, int score, int wins) =>
        FormatPublishedResult(totalSeconds, score, wins);

    public string FormatPublishedResult(double totalSeconds, long score, long wins) => rankingType switch
    {
        "score" => FormatNumber("item.result.score.text", "%08d", score),
        "win" => FormatNumber("item.result.win.text", "Stage %d", wins),
        _ => FormatResult(totalSeconds),
    };

    private string FormatNumber(string key, string fallback, long value) =>
        Case(Substitute(fields.Value(key) ?? fallback, value.ToString(Culture), numeric: true), Result.Uppercase);

    public string FormatName(string name) => Substitute(nameFormat, NormalizeName(name));
    public string NormalizeName(string name) => Case(name, Name.Uppercase);
    public string FormatTimer(int remaining) => Substitute(Timer.Caption.Text, remaining.ToString(Culture));

    private static string Substitute(string format, string value, bool numeric = false) => Field.Replace(format, field =>
    {
        if (field.Value == "%%") return "%";
        string width = field.Groups[1].Value;
        int padding = int.TryParse(width, Culture, out int size) && size <= 4096 ? size : 0;
        bool zeroPad = field.Groups[2].Value != "s" && width.StartsWith('0');
        if (numeric && zeroPad && padding > value.Length && value.StartsWith('-'))
            return "-" + value[1..].PadLeft(padding - 1, '0');
        return value.PadLeft(padding, zeroPad ? '0' : ' ');
    });

    private static string Case(string text, bool uppercase) => uppercase ? text.ToUpperInvariant() : text;
    private static byte Alpha(float channel) => (byte)Math.Clamp(channel, 0, 255);
}
