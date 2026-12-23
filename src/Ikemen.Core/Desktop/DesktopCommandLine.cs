// Port of Ikemen GO src/main.go:214 at 81c6da71d689625e20db79586815b695da00dd6d.
// See THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ikemen.Core;

internal static partial class DesktopCommandLine
{
    private static readonly HashSet<string> BooleanFlags = new(StringComparer.Ordinal)
    {
        "-windowed", "-togglelifebars", "-maxpowermode", "-debug", "-nojoy", "-nomusic", "-nosound"
    };

    private static bool IsHelpAlias(string argument) => argument is "-h" or "-%" or "-?";

    public static bool RequestsHelp(Dictionary<string, string> options)
    {
        foreach (var key in options.Keys)
            if (IsHelpAlias(key))
                return true;
        return false;
    }

    public static Dictionary<string, string> Parse(IReadOnlyList<string> args)
    {
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        var pending = "";
        var flagsEncountered = false;
        var player = 1;
        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            if (i + 1 < args.Count && PlayerFlag().IsMatch(argument) && PlayerSuffix().IsMatch(args[i + 1]))
                argument += args[++i];

            var flag = argument.StartsWith('-');
            if (pending.Length != 0 && (!flag || IsNegativeFloatValue(argument)))
            {
                flags[pending] = argument;
                pending = "";
            }
            else if (flag)
            {
                flagsEncountered = true;
                if (IsHelpAlias(argument))
                    return new Dictionary<string, string>(StringComparer.Ordinal) { [argument] = "true" };
                if (BooleanFlags.Contains(argument))
                {
                    flags[argument] = "true";
                }
                else
                {
                    flags[argument] = "";
                    pending = argument;
                }
            }
            else if (!flagsEncountered && player <= 2)
            {
                flags[$"-p{player++}"] = argument;
            }
        }

