// Ikemen GO v1.0.0 compiler.go mathFunc and bytecode.go numeric trigger operations.
using System;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadUnaryMath(string name)
    {
        if (!Take("(")) throw Error($"Expected {name} argument");
        var operandsBefore = ContextReads;
        var argument = Expression(1);
        if (!Take(")")) throw Error("Expected closing parenthesis");
        bool dynamicArgument = ContextReads != operandsBefore;
        Func<double, double> operation = name switch
        {
            "acos" => Math.Acos,
            "asin" => Math.Asin,
            "atan" => Math.Atan,
            "cos" => Math.Cos,
            "sin" => Math.Sin,
            "tan" => Math.Tan,
            "exp" => Math.Exp,
            "ln" => Math.Log,
            "deg" => value => value * 180 / Math.PI,
            "rad" => value => value * Math.PI / 180,
            _ => throw new InvalidOperationException(name)
        };
        // The original folds a constant Ln through the same logarithm routine at load time.
        if (name == "ln" && !dynamicArgument)
            return FoldLogarithm(null, argument(TypedConstant).Value);
        // Deg/Rad always emit bytecode, even with a constant operand.
        return name is "deg" or "rad" ? Contextual(Evaluate) : Evaluate;

        CnsValue Evaluate(Evaluation context)
        {
            double value = argument(context.AtOrigin).Value;
            if (name == "ln" && value <= 0)
            {
                context.LocalOwner.AppendScriptWarning("Invalid logarithm");
                return new(double.NaN);
            }
            return MathResult(operation(value));
        }
    }

    private Operand ReadLog()
    {
        if (!Take("(")) throw Error("Expected Log arguments");
        var operandsBefore = ContextReads;
        var basis = Expression(1);
        if (!Take(",")) throw Error("Expected ',' between Log arguments");
        var number = Expression(1);
        if (!Take(")")) throw Error("Expected closing parenthesis");
        if (ContextReads == operandsBefore)
            return FoldLogarithm(basis(TypedConstant).Value, number(TypedConstant).Value);
        return context =>
        {
            var origin = context.AtOrigin;
            double left = basis(origin).Value, right = number(origin).Value;
            if (left <= 0 || right <= 0)
            {
                context.LocalOwner.AppendScriptWarning("Invalid logarithm");
                return new(double.NaN);
            }
            return MathResult(Math.Log(right) / Math.Log(left));
        };
    }

    private Operand FoldLogarithm(double? basis, double number)
    {
        CnsValue result;
        if (number <= 0 || basis is <= 0)
        {
            // Report after a successful parse. A parenthesized operand can be parsed
            // speculatively by the interval reader before being parsed as a normal expression.
            // Legacy CNS tolerates compile-time math warnings. ZSS enables strict mode.
            QueueMathWarning("Invalid logarithm");
            result = new(double.NaN);
        }
        else
        {
            double logarithm = Math.Log(number);
            result = MathResult(basis is { } value ? logarithm / Math.Log(value) : logarithm);
        }
        return _ => result;
    }

    private Operand ReadClampOrLerp(string name)
    {
        if (!Take("(")) throw Error($"Expected {name} arguments");
        var first = Expression(1);
        if (!Take(",")) throw Error($"Expected ',' between {name} arguments");
        var second = Expression(1);
        if (!Take(",")) throw Error($"Expected ',' between {name} arguments");
        var third = Expression(1);
        if (!Take(")")) throw Error("Expected closing parenthesis");
        return context =>
        {
            var origin = context.AtOrigin;
            double a = first(origin).Value, b = second(origin).Value, c = third(origin).Value;
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c)) return new(double.NaN);
            // Clamp checks the lower bound first, even when the bounds are reversed.
            if (name == "clamp") return MathResult(a <= b ? b : a >= c ? c : a);
            return MathResult(a + (b - a) * Math.Clamp(c, 0, 1));
        };
    }

    private static CnsValue MathResult(double result) =>
        double.IsNaN(result) ? new(double.NaN) : CnsValue.Float((float)result);
}
