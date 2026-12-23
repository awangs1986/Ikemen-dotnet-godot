using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Ikemen.Core.Content;

internal sealed record IniValue(string Key, string Text, string Source, int Line);

internal sealed record CharacterSection(string Name, string Subname = "")
{
    internal string AuthoredSubname { get; init; } = Subname;
    internal Dictionary<string, IniValue> Values { get; } = new(StringComparer.Ordinal);
    internal IniValue? Get(string key) => Values.GetValueOrDefault(key);
    // A Latin-1 view of the authored bytes for the original wire checksum.
    internal string? NameBytes { get; set; }
}

// Ikemen GO common.go: LoadText, SplitAndTrim, SectionName, ReadIniSection and IniSection.Parse.
// Per-value decoding keeps the UTF-8 fast path when another value in the same file uses Shift JIS.
internal static class CharacterIni
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    internal static List<CharacterSection> Read(string source, byte[] bytes)
    {
        var sections = new List<CharacterSection>();
        CharacterSection? section = null;
        ReadOnlySpan<byte> data = bytes;
        if (data.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
            data = data[3..];

        int number = 0;
        foreach (string raw in Encoding.Latin1.GetString(data).Split('\n'))
        {
            number++;
            int comment = raw.IndexOf(';');
            string line = (comment >= 0 ? raw[..comment] : raw).Trim();
            if (line.StartsWith('['))
            {
                section = null;
                if (!line.EndsWith(']')) continue;
                string header = line[1..line.IndexOf(']')];
                int space = header.IndexOf(' ');
                string name = space < 0 ? header : header[..(space + 1)];
                string subname = space < 0 ? "" : header[(space + 1)..];
                section = new(name.ToLowerInvariant(), subname.ToLowerInvariant()) { AuthoredSubname = subname };
                sections.Add(section);
                continue;
            }
            if (section is null) continue;
            int first = line.IndexOfAny(new[] { '=', ' ', '\t' });
            if (first <= 0) continue;
            string key = line[..first].ToLowerInvariant();
            int equals = line.IndexOf('=');
            string text = equals >= 0 ? line[(equals + 1)..].Trim() : "";
            var value = new IniValue(key, DecodeValue(Encoding.Latin1.GetBytes(text)), source, number);
            if (section.Values.TryAdd(key, value) && key == "name")
                section.NameBytes = Unquote(text, files: false);
        }
        return sections;
    }

    internal static string DecodeValue(byte[] value)
    {
        try { return Utf8.GetString(value); }
        catch (DecoderFallbackException) { return ShiftJis.GetString(value); }
    }

    internal static string Unquote(string value, bool files)
    {
        if (value.Length >= 2 && value[0] == value[^1] &&
            (value[0] == '"' || (files && value[0] == '\'')))
            return value[1..^1];
        return value;
    }

    // common.go: Atoi used by ReadI32 and natural ordering.
    internal static int ReadInteger(string value)
    {
        value = value.Trim();
        bool negative = value.StartsWith('-');
        int start = negative || value.StartsWith('+') ? 1 : 0;
        long result = 0;
        for (int i = start; i < value.Length && char.IsAsciiDigit(value[i]); i++)
        {
            result = result * 10 + (value[i] - '0');
            if (result > int.MaxValue) return negative ? int.MinValue : int.MaxValue;
        }
        return (int)(negative ? -result : result);
    }

    internal static (int Major, int Minor) ReadMugenVersion(string? text)
    {
        Span<ushort> version = [0, 0];
        return ReadVersion(text, version) && version[0] == 1 && version[1] <= 1
            ? (version[0], version[1]) : (0, 5);
    }

    internal static (int Major, int Minor, int Patch) ReadIkemenVersion(string? text)
    {
        Span<ushort> version = [0, 0, 0];
        ReadVersion(text, version);
        return (version[0], version[1], version[2]);
    }

    // A malformed component ends parsing. Ikemen retains the earlier components.
    private static bool ReadVersion(string? text, Span<ushort> components)
    {
        string[] parts = (text ?? "").Split('.');
        for (int i = 0; i < Math.Min(parts.Length, components.Length); i++)
            if (!ushort.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out components[i]))
                return false;
        return true;
    }
}
