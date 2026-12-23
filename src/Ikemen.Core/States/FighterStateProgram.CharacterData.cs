// Ikemen GO v1.0.0 compiler_functions.go saveLoadFileSub, compiler.go paramSaveData
// and paramStringList. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record CharacterDataScript(string Path, CharacterDataKind? Kind,
    string[] ExactMaps, string[] MapSubstrings);

public sealed partial class FighterStateProgram
{
    internal string? CharacterContentRoot { get; private init; }

    private static CharacterDataScript CompileCharacterData(string source, Section section, int state, string controller)
    {
        var path = section.Get("path");
        if (path is null || path.Text.Length < 2 || path.Text[0] != '"' || path.Text[^1] != '"')
            throw Diagnostic(path, "path", "Expected a quoted character data path.");
        var kind = section.Get("savedata");
        CharacterDataKind? value = kind?.Text.ToLowerInvariant() switch
        {
            null => null, "map" => CharacterDataKind.Map, "var" => CharacterDataKind.Var,
            "fvar" => CharacterDataKind.FVar,
            _ => throw Diagnostic(kind, "savedata", "Expected map, var, or fvar."),
        };
        return new(path.Text[1..^1], value, ReadStrings("maps"), ReadStrings("maps.include"));

        string[] ReadStrings(string name)
        {
            if (section.Get(name) is not { } field) return [];
            var entries = new List<string>();
            foreach (string entry in field.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Length < 2 || entry[0] != '"' || entry[^1] != '"')
                    throw Diagnostic(field, name, "Expected a comma-separated list of quoted map keys.");
                try { entries.Add(ReadGoMapKey(entry)); }
                catch (Exception error) when (error is FormatException or DecoderFallbackException)
                { throw Diagnostic(field, name, "Invalid quoted UTF-8 map key."); }
            }
            return entries.ToArray();
        }

        StateCompileException Diagnostic(IniValue? field, string key, string message) =>
            new(new(source, field?.Line ?? section.Line, state, controller, key, field?.Text ?? "", message));
    }

    // Go strconv.Unquote treats octal and \x escapes as bytes, but \u and \U
    // as Unicode scalar values. Decode after assembling the bytes so \xC3\xA9
    // and \u00E9 identify the same key in the engine's UTF-8 map.
    private static string ReadGoMapKey(string literal)
    {
        var utf8 = new UTF8Encoding(false, true);
        using var bytes = new MemoryStream(literal.Length);
        ReadOnlySpan<char> text = literal.AsSpan(1, literal.Length - 2);
        Span<byte> encoded = stackalloc byte[4];

        for (int index = 0; index < text.Length;)
        {
            char value = text[index++];
            if (value is '"' or '\n') throw new FormatException();
            if (value != '\\')
            {
                if (value < 128)
                {
                    bytes.WriteByte((byte)value);
                    continue;
                }
                if (Rune.DecodeFromUtf16(text[(index - 1)..], out var rune, out int consumed)
                    != System.Buffers.OperationStatus.Done) throw new FormatException();
                index += consumed - 1;
                bytes.Write(encoded[..rune.EncodeToUtf8(encoded)]);
                continue;
            }

            if (index == text.Length) throw new FormatException();
            char escape = text[index++];
            switch (escape)
            {
                case 'a': bytes.WriteByte(7); break;
                case 'b': bytes.WriteByte(8); break;
                case 'f': bytes.WriteByte(12); break;
                case 'n': bytes.WriteByte(10); break;
                case 'r': bytes.WriteByte(13); break;
                case 't': bytes.WriteByte(9); break;
                case 'v': bytes.WriteByte(11); break;
                case '"': case '\\': bytes.WriteByte((byte)escape); break;
                case 'x':
                    bytes.WriteByte((byte)Digits(text, ref index, 2, 16));
                    break;
                case 'u': case 'U':
                    uint scalar = Digits(text, ref index, escape == 'u' ? 4 : 8, 16);
                    if (scalar > 0x10FFFF || !Rune.TryCreate((int)scalar, out var unicode)) throw new FormatException();
                    bytes.Write(encoded[..unicode.EncodeToUtf8(encoded)]);
                    break;
                case >= '0' and <= '7':
                    index--;
                    uint octal = Digits(text, ref index, 3, 8);
                    if (octal > 255) throw new FormatException();
                    bytes.WriteByte((byte)octal);
                    break;
                default: throw new FormatException();
            }
        }

        // Go strings may hold invalid UTF-8; managed character maps do not.
        return utf8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);

        static uint Digits(ReadOnlySpan<char> chars, ref int index, int count, uint radix)
        {
            if (index + count > chars.Length) throw new FormatException();
            uint value = 0;
            for (int end = index + count; index < end; index++)
            {
                int digit = chars[index] switch
                {
                    >= '0' and <= '9' => chars[index] - '0',
                    >= 'A' and <= 'F' => chars[index] - 'A' + 10,
                    >= 'a' and <= 'f' => chars[index] - 'a' + 10,
                    _ => -1
                };
                if ((uint)digit >= radix) throw new FormatException();
                value = value * radix + (uint)digit;
            }
            return value;
        }
    }
}
