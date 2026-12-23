using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadTeamMode()
    {
        bool negate = Take("!=");
        if (!negate && !Take("=")) throw Error("Expected TeamMode comparison");
        string mode = Identifier();
        var expected = mode switch
        {
            "single" => TeamMode.Single,
            "simul" => TeamMode.Simul,
            "turns" => TeamMode.Turns,
            "tag" => TeamMode.Tag,
            _ => throw Error($"Invalid TeamMode '{mode}'"),
        };
        return Runtime(fighter => CnsValue.Bool((fighter.TeamMode == expected) != negate));
    }

    private Operand ReadRosterRedirection(string name, Func<FighterStateMachine, int, FighterStateMachine?> select,
        Func<int, FormattableString> missing, bool optionalIndex = false)
    {
        Operand index = _ => new(0);
        if (Take("("))
        {
            index = Expression(1);
            if (!Take(")")) throw Error($"Expected closing {name} parenthesis");
        }
        else if (!optionalIndex) throw Error($"Expected {name} argument");

        // Existence tests and name comparisons share these lookups but must stay silent.
        return ReadRedirectedOperand(name, context =>
        {
            int slot = index(context.AtOrigin).Integer;
            var actor = select(context.Subject, slot);
            if (actor is null) context.Subject.AppendScriptWarning(FormattableString.Invariant(missing(slot)));
            return actor;
        });
    }

    private Operand ReadPlayerExists(string name, Func<FighterStateMachine, int, bool> exists)
    {
        if (!Take("(")) throw Error($"Expected {name} argument");
        var index = Expression(1);
        if (!Take(")")) throw Error($"Expected closing {name} parenthesis");
        return Contextual(context =>
        {
            var value = index(context.AtOrigin);
            return double.IsNaN(value.Value) ? value : CnsValue.Bool(exists(context.Subject, value.Integer));
        });
    }

    private Operand ReadNameComparison(string kind, Func<FighterStateMachine, string?> actual)
    {
        bool negate = Take("!=");
        if (!negate && !Take("=")) throw Error($"Expected {kind} name comparison");
        string expected = ReadQuotedName(kind).ToLowerInvariant();
        internString?.Invoke(expected);
        return Runtime(fighter => CnsValue.Bool((actual(fighter) == expected) != negate));
    }
}
