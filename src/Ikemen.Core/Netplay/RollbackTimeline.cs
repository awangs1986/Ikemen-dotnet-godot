// Ikemen GGPO b08e7d27b7f2 internal/input/input_queue.go and sync.go.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

/// <summary>Combines delayed controller inputs and detects the first simulation frame that needs correction.</summary>
/// <remarks>The simulation owns its checkpoints and must restore the checkpoint at the returned rewind frame.</remarks>
public sealed class RollbackTimeline(bool isHost)
{
    private readonly Dictionary<int, ReplayControllerInput> local = new(), remote = new(), predicted = new();
    private ReplayControllerInput lastRemote;
    private int lastLocalFrame = -1, lastRemoteFrame = -1, retainedFrom;

    public int NextFrame { get; private set; }
    public int ConfirmedThrough => Math.Min(lastLocalFrame, lastRemoteFrame);
    public int? FirstIncorrectFrame { get; private set; }

    public void AddLocalInput(int frame, ReplayControllerInput input) =>
        Append(local, ref lastLocalFrame, frame, input);

    public void AddRemoteInput(int frame, ReplayControllerInput input)
    {
        int previous = lastRemoteFrame;
        Append(remote, ref lastRemoteFrame, frame, input);
        lastRemote = input;
        // A delayed first input implicitly confirms the preceding neutral frames.
        for (int index = previous + 1; index <= frame; index++)
        {
            if (predicted.Remove(index, out var old) && old != remote[index])
                FirstIncorrectFrame = Math.Min(FirstIncorrectFrame ?? index, index);
        }
    }

    /// <summary>Reads the next frame, repeating the last received remote sample when prediction is required.</summary>
    public bool TryAdvance(out NetplayInputFrame frame)
    {
        frame = default;
        if (FirstIncorrectFrame.HasValue || !local.TryGetValue(NextFrame, out var own) ||
            NextFrame >= RollbackPeer.PredictionLimit && NextFrame - ConfirmedThrough >= RollbackPeer.PredictionLimit)
            return false;

        if (!remote.TryGetValue(NextFrame, out var other))
        {
            other = lastRemote;
            predicted.Add(NextFrame, other);
        }
        frame = Pair(NextFrame++, own, other);
        return true;
    }

    /// <summary>Returns the frame to restore and makes its corrected input available to the simulation.</summary>
    public int Rewind()
    {
        if (FirstIncorrectFrame is not { } first)
            throw new InvalidOperationException("There is no rollback correction to apply.");
        for (int frame = first; frame < NextFrame; frame++) predicted.Remove(frame);
        NextFrame = first;
        FirstIncorrectFrame = null;
        return first;
    }

    /// <summary>Returns input safe to publish after its corrected simulation step has completed.</summary>
    public bool TryGetConfirmed(int frame, out NetplayInputFrame input)
    {
        input = default;
        if (frame < retainedFrom || frame >= NextFrame || frame > ConfirmedThrough ||
            FirstIncorrectFrame is { } incorrect && frame >= incorrect)
            return false;
        input = Pair(frame, local[frame], remote[frame]);
        return true;
    }

    /// <summary>Reads an already simulated input for the partial replay saved when the session aborts.</summary>
    /// <remarks>A disconnected controller is neutral beyond its last received input.</remarks>
    public NetplayInputFrame ReadAbortedReplayFrame(int frame, bool remoteDisconnected)
    {
        if (frame < retainedFrom || frame >= NextFrame)
            throw new ArgumentOutOfRangeException(nameof(frame));
        if (!remote.TryGetValue(frame, out var input) && !remoteDisconnected)
            input = predicted[frame];
        return Pair(frame, local[frame], input);
    }

    /// <summary>Discards checkpoints' input history only after all earlier frames have been confirmed and processed.</summary>
    public void DiscardBefore(int frame)
    {
        if (frame < retainedFrom || frame > NextFrame || frame > ConfirmedThrough + 1 ||
            FirstIncorrectFrame is { } incorrect && frame > incorrect)
            throw new ArgumentOutOfRangeException(nameof(frame));
        for (; retainedFrom < frame; retainedFrom++)
        {
            local.Remove(retainedFrom);
            remote.Remove(retainedFrom);
        }
    }

    private NetplayInputFrame Pair(int frame, ReplayControllerInput own, ReplayControllerInput other) =>
        isHost ? new(frame, 1, own, 2, other) : new(frame, 1, other, 2, own);

    private static void Append(Dictionary<int, ReplayControllerInput> inputs, ref int last, int frame,
        ReplayControllerInput input)
    {
        if (frame < 0 || (last < 0 ? frame > byte.MaxValue : frame != last + 1))
            throw new InvalidDataException("Rollback input must start at its delayed frame and then remain consecutive.");
        for (int index = last + 1; index < frame; index++) inputs.Add(index, default);
        inputs.Add(frame, input);
        last = frame;
    }
}
