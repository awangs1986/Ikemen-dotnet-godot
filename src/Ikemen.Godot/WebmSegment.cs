using System;
using System.IO;

namespace Ikemen.Godot;

/// <summary>Read only the EBML header and the first Segment extent. Leave packet validation to the decoder.</summary>
internal static class WebmSegment
{
    private const long Header = 0x1A45DFA3;
    private const long Segment = 0x18538067;
    private const long Void = 0xEC;
    private const long Crc32 = 0xBF;

    // A damaged Cues trailer need not lose a single frame. Count missing bytes
    // independently of decoder EOF. An unknown length is legal for streaming.
    internal static long? MissingBytes(Stream source)
    {
        if (!source.CanSeek) return null;
        long start = source.Position;
        try
        {
            if (ReadInteger(source, id: true) != Header || ReadInteger(source, id: false) is not long length)
                return null;
            // Skip top-level padding without allocating buffers for declared lengths.
            for (int index = 0; index < 64 && length <= source.Length - source.Position; index++)
            {
                source.Position += length;
                long? element = ReadInteger(source, id: true);
                if (ReadInteger(source, id: false) is not long size) return null;
                if (element == Segment) return Math.Max(0, size - (source.Length - source.Position));
                if (element is not (Void or Crc32)) return null;
                length = size;
            }
            return null;
        }
        finally
        {
            source.Position = start;
        }
    }

    // IDs retain their marker bit. In an element size, all payload bits set
    // denotes unknown length, never a request to read 2^56 - 1 bytes.
    private static long? ReadInteger(Stream source, bool id)
    {
        int first = source.ReadByte();
        if (first <= 0) return null;
        int mask = 0x80;
        int width = 1;
        while ((first & mask) == 0)
        {
            mask >>= 1;
            width++;
        }
        if (id && width > 4) return null;
        long value = id ? first : first & (mask - 1);
        for (int i = 1; i < width; i++)
        {
            int next = source.ReadByte();
            if (next < 0) return null;
            value = (value << 8) | (byte)next;
        }
        return !id && value == (1L << (7 * width)) - 1 ? null : value;
    }
}
