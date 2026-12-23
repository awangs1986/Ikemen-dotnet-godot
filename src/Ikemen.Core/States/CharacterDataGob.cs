// Narrow implementation of Go encoding/gob for the three maps used by Ikemen GO
// v1.0.0 SaveFile. No general reflection, type activation, or archive extraction.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ikemen.Core.States;

internal enum CharacterDataKind { Map, Var, FVar }

internal static class CharacterDataGob
{
    private const int IntType = 2, FloatType = 4, StringType = 6, MapType = 64;
    internal const int MaxBytes = 16 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte[] Encode(CharacterDataKind kind, IReadOnlyDictionary<string, float>? maps,
        IReadOnlyDictionary<int, CnsValue>? variables)
    {
        using var stream = new MemoryStream();
        WriteFrame(stream, frame =>
        {
            Signed(frame, IntType);
            Unsigned(frame, 0); // top-level, non-struct singleton
            Signed(frame, (int)kind);
        });
        WriteFrame(stream, frame =>
        {
            Signed(frame, -MapType);
            Unsigned(frame, 4); // wireType.MapT
            Unsigned(frame, 1); // mapType.CommonType
            Unsigned(frame, 2); // CommonType.Id; omit the empty Name
            Signed(frame, MapType);
            Unsigned(frame, 0);
            Unsigned(frame, 1); Signed(frame, kind == CharacterDataKind.Map ? StringType : IntType);
            Unsigned(frame, 1); Signed(frame, kind == CharacterDataKind.Var ? IntType : FloatType);
            Unsigned(frame, 0);
            Unsigned(frame, 0);
        });
        WriteFrame(stream, frame =>
        {
            Signed(frame, MapType);
            Unsigned(frame, 0);
            if (kind == CharacterDataKind.Map)
            {
                Unsigned(frame, (ulong)maps!.Count);
                foreach (var pair in maps.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    byte[] text = Utf8.GetBytes(pair.Key);
                    Unsigned(frame, (ulong)text.Length);
                    frame.Write(text);
                    Float(frame, pair.Value);
                }
                return;
            }
            Unsigned(frame, (ulong)variables!.Count);
            foreach (var pair in variables.OrderBy(x => x.Key))
            {
                Signed(frame, pair.Key);
                if (kind == CharacterDataKind.Var) Signed(frame, pair.Value.Integer);
                else Float(frame, pair.Value.Single);
            }
        });
        if (stream.Length > MaxBytes) throw new InvalidDataException("Character save exceeds the size limit.");
        return stream.ToArray();
    }

    internal static CharacterDataKind DecodeKind(ref Reader stream)
    {
        var header = stream.Frame();
        if (header.Int() != IntType || header.Uint() != 0) throw Invalid();
        int kind = header.Int();
        header.End();
        if (kind is < 0 or > 2) throw Invalid();
        return (CharacterDataKind)kind;
    }

    internal static (Dictionary<string, float>? Maps, Dictionary<int, CnsValue>? Variables)
        DecodeValues(ref Reader stream, CharacterDataKind kind)
    {
        var descriptor = stream.Frame();
        int marker = descriptor.Int();
        if (marker == int.MinValue || marker > -64 || descriptor.Uint() != 4 || descriptor.Uint() != 1) throw Invalid();
        int id = -marker;
        ulong field = descriptor.Uint();
        if (field == 1)
        {
            _ = descriptor.String(); // a wire name is optional and immaterial
            field += descriptor.Uint();
        }
        if (field != 2 || descriptor.Int() != id || descriptor.Uint() != 0) throw Invalid();
        if (descriptor.Uint() != 1 || descriptor.Int() != (kind == CharacterDataKind.Map ? StringType : IntType))
            throw Invalid();
        if (descriptor.Uint() != 1 || descriptor.Int() != (kind == CharacterDataKind.Var ? IntType : FloatType))
            throw Invalid();
        if (descriptor.Uint() != 0 || descriptor.Uint() != 0) throw Invalid();
        descriptor.End();

        var data = stream.Frame();
        if (data.Int() != id || data.Uint() != 0) throw Invalid();
        ulong count = data.Uint();
        if (count > (ulong)(data.Remaining / 2)) throw Invalid();
        if (kind == CharacterDataKind.Map)
        {
            var maps = new Dictionary<string, float>(StringComparer.Ordinal);
            for (ulong i = 0; i < count; i++) maps[data.String()] = data.Float();
            data.End();
            return (maps, null);
        }
        var variables = new Dictionary<int, CnsValue>();
        for (ulong i = 0; i < count; i++)
        {
            int key = data.Int();
            variables[key] = kind == CharacterDataKind.Var ? new(data.Int()) : CnsValue.Float(data.Float());
        }
        data.End();
        return (null, variables);
    }

    private static void WriteFrame(Stream output, Action<Stream> write)
    {
        using var payload = new MemoryStream();
        write(payload);
        Unsigned(output, (ulong)payload.Length);
        payload.Position = 0;
        payload.CopyTo(output);
    }

    private static void Signed(Stream output, int value) => Unsigned(output,
        (ulong)(((long)value << 1) ^ (value >> 31)));

    private static void Float(Stream output, float value) => Unsigned(output,
        BinaryPrimitives.ReverseEndianness(unchecked((ulong)BitConverter.DoubleToInt64Bits(value))));

    private static void Unsigned(Stream output, ulong value)
    {
        if (value < 128) { output.WriteByte((byte)value); return; }
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(buffer, value);
        int start = 0;
        while (buffer[start] == 0) start++;
        output.WriteByte(unchecked((byte)(start - 8)));
        output.Write(buffer[start..]);
    }

    internal static InvalidDataException Invalid() => new("Invalid Ikemen character save data.");

    internal ref struct Reader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> data = remaining;

        internal readonly int Remaining => data.Length;

        internal ulong Uint()
        {
            if (data.IsEmpty) throw Invalid();
            int first = data[0];
            data = data[1..];
            if (first < 128) return (ulong)first;
            int count = 256 - first;
            if (count > 8 || data.Length < count) throw Invalid();
            ulong value = 0;
            for (int i = 0; i < count; i++) value = (value << 8) | data[i];
            data = data[count..];
            return value;
        }

        internal int Int()
        {
            ulong bits = Uint();
            if (bits > uint.MaxValue) throw Invalid();
            int pair = (int)(bits >> 1);
            return (bits & 1) == 0 ? pair : ~pair;
        }

        internal float Float()
        {
            double value = BitConverter.Int64BitsToDouble(unchecked((long)BinaryPrimitives.ReverseEndianness(Uint())));
            if (double.IsFinite(value) && Math.Abs(value) > float.MaxValue) throw Invalid();
            return (float)value;
        }

        private ReadOnlySpan<byte> Bytes()
        {
            ulong length = Uint();
            if (length > (ulong)data.Length) throw Invalid();
            var bytes = data[..(int)length];
            data = data[(int)length..];
            return bytes;
        }

        internal string String()
        {
            try { return Utf8.GetString(Bytes()); }
            catch (DecoderFallbackException) { throw Invalid(); }
        }

        internal Reader Frame() => new(Bytes());
        internal readonly void End() { if (!data.IsEmpty) throw Invalid(); }
    }
}
