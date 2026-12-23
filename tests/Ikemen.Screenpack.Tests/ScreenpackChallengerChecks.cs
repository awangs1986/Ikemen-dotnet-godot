using Ikemen.Core;

internal static class ScreenpackChallengerChecks
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("screenpack-challenger-");
        try
        {
            var path = Path.Combine(root.FullName, "system.def");
            File.WriteAllText(Path.Combine(root.FullName, "config.ini"), "[Config]\nSystem=probe\nLanguage=fr\n");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("probe", plan => plan);
            ScreenpackChallenger Read(string motif)
            {
                File.WriteAllText(path, motif);
                return ScreenpackChallenger.Load(modes.Open(root.FullName,
                    ["-config", "config.ini", "-r", "system.def"], persist: false));
            }

            var fallback = Read("[Info]\nname=Probe\n");
            Check(!fallback.Enabled && !fallback.ExplicitlyDisabled && fallback.TriggerKeys == "s"
                && fallback.Fades.Enter.Time == 0 && fallback.Fades.Leave.Time == 64);
            var stock = Read("""
                [Challenger Info]
                enabled = 1
                time = 85
                pause.time = 0
                snd.time = 0
                fadeout.time = 15
                """);
            Check(stock.Enabled && !stock.ExplicitlyDisabled && stock.Sample(0, 15) == new ChallengerPresentationSample(true, true, false, false));
            Check(stock.Sample(84, 15) == new ChallengerPresentationSample(true, false, false, false)
                && stock.Sample(85, 15) == new ChallengerPresentationSample(true, false, true, false)
                && !stock.Sample(99, 15).ReadyToTransfer && stock.Sample(100, 15).ReadyToTransfer);
            Check(stock.Sample(85, 0).StartFadeOut && stock.Sample(85, 0).ReadyToTransfer);
            var custom = Read("""
                [Challenger Info]
                enabled = 1
                time = 7
                pause.time = 3
                snd.time = 4
                [fr.Challenger Info]
                enabled = false
                key = b, s
                """);
            Check(!custom.Enabled && custom.ExplicitlyDisabled && custom.TriggerKeys == "b, s");
            Check(!custom.Sample(2, 15).FreezeBattle && custom.Sample(3, 15).FreezeBattle
                && custom.Sample(4, 15).PlaySound);
            var trigger = stock with { TriggerKeys = "b, s" };
            int[] shared = [11, 11, 14], distinct = [11, 13, 14];
            Check(trigger.FindRequester(distinct, (slot, key) => slot == 1 && key == "s", true, false, 0) == 1);
            Check(trigger.FindRequester(shared, (slot, key) => slot == 1 && key == "s", true, false, 0) is null);
            Check(trigger.FindRequester(distinct, (slot, key) => slot == 0 && key == "b" || slot == 2 && key == "s",
                true, false, 0) is null);
            Check(trigger.FindRequester(distinct, (slot, key) => slot == 2 && key == "s", true, true, 0) is null);
            Check(trigger.FindRequester(distinct, (slot, key) => slot == 2 && key == "s", true, true, 1) == 2);
            Check(trigger.FindRequester(distinct, (slot, key) => slot == 2 && key == "s", false, false, 1) is null);
            Console.WriteLine("PASS Challenger defaults, controller arbitration and independent pause, cue and handoff boundaries");
        }
        finally { root.Delete(recursive: true); }
    }

    private static void Check(bool value)
    {
        if (!value) throw new Exception("Challenger motif policy or clock differs from the reference.");
    }
}
