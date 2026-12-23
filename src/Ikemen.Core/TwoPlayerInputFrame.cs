using System.Text.Json.Serialization;

namespace Ikemen.Core;

/// <summary>Absolute six-axis controller sample in the original signed-byte input format.</summary>
public readonly record struct PlayerAnalogInput(sbyte LeftX, sbyte LeftY, sbyte RightX, sbyte RightY,
    sbyte LeftTrigger, sbyte RightTrigger)
{
    /// <summary>Menu-only directions, using the original signed-axis normalization.</summary>
    public InputBits MenuDirections(float threshold)
    {
        var axes = AnalogAxes.FromSample(this);
        var horizontal = axes.LeftX > threshold ? InputBits.Right
            : axes.LeftX < -threshold ? InputBits.Left : InputBits.None;
        var vertical = axes.LeftY > threshold ? InputBits.Down
            : axes.LeftY < -threshold ? InputBits.Up : InputBits.None;
        return horizontal | vertical;
    }

    internal sbyte[] ToArray() => [LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger];
}

internal readonly record struct AnalogAxes(float LeftX, float LeftY, float RightX, float RightY,
    float LeftTrigger, float RightTrigger)
{
    internal static AnalogAxes FromSample(PlayerAnalogInput sample) =>
        new(Normalize(sample.LeftX), Normalize(sample.LeftY), Normalize(sample.RightX), Normalize(sample.RightY),
            Normalize(sample.LeftTrigger), Normalize(sample.RightTrigger));

    private static float Normalize(sbyte value) => value / (value < 0 ? 128f : 127f);
}

/// <summary>Absolute input bits sampled for each player slot at a single simulation tick.</summary>
public readonly record struct TwoPlayerInputFrame(long Tick, InputBits Player1, InputBits Player2)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PlayerAnalogInput Analog1 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PlayerAnalogInput Analog2 { get; init; }

    /// <summary>Byte offset of this input in an observed public replay, when available.</summary>
    [JsonIgnore]
    public long? ObservedReplayFrameOffset { get; init; }

    /// <summary>A host button request to skip an introduction or win pose.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RoundSkipRequested { get; init; }
}

/// <summary>Absolute input for an additional simultaneously active player slot.</summary>
public readonly record struct PlayerSlotInput(int Slot, InputBits Buttons, PlayerAnalogInput Analog = default);
