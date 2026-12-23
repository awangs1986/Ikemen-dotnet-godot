using Ikemen.Core;

internal static class LocalButtonAssistChecks
{
    public static void Run()
    {
        const InputBits passthrough = InputBits.Up | InputBits.Down | InputBits.Left | InputBits.Right | InputBits.M;
        // All nine-button masks and every two-sample transition. Directions and
        // the menu bit are never delayed, dragged into a chord, or buffered.
        for (int prior = 0; prior < 512; prior++)
        {
            for (int current = 0; current < 512; current++)
            {
                InputBits first = (InputBits)(prior << 4), second = (InputBits)(current << 4);
                var assist = new LocalButtonAssist();
                Equal(passthrough, assist.Filter(first | passthrough, active: true));
                Equal(prior == 0 ? InputBits.None : first | second, assist.Filter(second, active: true));
                Equal(second | passthrough, assist.Filter(passthrough, active: true));
                Equal(second | passthrough, assist.Filter(second | passthrough, active: false));
                Equal(passthrough, assist.Filter(first | passthrough, active: true));
            }
        }

        var p1 = new LocalButtonAssist();
        var p2 = new LocalButtonAssist();
        Equal(InputBits.None, p1.Filter(InputBits.A, active: true));
        Equal(InputBits.None, p2.Filter(InputBits.B, active: true));
        Equal(InputBits.A, p1.Filter(InputBits.None, active: true));
        p2.Reset();
        Equal(InputBits.None, p2.Filter(InputBits.None, active: true));
        Console.WriteLine("PASS: local button assist matches 262144 input transitions, with reset and isolated buffers");
    }

    private static void Equal(InputBits expected, InputBits actual)
    {
        if (expected != actual)
            throw new InvalidOperationException($"Button assist: expected {expected}, got {actual}");
    }
}
