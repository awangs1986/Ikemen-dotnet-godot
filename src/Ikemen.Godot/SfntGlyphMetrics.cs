using System;
using System.Buffers.Binary;

namespace Ikemen.Godot;

/// <summary>Reads metrics which Godot's text API does not expose for glyph zero.</summary>
internal static class SfntGlyphMetrics
{
    public static float MissingGlyphAdvance(ReadOnlySpan<byte> bytes, int height)
    {
        if (bytes.Length < 12 || height <= 0) return 0;
        uint face = 0;
        // Collections store the first face's directory separately; table offsets are file-relative.
        if (bytes[..4].SequenceEqual("ttcf"u8))
        {
            if (bytes.Length < 16 || BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) == 0) return 0;
            face = BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]);
        }
        if (face > bytes.Length - 12) return 0;
        int directory = (int)face;
        var version = bytes.Slice(directory, 4);
        if (BinaryPrimitives.ReadUInt32BigEndian(version) != 0x00010000 &&
            !version.SequenceEqual("OTTO"u8) && !version.SequenceEqual("true"u8)) return 0;

        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(bytes[(directory + 4)..]);
        int entries = directory + 12;
        if (tableCount > (bytes.Length - entries) / 16) return 0;
        int unitsPerEm = 0, advance = -1;
        for (int i = 0; i < tableCount; i++)
        {
            var entry = bytes.Slice(entries + i * 16, 16);
            bool head = entry[..4].SequenceEqual("head"u8), hmtx = entry[..4].SequenceEqual("hmtx"u8);
            if (!head && !hmtx) continue;
            uint start = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
            uint needed = head ? 20u : 4u;
            if (start > bytes.Length || length > bytes.Length - start || length < needed) return 0;
            if (head) unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(bytes[((int)start + 18)..]);
            else advance = BinaryPrimitives.ReadUInt16BigEndian(bytes[(int)start..]);
        }
        return unitsPerEm > 0 && advance >= 0 ? (float)advance * height / unitsPerEm : 0;
    }
}
