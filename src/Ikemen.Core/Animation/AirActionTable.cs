using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Ikemen.Core.Content;

namespace Ikemen.Core.Animation;

public readonly record struct AirBox(float Left, float Top, float Right, float Bottom);

public sealed record AirElement(int Group, int Number, int OffsetX, int OffsetY, int Duration,
    bool FlipX, bool FlipY, IReadOnlyList<AirBox> AttackBoxes, IReadOnlyList<AirBox> HurtBoxes,
    string Source, int SourceLine)
{
    [JsonIgnore]
    public AirDisplay Display { get; internal init; } = AirDisplay.Default;
    // The raw AIR code -1 is checked before the SFF lookup wraps to 16 bits.
    [JsonIgnore]
    public bool IsBlankSprite => Group == -1 || Number == -1;

    internal AirInterpolation InterpolateInto { get; init; }
}

public sealed class AirAction
{
    public IReadOnlyList<AirElement> Elements { get; }
    public int LoopStart { get; }
    internal int TotalTime { get; }
    internal int LoopTime { get; }
    internal int PreLoopTime { get; }

    public AirCursor CreateCursor() => new(this);

    internal AirAction(List<AirElement> elements, int loopStart, bool finalize = true)
    {
        Elements = elements.AsReadOnly();
        LoopStart = loopStart;
        if (!finalize) return;
        if (elements.Count > 0 && elements[^1].Duration == -1)
        {
            TotalTime = -1;
            return;
        }
        int prefix = 0;
        for (int i = 0; i < elements.Count; i++)
        {
            int duration = elements[i].Duration;
            if (duration == -1)
            {
                TotalTime = 0;
                LoopTime = -prefix;
                PreLoopTime = 0;
            }
            TotalTime += duration;
            if (i < loopStart)
            {
                PreLoopTime += duration;
                prefix += duration;
            }
            else LoopTime += duration;
        }
        if (TotalTime == -1) PreLoopTime = 0;
    }
}

// Ikemen GO v1.0.0 anim.go ReadAction/ReadAnimation/ReadAnimFrame;
// char.go Char.load merges the character AIR before the shared AIR files.
public sealed class AirActionTable
{
    private readonly Dictionary<int, AirAction> actions = new();
    public AirAction this[int number] => actions[number];

    internal AirAction? Find(int number) => actions.GetValueOrDefault(number);

    /// <summary>Reads AIR action blocks directly from a DEF or AIR file.</summary>
    public static AirActionTable Read(string source, ReadOnlyMemory<byte> bytes)
    {
        return Resolve(ParseSource(source, bytes));
    }

    public static AirActionTable Load(string gameRoot, CharacterPackage package)
    {
        var merged = new Dictionary<int, Draft>();
        foreach (var entry in package.Dependencies)
        {
            if (entry.Kind is not (CharacterResourceKind.Animation or CharacterResourceKind.CommonAnimation))
                continue;
            byte[] bytes = CharacterFileSearch.ReadContent(gameRoot, entry.Path);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{entry.Path} changed after the character package was imported.");
            foreach (var (number, draft) in ParseSource(entry.Path, bytes))
                merged.TryAdd(number, draft);
        }
        // Character aliases can target actions from common AIR and vice versa.
        return Resolve(merged);
    }

    private static Dictionary<int, Draft> ParseSource(string source, ReadOnlyMemory<byte> bytes)
    {
        var content = bytes.Span;
        if (content.StartsWith(Encoding.UTF8.Preamble)) content = content[Encoding.UTF8.Preamble.Length..];
        var lines = Encoding.Latin1.GetString(content).Split('\n');
        return Parse(lines, source);
    }

    private static string Content(string line)
    {
        int comment = line.IndexOf(';');
        return (comment < 0 ? line : line[..comment]).Trim().ToLowerInvariant();
    }

    private sealed record Draft(AirAction Action, int Copy);

    private static AirActionTable Resolve(Dictionary<int, Draft> merged)
    {
        var table = new AirActionTable();
        var drafts = new Dictionary<int, Draft>(merged);
        foreach (int number in merged.Keys)
        {
            var draft = drafts[number];
            // Match the original bounded traversal. Do not resurrect unresolved
            // aliases using a lower-priority source after the tables were merged.
            for (int hop = 0; draft.Copy >= 0 && hop < 8; hop++)
            {
                if (draft.Copy == number || !drafts.TryGetValue(draft.Copy, out var target)) break;
                draft = target.Copy >= 0 ? draft with { Copy = target.Copy } : target;
            }
            drafts[number] = draft;
            if (draft.Copy < 0) table.actions.Add(number, draft.Action);
        }
        return table;
    }

