// Ikemen GO v1.0.0 external/script/start.lua stageShuffleBag and f_shuffleTable.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

internal sealed class StageShuffleBags<TKey> where TKey : notnull
{
    private readonly Dictionary<TKey, Stack<int>> bags = new();
    // The original remembers this pool-relative index across distinct stage bags.
    internal int LastIndex { get; set; } = -1;

    internal string Next(TKey key, IReadOnlyList<string> stages, CombatRandom random) =>
        stages[NextIndex(key, stages.Count, random)];

    internal int NextIndex(TKey key, int count, CombatRandom random)
    {
        if (!bags.TryGetValue(key, out var bag) || bag.Count == 0)
        {
            int[] indices = Enumerable.Range(0, count).ToArray();
            for (int index = indices.Length - 1; index > 0; index--)
            {
                int other = random.Range(0, index);
                (indices[index], indices[other]) = (indices[other], indices[index]);
            }
            if (indices.Length > 1 && indices[^1] == LastIndex)
            {
                int repeated = indices[^1];
                Array.Copy(indices, 0, indices, 1, indices.Length - 1);
                indices[0] = repeated;
            }
            bags[key] = bag = new Stack<int>(indices);
        }
        LastIndex = bag.Pop();
        return LastIndex;
    }
}
