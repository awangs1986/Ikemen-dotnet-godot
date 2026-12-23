// Ikemen GO v1.0.0 char.go loadMovelists and common.go LoadText.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Ikemen.Core.Content;

internal static class CharacterMoveLists
{
    internal static IEnumerable<IniValue> Entries(CharacterSection? files)
    {
        if (files is null) yield break;
        if (files.Get("movelist") is { } primary) yield return primary;
        if (files.Get("movelist0") is { } alternate) yield return alternate;
        foreach (var field in files.Values.Values)
            if (field.Key is not ("movelist" or "movelist0") && Index(field.Key) >= 0)
                yield return field;
    }

    internal static int Index(string key)
    {
        const string prefix = "movelist";
        if (key == prefix) return 0;
        return key.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(key.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            && value >= 0 ? value : -1;
    }

    internal static string Decode(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) data = data[3..];
        return Encoding.UTF8.GetString(data);
    }
}
