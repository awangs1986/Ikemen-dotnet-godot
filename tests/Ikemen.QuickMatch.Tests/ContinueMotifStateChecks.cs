using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ContinueMotifStateChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string dir = "chars/hit-confirm";
        const string probe = dir + "/continue-state.def";
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        if (!definition.Contains("st4 = round.cns", StringComparison.Ordinal))
            throw new InvalidOperationException("The Continue fixture needs the base state list.");
        File.WriteAllText(Path.Combine(game, probe),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = continue-state.cns"));
        File.WriteAllText(Path.Combine(game, dir, "continue-state.cns"), """
            [Statedef -4]
            [State -4, read live motif state]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d/%d/%d/%d/%d/%d"
            params = MotifState(ContinueScreen), MotifState(ContinueYes), MotifState(ContinueNo), MotifState(VictoryScreen), MotifState(WinScreen), MotifState(Demo)
            """);
        var match = (setup with { Player1 = probe, RoundTimeTicks = 1, MatchWins = 1, MaxDraws = 0 })
            .Load(game).Start(1729);
        Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), "0/0/0/0/0/0");
        match.SetDemoScriptState(active: true);
        Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), "0/0/0/0/0/1");
        var duringDemo = match.CaptureSnapshot();
        match.SetDemoScriptState(active: false);
        Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), "0/0/0/0/0/0");
        var demoBranch = duringDemo.Restore();
        Check(demoBranch.Step(new(demoBranch.NextFrame, InputBits.None, InputBits.None)), "0/0/0/0/0/1");
        for (int i = 0; i < 1200 && !match.Complete; i++)
            match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        if (!match.Complete) throw new InvalidOperationException("The Continue fixture did not settle.");

        Check(match.StepPostMatch(characterSounds: false), "0/0/0/0/0/0");
        match.SetVictoryScriptState(active: true);
        Check(match.StepPostMatch(characterSounds: false), "0/0/0/1/0/0");
        var showingVictory = match.CaptureSnapshot();

        match.SetVictoryScriptState(active: false);
        Check(match.StepPostMatch(characterSounds: false), "0/0/0/0/0/0");
        Check(showingVictory.Restore().StepPostMatch(characterSounds: false), "0/0/0/1/0/0");
        match.SetResultsScriptState(active: true);
        Check(match.StepPostMatch(characterSounds: false), "0/0/0/0/1/0");
        var showingResults = match.CaptureSnapshot();
        match.SetResultsScriptState(active: false);
        Check(match.StepPostMatch(characterSounds: false), "0/0/0/0/0/0");
        Check(showingResults.Restore().StepPostMatch(characterSounds: false), "0/0/0/0/1/0");

        match.SetContinueScriptState(active: true);
        Check(match.StepPostMatch(characterSounds: false), "1/0/0/0/0/0");
        var choosing = match.CaptureSnapshot();
        match.SetContinueScriptState(active: true, confirmed: true);
        Check(match.StepPostMatch(characterSounds: false), "1/1/0/0/0/0");
        var declined = choosing.Restore();
        Check(declined.StepPostMatch(characterSounds: false), "1/0/0/0/0/0");
        declined.SetContinueScriptState(active: true, confirmed: false);
        Check(declined.StepPostMatch(characterSounds: false), "1/0/1/0/0/0");
        declined.SetContinueScriptState(active: false, confirmed: false);
        Check(declined.StepPostMatch(characterSounds: false), "0/0/0/0/0/0");
        Check(match.StepPostMatch(characterSounds: false), "1/1/0/0/0/0");
        Console.WriteLine("PASS Demo, Victory, Results and Continue MotifState track real session phases and snapshot branches independently");
    }

    private static void Check(CombatFrame frame, string expected)
    {
        if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
            throw new InvalidOperationException($"Expected Continue MotifState {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
    }
}
