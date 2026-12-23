// Ikemen GO v1.0.0 start.lua f_shuffleTable, f_randomChar and f_randomPal.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core;

/// <summary>Draws each roster entry once per shuffle, then avoids a repeat at the refill boundary.</summary>
internal sealed class RosterShuffleBag
{
    private readonly List<int> remaining = [];
    private int? last;

    internal int? Draw(IEnumerable<int> choices, Func<int, int> randomIndex)
    {
        if (remaining.Count == 0)
        {
            remaining.AddRange(choices);
            for (int index = remaining.Count - 1; index > 0; index--)
                Swap(index, randomIndex(index + 1));
            if (remaining.Count > 1 && remaining[^1] == last)
                Swap(remaining.Count - 1, randomIndex(remaining.Count - 1));
        }
        if (remaining.Count == 0) return null;
        last = remaining[^1];
        remaining.RemoveAt(remaining.Count - 1);
        return last;
    }

    private void Swap(int first, int second) => (remaining[first], remaining[second]) = (remaining[second], remaining[first]);
}
