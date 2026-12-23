using System;

namespace Ikemen.Core.Netplay;

/// <summary>Incremental IEEE CRC-32 for Ikemen's synchronized match state.</summary>
internal struct IkemenCrc32()
{
    private const uint Polynomial = 0xedb88320;
    private static readonly uint[] Table = CreateTable();
    private uint value = uint.MaxValue;

    internal readonly uint Value => ~value;

    internal void AddLittleEndian(int word)
    {
        for (int shift = 0; shift < 32; shift += 8) Add((byte)(word >> shift));
    }

    internal void AddBigEndian(uint word)
    {
        for (int shift = 24; shift >= 0; shift -= 8) Add((byte)(word >> shift));
    }

    internal void AddBigEndian(int word) => AddBigEndian(unchecked((uint)word));

    // The caller supplies a Latin-1 view of the original DEF bytes, with quotes removed.
    internal static uint Name(string originalBytes)
    {
        var crc = new IkemenCrc32();
        foreach (char value in originalBytes) crc.Add((byte)value);
        return crc.Value;
    }

    private void Add(byte next) => value = Table[(byte)(value ^ next)] ^ (value >> 8);

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (int index = 0; index < table.Length; index++)
        {
            uint remainder = (uint)index;
            for (int bit = 0; bit < 8; bit++)
                remainder = (remainder >> 1) ^ ((remainder & 1) != 0 ? Polynomial : 0);
            table[index] = remainder;
        }
        return table;
    }
}
