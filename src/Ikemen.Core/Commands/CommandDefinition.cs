// Ikemen GO v1.0.0 input.go: Command.ReadCommandSymbols, AutoGreaterExpand,
// CommandStep.IsDirToButton and ApplyBackwardCompatibility. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Commands;

internal enum Key { U, D, B, F, L, R, UB, UF, DB, DF, UL, UR, DL, DR, N, a, b, c, x, y, z, s, d, w, m }
internal readonly record struct StepKey(Key Key, bool Held = false, bool Released = false,
    bool Dollar = false, int Charge = 0);
internal sealed record CommandStep(StepKey[] Keys, bool Greater, bool Any)
{
    internal bool SingleDirection => Keys.Length == 1 && Keys[0].Key <= Key.N;

    internal bool CanShareFrameWith(CommandStep next)
    {
        if (next.Keys.Any(n => n.Held) || Keys.Any(k => k.Key > Key.N)) return false;
        if (Keys.Any(k => next.Keys.Any(n => k.Key == n.Key))) return false;
        return next.Keys.Any(n => n.Key > Key.N && !n.Released)
            || Keys.Any(k => k.Released) && next.Keys.Any(n => n.Key > Key.N || !n.Released);
    }
}

internal sealed record CommandDefinition(string Name, CommandStep[] Steps, int[] Order, int Time,
    int StepTime, int BufferTime, bool BufferShared, bool BufferHitPause, bool BufferPauseEnd)
{
    internal static CommandStep[] Parse(string symbols, IReadOnlyDictionary<Key, Key> remap,
        bool autoGreater, out string? diagnostic)
    {
        diagnostic = null;
        if (string.IsNullOrWhiteSpace(symbols)) return Array.Empty<CommandStep>();
        var steps = new List<CommandStep>();
        CommandStep? previousSource = null;
        foreach (string raw in symbols.Split(','))
        {
            string text = raw.Trim();
            CommandStep step;
            if (text.Length == 0 && previousSource is not null)
            {
                diagnostic = "Empty command step found";
                step = new(Array.Empty<StepKey>(), false, false);
            }
            else step = ReadStep(text, remap, ref diagnostic);
            if (autoGreater && step.SingleDirection && previousSource is { SingleDirection: true } prior &&
                prior.Greater == step.Greater && prior.Keys[0] == step.Keys[0])
            {
                var key = step.Keys[0];
                steps.Add(new(new[] { new StepKey(key.Key, Released: !key.Released, Dollar: key.Dollar) }, true, false));
                steps.Add(step with { Greater = true, Any = false });
            }
            else steps.Add(step);
            previousSource = step;
        }
        return steps.ToArray();
    }

    private static CommandStep ReadStep(string text, IReadOnlyDictionary<Key, Key> remap,
        ref string? diagnostic)
    {
        bool any = text.Contains('|');
        if (any && text.Contains('+'))
        {
            diagnostic = "Cannot use both '+' and '|' in the same command step";
            return new(Array.Empty<StepKey>(), false, false);
        }
        bool greater = false;
        var keys = new List<StepKey>();
        foreach (string part in text.Split(any ? '|' : '+'))
        {
            string rest = part.Trim();
            if (rest.Length == 0)
            {
                diagnostic = "Unexpected '+' with no key";
                continue;
            }
            int keyCount = 0;
            for (int i = 0; i < rest.Length; i++)
            {
                if (!KeyAt(rest, i, out _, out int width)) continue;
                keyCount++;
                i += width - 1;
            }
            if (keyCount == 0) diagnostic = "No keys found in command step";
            if (keyCount > 1) diagnostic = "Multiple keys found without '+' separator";
            bool held = false, released = false, dollar = false;
            int charge = 0;
            while (rest.Length != 0 && rest[0] is '>' or '/' or '~' or '$')
            {
                char prefix = rest[0];
                rest = rest[1..].Trim();
                switch (prefix)
                {
                    case '>' when !greater: greater = true; break;
                    case '/' when !held: held = true; break;
                    case '~' when !released: released = true; break;
                    case '$' when !dollar: dollar = true; break;
                    default: diagnostic = $"Duplicate '{prefix}' symbol found"; break;
                }
                if (prefix is '~' or '/')
                {
                    int count = 0;
                    while (rest.Length > 0 && char.IsAsciiDigit(rest[0]))
                    {
                        count = unchecked(count * 10 + rest[0] - '0');
                        rest = rest[1..].Trim();
                    }
                    if (count > 0) charge = count;
                }
            }
            if (rest.Length == 0 || !KeyAt(rest, 0, out var key, out _))
            {
                char symbol = rest.Length == 0 ? '\ufffd' : (char)System.Text.Encoding.UTF8.GetBytes(rest)[0];
                diagnostic = $"Invalid symbol '{symbol}' found";
                continue;
            }
            if (key > Key.N)
            {
                key = remap.GetValueOrDefault(key, key);
                dollar = false;
            }
            keys.Add(new(key, held, released, dollar, charge));
        }
        return new(keys.ToArray(), greater, any);
    }

    private static bool KeyAt(string text, int index, out Key key, out int width)
    {
        width = text[index] is 'U' or 'D' && index + 1 < text.Length &&
                text[index + 1] is 'B' or 'F' or 'L' or 'R' ? 2 : 1;
        var token = text.AsSpan(index, width);
        key = default;
        return char.IsAsciiLetter(token[0]) && Enum.TryParse(token, out key);
    }

    internal static int[] EvaluationOrder(CommandStep[] steps)
    {
        var order = new List<int>(steps.Length);
        for (int i = steps.Length - 1; i >= 0;)
        {
            int start = i;
            while (start > 0 && steps[start - 1].CanShareFrameWith(steps[start])) start--;
            for (int j = start; j <= i; j++) order.Add(j);
            i = start - 1;
        }
        return order.ToArray();
    }
}
