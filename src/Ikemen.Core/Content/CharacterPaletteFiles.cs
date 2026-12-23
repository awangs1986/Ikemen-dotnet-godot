using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ikemen.Core.Content;

internal static class CharacterPaletteFiles
{
    internal const int DefaultLimit = 100;

    internal static IEnumerable<(int Slot, IniValue Reference)> Entries(CharacterSection? files, int limit)
    {
        if (files is null) yield break;
        foreach (var entry in files.Values.Values
            .Select(value => (Slot: Slot(value.Key), Reference: value))
            .Where(entry => entry.Slot >= 1 && entry.Slot <= limit && entry.Reference.Text.Length != 0)
            .OrderBy(entry => entry.Slot))
            yield return entry;
    }

    internal static int Slot(string key) =>
        key.Length > 3 && key.StartsWith("pal", StringComparison.Ordinal) && key[3] != '0' &&
        int.TryParse(key.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) &&
        slot <= ushort.MaxValue ? slot : 0;

    internal static (string? Path, byte[]? Bytes, string? Error) Read(string root, string definition, string reference)
    {
        try
        {
            string? path = ScreenpackAssets.ResolveBeside(root, definition, reference);
            return path is null ? (null, null, "Referenced palette file not found.")
                : (path, DesktopMotifFile.Read(root, path), null);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null, error.Message);
        }
    }
}
