namespace Ikemen.Core;

/// <summary>Ikemen GO's per-local-input button assist, before input capture or synchronization.</summary>
public struct LocalButtonAssist
{
    private const InputBits Assisted = InputBits.A | InputBits.B | InputBits.C | InputBits.X
        | InputBits.Y | InputBits.Z | InputBits.S | InputBits.D | InputBits.W;
    private InputBits previous;

    public InputBits Filter(InputBits raw, bool active)
    {
        if (!active)
        {
            Reset();
            return raw;
        }

        // The first press after neutral is deferred; a preceding held button allows
        // the current and previous sample to form a chord.
        InputBits output = previous;
        if (previous != InputBits.None)
            output |= raw & Assisted;
        previous = raw & Assisted;
        return (raw & ~Assisted) | output;
    }

    public void Reset() => previous = InputBits.None;
}
