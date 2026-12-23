namespace Ikemen.Core.Replay;

/// <summary>Digital and signed analog inputs for one controller in a public replay frame.</summary>
public readonly record struct ReplayControllerInput(InputBits Buttons, PlayerAnalogInput Analog)
{
    // The public format stores MaxSimul * 2 slots even in a one-on-one match.
    public const int ControllerCount = 8;
}
