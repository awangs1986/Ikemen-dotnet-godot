// Ikemen GO v1.0.0 bytecode.go forceFeedback and system.go System.action.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.Combat;

public readonly record struct ForceFeedbackEnvelope(float Start, float First, float Second);
public readonly record struct ForceFeedbackRequest(int ControllerSlot, int RecipientSlot, uint Ticks,
    ushort Low, ushort High, ForceFeedbackEnvelope? Legacy);
public readonly record struct ForceFeedbackPulse(int Device, uint Ticks, ushort Low, ushort High);

/// <summary>Resolves requests to configured devices and advances legacy motors on the match clock.</summary>
public sealed class ForceFeedbackTimeline
{
    private readonly SortedDictionary<int, (uint Remaining, ForceFeedbackEnvelope Envelope)> legacy = new();

    public IReadOnlyList<ForceFeedbackPulse> Advance(IReadOnlyList<ForceFeedbackRequest>? requests, Func<int, int?> resolveDevice)
    {
        if (requests is null && legacy.Count == 0) return Array.Empty<ForceFeedbackPulse>();
        var pulses = new List<ForceFeedbackPulse>();
        foreach (var request in requests ?? [])
        {
            if (resolveDevice(request.ControllerSlot) is null || resolveDevice(request.RecipientSlot) is not int device) continue;
            if (request.Legacy is not { } envelope)
                pulses.Add(new(device, request.Ticks, request.Low, request.High));
            else if (request.Ticks > 0)
                legacy[device] = (request.Ticks, envelope);
            else
                legacy.Remove(device);
        }
        // The original resolves all immediate motor calls in controller order, then steps the legacy device slots.
        foreach (var device in new List<int>(legacy.Keys))
        {
            var (time, envelope) = legacy[device];
            float first = (float)Math.Pow(envelope.First, time);
            float second = (float)Math.Pow(envelope.Second, unchecked(time * time));
            float third = (float)Math.Pow(second, unchecked(time * time * time));
            ushort intensity = unchecked((ushort)((envelope.Start + first + second + third) / 255f * ushort.MaxValue));
            // The release's compiler encodes waveform as integers, so the legacy string decoder always selects sine.
            pulses.Add(new(device, 1, intensity, 0));
            if (time == 1) legacy.Remove(device);
            else legacy[device] = (time - 1, envelope);
        }
        return pulses;
    }
}
