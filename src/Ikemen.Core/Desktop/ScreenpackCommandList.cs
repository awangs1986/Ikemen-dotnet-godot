// Ikemen GO v1.0.0 menu.lua f_commandlistParse/f_commandlistRender and motif.go Movelist.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Ikemen.Core.Combat;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public readonly record struct CommandListGlyph(int Group, int Number);
public readonly record struct CommandListColor(byte Red, byte Green, byte Blue);
public sealed record CommandListRun(string Text, int Alignment, CommandListGlyph? Glyph, CommandListColor? Color);

/// <summary>The motif's Command List layout and glyph definitions.</summary>
public sealed class ScreenpackCommandList
{
    private const string Section = "Pause Menu";
    private static readonly Lazy<DesktopConfiguration> Defaults = new(() =>
    {
        using var stream = typeof(ScreenpackCommandList).Assembly.GetManifestResourceStream("Ikemen.Core.DefaultCommandList.ini")
            ?? throw new InvalidOperationException("Missing the default command list definitions.");
        using var reader = new StreamReader(stream);
        return DesktopConfiguration.Parse(reader.ReadToEnd(), firstWins: true);
    });
    private static readonly Regex Tags = new("<([^<>\\s]+)>", RegexOptions.CultureInvariant);
    private readonly IReadOnlyDictionary<string, CommandListGlyph> glyphs;
    private readonly string[] tokens;

    public ScreenpackFooterText Title { get; }
    public ScreenpackFooterText Body { get; }
    public ScreenpackFooterOverlay Overlay { get; }
    public ScreenpackMenuArrow Up { get; }
    public ScreenpackMenuArrow Down { get; }
    public Vector2 Position { get; }
    public Vector2 TextSpacing { get; }
    public Vector2 GlyphOffset { get; }
    public Vector2 GlyphScale { get; }
    public Vector2 GlyphLocalSize { get; }
    public int GlyphLayer { get; }
    public float GlyphSpacing { get; }
    public Vector2 WindowMargins { get; }
    public int Width { get; }
    public int VisibleRows { get; }
    public string GlyphArchive { get; }
    public bool Uppercase { get; }

