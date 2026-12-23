using static Ikemen.Core.Combat.CombatParameters;

namespace Ikemen.Core.Combat;

/// <summary>Overrides for the command windows loaded for the fighters in one match.</summary>
public sealed record CommandTimingParameters
{
    /// <summary>Total command recognition window in logic frames.</summary>
    public int? Time { get; init; }
    /// <summary>Maximum wait between steps. Zero uses the effective total recognition window.</summary>
    public int? StepTime { get; init; }
    /// <summary>Frames the command remains active, including the recognition frame.</summary>
    public int? BufferTime { get; init; }

    internal void Validate()
    {
        ValidateFrames(Time, nameof(Time), minimum: 1);
        ValidateFrames(StepTime, nameof(StepTime));
        // Recognition during a pause can add one more frame.
        ValidateFrames(BufferTime, nameof(BufferTime), minimum: 1, maximum: int.MaxValue - 1);
    }
}
