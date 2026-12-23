using Ikemen.Core;

internal static class ScreenpackDemoTimingChecks
{
    internal static void Run()
    {
        // Samples captured from the pinned MotifDemo and Fade step-and-draw phases.
        Check(2, 3, 3, -1,
        [
            (255, null, false), (255, 7, false), (127, null, false), (0, null, false),
            (0, null, false), (85, 8, false), (170, null, false), (0, null, true),
        ]);
        Check(4, 3, -1, 1,
        [
            (255, null, false), (0, 7, false), (85, 8, false), (170, null, false), (0, null, true),
        ]);
        Check(0, 0, 0, -1, [(0, null, false), (0, null, true)]);
        Console.WriteLine("PASS demo logic ticks, incoming/outgoing fades, cue order, cancel and zero-time exit");
        CheckAnimatedDemo();
    }

    private static void CheckAnimatedDemo()
    {
        var fades = new ScreenpackTitleFades(new(30, 1, 2, 3, 711, new(7, 0)),
            new(50, 4, 5, 6, 712, new(8, 0)));
        var settings = new ScreenpackDemoSettings(true, 600, 4, false, false, false, "a", fades);
        static int Length(int action) => action switch { 711 => 2, 712 => 3, _ => 0 };
        var demo = new ScreenpackDemoTiming(settings, Length);
        int?[] samples = [0, 1, 2, null, null, 0, 1, 2, null];
        for (int tick = 0; tick < samples.Length; tick++)
        {
            bool ended = demo.Advance(cancel: false);
            int? cue = tick switch { 1 => 7, 6 => 8, _ => null };
            if (demo.AnimationTick != samples[tick] || demo.Alpha != 0 || demo.Sound?.Group != cue ||
                demo.Style.Animation != (tick < 5 ? 711 : 712) || ended != (tick == 8) || demo.Active == ended)
                throw new Exception($"Demo AIR sample, color, cue or exit mismatched at tick {tick}.");
        }

        // A missing action must still use its authored color time. Cancelling during
        // that fallback starts the outgoing action at its own first sample.
        demo = new(settings with { Fades = fades with { Enter = fades.Enter with { Animation = 99 } } }, Length);
        if (demo.Advance(false) || demo.AnimationTick.HasValue || demo.Alpha != 255 ||
            demo.Advance(true) || demo.AnimationTick != 0 || demo.Alpha != 0 || demo.Sound?.Group != 7 ||
            demo.Advance(false) || demo.AnimationTick != 1 || demo.Sound?.Group != 8 ||
            demo.Advance(false) || demo.AnimationTick != 2 || !demo.Advance(false) || demo.AnimationTick.HasValue)
            throw new Exception("Demo cancellation did not reset the AIR clock after a missing-action color fallback.");
        Console.WriteLine("PASS Demo Mode AIR lengths supersede color times, preserve motif-step timing and fall back per action");
    }

    private static void Check(int enter, int leave, int timeout, int cancel,
        (int Alpha, int? Sound, bool End)[] expected)
    {
        var fades = new ScreenpackTitleFades(new(enter, 11, 22, 33, -1, new(7, 0)),
            new(leave, 44, 55, 66, -1, new(8, 0)));
        var timing = new ScreenpackDemoTiming(new(true, 600, timeout, false, false, false, "a", fades));
        if (timing.Active) throw new Exception("Demo must be inactive before its first motif step.");
        for (int i = 0; i < expected.Length; i++)
        {
            bool ended = timing.Advance(i == cancel);
            if (timing.Active == ended) throw new Exception($"Demo active/exit phase mismatch at tick {i}.");
            var observed = (ended ? 0 : (int)timing.Alpha, timing.Sound?.Group, ended);
            if (observed != expected[i])
                throw new Exception($"Demo tick {i}: expected {expected[i]}, got {observed}.");
        }
    }
}
