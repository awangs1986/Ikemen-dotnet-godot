// Port of Ikemen GO v1.0.0 InputBuffer.updateInputTime, State and StateCharge.
// Direction groups below retain the conflicts used by the original switch arms.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.Commands;

internal sealed class InputMemory(OpposingDirectionResolution resolution)
{
    private readonly int[] current = new int[(int)Key.m + 1];
    private readonly int[] previous = new int[(int)Key.m + 1];
    private FirstHeld verticalFirst;
    private FirstHeld horizontalFirst;

    private enum FirstHeld { Neither, Preferred, Opposite }

    internal InputMemory Copy()
    {
        var copy = new InputMemory(resolution) { verticalFirst = verticalFirst, horizontalFirst = horizontalFirst };
        current.CopyTo(copy.current, 0);
        previous.CopyTo(copy.previous, 0);
        return copy;
    }

    internal void Reset()
    {
        Array.Clear(current);
        Array.Clear(previous);
        verticalFirst = horizontalFirst = FirstHeld.Neither;
    }

    private sealed record Direction(Key[] Required, Key[] Conflicts);
    private static readonly Direction[] Directions =
    {
        new([Key.U], [Key.D, Key.B, Key.F]), new([Key.D], [Key.U, Key.B, Key.F]),
        new([Key.B], [Key.D, Key.U, Key.F]), new([Key.F], [Key.D, Key.U, Key.B]),
        new([Key.L], [Key.D, Key.U, Key.R]), new([Key.R], [Key.D, Key.U, Key.L]),
        new([Key.U, Key.B], [Key.D, Key.F]), new([Key.U, Key.F], [Key.D, Key.B]),
        new([Key.D, Key.B], [Key.U, Key.F]), new([Key.D, Key.F], [Key.U, Key.B]),
        new([Key.U, Key.L], [Key.D, Key.R]), new([Key.U, Key.R], [Key.D, Key.L]),
        new([Key.D, Key.L], [Key.U, Key.R]), new([Key.D, Key.R], [Key.U, Key.L])
    };
    private static readonly Key[] ChangeKeys =
        [Key.U, Key.D, Key.B, Key.F, Key.a, Key.b, Key.c, Key.x, Key.y, Key.z, Key.s, Key.d, Key.w];

    public int Counter(Key key, bool old = false) => (old ? previous : current)[(int)key];

    public void Advance(InputBits bits, int facing)
    {
        Array.Copy(current, previous, current.Length);
        bool up = (bits & InputBits.Up) != 0;
        bool down = (bits & InputBits.Down) != 0;
        bool left = (bits & InputBits.Left) != 0;
        bool right = (bits & InputBits.Right) != 0;
        bool forward = facing > 0 ? right : left;
        bool back = facing > 0 ? left : right;
        // Up and forward win fixed priority. In a simultaneous first press,
        // the upstream input reader latches down and back.
        ResolveOpposites(ref up, ref down, ref verticalFirst);
        ResolveOpposites(ref forward, ref back, ref horizontalFirst);
        left = facing > 0 ? back : forward;
        right = facing > 0 ? forward : back;
        Update(Key.U, up);
        Update(Key.D, down);
        Update(Key.L, left);
        Update(Key.R, right);
        Update(Key.B, back);
        Update(Key.F, forward);
        Update(Key.N, !(up || down || left || right));
        for (int i = 0; i < 10; i++)
            Update(Key.a + i, ((int)bits & (1 << (4 + i))) != 0);
    }

    private void ResolveOpposites(ref bool preferred, ref bool opposite, ref FirstHeld first)
    {
        if (resolution is OpposingDirectionResolution.FirstDirection or OpposingDirectionResolution.LastDirection)
        {
            // A direction pressed before its opposite stays latched until released.
            first = (preferred, opposite) switch
            {
                (false, false) => FirstHeld.Neither,
                (true, false) => FirstHeld.Preferred,
                (false, true) => FirstHeld.Opposite,
                _ => first == FirstHeld.Neither ? FirstHeld.Opposite : first,
            };
        }
        if (!preferred || !opposite || resolution == OpposingDirectionResolution.AllowBoth) return;

        (preferred, opposite) = resolution switch
        {
            OpposingDirectionResolution.LastDirection => (first == FirstHeld.Opposite, first == FirstHeld.Preferred),
            OpposingDirectionResolution.UpAndForward => (true, false),
            OpposingDirectionResolution.FirstDirection => (first == FirstHeld.Preferred, first == FirstHeld.Opposite),
            _ => (false, false),
        };
    }

    private void Update(Key key, bool held)
    {
        int value = current[(int)key];
        current[(int)key] = held ? (value > 0 ? value + 1 : 1) : (value > 0 ? -1 : value - 1);
    }

    private int YoungestAbsolute(Key[] keys)
    {
        int age = int.MaxValue;
        foreach (var key in keys) age = Math.Min(age, Abs32(Counter(key)));
        return age;
    }

    private static int Abs32(int value) => value < 0 ? unchecked(-value) : value;

    private int RequiredTime(Direction direction, bool old = false)
    {
        int time = int.MaxValue;
        foreach (var key in direction.Required) time = Math.Min(time, Counter(key, old));
        return time;
    }

    private int ConflictTime(Direction direction, bool ignoreJustPressed = false)
    {
        int conflict = int.MinValue;
        foreach (var key in direction.Conflicts)
        {
            int value = Counter(key);
            if (!ignoreJustPressed || value != 1) conflict = Math.Max(conflict, value);
        }
        return unchecked(-conflict);
    }

    public int State(StepKey input)
    {
        var key = input.Key;
        int value = Counter(key);
        if (key == Key.N)
            return input.Dollar ? YoungestAbsolute(ChangeKeys) : input.Released ? -value : value;
        if (key > Key.N)
            return !input.Released ? value : value < 0 || Counter(key, true) > 0 ? -value : 0;

        var direction = Directions[(int)key];
        if (input.Released)
            foreach (var part in direction.Required)
                if (Counter(part) >= 0 && Counter(part, true) <= 0) return 0;

        int held = RequiredTime(direction);
        if (!input.Dollar)
        {
            int strict = Math.Min(held, ConflictTime(direction));
            return input.Released ? -strict : strict;
        }
        if (!input.Released)
            return held > 0 ? Math.Min(YoungestAbsolute(direction.Required), YoungestAbsolute(direction.Conflicts)) : 0;
        if (held < 0) return -held;
        // The pinned ~$UR case explicitly uses R (rather than L) with D.
        if (key == Key.UR) return Math.Min(Abs32(Counter(Key.D)), Abs32(Counter(Key.R)));
        return YoungestAbsolute(direction.Conflicts);
    }

    public int Charge(StepKey input)
    {
        if (input.Key > Key.N || input.Key == Key.N && !input.Dollar) return Counter(input.Key, input.Released);
        if (input.Key == Key.N) return 0;
        var direction = Directions[(int)input.Key];
        int held = RequiredTime(direction, input.Released);
        return input.Dollar ? held : Math.Max(0, Math.Min(held, ConflictTime(direction, input.Released)));
    }
}
