using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SharedRedBoundsChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/shared-red-bounds.def";
        const string config = "reference/shared-red-bounds.ini";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = shared-red-bounds.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/shared-red-bounds.zss"), """
            [Statedef -4]
            if !IsHelper && PlayerNo = 1 && RoundState = 2 {
                if InputTime(w) = 1 {
                    ModifyPlayer { lifemax: 900; }
                    ModifyPlayer { redirectid: (Player(3), ID); lifemax: 600; }
                    LifeSet { redirectid: (Player(3), ID); value: 420; }
                    RedLifeSet { redirectid: (Player(3), ID); value: 510; }
                    LifeSet { value: 740; }
                    RedLifeSet { value: 810; }
                }
                if InputTime(w) = 2 {
                    RedLifeSet { redirectid: (Player(3), ID); value: 700; }
                    Var(40) := (Player(3), RedLife);
                    RedLifeSet { redirectid: (Player(3), ID); value: 780; }
                    Var(41) := (Player(3), RedLife);
                    RedLifeAdd { redirectid: (Player(3), ID); value: 10; absolute: 1; }
                    Var(42) := (Player(3), RedLife);
                    Var(43) := RedLife;
                    LifeSet { redirectid: (Player(3), ID); value: 430; }
                    RedLifeSet { redirectid: (Player(3), ID); value: 410; }
                    Var(44) := (Player(3), RedLife);
                    RedLifeSet { redirectid: (Player(3), ID); value: 610; }
                    Var(45) := (Player(3), RedLife);
                    RedLifeSet { redirectid: (Player(3), ID); value: 460; }
                    DisplayToClipboard {
                        text: "%d:%d:%d:%d:%d:%d";
                        params: Var(40), Var(41), Var(42), Var(43), Var(44), Var(45);
                    }
                }
            }
            """);
        foreach (bool share in new[] { true, false })
        {
            File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
                .Replace("[Options]", $"[Options]\nTeam.LifeShare = {(share ? 1 : 0)}"));
            var match = (setup with
            {
                Player1 = actor, Config = config, RedLife = true,
                Player1SimulPartners = [new(setup.Player1, 1)]
            }).Load(game).Start(783);
            var before = match.Step(new(match.NextFrame, InputBits.W, InputBits.None));
            if (before.Partners is not [{ Slot: 3, MaximumLife: 600 } third] ||
                third.Life != (share ? 740 : 420) || third.Hit.RedLife != (share ? 810 : 510))
                throw new InvalidOperationException($"Missing unequal-cap Simul setup, share={share}.");

            var snapshot = match.CaptureSnapshot();
            foreach (var run in new[] { match, snapshot.Restore() })
            {
                var frame = run.Step(new(run.NextFrame, InputBits.W, InputBits.None));
                string expected = share ? "740:600:740:740:430:600" : "600:600:600:810:430:600";
                if (frame.Player1.DebugClipboard is not [var line] || line != expected ||
                    frame.Player1.Life != (share ? 430 : 740) || frame.Player1.Hit.RedLife != (share ? 460 : 810) ||
                    frame.Partners is not [{ Slot: 3, Life: 430, Hit.RedLife: 460 }])
                    throw new InvalidOperationException($"Shared red-life bounds, share={share}: expected {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            }
            var idle = snapshot.Restore();
            var unchanged = idle.Step(new(idle.NextFrame, InputBits.None, InputBits.None));
            if (unchanged.Partners is not [var untouched] || untouched.Life != third.Life ||
                untouched.Hit.RedLife != third.Hit.RedLife || unchanged.Player1.Hit.RedLife != 810)
                throw new InvalidOperationException("Red-life edits leaked into an idle snapshot branch.");
        }
        Console.WriteLine("PASS shared red life respects lower-first bounds across unequal Simul caps and restore");
    }
}