    private ScreenpackCommandList(DesktopStartupPlan startup, Fields fields, Vector2 localSize)
    {
        var files = new Fields(Defaults.Value, startup.Motif, "Files", startup.Language);
        Position = fields.Vector("movelist.pos", new(10, 20));
        Title = Caption("title", "%s");
        Body = Caption("text", "Command List not found.");
        Uppercase = fields.Flag("movelist.title.uppercase");
        TextSpacing = fields.Vector("movelist.text.spacing", new(1, 1));
        GlyphOffset = fields.Vector("movelist.glyphs.offset", new(0, 2));
        GlyphScale = fields.Vector("movelist.glyphs.scale", Vector2.One);
        GlyphLocalSize = ScreenpackMenuStyle.PositiveSize(fields.IntegerVector("movelist.glyphs.localcoord", localSize), localSize);
        GlyphLayer = fields.Integer("movelist.glyphs.layerno", 2);
        GlyphSpacing = fields.Vector("movelist.glyphs.spacing", new(2, 0)).X;
        WindowMargins = fields.Vector("movelist.window.margins.y", new(20, 1));
        Width = fields.Integer("movelist.window.width", 300);
        VisibleRows = Math.Max(0, fields.Integer("movelist.window.visibleitems", 18));
        Overlay = ScreenpackVideoDialogs.ReadOverlay(fields, "movelist.overlay", localSize);
        Up = Arrow("movelist.arrow.up");
        Down = Arrow("movelist.arrow.down");
        GlyphArchive = files.Value("glyphs") ?? "";

        var map = new Dictionary<string, CommandListGlyph>(StringComparer.Ordinal);
        foreach (var (key, value) in Defaults.Value.SectionEntries("Glyphs").Concat(startup.Motif.SectionEntries("Glyphs"))
                     .Concat(startup.Motif.SectionEntries($"{startup.Language}.Glyphs")))
        {
            string[] pair = value.Split(',', StringSplitOptions.TrimEntries);
            if (pair.Length >= 2 && int.TryParse(pair[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group)
                && int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                map[key] = new(group, number);
        }
        glyphs = map;
        tokens = map.Keys.Where(key => key.Length > 0).OrderByDescending(key => key.Length).ToArray();

        ScreenpackFooterText Caption(string name, string fallback)
        {
            string prefix = "movelist." + name;
            var style = ScreenpackMenuStyle.ReadText(fields, files, prefix, localSize);
            return new(fields.Value(prefix + ".text") ?? fallback, style with { Offset = Position + style.Offset });
        }

        ScreenpackMenuArrow Arrow(string prefix) => new(ScreenpackSelectLayout.ReadSprite(fields, prefix,
            new(-1, -1, 0, Vector2.Zero, Vector2.One)),
            ScreenpackMenuStyle.PositiveSize(fields.IntegerVector(prefix + ".localcoord", localSize), localSize),
            fields.Integer(prefix + ".layerno", 2), fields.Window(prefix + ".window"));
    }

    public static ScreenpackCommandList Load(DesktopStartupPlan startup, string section, Vector2 localSize)
    {
        var local = new Fields(Defaults.Value, startup.Motif, Section, startup.Language);
        var fields = section == Section ? local : new Fields(local.Keys.Select(key => KeyValuePair.Create(key, local.Value(key)!))
            .Concat(startup.Motif.SectionEntries(section)).Concat(startup.Motif.SectionEntries($"{startup.Language}.{section}")));
        return new(startup, fields, localSize);
    }

    public string FighterTitle(string name)
    {
        string result = Title.Text.Replace("%s", name, StringComparison.Ordinal);
        return Uppercase ? result.ToUpperInvariant() : result;
    }

    public IReadOnlyList<CommandListRun[]> Parse(string text)
    {
        if (text.Length == 0) return [[new(Body.Text, 1, null, null)]];
        var source = text.Split('\n');
        var lines = new List<CommandListRun[]>(source.Length);
        CommandListColor? color = null;
        for (int n = 0; n < source.Length; n++)
        {
            if (n == source.Length - 1 && source[n].Length == 0) break;
            string line = source[n].TrimEnd();
            var runs = new List<CommandListRun>();
            for (int start = 0; start < line.Length;)
            {
                int part = start;
                while (part < line.Length && line[part] == '\t') part++;
                int end = line.IndexOf('\t', part);
                if (end < 0) end = line.Length;
                int alignment = 1 - Math.Min(2, part - start);
                int columnStart = runs.Count;
                ParseColumn(line[part..end], alignment, ref color, runs);
                if (alignment == -1) runs.Reverse(columnStart, runs.Count - columnStart);
                start = end;
            }
            lines.Add(runs.ToArray());
        }
        return lines;
    }

    private void ParseColumn(string column, int alignment, ref CommandListColor? color, List<CommandListRun> runs)
    {
        int position = 0;
        foreach (Match tag in Tags.Matches(column))
        {
            AddText(column.AsSpan(position, tag.Index - position), alignment, color, runs);
            string value = tag.Groups[1].Value.Replace("&lt;", "<", StringComparison.Ordinal)
                .Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);
            if (value == "/") color = null;
            else if (value.Length > 1 && value[0] == '#' && value[1..].All(char.IsAsciiLetterOrDigit))
                color = new(Hex(value, 1), Hex(value, 3), Hex(value, 5));
            else if (value != "#")
                runs.Add(new(value, alignment, glyphs.TryGetValue(value, out var glyph) ? glyph : null, color));
            position = tag.Index + tag.Length;
        }
        AddText(column.AsSpan(position), alignment, color, runs);
    }

    private void AddText(ReadOnlySpan<char> raw, int alignment, CommandListColor? color, List<CommandListRun> runs)
    {
        int textStart = 0;
        for (int pos = 0; pos < raw.Length;)
        {
            string? match = null;
            if (pos == 0 || raw[pos - 1] != '<')
                foreach (string token in tokens)
                    if (raw[pos..].StartsWith(token, StringComparison.Ordinal)) { match = token; break; }
            if (match is null) { pos++; continue; }
            if (pos > textStart) runs.Add(new(raw[textStart..pos].ToString(), alignment, null, color));
            runs.Add(new(match, alignment, glyphs[match], color));
            pos += match.Length;
            textStart = pos;
        }
        if (textStart < raw.Length) runs.Add(new(raw[textStart..].ToString(), alignment, null, color));
    }

    private static byte Hex(string text, int offset)
    {
        if (offset >= text.Length) return 255;
        return byte.TryParse(text.AsSpan(offset, Math.Min(2, text.Length - offset)), NumberStyles.HexNumber,
            CultureInfo.InvariantCulture, out byte channel) ? channel : (byte)255;
    }
}

/// <summary>Remembers each fighter's scroll position for the life of the match.</summary>
public sealed class CommandListNavigation
{
    private sealed class Page(FighterMoveList fighter, IReadOnlyList<CommandListRun[]> rows)
    {
        public FighterMoveList Fighter { get; } = fighter;
        public IReadOnlyList<CommandListRun[]> Rows { get; } = rows;
        public int FirstRow { get; set; }
    }

    private readonly Dictionary<int, Page> remembered = new();
    private Page[] pages = [];
    private int active;
    private int visibleRows;
    public string Name => pages[active].Fighter.Name;
    public IReadOnlyList<CommandListRun[]> Rows => pages[active].Rows;
    public int FirstRow => pages[active].FirstRow;
    public bool CanScrollUp => FirstRow > 0;
    public bool CanScrollDown => FirstRow < Rows.Count - visibleRows;

    public void ResetFighter() => active = 0;

    public void Open(ScreenpackCommandList layout, IReadOnlyList<FighterMoveList> fighters)
    {
        visibleRows = layout.VisibleRows;
        pages = (fighters.Count == 0 ? [new FighterMoveList(0, "", "")] : fighters).Select(fighter =>
        {
            if (!remembered.TryGetValue(fighter.Slot, out var page) || page.Fighter != fighter)
            {
                page = new(fighter, layout.Parse(fighter.Text));
                remembered[fighter.Slot] = page;
            }
            return page;
        }).ToArray();
        if (active >= pages.Length) active = 0;
    }

    public bool MoveFighter(int direction)
    {
        if (pages.Length < 2 || direction == 0) return false;
        active = (active + Math.Sign(direction) + pages.Length) % pages.Length;
        return true;
    }

    public bool Scroll(int direction)
    {
        if (direction == 0 || !(direction > 0 ? CanScrollDown : CanScrollUp)) return false;
        pages[active].FirstRow += Math.Sign(direction);
        return true;
    }
}
