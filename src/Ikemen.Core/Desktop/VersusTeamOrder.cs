// Ikemen GO v1.0.0 start.lua: f_selectVersus.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core;

/// <summary>Resolves per-member order controls and appends members when a choice is implicit.</summary>
public sealed class VersusTeamOrder(IReadOnlyList<InputBits> memberKeys)
{
    private readonly List<int> selected = new();

    public IReadOnlyList<int> Selected => selected;
    public bool Complete => selected.Count == memberKeys.Count;

    public bool Accept(Func<InputBits, bool> pressed)
    {
        int before = selected.Count;
        for (int index = 0; index < memberKeys.Count; index++)
        {
            if (selected.Contains(index)) continue;
            var key = memberKeys[index];
            if (key == InputBits.None && selected.Count == index || key != InputBits.None && pressed(key))
                selected.Add(index);
        }
        if (selected.Count == memberKeys.Count - 1) Finish();
        return selected.Count != before;
    }

    public void Finish() => selected.AddRange(Enumerable.Range(0, memberKeys.Count).Except(selected).ToArray());
}