        if (pending.Length != 0)
            flags[pending] = "true";
        return flags;
    }

    // Only leading '-' tokens need numeric classification. Keep the authored string;
    // each option's consumer is still responsible for parsing its own value.
    private static bool IsNegativeFloatValue(string value)
    {
        if (value.Equals("-inf", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("-infinity", StringComparison.OrdinalIgnoreCase))
            return true;

        if (value.StartsWith("-0x", StringComparison.OrdinalIgnoreCase))
        {
            var match = HexFloat().Match(value);
            return match.Success && HexFloatInRange(match.Groups["mantissa"].ValueSpan,
                match.Groups["exponent"].ValueSpan);
        }

        return DecimalFloat().IsMatch(value) &&
            double.TryParse(value.Replace("_", "", StringComparison.Ordinal), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double result) && double.IsFinite(result);
    }

    // The original stock Lua script calls tonumber with no explicit base.
    internal static bool TryParseStockNumber(string text, out double result)
    {
        string token = text.Trim(' ', '\t', '\n');
        result = 0;
        if (!token.Contains('.'))
        {
            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> digits = token.AsSpan(2);
                bool negative = digits.StartsWith("-");
                if (negative || digits.StartsWith("+")) digits = digits[1..];
                ulong max = negative ? 1UL << 63 : long.MaxValue;
                if (!ulong.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong magnitude)
                    || magnitude > max)
                    return false;
                result = negative ? -(double)magnitude : magnitude;
                return true;
            }
            if (!long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
                return false;
            result = integer;
            return true;
        }

        if (DecimalFloat().IsMatch(token))
            return double.TryParse(token.Replace("_", "", StringComparison.Ordinal), NumberStyles.Float,
                CultureInfo.InvariantCulture, out result) && double.IsFinite(result);

        var hex = HexFloat().Match(token);
        if (!hex.Success || !HexFloatInRange(hex.Groups["mantissa"].ValueSpan, hex.Groups["exponent"].ValueSpan))
            return false;

        // Keep the leading nibbles and a sticky bit for float rounding. The exponent
        // is applied after normalizing the significand so the integer cannot overflow.
        ulong significant = 0;
        int retained = 0, offset = 0;
        bool fraction = false, droppedNonzero = false;
        foreach (char c in hex.Groups["mantissa"].ValueSpan)
        {
            if (c == '_') continue;
            if (c == '.') { fraction = true; continue; }
            uint digit = c is >= '0' and <= '9' ? (uint)(c - '0') : (uint)((c | 32) - 'a' + 10);
            if (fraction) offset--;
            if (retained == 0 && digit == 0) continue;
            if (retained < 15) { significant = (significant << 4) | digit; retained++; }
            else { droppedNonzero |= digit != 0; offset++; }
        }
        if (droppedNonzero) significant |= 1;
        var exponent = hex.Groups["exponent"].ValueSpan;
        int power = 0;
        foreach (char c in exponent)
            if (c is >= '0' and <= '9' && power < 10000) power = power * 10 + c - '0';
        result = Math.ScaleB(significant, 4 * offset + (exponent[0] == '-' ? -power : power));
        if (token[0] == '-') result = -result;
        return true;
    }

    private static bool HexFloatInRange(ReadOnlySpan<char> mantissa, ReadOnlySpan<char> exponent)
    {
        bool negativeExponent = exponent[0] == '-';
        int power = 0;
        foreach (char c in exponent)
        {
            // The pinned strconv reader stops accumulating once the exponent reaches 10000.
            if (c is >= '0' and <= '9' && power < 10000)
                power = power * 10 + (c - '0');
        }

        long digitCount = 0, wholeDigits = -1, firstNonzero = -1;
        int highestBit = 0, leadingOnes = 0;
        bool allOnes = true;
        foreach (char c in mantissa)
        {
            if (c == '_') continue;
            if (c == '.')
            {
                wholeDigits = digitCount;
                continue;
            }
            int digit = c is >= '0' and <= '9' ? c - '0' : (c | 32) - 'a' + 10;
            if (firstNonzero < 0 && digit != 0)
            {
                firstNonzero = digitCount;
                highestBit = digit >= 8 ? 3 : digit >= 4 ? 2 : digit >= 2 ? 1 : 0;
                for (int bit = highestBit; bit >= 0; bit--)
                    CountOne(digit, bit);
            }
            else if (firstNonzero >= 0 && allOnes && leadingOnes < 54)
            {
                for (int bit = 3; bit >= 0 && leadingOnes < 54; bit--)
                    CountOne(digit, bit);
            }
            digitCount++;
        }
        if (firstNonzero < 0) return true; // Zero remains finite even with a large exponent.
        if (wholeDigits < 0) wholeDigits = digitCount;
        long topPower = 4 * (wholeDigits - firstNonzero - 1) + highestBit +
            (negativeExponent ? -power : power);
        // At exponent 1023, rounding 54 leading one bits is exactly at or beyond
        // the halfway point between the largest finite double and infinity.
        return topPower < 1023 || topPower == 1023 && leadingOnes < 54;

        void CountOne(int digit, int bit)
        {
            if ((digit & (1 << bit)) == 0) allOnes = false;
            else if (allOnes) leadingOnes++;
        }
    }

    [GeneratedRegex(@"\A[+-]?(?:[0-9](?:_?[0-9])*(?:\.(?:[0-9](?:_?[0-9])*)?)?|\.[0-9](?:_?[0-9])*)(?:[eE][+-]?[0-9](?:_?[0-9])*)?\z")]
    private static partial Regex DecimalFloat();

    [GeneratedRegex(@"\A[+-]?0[xX](?<mantissa>_?[0-9a-fA-F](?:_?[0-9a-fA-F])*(?:\.(?:[0-9a-fA-F](?:_?[0-9a-fA-F])*)?)?|\.[0-9a-fA-F](?:_?[0-9a-fA-F])*)[pP](?<exponent>[+-]?[0-9](?:_?[0-9])*)\z")]
    private static partial Regex HexFloat();

    [GeneratedRegex(@"\A-p[0-9]+\z")]
    private static partial Regex PlayerFlag();

    [GeneratedRegex(@"\A\.[A-Za-z][A-Za-z0-9]*\z")]
    private static partial Regex PlayerSuffix();
}
