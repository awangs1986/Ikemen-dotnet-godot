// Ikemen GO compiler.go fullExpression and bytecode.go BytecodeValue / BytecodeExp.run.
// Translated expression operations for the CNS walking path. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Combat;
using Ikemen.Core.Commands;

namespace Ikemen.Core.States;

internal static class CnsStateType
{
    internal static char Parse(string field, string text)
    {
        char value = text.Length == 0 ? '\0' : char.ToUpperInvariant(text[0]);
        string allowed = field switch { "statetype" => "SCAL", "movetype" => "IAH", _ => "SCAN" };
        return allowed.Contains(value) ? value : '\0';
    }
}

internal readonly record struct CnsValue(double Value, bool Floating = false)
{
    internal int Integer => double.IsNaN(Value) ? 0 : (int)Value;
    internal long Integer64 => double.IsNaN(Value) ? 0 : (long)Value;
    internal float Single => double.IsNaN(Value) ? 0 : (float)Value;
    internal bool Boolean => Value != 0 && !double.IsNaN(Value);
    internal static CnsValue Bool(bool value) => new(value ? 1 : 0);
    // BytecodeFloat/SetF clear the float tag on NaN; later arithmetic must not
    // promote an Undefined plus an integer to float just because it came from floats.
    internal static CnsValue Float(float value) => float.IsNaN(value) ? new(double.NaN) : new(value, true);
}

internal delegate CnsValue CnsExpression(FighterStateMachine fighter);
internal delegate bool CommandValidator(string name, bool self);