    private static Dictionary<int, Draft> Parse(string[] lines, string source)
    {
        var result = new Dictionary<int, Draft>();
        var empty = new List<(int Number, Draft Entry)>();
        int index = 0;
        while (index < lines.Length)
        {
            string header = Content(lines[index++]);
            if (!header.StartsWith("[begin action ", StringComparison.Ordinal) || !header.EndsWith(']')) continue;
            int number = CharacterIni.ReadInteger(header[14..]);
            var elements = new List<AirElement>();
            var attack = new BoxGroup();
            var hurt = new BoxGroup();
            int loopStart = 0, previousLoopStart = 0;
            var interpolation = AirInterpolation.None;
            int copy = -1;
            bool earlyCopy = false;
            while (index < lines.Length && !lines[index].TrimStart().StartsWith('['))
            {
                string line = Content(lines[index++]);
                if (line.Length == 0) continue;
                if (line.StartsWith("copy action ", StringComparison.Ordinal))
                {
                    // Copy Action stops evaluating this action immediately, even
                    // if the operand is invalid, negative, or preceded by frames.
                    if (!int.TryParse(line[12..].Trim(), NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out copy)) copy = -1;
                    earlyCopy = true;
                    while (index < lines.Length && !lines[index].TrimStart().StartsWith('[')) index++;
                    break;
                }
                if (line.StartsWith("loopstart", StringComparison.Ordinal))
                    loopStart = elements.Count;
                else if (line.StartsWith("interpolate offset", StringComparison.Ordinal))
                    interpolation |= AirInterpolation.Offset;
                else if (line.StartsWith("interpolate scale", StringComparison.Ordinal))
                    interpolation |= AirInterpolation.Scale;
                else if (line.StartsWith("interpolate angle", StringComparison.Ordinal))
                    interpolation |= AirInterpolation.Angle;
                else if (line.StartsWith("interpolate blend", StringComparison.Ordinal))
                    interpolation |= AirInterpolation.Blend;
                else if (line.StartsWith("clsn1", StringComparison.Ordinal))
                    attack.Read(line, lines, ref index);
                else if (line.StartsWith("clsn2", StringComparison.Ordinal))
                    hurt.Read(line, lines, ref index);
                else if (char.IsAsciiDigit(line[0]) || line[0] == '-')
                {
                    string[] fields = line.Split(',', 10, StringSplitOptions.TrimEntries);
                    if (fields.Length < 5) continue;
                    int x = CharacterIni.ReadInteger(fields[2]);
                    int y = CharacterIni.ReadInteger(fields[3]);
                    bool flipX = false, flipY = false;
                    if (fields.Length >= 6)
                        foreach (char flag in fields[5])
                        {
                            if (flag == 'h') { flipX = true; x = -x; }
                            if (flag == 'v') { flipY = true; y = -y; }
                        }
                    elements.Add(new(CharacterIni.ReadInteger(fields[0]), CharacterIni.ReadInteger(fields[1]), x, y,
                        CharacterIni.ReadInteger(fields[4]), flipX, flipY, attack.Take(), hurt.Take(), source, index)
                    {
                        Display = AirDisplay.Read(fields),
                        InterpolateInto = interpolation,
                    });
                    interpolation = AirInterpolation.None;
                    previousLoopStart = loopStart;
                }
            }
            if (!result.TryGetValue(number, out var draft))
            {
                int loop = earlyCopy || loopStart < elements.Count ? loopStart : previousLoopStart;
                draft = new(new(elements, loop, finalize: !earlyCopy), copy);
                if (elements.Count == 0 && copy < 0)
                {
                    // The upstream reader recursively tries the next parsed action.
                    // Keep a list instead of recursing through arbitrary input.
                    empty.Add((number, draft));
                    continue;
                }
                result.Add(number, draft);
            }
            FillEmpty(draft);
        }
        if (empty.Count != 0) FillEmpty(empty[^1].Entry);
        return result;

        void FillEmpty(Draft target)
        {
            for (int i = empty.Count - 1; i >= 0; i--)
                result[empty[i].Number] = target;
            empty.Clear();
        }
    }

    private sealed class BoxGroup
    {
        private IReadOnlyList<AirBox> defaults = Array.Empty<AirBox>();
        private IReadOnlyList<AirBox>? next;

        public void Read(string declaration, string[] lines, ref int index)
        {
            int colon = declaration.IndexOf(':');
            if (colon < 0) return;
            int count = CharacterIni.ReadInteger(declaration[(colon + 1)..]);
            if (count < 0) return;
            var boxes = new AirBox[count];
            for (int n = 0; n < count && index < lines.Length;)
            {
                string line = Content(lines[index]);
                if (line.Length == 0) { index++; continue; }
                int equals = line.IndexOf('=');
                if (!line.StartsWith("clsn", StringComparison.Ordinal) || equals < 0) break;
                string[] values = line[(equals + 1)..].Split(',');
                if (values.Length < 4) break;
                int x1 = CharacterIni.ReadInteger(values[0]), x2 = CharacterIni.ReadInteger(values[2]);
                int y1 = CharacterIni.ReadInteger(values[1]), y2 = CharacterIni.ReadInteger(values[3]);
                boxes[n++] = new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
                index++;
            }
            next = Array.AsReadOnly(boxes);
            if (declaration.AsSpan(5).StartsWith("default", StringComparison.Ordinal))
                defaults = next;
        }

        public IReadOnlyList<AirBox> Take()
        {
            var boxes = next ?? defaults;
            next = null;
            return boxes;
        }
    }
}
