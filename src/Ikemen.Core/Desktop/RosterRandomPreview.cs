using System;

namespace Ikemen.Core;

/// <summary>The input ticks and current draw for a player's random preview.</summary>
internal sealed class RosterRandomPreview
{
    private int remaining;
    internal int? Value { get; private set; }

    internal bool Advance(int switchTime, Func<int?> draw)
    {
        if (remaining > 0)
        {
            remaining--;
            return false;
        }
        remaining = switchTime;
        Value = draw();
        return true;
    }

    internal void Reset()
    {
        remaining = 0;
        Value = null;
    }
}
