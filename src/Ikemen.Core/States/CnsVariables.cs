// Ikemen GO v1.0.0 char.go CNS variables and system.go round initialization.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.States;

internal enum CnsVariableBank { Var, FVar, SysVar, SysFVar }

internal sealed class CnsVariables
{
    internal const int MaxRangeWrites = 2500;
    private readonly Dictionary<int, CnsValue>[] values = [[], [], [], []];

    internal CnsVariables Copy()
    {
        var copy = new CnsVariables();
        for (int bank = 0; bank < values.Length; bank++)
            copy.values[bank] = new(values[bank]);
        return copy;
    }

    public CnsValue Read(CnsVariableBank bank, int index) => index < 0 ? new(double.NaN)
        : values[(int)bank].GetValueOrDefault(index, Convert(bank, default));

    public CnsValue Write(CnsVariableBank bank, int index, CnsValue value)
    {
        if (index < 0) return new(double.NaN);
        var converted = Convert(bank, value);
        values[(int)bank][index] = converted;
        return converted;
    }

    public void Add(CnsVariableBank bank, int index, CnsValue value)
    {
        if (index < 0) return;
        var entries = values[(int)bank];
        if (entries.TryGetValue(index, out var previous))
            value = previous.Floating ? CnsValue.Float(previous.Single + value.Single)
                : new(unchecked(previous.Integer + value.Integer));
        Write(bank, index, value);
    }

    // Report actual loop exhaustion, not the size of a sparse deletion interval.
    public bool SetRange(CnsVariableBank bank, int first, int last, CnsValue value)
    {
        if (first < 0 || first > last) return false;
        var converted = Convert(bank, value);
        var entries = values[(int)bank];
        if (converted.Value == 0)
        {
            if (first == 0 && last == int.MaxValue)
            {
                entries.Clear();
                return false;
            }
            var keys = entries.Keys.Where(index => index >= first && index <= last)
                .Order().Take(MaxRangeWrites).ToArray();
            foreach (int index in keys) entries.Remove(index);
            return keys.Length == MaxRangeWrites;
        }
        int count = (int)System.Math.Min(MaxRangeWrites, (long)last - first + 1);
        for (int offset = 0; offset < count; offset++)
            entries[first + offset] = converted;
        return count == MaxRangeWrites;
    }

    public void RestoreForNextRound(CnsVariables previous, int intPersistIndex, int floatPersistIndex)
    {
        // prepareNextRound clears both system banks. Only ordinary banks can keep values.
        values[(int)CnsVariableBank.Var] = new(previous.values[(int)CnsVariableBank.Var]);
        values[(int)CnsVariableBank.FVar] = new(previous.values[(int)CnsVariableBank.FVar]);
        SetRange(CnsVariableBank.Var, 0, unchecked(intPersistIndex - 1), default);
        SetRange(CnsVariableBank.FVar, 0, unchecked(floatPersistIndex - 1), default);
    }

    internal IReadOnlyDictionary<int, CnsValue> ReadBank(CnsVariableBank bank) => values[(int)bank];

    internal void ReplaceBank(CnsVariableBank bank, Dictionary<int, CnsValue> replacement) =>
        values[(int)bank] = replacement;

    internal void RestoreMatchRestartVariables(CnsVariables source)
    {
        for (int bank = (int)CnsVariableBank.Var; bank <= (int)CnsVariableBank.FVar; bank++)
            foreach (var (index, value) in source.values[bank])
                values[bank][index] = value;
    }

    private static CnsValue Convert(CnsVariableBank bank, CnsValue value) => bank is CnsVariableBank.FVar or CnsVariableBank.SysFVar
        ? CnsValue.Float(value.Single) : new(value.Integer);
}
