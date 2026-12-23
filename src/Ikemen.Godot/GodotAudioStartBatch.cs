using System;
using System.Collections.Generic;
using Godot;

namespace Ikemen.Godot;

/// <summary>Submits prepared soundtracks together to the mixer on one confirmed frame.</summary>
public sealed class GodotAudioStartBatch
{
    private readonly List<(Action Start, Action Refill)> starts = new();

    internal bool HasPending => starts.Count > 0;

    internal void Add(Action start, Action refill) => starts.Add((start, refill));

    public void Commit() => Commit(null);

    internal void Commit(Action? startMusic)
    {
        if (!HasPending)
        {
            startMusic?.Invoke();
            return;
        }

        // Preparation, including decoding the first PCM blocks, is complete before locking the mixer.
        try
        {
            AudioServer.Lock();
            try
            {
                startMusic?.Invoke();
                foreach (var pending in starts) pending.Start();
            }
            finally { AudioServer.Unlock(); }
            foreach (var pending in starts) pending.Refill();
        }
        finally { starts.Clear(); }
    }
}
