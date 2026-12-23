using System;
using System.Globalization;
using Ikemen.Core;

/// <summary>Repeats menu directions using only synchronized input samples.</summary>
internal sealed class NetplayMenuRepeat
{
    private readonly int delay, rate;
    private readonly int[,] held = new int[2, 2];

    public NetplayMenuRepeat(DesktopConfiguration configuration)
    {
        delay = Math.Max(0, Setting("UiRepeatDelay", 30));
        rate = Math.Max(1, Setting("UiRepeatRate", 4));

        int Setting(string key, int fallback) =>
            int.TryParse(configuration.GetValue("Input", key), CultureInfo.InvariantCulture, out int value)
                ? value : fallback;
    }

    public bool Move(TwoPlayerInputFrame frame, InputBits mask, int direction)
    {
        int column = direction > 0 ? 0 : 1;
        return Pulse(frame.Player1, ref held[0, column]) | Pulse(frame.Player2, ref held[1, column]);

        bool Pulse(InputBits buttons, ref int duration)
        {
            duration = (buttons & mask) == 0 ? 0 : duration + 1;
            int elapsed = duration - 1 - delay;
            return duration == 1 || duration > 1 && elapsed >= 0 && elapsed % rate == 0;
        }
    }

    public void Reset() => Array.Clear(held);
}