internal sealed partial class CnsExpressionCompiler(string text, bool compileLegacyExponentBits,
    IReadOnlyDictionary<string, int>? locals = null,
    bool strictScript = false, bool eagerLogicalOperands = false, CommandValidator? validateCommand = null,
    Action<string>? internString = null)
{
    private delegate CnsValue Operand(Evaluation evaluation);

    private readonly record struct Evaluation(FighterStateMachine Origin, FighterStateMachine Subject,
        FighterStateMachine LocalOwner)
    {
        // Supply an author version only for typed constants, never by inferring it from a missing owner.
        internal bool? TypedLegacyExponentBits { get; init; }
        internal Evaluation AtOrigin => this with { Subject = Origin };
        internal Evaluation StartingAtSubject => this with { Origin = Subject };
        internal float LocalScaleRatio => Subject.LocalScale / Origin.LocalScale;
    }

    private Evaluation TypedConstant => new() { TypedLegacyExponentBits = compileLegacyExponentBits };

    private int index;
    private int runtimeOperands;
    // PalFXVar needs a live subject, but runtimeOperands also controls legacy
    // redirection syntax. Only combine them when guarding empty-context evaluation.
    private int paletteReads;
    private (int Runtime, int Palette) ContextReads => (runtimeOperands, paletteReads);
    private List<string>? pendingMathWarnings;
    private bool? needsMathDiagnostics;
    private bool TrackNumericLiterals => needsMathDiagnostics ??=
        text.Contains('/') || text.Contains('%') || text.Contains("**", StringComparison.Ordinal);

    // Only these explicitly bound values can be inspected without a combat context.
    // Parentheses preserve the operand. Other delegates may capture a fighter.
    private sealed class NumericLiteral(CnsValue value)
    {
        internal CnsValue Value { get; } = value;
        internal CnsValue Read(Evaluation _) => Value;
    }

    private void QueueMathWarning(string message)
    {
        if (strictScript || locals is not null) (pendingMathWarnings ??= []).Add(message);
    }

    internal CnsExpression Compile(bool integerConstant = false)
    {
        var result = Expression(1);
        RequireEnd();
        var expression = Bind(result);
        if (!integerConstant || ContextReads != (0, 0)) return expression;
        // Ikemen's typedExp converts compile-time values but leaves dynamic expressions in their original type.
        int value = result(TypedConstant).Integer;
        return _ => new(value);
    }

    internal (CnsExpression First, CnsExpression? Second) CompilePair(bool integerConstants = false)
    {
        var first = Argument();
        var second = Take(",") ? Argument() : null;
        RequireEnd();
        return (first, second);

        CnsExpression Argument()
        {
            var previous = ContextReads;
            var operand = Expression(1);
            if (!integerConstants || ContextReads != previous) return Bind(operand);
            int value = operand(TypedConstant).Integer;
            return _ => new(value);
        }
    }

    internal CnsExpression[] CompileArguments()
    {
        SkipSpace();
        if (index == text.Length) return [];
        var arguments = new List<CnsExpression> { Bind(Expression(1)) };
        while (Take(",")) arguments.Add(Bind(Expression(1)));
        RequireEnd();
        return arguments.ToArray();
    }

    internal (CnsExpression Priority, TradeType Trade) CompileHitPriority()
    {
        var value = Bind(Expression(1));
        TradeType trade = TradeType.Hit;
        if (Take(",") && index < text.TrimEnd().Length)
            trade = Identifier()[0] switch
            {
                'h' => TradeType.Hit, 'm' => TradeType.Miss, 'd' => TradeType.Dodge,
                _ => throw Error("Invalid HitDef priority type")
            };
        RequireEnd();
        return (value, trade);
    }

    internal CnsExpression?[] CompileGroundVelocity()
    {
        var axes = new List<CnsExpression?>(3);
        do
        {
            if (axes.Count == 3) throw Error("Expected at most three velocity axes");
            SkipSpace();
            int start = index;
            if (Take("n") || Take("N"))
            {
                SkipSpace();
                if (index == text.Length || text[index] == ',' && axes.Count == 0)
                {
                    axes.Add(null);
                    continue;
                }
                index = start;
            }
            axes.Add(Bind(Expression(1)));
        } while (Take(","));
        RequireEnd();
        return axes.ToArray();
    }

    internal (CnsExpression[] Coordinates, char Anchor) CompileTargetAnchor()
    {
        var coordinates = new List<CnsExpression> { Bind(Expression(1)) };
        if (Take(",")) coordinates.Add(Bind(Expression(1)));
        char anchor = 'f';
        if (Take(","))
        {
            // Ikemen uses the first letter of the remaining token for head, mid or foot.
            string tail = text[index..].Trim();
            if (tail.Length > 0)
            {
                anchor = char.ToLowerInvariant(tail[0]);
                if (anchor is not ('h' or 'm' or 'f')) throw Error("Invalid BindToTarget position type");
            }
            index = text.Length;
        }
        RequireEnd();
        return (coordinates.ToArray(), anchor);
    }

    private static CnsExpression Bind(Operand operand) => fighter => operand(new(fighter, fighter, fighter));

    private void RequireEnd()
    {
        SkipSpace();
        if (index != text.Length) throw Error("Unsupported CNS expression");
        if (pendingMathWarnings is null) return;
        foreach (string warning in pendingMathWarnings) Console.Error.WriteLine(warning);
        pendingMathWarnings.Clear();
    }

    private FormatException Error(string message, int? offset = null) =>
        new($"{message} at column {(offset ?? index) + 1} in '{text}'");

    private void SkipSpace()
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
    }

    private bool Take(string token)
    {
        SkipSpace();
        if (!text.AsSpan(index).StartsWith(token, StringComparison.Ordinal)) return false;
        index += token.Length;
        return true;
    }

    private string Identifier(bool caseSensitive = false)
    {
        SkipSpace();
        var begin = index;
        while (index < text.Length && (char.IsAsciiLetterOrDigit(text[index]) || text[index] is '_' or '.')) index++;
        if (begin == index) throw Error("Expected identifier");
        string identifier = text[begin..index];
        return caseSensitive ? identifier : identifier.ToLowerInvariant();
    }

    // compiler.go:4466-4489 validates the selector before fetching its closing parenthesis.
    private Operand ReadDebugMode()
    {
        if (!Take("(")) throw Error("Missing '(' after debugmode");
        SkipSpace();
        int begin = index;
        string selector = CurrentToken();
        index += selector.Length;
        Operand value = selector switch
        {
            "accel" => Runtime(f => CnsValue.Float(f.DebugMode.Acceleration)),
            "clsndisplay" => Runtime(f => CnsValue.Bool(f.DebugMode.CollisionDisplay)),
            "debugdisplay" => Runtime(f => CnsValue.Bool(f.DebugMode.DisplayVisible)),
            "lifebarhide" => Runtime(f => CnsValue.Bool(f.DebugMode.LifebarHidden)),
            "roundreset" => Runtime(f => CnsValue.Bool(f.DebugMode.RoundReset)),
            "wireframedisplay" => Runtime(f => CnsValue.Bool(f.DebugMode.WireframeDisplay)),
            _ => throw Error($"Invalid Debug trigger argument: {selector}", begin)
        };
        if (!Take(")")) throw Error($"Missing ')' before {CurrentToken()}");
        return value;

        // This selector is a single compiler.go token, not a general identifier.
        // Keep the diagnostic spelling and leave the parser on the offending column.
        string CurrentToken()
        {
            ReadOnlySpan<char> rest = text.AsSpan(index);
            if (rest.IsEmpty) return "";
            if (rest.Length >= 2 && rest[..2] is ":=" or "!=" or ">=" or "<=" or "&&" or "^^" or "||" or "**")
                return rest[..2].ToString();

            int length = 0;
            if (char.IsAsciiDigit(rest[0]) || rest[0] == '.')
            {
                while (length < rest.Length && char.IsAsciiDigit(rest[length])) length++;
                if (length < rest.Length && rest[length] == '.')
                {
                    length++;
                    while (length < rest.Length && char.IsAsciiDigit(rest[length])) length++;
                }
                if (length < rest.Length && rest[length] is 'e' or 'E')
                {
                    length++;
                    if (length < rest.Length && rest[length] is '+' or '-') length++;
                    while (length < rest.Length && char.IsAsciiDigit(rest[length])) length++;
                }
            }
            else
            {
                const string separators = " !=<>()|&+-*/%,[]^:;{}#\"\t\r\n";
                if (rest[0] == '~') return "~";
                length = rest.IndexOfAny(separators);
                if (length < 0) length = rest.Length;
                else if (length == 0 && rest[0] != '#') length = 1;
            }
            return rest[..length].ToString().ToLowerInvariant();
        }
    }

    private const int EqualityPrecedence = 7;
    private const int AdditionPrecedence = 9;

    // Match multi-character operators before their single-character prefixes.
    private static readonly (string Token, int Precedence)[] Operators =
    [
        ("||", 1), ("^^", 2), ("&&", 3), ("|", 4), ("^", 5), ("&", 6),
        ("!=", EqualityPrecedence), ("=", EqualityPrecedence), (">=", 8), ("<=", 8), (">", 8), ("<", 8),
        ("+", AdditionPrecedence), ("-", AdditionPrecedence), ("**", 11), ("*", 10), ("/", 10), ("%", 10)
    ];

    private Operand Expression(int minimum)
    {
        int operandsBefore = runtimeOperands;
        var left = Atom();
        while (true)
        {
            SkipSpace();
            string? op = null;
            int precedence = 0;
            foreach (var item in Operators)
            {
                if (!text.AsSpan(index).StartsWith(item.Token, StringComparison.Ordinal)) continue;
                if (item.Precedence < minimum) return left;
                op = item.Token;
                precedence = item.Precedence;
                break;
            }
            if (op is null) return left;
            index += op.Length;
            if (op is "=" or "!=" && ReadInterval(left, op == "!=", operandsBefore) is { } interval)
            {
                left = interval;
                continue;
            }
            var right = Expression(precedence + 1);
            // Fold only proven literal subtrees. compiler.go expPow uses the
            // compiling player's version, not the eventual state recipient's.
            if (left.Target is NumericLiteral x && right.Target is NumericLiteral y &&
                op is "**" or "+" or "-" or "*" or "/" or "%")
            {
                CnsValue value;
                if (op == "**")
                {
                    value = Exponentiate(x.Value, y.Value, compileLegacyExponentBits);
                    if (float.IsInfinity(value.Single)) QueueMathWarning("Invalid exponentiation");
                }
                else if (op == "+") value = Add(x.Value, y.Value);
                else if (op == "-") value = Subtract(x.Value, y.Value);
                else if (op == "*") value = Multiply(x.Value, y.Value);
                else
                {
                    value = DivideOrRemainder(op, x.Value, y.Value, out string? warning);
                    if (warning is not null) QueueMathWarning(warning);
                }
                left = new NumericLiteral(value).Read;
                continue;
            }
            left = Binary(op, left, right, eagerLogicalOperands: eagerLogicalOperands,
                reportDivisor: runtimeOperands != operandsBefore);
            if (op == "**" && runtimeOperands != operandsBefore) left = CheckPowerAtExecution(left);
        }
    }

    private Operand? ReadInterval(Operand tested, bool negate, int operandsBefore)
    {
        int start = index;
        var operandsAfterValue = ContextReads;
        int warningsAfterValue = pendingMathWarnings?.Count ?? 0;
        bool includeLower = Take("[");
        if (!includeLower && !Take("(")) return null;
        var lower = Expression(1);
        if (!Take(","))
        {
            if (includeLower) throw Error("Expected ',' after the interval lower bound");
            // An ordinary parenthesized right-hand operand has no top-level comma.
            index = start;
            (runtimeOperands, paletteReads) = operandsAfterValue;
            if (pendingMathWarnings is { } warnings)
                warnings.RemoveRange(warningsAfterValue, warnings.Count - warningsAfterValue);
            return null;
        }
        var upper = Expression(1);
        bool includeUpper = Take("]");
        if (!includeUpper && !Take(")")) throw Error("Expected ']' or ')' after the interval upper bound");
        bool constant = runtimeOperands == operandsBefore;
        return f =>
        {
            var v = tested(f);
            var lo = lower(f);
            var hi = upper(f);
            // Run-time interval tests preserve undefined even when using '!='.
            if (!constant && (double.IsNaN(v.Value) || double.IsNaN(lo.Value) || double.IsNaN(hi.Value)))
                return new(double.NaN);
            bool floating = v.Floating || lo.Floating || hi.Floating;
            double value = floating ? (double)v.Single : v.Integer;
            double minimum = floating ? (double)lo.Single : lo.Integer;
            double maximum = floating ? (double)hi.Single : hi.Integer;
            bool inside = (includeLower ? value >= minimum : value > minimum)
                && (includeUpper ? value <= maximum : value < maximum);
            return CnsValue.Bool(inside != negate);
        };
    }

    // Unlike a general CNS interval, the legacy AnimElem suffix takes integer literals.
    private Operand? ReadLegacyAnimElemInterval(Operand elapsed, bool negate)
    {
        int start = index;
        bool includeLower = Take("[");
        if (!includeLower && !Take("(")) return null;
        if (!ReadLegacyRangeBound(out int lower) || !Take(","))
        {
            if (includeLower) throw Error("Expected an integer and ',' in the AnimElem interval");
            // Leave a parenthesized scalar suffix to the existing scalar parser.
            index = start;
            return null;
        }
        if (!ReadLegacyRangeBound(out int upper))
            throw Error("Expected an integer upper bound in the AnimElem interval");
        bool includeUpper = Take("]");
        if (!includeUpper && !Take(")"))
            throw Error("Expected ']' or ')' after the AnimElem interval");
        return context =>
        {
            var value = elapsed(context);
            if (double.IsNaN(value.Value)) return value;
            int tick = value.Integer;
            bool inside = (includeLower ? tick >= lower : tick > lower) &&
                (includeUpper ? tick <= upper : tick < upper);
            return CnsValue.Bool(inside != negate);
        };
    }

    private bool ReadLegacyRangeBound(out int value)
    {
        bool negative = Take("-");
        SkipSpace();
        int start = index;
        int magnitude = 0;
        while (index < text.Length && text[index] is >= '0' and <= '9')
        {
            int digit = text[index++] - '0';
            // The native magnitude reader saturates to int32.MaxValue before applying the sign.
            magnitude = (int)Math.Min(int.MaxValue, magnitude * 10L + digit);
        }
        value = negative ? -magnitude : magnitude;
        return index != start;
    }

    private static CnsValue Add(CnsValue a, CnsValue b) =>
        a.Floating || b.Floating ? CnsValue.Float(a.Single + b.Single) : new(unchecked(a.Integer + b.Integer));

    private static CnsValue Multiply(CnsValue a, CnsValue b) =>
        a.Floating || b.Floating ? CnsValue.Float(a.Single * b.Single) : new(unchecked(a.Integer * b.Integer));

    private static CnsValue Subtract(CnsValue a, CnsValue b) =>
        a.Floating || b.Floating ? CnsValue.Float(a.Single - b.Single) : new(unchecked(a.Integer - b.Integer));

    private static CnsValue DivideOrRemainder(string op, CnsValue a, CnsValue b, out string? warning)
    {
        // bytecode.go div and mod test the divisor after different conversions.
        warning = null;
        if (op == "%")
        {
            if (b.Integer != 0) return new((long)a.Integer % b.Integer);
            warning = "Modulus by 0";
        }
        else
        {
            if (b.Single != 0) return a.Floating || b.Floating
                ? CnsValue.Float(a.Single / b.Single)
                : new(unchecked((int)((long)a.Integer / b.Integer)));
            warning = "Division by 0";
        }
        return new(double.NaN);
    }

    private static Operand Binary(string op, Operand left, Operand right, bool skipUndefinedLeft = false,
        bool eagerLogicalOperands = false, bool reportDivisor = false)
    {
        // Ikemen emits eager bland/blor inside a CNS trigger line. Separate trigger
        // lines retain their own short-circuit jumps outside this expression.
        if (op == "&&") return eagerLogicalOperands
            ? f => CnsValue.Bool(left(f).Boolean & right(f).Boolean)
            : f => CnsValue.Bool(left(f).Boolean && right(f).Boolean);
        if (op == "||") return eagerLogicalOperands
            ? f => CnsValue.Bool(left(f).Boolean | right(f).Boolean)
            : f => CnsValue.Bool(left(f).Boolean || right(f).Boolean);
        return f =>
        {
            var a = left(f);
            if (skipUndefinedLeft && double.IsNaN(a.Value)) return a;
            var b = right(f);
            if (op is "/" or "%")
            {
                var result = DivideOrRemainder(op, a, b, out string? warning);
                if (reportDivisor && warning is not null) f.LocalOwner.AppendScriptWarning(warning);
                return result;
            }
            bool floating = a.Floating || b.Floating;
            // The Go VM promotes either single-precision operand before comparisons.
            double first = floating ? (double)a.Single : a.Integer;
            double second = floating ? (double)b.Single : b.Integer;
            return op switch
            {
                "=" => CnsValue.Bool(first == second), "!=" => CnsValue.Bool(first != second),
                ">" => CnsValue.Bool(first > second), "<" => CnsValue.Bool(first < second),
                ">=" => CnsValue.Bool(first >= second), "<=" => CnsValue.Bool(first <= second),
                "+" => Add(a, b),
                "-" => Subtract(a, b),
                "&" => new(a.Integer & b.Integer), "^" => new(a.Integer ^ b.Integer), "|" => new(a.Integer | b.Integer),
                "^^" => CnsValue.Bool(a.Boolean != b.Boolean),
                "**" => Exponentiate(a, b, f.TypedLegacyExponentBits ?? f.LocalOwner.UsesLegacyExponentBits),
                "*" => Multiply(a, b),
                _ => throw new InvalidOperationException(op)
            };
        };
    }

    private static Operand CheckPowerAtExecution(Operand evaluate) => context =>
    {
        var value = evaluate(context);
        // BytecodeValue.SetF maps NaN to Undefined; ToF then yields zero.
        if (float.IsInfinity(value.Single))
            context.LocalOwner.AppendScriptWarning("Invalid exponentiation");
        return value;
    };

    private static bool IsFloatingPower(CnsValue value, CnsValue exponent) =>
        value.Floating && !double.IsNaN(value.Value) ||
        exponent.Floating && !double.IsNaN(exponent.Value) || exponent.Single < 0;

    private static CnsValue FloatingPower(CnsValue value, CnsValue exponent) =>
        CnsValue.Float((float)Math.Pow(value.Single, exponent.Single));

    private static CnsValue Exponentiate(CnsValue value, CnsValue exponent, bool reverseLegacyBits)
    {
        // BytecodeExp.pow promotes negative exponents and computes floating results in double
        // before writing back a single. Undefined operands are read as zero.
        if (IsFloatingPower(value, exponent)) return FloatingPower(value, exponent);

        uint bits = (uint)exponent.Integer;
        int highest = BitOperations.Log2(bits);
        int result = 1, factor = value.Integer;
        for (int bit = 0; bit <= highest; bit++)
        {
            // WinMUGEN traverses the bits below the highest set bit in reverse order.
            int shift = reverseLegacyBits && bit != highest ? highest - 1 - bit : bit;
            if ((bits & 1u << shift) != 0) result = unchecked(result * factor);
            factor = unchecked(factor * factor);
        }
        return new(result);
    }

    private static CnsValue ElementTime(FighterStateMachine fighter, CnsValue element) =>
        fighter.Animation?.ElementTime(element.Integer) is { } elapsed ? new(elapsed) : new(double.NaN);

    private Operand Runtime(CnsExpression evaluate) => Contextual(context => evaluate(context.Subject));

    private Operand Contextual(Operand evaluate)
    {
        runtimeOperands++;
        return evaluate;
    }

    private Operand Conditional(string name)
    {
        if (!Take("(")) throw Error($"Expected {name} argument list");
        int operandsBefore = runtimeOperands;
        var test = Expression(1);
        if (!Take(",")) throw Error($"Expected ',' after {name} condition");
        var whenTrue = Expression(1);
        if (!Take(",")) throw Error($"Expected ',' after {name} true branch");
        var whenFalse = Expression(1);
        if (!Take(")")) throw Error("Expected closing parenthesis");

        if (name == "ifelse")
            return evaluation =>
            {
                var context = evaluation.AtOrigin;
                bool selectTrue = test(context).Boolean;
                var trueValue = whenTrue(context);
                var falseValue = whenFalse(context);
                return selectTrue ? trueValue : falseValue;
            };

        // compiler.go preserves an undefined Cond condition only when it folds the whole expression.
        bool constant = runtimeOperands == operandsBefore;
        return evaluation =>
        {
            var context = evaluation.StartingAtSubject;
            var condition = test(context);
            if (constant && double.IsNaN(condition.Value)) return condition;
            return condition.Boolean ? whenTrue(context) : whenFalse(context);
        };
    }

    private string ReadQuotedName(string kind)
    {
        if (!Take("\"")) throw Error($"Expected quoted {kind} name");
        int end = text.IndexOf('"', index);
        if (end < 0) throw Error($"Unclosed {kind} name");
        string value = text[index..end];
        index = end + 1;
        return value;
    }

    private Operand ReadExtremum(string name)
    {
        if (!Take("(")) throw Error($"Expected {name} arguments");
        var first = Expression(1);
        if (!Take(",")) throw Error($"Expected ',' between {name} arguments");
        var second = Expression(1);
        if (!Take(")")) throw Error($"Expected closing {name} parenthesis");
        bool minimum = name == "min";
        return context =>
        {
            // Min/Max reset expression redirection and always return a single-precision value.
            var origin = context.AtOrigin;
            double left = first(origin).Value, right = second(origin).Value;
            if (double.IsNaN(left) || double.IsNaN(right)) return new(double.NaN);
            bool takeLeft = minimum ? left <= right : left >= right;
            return CnsValue.Float((float)(takeLeft ? left : right));
        };
    }

    private Operand ReadIsHelper()
    {
        Operand? id = null, index = null;
        if (Take("("))
        {
            id = Expression(1);
            if (Take(",")) index = Expression(1);
            if (!Take(")")) throw Error("Expected closing IsHelper parenthesis");
        }
        return Contextual(context =>
        {
            var caller = context.AtOrigin;
            int requestedId = id?.Invoke(caller).Integer ?? int.MinValue;
            int requestedIndex = index?.Invoke(caller).Integer ?? int.MinValue;
            return CnsValue.Bool(context.Subject.MatchesHelper(requestedId, requestedIndex));
        });
    }

    private Operand Atom(bool redirected = false)
    {
        if (Take("("))
        {
            int operandsBefore = runtimeOperands;
            var expression = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (redirected && runtimeOperands != operandsBefore)
                throw Error("Parentheses cannot be used within a trigger redirection");
            return expression;
        }
        if (Take("!"))
        {
            int operandsBefore = runtimeOperands;
            var value = Atom();
            if (redirected && runtimeOperands != operandsBefore)
                throw Error("'!' operator cannot be used within a trigger redirection");
            return f =>
            {
                var operand = value(f);
                return double.IsNaN(operand.Value) ? operand : CnsValue.Bool(!operand.Boolean);
            };
        }
        if (Take("~"))
        {
            int operandsBefore = runtimeOperands;
            var value = Atom();
            if (redirected && runtimeOperands != operandsBefore)
                throw Error("'~' operator cannot be used within a trigger redirection");
            return f => new(~value(f).Integer);
        }
        if (Take("-"))
        {
            int operandsBefore = runtimeOperands;
            var value = Atom();
            if (redirected && runtimeOperands != operandsBefore)
                throw Error("'-' operator cannot be used within a trigger redirection");
            if (value.Target is NumericLiteral literal) return new NumericLiteral(Negate(literal.Value)).Read;
            return f => Negate(value(f));

            static CnsValue Negate(CnsValue v) =>
                v.Floating ? CnsValue.Float(-v.Single) : new(unchecked(-v.Integer));
        }

        if (locals is not null && Take("$"))
        {
            string variable = Identifier();
            if (!locals.TryGetValue(variable, out int slot)) throw Error($"Undeclared ZSS local '{variable}'");
            return Contextual(context => context.LocalOwner.ReadStateLocal(slot));
        }

        string name = Identifier();
        if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int integer))
            return TrackNumericLiterals ? new NumericLiteral(new(integer)).Read : _ => new(integer);
        if ((char.IsAsciiDigit(name[0]) || name[0] == '.') &&
            float.TryParse(name, NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
            return TrackNumericLiterals ? new NumericLiteral(CnsValue.Float(number)).Read : _ => CnsValue.Float(number);
        if (name is "cond" or "ifelse") return Conditional(name);
        if (name == "p2") return ReadP2();
        if (name == "stateowner") return ReadStateOwner();
        if (name == "target") return ReadIndexedRedirection(helper: false);
        if (name == "numtarget") return ReadTargetCount();
        if (name == "numtext") return ReadTextCount();
        if (name == "numproj") return Runtime(f => new(f.CountProjectiles()));
        if (name == "projvar") return ReadProjectileVariable();
        if (name == "projcontacttime") return ReadProjectileContactTime(null);
        if (name == "projhittime") return ReadProjectileContactTime(ProjectileContactKind.Hit);
        if (name == "projguardedtime") return ReadProjectileContactTime(ProjectileContactKind.Guarded);
        if (name == "projcanceltime") return ReadProjectileContactTime(ProjectileContactKind.Cancelled);
        if (name == "timemod") return ReadTimeModulo();
        if (name.StartsWith("projhit", StringComparison.Ordinal))
            return ReadLegacyProjectileContact(name, "projhit", ProjectileContactKind.Hit);
        if (name.StartsWith("projguarded", StringComparison.Ordinal))
            return ReadLegacyProjectileContact(name, "projguarded", ProjectileContactKind.Guarded);
        if (name.StartsWith("projcontact", StringComparison.Ordinal))
            return ReadLegacyProjectileContact(name, "projcontact", null);
        if (name == "explodvar") return ReadExplodVariable();
        if (name == "debugmode") return ReadDebugMode();
        if (name == "stagevar") return ReadStageVariable();
        if (name == "bgmvar") return ReadBackgroundMusicVariable();
        if (name == "shader") return ReadNameComparison("shader", f => f.ActiveCharacterShaderName);
        if (name == "fightscreenstate") return ReadFightScreenState();
        if (name == "fightscreenvar") return ReadFightScreenVar();
        if (name == "motifstate") return ReadMotifState();
        if (name == "motifvar") return ReadMotifVar();
        if (name == "stagebgvar") return ReadStageBackgroundVariable();
        if (name == "numstagebg")
        {
            if (!Take("(")) return Runtime(f => new(f.ScriptBackgrounds?.CountLayers(-1) ?? 0));
            var id = Expression(1);
            if (!Take(")")) throw Error("Expected closing NumStageBG parenthesis");
            return Contextual(c =>
            {
                var value = id(c.AtOrigin);
                return double.IsNaN(value.Value) ? value :
                    new(c.Subject.ScriptBackgrounds?.CountLayers(value.Integer) ?? 0);
            });
        }
        if (name == "stageconst") return ReadStageConstant();
        if (name == "numprojid")
        {
            if (!Take("(")) throw Error("Expected NumProjID projectile ID");
            var id = Expression(1);
            if (!Take(")")) throw Error("Expected closing NumProjID parenthesis");
            return Contextual(c =>
            {
                var requested = id(c.AtOrigin);
                return double.IsNaN(requested.Value) ? requested :
                    new(c.Subject.CountProjectiles(requested.Integer));
            });
        }
        if (name == "jugglepoints")
        {
            if (!Take("(")) throw Error("Expected JugglePoints character ID");
            var id = Expression(1);
            if (!Take(")")) throw Error("Expected closing JugglePoints parenthesis");
            return Contextual(c => new(c.Subject.ReadJugglePoints(id(c.AtOrigin).Integer)));
        }
        if (name == "teammode") return ReadTeamMode();
        if (name is "name" or "p1name") return ReadNameComparison("character", fighter => fighter.NameLowercase);
        if (name == "displayname") return ReadNameComparison("display", fighter => fighter.DisplayNameLowercase);
        if (name == "authorname") return ReadNameComparison("author", fighter => fighter.AuthorLowercase);
        if (name == "helpername") return ReadNameComparison("helper", fighter =>
            fighter.IsHelper ? fighter.HelperName?.ToLowerInvariant() : null);
        if (name.Length == 6 && name[0] == 'p' && name[1] is >= '2' and <= '8' && name[2..] == "name")
        {
            int fighterNumber = name[1] - '0';
            return ReadNameComparison("character", fighter => (fighterNumber % 2 == 0
                ? fighter.P2ListOpponent(fighterNumber / 2 - 1)
                : fighter.Partner((fighterNumber - 3) / 2))?.NameLowercase);
        }
        if (name == "gamemode") return ReadNameComparison("game mode",
            fighter => fighter.ModeContext.Name?.ToLowerInvariant() ?? "");
        if (name == "enemy") return ReadRosterRedirection("Enemy", (f, i) => f.Enemy(i),
            i => $"has no enemy with index {i}", optionalIndex: true);
        if (name == "enemynear") return ReadRosterRedirection("EnemyNear", (f, i) => f.EnemyNear(i),
            i => $"has no nearest enemy: {i}", optionalIndex: true);
        if (name == "partner") return ReadRosterRedirection("Partner", (f, i) => f.Partner(i),
            i => $"has no partner: {Math.Max(0, i)}", optionalIndex: true);
        if (name == "player") return ReadRosterRedirection("Player", (f, i) => f.Player(i),
            i => $"found no player with number: {i}");
        if (name == "playerid") return ReadRosterRedirection("PlayerID", (f, i) => f.PlayerById(i),
            i => $"found no player with ID: {i}");
        if (name == "playeridexist") return ReadPlayerExists("PlayerIDExist", (fighter, id) => fighter.PlayerById(id) is not null);
        if (name == "playerindex") return ReadRosterRedirection("PlayerIndex", (f, i) => f.PlayerAtIndex(i),
            i => $"found no player with index: {i}");
        if (name == "playerindexexist") return ReadPlayerExists("PlayerIndexExist",
            (fighter, index) => fighter.PlayerAtIndex(index) is not null);
        if (name == "index") return Runtime(fighter => new(fighter.CreationIndex));
        if (name == "numplayer") return Runtime(fighter => new(fighter.PlayerCount));
        if (name == "playernoexist") return ReadPlayerExists("PlayerNoExist", (fighter, number) =>
            fighter.Player(number) is { ExecutionDisabled: false });
        if (name == "ishelper") return ReadIsHelper();
        if (name == "helpervar") return ReadHelperVariable();
        if (name == "numhelper") return ReadNumHelpers();
        if (name == "helper") return ReadIndexedRedirection(helper: true);
        if (name == "helperindex") return ReadRosterRedirection("HelperIndex", (f, i) => f.HelperAtIndex(i),
            i => $"has no helper with index: {i}");
        if (name == "helperindexexist") return ReadPlayerExists("HelperIndexExist",
            (fighter, index) => fighter.HelperAtIndex(index) is not null);
        if (name == "selfstatenoexist") return ReadPlayerExists("SelfStateNoExist",
            (fighter, number) => fighter.HasOwnState(number));
        if (name == "parent") return ReadRedirectedOperand("Parent", c => c.Subject.ReadAncestor(toParent: true));
        if (name == "root") return ReadRedirectedOperand("Root", c => c.Subject.ReadAncestor(toParent: false));
        if (name == "parentexist") return Runtime(f => CnsValue.Bool(f.Parent is not null));
        if (name == "clsnoverlap") return ReadCollisionOverlap();
        if (name == "projclsnoverlap") return ReadProjectileCollisionOverlap();
        if (name == "clsnvar") return ReadCollisionVariable();
        if (name == "animelemvar") return ReadAnimationElementVariable();
        if (name == "spritevar") return ReadSpriteVariable();
        if (name == "drawpal")
        {
            if (!Take("(")) throw Error("Expected DrawPal opening parenthesis");
            string field = Identifier();
            if (field is not ("group" or "index")) throw Error($"Invalid DrawPal argument: {field}");
            if (!Take(")")) throw Error("Expected DrawPal closing parenthesis");
            bool group = field == "group";
            return Runtime(f => new(f.ReadDrawPalette(group)));
        }
        if (name == "hitbyattr")
        {
            if (!Take("(")) throw Error("Expected HitByAttr opening parenthesis");
            int mask = ReadHitAttributeMask();
            if (!Take(")")) throw Error("Expected HitByAttr closing parenthesis");
            return Runtime(f => CnsValue.Bool(f.MatchesHitByAttributes(mask)));
        }
        if (name == "reversaldefattr")
            return ReadHitAttributeComparison("ReversalDefAttr", (f, mask) => f.MatchesReversalDefinitionAttributes(mask));
        if (name == "hitdefattr") return ReadHitAttributeComparison("HitDefAttr", (fighter, mask) => fighter.MatchesHitDefinitionAttributes(mask));
        if (name is "command" or "selfcommand")
        {
            bool self = name == "selfcommand";
            bool negate = Take("!=");
            if (!negate && !Take("="))
                throw Error(self ? "Expected SelfCommand comparison" : "Expected command comparison");
            string command = ReadQuotedName(name);
            // compiler.go validates against the author before any runtime redirect.
            if (validateCommand?.Invoke(command, self) != true)
                throw Error($"Command doesn't exist: {command}");
            internString?.Invoke(command);
            if (!self)
                return Contextual(context => CnsValue.Bool(
                    context.Subject.IsScriptCommandActive(context.Origin, command) != negate));
            return Contextual(context => CnsValue.Bool(
                context.Subject.IsSelfCommandActive(context.LocalOwner.ExecutingStateOwner.PlayerNumber, command) != negate));
        }
        if (name == "isasserted")
        {
            if (!Take("(")) throw Error("Expected IsAsserted flag");
            string flag = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            var character = ScriptAssertions.Character(flag);
            var round = ScriptAssertions.Round(flag);
            if (character == MovementAssertion.None && round == RoundAssertion.None)
                throw Error($"Unsupported IsAsserted flag '{flag}'");
            return Runtime(f => CnsValue.Bool(f.IsAsserted(character, round)));
        }
        if (name == "inputtime")
        {
            if (!Take("(")) throw Error("Expected InputTime key");
            string key = Identifier(caseSensitive: true);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (!FighterCommandBuffer.CounterNames.Contains(key)) throw Error($"Unknown InputTime key '{key}'");
            return Runtime(f => f.CanReadCommandInput ? new(f.Commands.InputTime(key)) : new(double.NaN));
        }
        if (name == "analog")
        {
            if (!Take("(")) throw Error("Expected Analog axis");
            string axis = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            Func<AnalogAxes, float> read = axis switch
            {
                "leftx" => input => input.LeftX, "lefty" => input => input.LeftY,
                "rightx" => input => input.RightX, "righty" => input => input.RightY,
                "lefttrigger" => input => input.LeftTrigger, "righttrigger" => input => input.RightTrigger,
                _ => throw Error($"Unknown Analog axis '{axis}'")
            };
            return Runtime(f => CnsValue.Float(read(f.AnalogInput)));
        }
        if (name == "map")
        {
            if (!Take("(")) throw Error("Expected map name");
            SkipSpace();
            int begin = index;
            const string separators = " !=<>()|&+-*/%,[]^:;{}#\"\t\r\n";
            while (index < text.Length && !separators.Contains(text[index])) index++;
            if (index == begin) throw Error("Expected map name");
            string key = text[begin..index].ToLowerInvariant();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (!Take(":="))
            {
                internString?.Invoke(key);
                return Runtime(fighter => CnsValue.Float(fighter.ReadCharacterMap(key)));
            }
            // compiler.go parses the assignment through equality, leaving lower-precedence operators outside it.
            var assigned = Expression(EqualityPrecedence);
            internString?.Invoke(key);
            return Contextual(context => CnsValue.Float(context.Subject.SetCharacterMap(key, assigned(context.AtOrigin).Single)));
        }
        if (name is "var" or "fvar" or "sysvar" or "sysfvar")
        {
            var bank = name switch
            {
                "var" => CnsVariableBank.Var,
                "fvar" => CnsVariableBank.FVar,
                "sysvar" => CnsVariableBank.SysVar,
                _ => CnsVariableBank.SysFVar,
            };
            if (!Take("(")) throw Error($"Expected {name} index");
            var variableIndex = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (!Take(":=")) return Contextual(context => context.Subject.Variables.Read(bank, variableIndex(context.AtOrigin).Integer));
            var assigned = Expression(EqualityPrecedence);
            return Contextual(context => context.Subject.Variables.Write(bank,
                variableIndex(context.AtOrigin).Integer, assigned(context.AtOrigin)));
        }
        if (name == "palfxvar")
        {
            if (!Take("(")) throw Error("Expected PalFXVar field");
            string field = Identifier();
            if (!Take(")")) throw Error("Expected ')' after PalFXVar field");
            bool background = field.StartsWith("bg.", StringComparison.Ordinal);
            bool all = field.StartsWith("all.", StringComparison.Ordinal);
            string key = field[(background ? 3 : all ? 4 : 0)..];
            // The background scope alone has no invertblend opcode.
            if (key is not ("time" or "add.r" or "add.g" or "add.b" or "mul.r" or "mul.g" or "mul.b"
                or "color" or "hue" or "invertall") && (background || key != "invertblend"))
                throw Error($"Unsupported PalFXVar field '{field}'");
            paletteReads++;
            return evaluation => evaluation.Subject.ReadPaletteVariable(key, background, all);
        }
        if (name == "soundvar")
        {
            if (!Take("(")) throw Error("Expected SoundVar channel");
            var channel = Expression(1);
            if (!Take(",")) throw Error("Expected SoundVar property");
            string property = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (property is not ("group" or "number" or "isplaying" or "length" or "volumescale" or "pan" or "freqmul" or
                "startposition" or "position" or "priority" or "loopstart" or "loopend" or "loopcount"))
                throw Error($"Unsupported SoundVar property '{property}'");
            return Contextual(context =>
            {
                var id = channel(context.AtOrigin);
                if (double.IsNaN(id.Value)) return id;
                if (property == "priority") return new(context.Subject.SoundPriority(id.Integer));
                if (property == "position") return new(context.Subject.SoundPosition(id.Integer));
                if (property == "loopcount") return new(context.Subject.SoundRemainingWraps(id.Integer));
                var voice = context.Subject.SoundChannel(id.Integer);
                return property switch
                {
                    "group" => new(voice?.Group ?? -1), "number" => new(voice?.Number ?? -1),
                    "isplaying" => CnsValue.Bool(voice is not null), "length" => new(voice?.DeclaredSamples ?? voice?.Samples ?? 0),
                    "pan" => CnsValue.Float(voice?.Pan ?? 0),
                    "freqmul" => CnsValue.Float(voice?.FrequencyMultiplier ?? 1),
                    "startposition" => new(voice?.StartPosition ?? 0),
                    "loopstart" => new(voice?.LoopStart ?? 0),
                    "loopend" => new(voice?.LoopEnd ?? 0),
                    _ => CnsValue.Float(voice?.VolumeScale ?? 0)
                };
            });
        }
        if (name == "const")
        {
            if (!Take("(")) throw Error("Expected constant name");
            string key = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (internString is not null && !DirectConstantOpcodes.Contains(key)) internString(key);
            if (key == "data.life") return Runtime(f => new(f.AuthoredLife));
            if (key == "data.fall.defence_up") return Runtime(f => new(f.AuthoredFallDefenseUp));
            if (key == "data.fall.defence_mul") return Runtime(f => CnsValue.Float(f.AuthoredFallDefenseMultiplier));
            if (key == "data.sparkno") return Runtime(f => new(f.AuthoredSpark));
            if (key == "data.guard.sparkno") return Runtime(f => new(f.AuthoredGuardSpark));
            if (key == "data.ko.echo") return Runtime(f => new(f.AuthoredKoEcho));
            if (key == "data.volume") return Runtime(f => new(f.AuthoredVolume));
            if (key == "data.intpersistindex") return Runtime(f => new(f.AuthoredIntPersistIndex));
            if (key == "data.floatpersistindex") return Runtime(f => new(f.AuthoredFloatPersistIndex));
            if (key == "data.airjuggle") return Runtime(f => new(f.AuthoredJuggleLimit));
            if (key == "data.liedown.time") return Runtime(f => new(f.AuthoredLieDownTime));
            if (key == "movement.airjump.num") return Runtime(f => new(f.AuthoredAirJumpLimit));
            if (key == "data.attack") return Runtime(f => new(f.AuthoredAttack));
            if (key == "data.defence") return Runtime(f => new(f.AuthoredDefense));
            if (key == "data.power") return Runtime(f => new(f.AuthoredPower));
            if (key == "data.dizzypoints") return Runtime(f => new(f.AuthoredDizzyPoints));
            if (key == "data.guardpoints") return Runtime(f => new(f.AuthoredGuardPoints));
            if (key == "data.hitsound.channel") return Runtime(f => new(f.DefaultImpactSoundChannel(false)));
            if (key == "data.guardsound.channel") return Runtime(f => new(f.DefaultImpactSoundChannel(true)));
            if (ReadFighterSizeConstant(key) is { } geometry) return geometry;
            if (IsScaledRecoveryConstant(key)) return Contextual(c => CnsValue.Float(
                c.Subject.ReadConstant(key, 0) * (c.Subject.HomeLocalScale / c.Origin.LocalScale)));
            // OC_const_constants looks up named float values on the subject, even when the key
            // was absent on the character that compiled the expression. Missing entries read as zero.
            return Runtime(fighter => CnsValue.Float(fighter.ReadConstant(key, 0)));
        }
        if (name is "const240p" or "const480p" or "const720p" or "const1080p")
        {
            int referenceWidth = name switch
            {
                "const240p" => 320, "const480p" => 640, "const720p" => 1280, _ => 1920
            };
            if (!Take("(")) throw Error($"Expected {name} argument");
            var value = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context => CnsValue.Float(
                context.Subject.ScaleResolutionConstant(referenceWidth, value(context).Single)));
        }
        if (name == "alpha")
        {
            string part = Identifier();
            return part switch
            {
                "source" => Runtime(f => new(f.Transparency?.SourceAlpha ?? 255)),
                "dest" => Runtime(f => new(f.Transparency?.DestinationAlpha ?? 0)),
                _ => throw Error($"Invalid Alpha component '{part}'")
            };
        }
        if (name is "hitvel" or "localcoord" or "offset")
        {
            string axis = Identifier();
            if (name == "hitvel")
            {
                if (axis is not ("x" or "y" or "z")) throw Error($"Invalid HitVel axis '{axis}'");
                return Contextual(c => CnsValue.Float((axis switch
                {
                    "x" => c.Subject.HitVelocity.X * c.Subject.Facing,
                    "y" => c.Subject.HitVelocity.Y,
                    _ => c.Subject.HitVelocity.Z
                }) * c.LocalScaleRatio));
            }
            if (axis is not ("x" or "y")) throw Error($"Invalid {name} axis '{axis}'");
            bool x = axis == "x";
            return name == "localcoord"
                ? Runtime(f => new(x ? f.AuthoredLocalWidth : f.AuthoredLocalHeight))
                : Contextual(c => CnsValue.Float((x ? c.Subject.RuntimeOffset.X : c.Subject.RuntimeOffset.Y) /
                    c.Origin.LocalScale));
        }
        if (name is "mugenversion" or "ikemenversion")
        {
            if (!Take("(")) throw Error($"Expected {name} component");
            string component = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Runtime((name, component) switch
            {
                ("mugenversion", "major") => f => new(f.MugenVersion.Major),
                ("mugenversion", "minor") => f => new(f.MugenVersion.Minor),
                ("ikemenversion", "major") => f => new(f.IkemenVersion.Major),
                ("ikemenversion", "minor") => f => new(f.IkemenVersion.Minor),
                ("ikemenversion", "patch") => f => new(f.IkemenVersion.Patch),
                _ => throw Error($"Invalid {name} component '{component}'")
            });
        }
        if (name == "gamevar")
        {
            if (!Take("(")) throw Error("Expected GameVar name");
            string key = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Runtime(key switch
            {
                "introtime" => f => new(Math.Max(f.SignedRoundClock, 0)),
                "outrotime" => f => new(Math.Max(-f.SignedRoundClock, 0)),
                "hidebars" => f => CnsValue.Bool(f.GameBarsHidden),
                "pausetime" => f => new(f.ScriptedPause?.Regular.Remaining ?? 0),
                "superpausetime" => f => new(f.ScriptedPause?.Super.Remaining ?? 0),
                "slowtime" => f => new(f.KnockoutSlowTime),
                "persistlife" => f => CnsValue.Bool(f.ModeContext.PersistLife),
                "persistmusic" => f => CnsValue.Bool(f.ModeContext.PersistMusic),
                "persistrounds" => f => CnsValue.Bool(f.ModeContext.PersistRounds),
                _ => throw Error($"Unsupported GameVar '{key}'"),
            });
        }
        if (name == "zoomvar")
        {
            if (!Take("(")) throw Error("Expected ZoomVar field");
            string field = Identifier();
            if (!Take(")")) throw Error("Expected ')' after ZoomVar field");
            return Contextual(field switch
            {
                "scale" => c => CnsValue.Float(c.Origin.Zoom?.CurrentScale ?? 1),
                "pos.x" => c => CnsValue.Float((c.Origin.Zoom?.CurrentPosition.X ?? 0) / c.Origin.LocalScale),
                "pos.y" => c => CnsValue.Float((c.Origin.Zoom?.CurrentPosition.Y ?? 0) / c.Origin.LocalScale),
                "lag" => c => CnsValue.Float(c.Origin.Zoom?.Lag ?? 0),
                "time" => c => new(c.Origin.Zoom?.Time ?? 0),
                _ => throw Error($"Unsupported ZoomVar field '{field}'"),
            });
        }
        if (name == "envshakevar")
        {
            if (!Take("(")) throw Error("Expected EnvShakeVar field");
            string field = Identifier();
            if (!Take(")")) throw Error("Expected ')' after EnvShakeVar field");
            // The match owns the clock and shake parameters. Amplitude uses the originating script's units.
            return Contextual(field switch
            {
                "time" => c => new(c.Origin.ShakeTimeRemaining),
                "freq" => c => CnsValue.Float(c.Origin.ShakeSettings.Frequency),
                "ampl" => c => CnsValue.Float(MathF.Abs(c.Origin.ShakeSettings.Amplitude / c.Origin.LocalScale)),
                "dir" => c => CnsValue.Float(c.Origin.ShakeSettings.Direction),
                _ => throw Error($"Unsupported EnvShakeVar field '{field}'"),
            });
        }
        if (name == "gameoption")
        {
            if (!Take("(")) throw Error("Expected GameOption name");
            string key = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            internString?.Invoke(key);
            // Unlike Const, the compiler accepts an arbitrary query token. Missing
            // and non-scalar fields evaluate to false after normal redirection.
            return Runtime(f => (f.MatchGameOptions ?? f.ScriptOptions.GameOptions).Read(key));
        }
        if (name == "scale")
        {
            string axis = Identifier();
            return Runtime(axis switch
            {
                "x" => f => CnsValue.Float(f.DrawScale.X),
                "y" => f => CnsValue.Float(f.DrawScale.Y),
                "z" => f => CnsValue.Float(f.DepthScale),
                _ => throw Error($"Unsupported Scale axis '{axis}'"),
            });
        }
        // v1.0.0 (81c6da7): Char.update clears groundAngle (char.go:12408). Only
        // onPlatform writes it (:13752), but the projectile platform parameters and
        // setters are disabled (bytecode.go:8088-92,8301-16). Even with GroundLevelOffset,
        // a *resolved* subject therefore reads float32 zero. Keep this a runtime
        // operand: a failed redirect must still yield Undefined, not a folded zero.
        if (name == "groundangle") return Runtime(_ => CnsValue.Float(0f));
        if (name == "groundlevel") return Contextual(c => CnsValue.Float(c.Subject.GroundOffset * c.LocalScaleRatio));
        if (name is "vel" or "pos" or "screenpos" or "camerapos") return ReadSpatialOperand(name, Identifier());
        if (name is "parentdist" or "rootdist")
        {
            string axis = Identifier();
            if (axis is not ("x" or "y" or "z")) throw Error($"Unsupported {name} axis '{axis}'");
            bool parent = name == "parentdist";
            return Contextual(c => c.Subject.ReadAncestorDistance(parent, axis[0], c.Origin.LocalScale));
        }
        if (name == "p2dist")
        {
            string axis = Identifier();
            if (axis is not ("x" or "y" or "z")) throw Error($"Unsupported P2Dist axis '{axis}'");
            return Contextual(c => c.Subject.ReadP2Distance(axis[0], c.Origin.LocalScale));
        }
        if (name == "p2bodydist")
        {
            string axis = Identifier();
            return Contextual(axis switch
            {
                "x" => c => c.Subject.ReadP2BodyDistX(c.Origin.LocalScale),
                "y" => c => c.Subject.ReadP2BodyDistY(c.Origin),
                "z" => c => c.Subject.ReadP2BodyDistZ(c.Origin.LocalScale),
                _ => throw Error($"Unsupported P2BodyDist axis '{axis}'"),
            });
        }
        if (name is "statetype" or "movetype" or "physics" or "p2statetype" or "p2movetype" or "prevstatetype" or "prevmovetype")
        {
            bool inverted = Take("!=");
            if (!inverted && !Take("=")) throw Error($"Expected {name} comparison");
            string token = Identifier();
            bool opponent = name is "p2statetype" or "p2movetype";
            bool previous = name is "prevstatetype" or "prevmovetype";
            string type = opponent ? name[2..] : previous ? name[4..] : name;
            char expected = CnsStateType.Parse(type, token);
            if (expected == '\0') throw Error($"Invalid {name} '{token}'");
            Func<FighterStateMachine, char> current = name switch
            {
                "prevstatetype" => f => f.PreviousStateType,
                "prevmovetype" => f => f.PreviousMoveType,
                "statetype" or "p2statetype" => f => f.StateType,
                "movetype" or "p2movetype" => f => f.MoveType,
                _ => f => f.Physics
            };
            if (opponent)
                return Runtime(f => f.ActiveOpponent is { } other
                    ? CnsValue.Bool((current(other) == expected) != inverted) : new(double.NaN));
            return Runtime(f => CnsValue.Bool((current(f) == expected) != inverted));
        }
        if (name is "min" or "max") return ReadExtremum(name);
        if (name == "pi") return static _ => CnsValue.Float((float)Math.PI);
        if (name == "e") return static _ => CnsValue.Float((float)Math.E);
        if (name is "acos" or "asin" or "atan" or "cos" or "sin" or "tan" or "exp" or "ln" or "deg" or "rad")
            return ReadUnaryMath(name);
        if (name == "log") return ReadLog();
        if (name is "clamp" or "lerp") return ReadClampOrLerp(name);
        if (name == "atan2")
        {
            if (!Take("(")) throw Error("Expected ATan2 arguments");
            var y = Expression(1);
            if (!Take(",")) throw Error("Expected ',' between ATan2 arguments");
            var x = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return context =>
            {
                double ordinate = y(context.AtOrigin).Value;
                double abscissa = x(context.AtOrigin).Value;
                return double.IsNaN(ordinate) || double.IsNaN(abscissa) ? new(double.NaN)
                    : CnsValue.Float((float)Math.Atan2(ordinate, abscissa));
            };
        }
        if (name == "round")
        {
            if (!Take("(")) throw Error("Expected Round arguments");
            var amount = Expression(1);
            if (!Take(",")) throw Error("Expected ',' between Round arguments");
            var precision = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context =>
            {
                double value = amount(context.AtOrigin).Value;
                double places = precision(context.AtOrigin).Value;
                if (double.IsNaN(value) || double.IsNaN(places)) return new(double.NaN);
                // Ikemen rounds ties toward positive infinity and stores a single-precision result.
                double scale = Math.Pow(10, places);
                return CnsValue.Float((float)(Math.Floor(value * scale + 0.5) / scale));
            });
        }
        if (name == "abs")
        {
            if (!Take("(")) throw Error("Expected Abs argument");
            var operand = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return f =>
            {
                var value = operand(f.AtOrigin);
                if (double.IsNaN(value.Value)) return value;
                if (value.Floating) return new(Math.Abs(value.Value), true);
                int integerValue = value.Integer;
                return new(integerValue < 0 ? unchecked(-integerValue) : integerValue);
            };
        }
        if (name == "sign")
        {
            if (!Take("(")) throw Error("Expected Sign argument");
            var argument = Expression(1);
            if (!Take(")")) throw Error("Expected closing Sign parenthesis");
            return Contextual(context =>
            {
                var value = argument(context.AtOrigin);
                return double.IsNaN(value.Value) ? value : new(Math.Sign(value.Value));
            });
        }
        if (name is "floor" or "ceil")
        {
            if (!Take("(")) throw Error($"Expected {name} argument");
            var operand = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return f =>
            {
                var value = operand(f.AtOrigin);
                if (!value.Floating || double.IsNaN(value.Value)) return value;
                double rounded = name == "floor" ? Math.Floor(value.Value) : Math.Ceiling(value.Value);
                return new(unchecked((int)rounded));
            };
        }
        if (name == "float")
        {
            if (!Take("(")) throw Error("Expected Float argument");
            var operand = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context => CnsValue.Float(operand(context.AtOrigin).Single));
        }
        if (name == "animelemno")
        {
            if (!Take("(")) throw Error("Expected AnimElemNo offset");
            var offset = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context =>
            {
                int relativeTick = offset(context.AtOrigin).Integer;
                return context.Subject.Animation?.ElementNumber(relativeTick) is { } number
                    ? new(number) : new(double.NaN);
            });
        }
        if (name == "animelemtime")
        {
            if (!Take("(")) throw Error("Expected AnimElemTime element");
            var element = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context => ElementTime(context.Subject, element(context.AtOrigin)));
        }
        if (name is "animexist" or "selfanimexist")
        {
            if (!Take("(")) throw Error($"Expected {name} action");
            var action = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context =>
            {
                var value = action(context.AtOrigin);
                if (double.IsNaN(value.Value)) return value;
                return CnsValue.Bool(name == "animexist"
                    ? context.Subject.HasCurrentTableAnimation(value.Integer) : context.Subject.HasOwnAnimation(value.Integer));
            });
        }
        if (name == "randomrange")
        {
            if (!Take("(")) throw Error("Expected RandomRange argument list");
            var first = Expression(1);
            if (!Take(",")) throw Error("Expected ',' between RandomRange arguments");
            var second = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context =>
            {
                var lower = first(context.AtOrigin);
                var upper = second(context.AtOrigin);
                return double.IsNaN(lower.Value) || double.IsNaN(upper.Value)
                    ? new(double.NaN) : new(context.Origin.Random.Range(lower.Integer, upper.Integer));
            });
        }
        if (name == "animelem")
        {
            if (!Take("=")) throw Error("Expected AnimElem element comparison");
            var element = Expression(AdditionPrecedence);
            CnsValue ReadElapsed(Evaluation context) =>
                ElementTime(context.Subject, element(context.AtOrigin));
            string comparison = "=";
            Operand elapsed = _ => new(0);
            if (Take(","))
            {
                foreach (var token in new[] { "!=", ">=", "<=", "=", ">", "<" })
                {
                    if (!Take(token)) continue;
                    comparison = token;
                    break;
                }
                if (comparison is "=" or "!=" &&
                    ReadLegacyAnimElemInterval(ReadElapsed, comparison == "!=") is { } interval)
                    return Contextual(interval);
                elapsed = Expression(AdditionPrecedence);
            }
            // The legacy trigger skips its comparison when the AIR element does not exist.
            return Contextual(Binary(comparison, ReadElapsed,
                context => elapsed(context.AtOrigin), skipUndefinedLeft: true));
        }
        if (name == "numexplod")
        {
            if (!Take("(")) return Runtime(f => new(f.CountExplods(-1)));
            var operand = Expression(1);
            if (!Take(")")) throw Error("Expected closing parenthesis");
            return Contextual(context => new(context.Subject.CountExplods(operand(context.AtOrigin).Integer)));
        }
        if (name == "hitdefvar") return ReadHitDefinitionVariable();
        if (name == "gethitvar")
        {
            if (!Take("(")) throw Error("Expected GetHitVar field");
            string field = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (field == "guardflag")
            {
                bool negate = Take("!=");
                if (!negate && !Take("=")) throw Error("Expected GetHitVar guardflag comparison");
                var mask = (HitFlags)ReadHitFlagMask("GetHitVar");
                return Runtime(f => CnsValue.Bool(((f.ReceivedGuardFlags & mask) != 0) != negate));
            }
            if (field == "attr") return ReadHitAttributeComparison("GetHitVar(attr)", (fighter, mask) => fighter.MatchesReceivedHitAttributes(mask));
            if (field is "xoff" or "yoff" or "zoff" or "xvel" or "yvel" or "zvel" or "xaccel" or "yaccel" or "zaccel"
                or "fall.envshake.ampl" or "fall.xvel" or "fall.yvel" or "fall.zvel" or "xveladd" or "yveladd"
                or "air.velocity.x" or "air.velocity.y" or "air.velocity.z"
                or "ground.velocity.x" or "ground.velocity.y" or "ground.velocity.z"
                or "guard.velocity.x" or "guard.velocity.y" or "guard.velocity.z"
                or "down.velocity.x" or "down.velocity.y" or "down.velocity.z"
                or "airguard.velocity.x" or "airguard.velocity.y" or "airguard.velocity.z")
                return ReadScaledGetHitVar(field);
            return Runtime(field switch
            {
                "hitshaketime" => f => new(f.HitShakeTime), "hittime" => f => new(f.HitTime),
                "slidetime" => f => new(f.SlideTime), "ctrltime" => f => new(f.HitControlTime),
                "stand.friction" => f => CnsValue.Float(f.HitStandFriction),
                "crouch.friction" => f => CnsValue.Float(f.HitCrouchFriction),
                "animtype" => f => new(f.HitAnimationType),
                "ground.animtype" => f => new(f.ReceivedGroundAnimation),
                "air.animtype" => f => new(f.ReceivedAirAnimation),
                "fall.animtype" => f => new(f.ReceivedFallAnimation),
                "hitcount" => f => new(f.ReceivedHitCount),
                "priority" => f => new(f.ReceivedHitPriority),
                "facing" => f => new(f.ReceivedFacing),
                "power" => f => new(f.PendingReceivedPower),
                "hitpower" => f => new(f.ReceivedHitPower),
                "guardpower" => f => new(f.ReceivedGuardPower),
                "score" => f => CnsValue.Float(f.ReceivedHitScore),
                "redlife" => f => new(f.PendingRedLifeDamage),
                "damage" => f => new(f.PendingDamage), "kill" => f => CnsValue.Bool(f.ReceivedKill),
                "hitdamage" => f => new(f.ReceivedHitDamage), "guarddamage" => f => new(f.ReceivedGuardDamage),
                "guardko" => f => CnsValue.Bool(f.ReceivedGuardKnockout),
                "type" => f => new((int)f.ReceivedHitType),
                "groundtype" => f => new((int)f.GroundHitReaction),
                "airtype" => f => new((int)f.AirHitReaction),
                "guardcount" => f => new(f.ReceivedGuardCount),
                "guarded" => f => CnsValue.Bool(f.GetHitGuarded),
                "keepstate" => f => CnsValue.Bool(f.ReceivedKeepState),
                "teamside" => f => new(f.HitSourceTeam),
                "id" or "playerid" => f => new(f.HitSourceId),
                "hitid" or "chainid" => f => new(f.ScriptHitChainId),
                "playerno" => f => new(f.HitSourcePlayerNumber),
                "projid" => f => new(f.HitSourceProjectileId),
                "fall" => f => CnsValue.Bool(f.HitFall),
                "fallcount" => f => new(f.FallCount),
                "dizzypoints" => f => new(f.PendingDizzyDamage),
                "guardpoints" => f => new(f.PendingGuardDamage),
                "frame" => f => CnsValue.Bool(f.GetHitFrame),
                "isbound" => f => CnsValue.Bool(f.IsTargetBound),
                "fall.time" => f => new(f.FallTime),
                "fall.recovertime" => f => new(f.FallRecoveryTime),
                "fall.recover" => f => CnsValue.Bool(f.FallRecover),
                "recovertime" or "down.recovertime" => f => new(f.DownRecoveryTime),
                "down.recover" => f => CnsValue.Bool(f.DownRecover),
                "fall.damage" => f => new(f.FallDamage), "fall.kill" => f => CnsValue.Bool(f.FallKill),
                "fall.envshake.time" => f => new(f.ReceivedFallShake.Time),
                "fall.envshake.freq" => f => CnsValue.Float(f.ReceivedFallShake.Frequency),
                "fall.envshake.phase" => f => CnsValue.Float(f.ReceivedFallShake.Phase),
                "fall.envshake.mul" => f => CnsValue.Float(f.ReceivedFallShake.Multiplier),
                "fall.envshake.dir" => f => CnsValue.Float(f.ReceivedFallShake.Direction),
                _ => throw Error($"Unsupported GetHitVar field '{field}'")
            });
        }
        if (name == "movehitvar")
        {
            if (!Take("(")) throw Error("Expected MoveHitVar field");
            string field = Identifier();
            if (!Take(")")) throw Error("Expected closing parenthesis");
            if (field is "sparkx" or "sparky")
                return Contextual(c =>
                {
                    var spark = c.Subject.MoveHitSparkOffset;
                    return CnsValue.Float((field == "sparkx" ? spark.X : spark.Y) * c.LocalScaleRatio);
                });
            return Runtime(field switch
            {
                "frame" => f => CnsValue.Bool(f.MoveHitFrame),
                "playerid" or "id" => f => new(f.MoveHitPlayerId),
                "playerno" => f => new(f.MoveHitPlayerNumber),
                "uniqhit" => f => new(f.MoveHitDefinitionTargetCount),
                "power" => f => new(f.PendingMoveHitPower),
                "overridden" => f => CnsValue.Bool(f.MoveHitWasOverridden),
                "cornerpush.veloff" => f => CnsValue.Float(f.MoveHitCornerPushVelocity),
                _ => throw Error($"Unsupported MoveHitVar field '{field}'")
            });
        }
        if (name is "topbounddist" or "botbounddist" or "topboundbodydist" or "botboundbodydist")
        {
            bool top = name.StartsWith("top", StringComparison.Ordinal);
            bool body = name.Contains("body", StringComparison.Ordinal);
            return Contextual(context => context.Subject.ReadStageDepthDistance(top, body, context.LocalScaleRatio));
        }
        if (name is "stagefrontedgedist" or "stagebackedgedist" or "stagefrontedge" or "stagebackedge")
        {
            bool front = name is "stagefrontedgedist" or "stagefrontedge";
            return Contextual(context => context.Subject.ReadStageEdgeDistance(front, context.LocalScaleRatio));
        }
        if (name is "frontedgedist" or "backedgedist" or "frontedgebodydist" or "backedgebodydist")
        {
            bool front = name.StartsWith("front", StringComparison.Ordinal);
            bool body = name.Contains("body", StringComparison.Ordinal);
            return Contextual(context => context.Subject.ReadScreenEdgeDistance(front, body, context.LocalScaleRatio));
        }
        if (name is "leftedge" or "rightedge" or "frontedge" or "backedge" or "topedge" or "bottomedge")
            return Contextual(c => CnsValue.Float(c.Subject.ReadAbsoluteScreenEdge(name) * c.LocalScaleRatio));
        return Runtime(name switch
        {
            "stateno" => f => new(f.StateNumber), "prevstateno" => f => new(f.PreviousState),
            "p2stateno" => f => f.ActiveOpponent is { } other ? new(other.StateNumber) : new(double.NaN),
            "time" or "statetime" => f => new(f.StateTime), "ctrl" => f => CnsValue.Bool(f.Control),
            "tickspersecond" => f => new(f.LogicTicksPerSecond),
            "gametime" => f => new(f.GameTime), "fighttime" => f => new(f.FightTime), "roundtime" => f => new(f.RoundTime),
            "life" => f => new(f.Life), "lifemax" => f => new(f.LifeMax), "redlife" => f => new(f.RedLife),
            "p2life" => f => f.ActiveOpponent is { } opponent ? new(opponent.Life) : new(double.NaN),
            "power" => f => new(f.Power), "powermax" => f => new(f.PowerMax),
            "palno" => f => new(f.PaletteNumber),
            "alive" => f => CnsValue.Bool(f.Alive), "hitfall" => f => CnsValue.Bool(f.HitFall),
            "attack" => f => CnsValue.Float(f.EffectiveAttack), "attackmul" => f => CnsValue.Float(f.AttackScale.Damage),
            "defence" => f => CnsValue.Float((float)(Math.Round(f.FinalDefense * 100_000,
                MidpointRounding.AwayFromZero) / 1000)),
            "defencemul" => f => CnsValue.Float((float)(f.FinalDefense / f.DefenseBase * 100)),
            "xshear" => f => CnsValue.Float(f.ScriptXShear),
            "hitoverridden" => f => CnsValue.Bool(f.HitOverridden),
            "dizzy" => f => CnsValue.Bool(f.Dizzy),
            "guardbreak" => f => CnsValue.Bool(f.GuardBroken),
            "dizzypoints" => f => new(f.DizzyPoints),
            "dizzypointsmax" => f => new(f.DizzyPointsMax),
            "guardpoints" => f => new(f.GuardPoints),
            "guardpointsmax" => f => new(f.GuardPointsMax),
            // A helper can explicitly select its own root's state bank.
            // The two actors are distinct, but the author slot is still local.
            "incustomstate" => f => CnsValue.Bool(f.StateOwner.PlayerNumber != f.PlayerNumber),
            "canrecover" => f => CnsValue.Bool(f.CanRecover),
            "sprpriority" => f => new(f.SpritePriority), "layerno" => f => new(f.SpriteLayer),
            "angle" => f => CnsValue.Float(f.ScriptDrawAngles.Z),
            "xangle" => f => CnsValue.Float(f.ScriptDrawAngles.X),
            "yangle" => f => CnsValue.Float(f.ScriptDrawAngles.Y),
            "pausetime" => f => new(f.PauseTime),
            "hitpausetime" => f => new(f.HitPauseTime), "movehit" => f => new(f.MoveHit),
            "movecontact" => f => new(f.MoveContact), "movecountered" => f => new(f.MoveCountered),
            "movereversed" => f => new(f.MoveReversed), "moveguarded" => f => new(f.MoveGuarded),
            "hitover" => f => CnsValue.Bool(f.HitTime < 0), "hitshakeover" => f => CnsValue.Bool(f.HitShakeTime <= 0),
            "inguarddist" => f => CnsValue.Bool(f.InGuardDistance),
            "random" => f => new(f.Random.NextTrigger()),
            "ailevel" => f => f.ReadAiLevel(fractional: false), "ailevelf" => f => f.ReadAiLevel(fractional: true),
            "ishost" => f => CnsValue.Bool(f.IsSynchronizedHost),
            "roundstate" => f => new(f.RoundState), "matchover" => f => CnsValue.Bool(f.MatchOver),
            "introstate" => f => new(f.ScriptIntroState), "outrostate" => f => new(f.ScriptOutroState),
            "camerazoom" => f => CnsValue.Float(f.CameraZoom),
            "stagetime" => f => new(f.ScriptBackgrounds?.ScriptTime ?? 0),
            "screenwidth" => f => CnsValue.Float(f.ScreenWidth), "screenheight" => f => CnsValue.Float(f.ScreenHeight),
            "gamewidth" => f => CnsValue.Float(f.ReadGameExtent(forWidth: true)),
            "gameheight" => f => CnsValue.Float(f.ReadGameExtent(forWidth: false)),
            "consecutivewins" => f => new(f.ConsecutiveWins),
            "matchno" => f => new(f.ModeContext.MatchNumber),
            "ishometeam" => f => CnsValue.Bool(f.TeamSide == f.ModeContext.HomeTeam),
            "win" => f => CnsValue.Bool(f.RoundDecision.Won(f.RoundResultSide)),
            "lose" => f => CnsValue.Bool(f.RoundDecision.Lost(f.RoundResultSide)),
            "loseko" => f => CnsValue.Bool(f.RoundDecision is { Finish: RoundFinish.Knockout } ko && ko.Lost(f.RoundResultSide)),
            "losetime" => f => CnsValue.Bool(f.RoundDecision is { Finish: RoundFinish.Time } time && time.Lost(f.RoundResultSide)),
            "drawgame" => f => CnsValue.Bool(f.RoundState >= 3 && f.RoundDecision.WinningSide == 0),
            "roundswon" => f => new(f.RoundDecision.RoundsWon(f.RoundResultSide)),
            "winclutch" => f => CnsValue.Bool(f.RoundDecision is { Quality: RoundWinQuality.Clutch } decision && decision.Won(f.RoundResultSide)),
            "winperfect" => f => CnsValue.Bool(f.RoundDecision is { Quality: RoundWinQuality.Perfect } decision && decision.Won(f.RoundResultSide)),
            "winspecial" => f => CnsValue.Bool(f.RoundDecision is { Trigger: RoundWinTrigger.Special } decision && decision.Won(f.RoundResultSide)),
            "winhyper" => f => CnsValue.Bool(f.RoundDecision is { Trigger: RoundWinTrigger.Hyper } decision && decision.Won(f.RoundResultSide)),
            "winko" => f => CnsValue.Bool(f.RoundDecision is { Finish: RoundFinish.Knockout } decision && decision.Won(f.RoundResultSide)),
            "wintime" => f => CnsValue.Bool(f.RoundDecision is { Finish: RoundFinish.Time } decision && decision.Won(f.RoundResultSide)),
            "roundno" => f => new(f.RoundNumber), "roundsexisted" => f => new(f.RootCharacter.RoundsExisted),
            "runorder" => f => new(f.RunOrder),
            "decisiveround" => f => CnsValue.Bool(f.DecisiveRound),
            "timeremaining" => f => new(f.TimeRemaining), "timeelapsed" => f => new(f.TimeElapsed),
            "timetotal" => f => new(f.TimeTotal),
            "facing" => f => new(f.Facing),
            "standby" => f => CnsValue.Bool(f.Standby),
            "teamside" => f => new(f.TeamSide), "firstattack" => f => CnsValue.Bool(f.FirstAttack),
            "hitcount" => f => new(f.HitCount), "uniqhitcount" => f => new(f.UniqueHitCount),
            "guardcount" => f => new(f.GuardCount), "combocount" => f => new(f.ComboCount),
            "airjumpcount" => f => new(f.AirJumpCount),
            "receivedhits" => f => new(f.ReceivedHits),
            "receiveddamage" => f => new(f.ReceivedDamage),
            "score" => f => CnsValue.Float(f.Score), "scoretotal" => f => CnsValue.Float(f.ScoreTotal),
            "numenemy" => f => new(f.EnemyCount), "numpartner" => f => new(f.PartnerCount),
            "teamsize" => f => new(f.TeamSize), "teamleader" => f => new(f.TeamLeader),
            "memberno" => f => new(f.IsHelper ? 1 : (f.TeamMode == TeamMode.Tag ? f.TagOrder : f.MemberIndex) + 1),
            "playerno" => f => new(f.PlayerNumber),
            "id" => f => new(f.ScriptId), "lastplayerid" => f => new(f.LastPlayerId),
            "anim" => f => new(f.ActionNumber), "animtime" => f => new(f.Animation?.State.AnimTime ?? 0),
            "animlength" => f => new(f.Animation?.TotalTime ?? 0),
            "prevanim" => f => new(f.PreviousActionNumber),
            "animplayerno" => f => new(f.AnimationPlayerNumber),
            "spriteplayerno" => f => new(f.SpritePlayerNumber),
            "incustomanim" => f => CnsValue.Bool(f.AnimationPlayerNumber != f.PlayerNumber),
            _ => throw Error($"Unsupported CNS trigger '{name}'")
        });
    }
}
