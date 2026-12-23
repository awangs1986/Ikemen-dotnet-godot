// Ikemen GO v1.0.0 compiler.go evaluateComparison, parseOldAnimElemStyle,
// and the numeric-suffix projectile triggers in expValue.
using System;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private bool StrictLegacySyntax => strictScript || locals is not null;

    private Operand ReadTimeModulo()
    {
        ReadLegacyEquality("TimeMod");
        if (!TryReadLegacyInteger(allowNegative: false, out int period) || period <= 0)
            throw Error("TimeMod requires a positive integer period");
        var test = ReadLegacyComparison("TimeMod", required: true, out _);
        return Contextual(context => CnsValue.Bool(test(context.Subject.StateTime % period)));
    }

    private Operand ReadLegacyProjectileContact(string trigger, string baseName, ProjectileContactKind? kind)
    {
        string suffix = trigger[baseName.Length..];
        int id = 0;
        foreach (char digit in suffix)
        {
            if (!char.IsAsciiDigit(digit))
            {
                if (StrictLegacySyntax) throw Error($"Invalid projectile ID '{suffix}'");
                id = 0;
                break;
            }
            id = (int)Math.Min((long)id * 10 + digit - '0', int.MaxValue);
        }

        ReadLegacyEquality(baseName);
        if (!TryReadLegacyInteger(allowNegative: false, out int first))
            throw Error($"{baseName} requires an integer on its first comparison");
        if (StrictLegacySyntax && first is not (0 or 1)) throw Error($"{baseName} must be compared against 0 or 1");

        var test = ReadLegacyComparison(baseName, required: false, out bool hasSecond);
        return Contextual(context =>
        {
            int elapsed = context.Subject.ReadProjectileContactTime(id, kind);
            bool matched = (!hasSecond || elapsed >= 0) && test(elapsed);
            return CnsValue.Bool(first == 0 ? !matched : matched);
        });
    }

    private void ReadLegacyEquality(string name)
    {
        if (Take("=")) return;
        if (Take("!=") && !StrictLegacySyntax) return;
        throw Error($"Expected '=' after {name}");
    }

    private Func<int, bool> ReadLegacyComparison(string name, bool required, out bool comma)
    {
        comma = Take(",");
        string op = "";
        foreach (string candidate in new[] { "!=", ">=", "<=", "=", ">", "<" })
        {
            if (!Take(candidate)) continue;
            op = candidate;
            break;
        }
        if (required && !comma && op.Length == 0) throw Error($"Expected {name} comparison");
        if (op is "" or "=" or "!=")
        {
            bool includeLow = Take("[");
            if (includeLow || Take("("))
            {
                if (!TryReadLegacyInteger(allowNegative: true, out int low) || !Take(",") ||
                    !TryReadLegacyInteger(allowNegative: true, out int high))
                    throw Error($"Expected two integer bounds for {name}");
                bool includeHigh = Take("]");
                if (!includeHigh && !Take(")")) throw Error($"Expected closing range delimiter for {name}");
                return elapsed => ((includeLow ? elapsed >= low : elapsed > low) &&
                    (includeHigh ? elapsed <= high : elapsed < high)) != (op == "!=");
            }
        }

        if (!TryReadLegacyInteger(allowNegative: true, out int value) && op.Length > 0)
            throw Error($"Expected integer comparison value for {name}");
        return op switch
        {
            "!=" => elapsed => elapsed != value,
            ">=" => elapsed => elapsed >= value,
            "<=" => elapsed => elapsed <= value,
            ">" => elapsed => elapsed > value,
            "<" => elapsed => elapsed < value,
            _ => elapsed => elapsed == value
        };
    }

    private bool TryReadLegacyInteger(bool allowNegative, out int value)
    {
        int original = index;
        bool negative = allowNegative && Take("-");
        SkipSpace();
        int start = index;
        long magnitude = 0;
        long maximum = negative ? -(long)int.MinValue : int.MaxValue;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
            magnitude = Math.Min(magnitude * 10 + text[index++] - '0', maximum);

        if (index == start || index < text.Length && (text[index] is '.' or '_' || char.IsAsciiLetter(text[index])))
        {
            index = original;
            value = 0;
            return false;
        }
        value = (int)(negative ? -magnitude : magnitude);
        return true;
    }
}
