using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class StateTransitionFacingChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/state-transition-facing.def";
        var folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        var definition = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = state-transition-facing.zss");
        foreach (var (version, flag, expectedFacing) in new[]
        {
            ("", "", 1),
            ("ikemenversion = 1.0\n", "", -1),
            ("", "AssertSpecial { flag: NoAutoTurn; }", -1),
            ("", "AssertSpecial { flag: NoFaceP2; }", -1)
        })
        {
            File.WriteAllText(Path.Combine(game, actor), definition.Replace("[Info]\n", "[Info]\n" + version));
            File.WriteAllText(Path.Combine(folder, "state-transition-facing.zss"), $$"""
                [Statedef -4]
                if GameTime = 6 { ChangeState { value: 4879; } }
                if GameTime = 8 {
                    Turn {}
                    {{flag}}
                    ChangeState {
                        value: IfElse((Var(10) := Facing) != 0, 4881, 0);
                        ctrl: (Var(11) := Facing) > 0;
                        anim: IfElse((Var(12) := Facing) > 0, 20, 0);
                    }
                }
                [Statedef 4879; type: S; movetype: I; physics: N; ctrl: 1;]
                [Statedef 4881; type: S; movetype: I; physics: N;]
                if Time = 0 {
                    DisplayToClipboard { text: "%d %d %d %d"; params: Var(10), Var(11), Var(12), Facing; }
                }
                """);
            var match = (setup with { Player1 = actor }).Load(game).StartLive(783);
            while (match.IntroPending) match.StepIntro();
            FighterFrame? entered = null;
            for (int pass = 0; pass < 30 && entered is null; pass++)
            {
                var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                if (frame.ScriptGameTime == 8) entered = frame.Player1;
            }
            if (entered is not { State: 4881, Action: 0, Control: false } ||
                entered.Facing != expectedFacing || entered.DebugClipboard?.SingleOrDefault() != $"-1 -1 -1 {expectedFacing}")
                throw new InvalidOperationException($"ChangeState {version.Trim()} {flag} evaluated transition fields after turning F={entered?.Facing}, action={entered?.Action}, ctrl={entered?.Control}.");
        }
        Console.WriteLine("PASS ChangeState evaluates value, ctrl and anim before legacy auto-turn");
    }
}
