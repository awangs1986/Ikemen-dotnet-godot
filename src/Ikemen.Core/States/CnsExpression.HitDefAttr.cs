// Ikemen GO v1.0.0 compiler.go trgAttr and HitDefAttr. See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadHitAttributeComparison(string name, Func<FighterStateMachine, int, bool> matches)
    {
        bool negate = Take("!=");
        if (!negate && !Take("=")) throw Error($"Expected {name} comparison");

        int mask = ReadHitAttributeMask();
        return Runtime(fighter => CnsValue.Bool(matches(fighter, mask) != negate));
    }

    private int ReadHitAttributeMask()
    {
        int mask = HitFilterDefinition.ReadAttributes(Identifier());
        while (true)
        {
            int beforeSeparator = index;
            if (!Take(",")) break;
            SkipSpace();
            int start = index;
            while (index < text.Length && (char.IsAsciiLetterOrDigit(text[index]) || text[index] is '_' or '.')) index++;
            int attack = HitFilterDefinition.AttackAttributes(text[start..index]);
            if (attack == 0)
            {
                // A comma after the mask can belong to Cond or another enclosing expression.
                index = beforeSeparator;
                break;
            }
            mask |= attack;
        }

        return mask;
    }
}
