// Ikemen GO v1.0.0 compiler_functions.go varSetSub and bytecode.go varSet.Run.
using System;
using System.Collections.Generic;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record VariableWrite(CnsVariableBank Bank, CnsExpression Index, CnsExpression Value);

public sealed partial class FighterStateProgram
{
    private static readonly (string Key, CnsVariableBank Bank)[] IndexedVariableFields =
    [
        ("v", CnsVariableBank.Var), ("fv", CnsVariableBank.FVar),
        ("sysv", CnsVariableBank.SysVar), ("sysfv", CnsVariableBank.SysFVar),
    ];

    private VariableWrite CompileVariableWrite(string source, int number, Section section, string kind, bool zss)
    {
        var targets = new List<(CnsVariableBank Bank, IniValue IndexField, string IndexText, IniValue Value)>();
        if (section.Get("value") is { } value)
        {
            foreach (var (key, bank) in IndexedVariableFields)
                if (section.Get(key) is { } index)
                    targets.Add((bank, index, index.Text, value));
        }
        if (!zss)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in section.Fields)
                if (TryVariableField(field.Key, out var bank, out string index) && names.Add(field.Key))
                    targets.Add((bank, field, index, field));
        }
        if (targets.Count != 1)
            throw new StateCompileException(new(source, section.Line, number, kind, "value", "",
                "Specify exactly one variable index and value."));
        var target = targets[0];
        // In the CNS controller parser c.block is still live for both varSet operands
        // (compiler.go:5693,5738,6867,7073). ZSS clears it and uses conditional jumps.
        return new(target.Bank,
            CompileValue(target.IndexField, number, kind, target.IndexText, section.Locals, legacyTriggerLine: !zss),
            CompileValue(target.Value, number, kind, locals: section.Locals, legacyTriggerLine: !zss));
    }

    private static bool TryVariableField(string field, out CnsVariableBank bank, out string index)
    {
        bank = default;
        index = "";
        int open = field.IndexOf('(');
        if (open < 0 || !TryVariableBank(field.AsSpan(0, open), out bank)) return false;
        int close = VariableIndexEnd(field, open);
        if (close < 0) return false;
        index = field[(open + 1)..close].Trim();
        return true;
    }

    private static int VariableFieldSeparator(string line)
    {
        int equal = line.IndexOf('=');
        int open = line.IndexOf('(');
        if (equal < 0 || open < 0 || open > equal || !TryVariableBank(line.AsSpan(0, open), out _)) return equal;
        int close = VariableIndexEnd(line, open);
        return close < 0 ? equal : line.IndexOf('=', close + 1);
    }

    private static bool TryVariableBank(ReadOnlySpan<char> name, out CnsVariableBank bank)
    {
        var key = name.Trim();
        if (key.Equals("var", StringComparison.OrdinalIgnoreCase)) bank = CnsVariableBank.Var;
        else if (key.Equals("fvar", StringComparison.OrdinalIgnoreCase)) bank = CnsVariableBank.FVar;
        else if (key.Equals("sysvar", StringComparison.OrdinalIgnoreCase)) bank = CnsVariableBank.SysVar;
        else if (key.Equals("sysfvar", StringComparison.OrdinalIgnoreCase)) bank = CnsVariableBank.SysFVar;
        else
        {
            bank = default;
            return false;
        }
        return true;
    }

    private static int VariableIndexEnd(string text, int open)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = open; i < text.Length; i++)
        {
            char item = text[i];
            if (item == '"') quoted = !quoted;
            if (quoted) continue;
            if (item == '(') depth++;
            if (item == ')' && --depth == 0) return i;
        }
        return -1;
    }
}
