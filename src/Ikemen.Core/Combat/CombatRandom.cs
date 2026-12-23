using System;

namespace Ikemen.Core.Combat;

// common.go Srand, Random and Rand(0, 999), as used by bytecode.go OC_random.
// Every fighter in one match advances this same stream in its actual execution order.
internal sealed class CombatRandom(int seed)
{
    internal int State { get; private set; } = seed;
    internal CombatConsumption? Consumption { get; set; }

    internal void Reseed(int seed) => State = seed;

    internal int NextTrigger() => Range(0, 999);

    internal int Range(int first, int second)
    {
        int minimum = Math.Min(first, second);
        long span = (long)Math.Max(first, second) - minimum;
        int value = Next();
        // RandI uses a product across the wider part of the signed-int range.
        return span > int.MaxValue ? (int)(minimum + value * span / int.MaxValue)
            : minimum + (int)(value / (int.MaxValue / (span + 1) + 1));
    }

    internal float RangeFloat(float minimum, float maximum)
        => minimum + Next() / ((float)int.MaxValue / (maximum - minimum + 1f) + 1f);

    // common.go RandF is distinct from RandF32, including when both endpoints are zero.
    internal float SampleFloat(float minimum, float maximum) =>
        minimum + (float)Next() * (maximum - minimum) / int.MaxValue;

    private int Next()
    {
        if (Consumption is { } counters) counters.RandomDraws++;
        int w = State / 127773;
        State = unchecked((State - w * 127773) * 16807 - w * 2836);
        if (State <= 0) State += int.MaxValue - (State == 0 ? 1 : 0);
        return State;
    }
}
