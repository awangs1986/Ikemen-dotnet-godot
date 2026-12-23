// Ikemen GO v1.0.0 anim.go: ReadAnimFrame and UpdateInterpolation.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ikemen.Core.Animation;

public enum AirBlend { Opaque, Add, Subtract, SubtractAdd }

[Flags]
internal enum AirInterpolation { None = 0, Offset = 1, Scale = 2, Angle = 4, Blend = 8 }

public readonly record struct AirDisplay(Vector2 Scale, float Angle, AirBlend Blend, int SourceAlpha, int DestinationAlpha)
{
    private static readonly Regex NumericLiteral = new(
        @"\A[+-]?(?:(?:[0-9](?:_?[0-9])*(?:\.(?:[0-9](?:_?[0-9])*)?)?|\.[0-9](?:_?[0-9])*)(?:e[+-]?[0-9](?:_?[0-9])*)?|0x(?:_?[0-9a-f](?:_?[0-9a-f])*(?:\.(?:[0-9a-f](?:_?[0-9a-f])*)?)?|\.[0-9a-f](?:_?[0-9a-f])*)p[+-]?[0-9](?:_?[0-9])*)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static AirDisplay Default => new(Vector2.One, 0, AirBlend.Opaque, 255, 0);

    internal static AirDisplay Read(string[] fields)
    {
        var (blend, source, destination) = ReadBlend(fields.Length > 6 ? fields[6] : "");
        return new(new(ReadNumber(7, 1), ReadNumber(8, 1)), ReadNumber(9, 0), blend, source, destination);

        float ReadNumber(int index, float fallback) => index < fields.Length
            ? ReadLegacyNumber(fields[index], fallback) : fallback;
    }

    // ReadAnimFrame first validates with Go's float syntax but converts with
    // Ikemen's Atof. In particular the converter stops at a digit separator,
    // and tests the exponent sign using the original, potentially signed text.
    private static float ReadLegacyNumber(string text, float fallback)
    {
        if (text is "nan" or "inf" or "+inf" or "-inf" or "infinity" or "+infinity" or "-infinity")
            return 0;
        if (!NumericLiteral.IsMatch(text)) return fallback;

        bool negative = text[0] == '-';
        var value = text.AsSpan((negative || text[0] == '+') ? 1 : 0);
        if (value.StartsWith("0x")) return negative ? -0f : 0f;
        if (!double.TryParse(text.Replace("_", "", StringComparison.Ordinal), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double validation) || !double.IsFinite(validation))
            return fallback;

        double mantissa = 0;
        int i = 0, decimalStart = 0;
        for (; i < value.Length; i++)
        {
            if (value[i] == '.') { decimalStart = i + 1; continue; }
            if (!char.IsAsciiDigit(value[i])) break;
            mantissa = mantissa * 10 + (value[i] - '0');
        }

        double power = 0;
        if (i + 1 < value.Length && value[i] == 'e')
        {
            int j = i + 1;
            if (value[j] is '+' or '-') j++;
            for (; j < value.Length && char.IsAsciiDigit(value[j]); j++)
                power = power * 10 + (value[j] - '0');
            if (power != 0)
            {
                if (text[i + 1] == '-') power = -power;
                if (decimalStart == 0) decimalStart = i;
            }
        }
        if (decimalStart > 0) mantissa *= Math.Pow(10, decimalStart - i + power);
        float result = (float)(negative ? -mantissa : mantissa);
        return float.IsFinite(result) ? result : fallback;
    }

    private static (AirBlend, int, int) ReadBlend(string value)
    {
        int first = value.AsSpan().IndexOfAny('a', 's');
        if (first < 0) return (AirBlend.Opaque, 255, 0);
        ReadOnlySpan<char> field = value.AsSpan(first);
        if (field.SequenceEqual("a1")) return (AirBlend.Add, 255, 128);
        if (field.StartsWith("sas")) return Weights(AirBlend.SubtractAdd, field[3..], 255);
        if (field.StartsWith("sa")) return (AirBlend.SubtractAdd, 255, 255);
        if (field.StartsWith("as")) return Weights(AirBlend.Add, field[2..], 0);
        if (field.StartsWith("ss")) return Weights(AirBlend.Subtract, field[2..], 255);
        return (field[0] == 'a' ? AirBlend.Add : AirBlend.Subtract, 255, 255);
    }

    private static (AirBlend, int, int) Weights(AirBlend blend, ReadOnlySpan<char> field, int destination)
    {
        int source = ReadAlpha(ref field);
        if (field.Length > 1 && field[0] == 'd' && char.IsAsciiDigit(field[1]))
        {
            field = field[1..];
            destination = ReadAlpha(ref field);
        }
        return (blend, source, destination);
    }

    private static int ReadAlpha(ref ReadOnlySpan<char> field)
    {
        int count = 0, value = 0;
        while (count < field.Length && char.IsAsciiDigit(field[count]))
            value = (value * 10 + field[count++] - '0') & 0x3fff;
        field = field[count..];
        return Math.Min(value, 255);
    }
}
