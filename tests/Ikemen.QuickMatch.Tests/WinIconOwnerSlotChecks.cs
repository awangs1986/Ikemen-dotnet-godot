using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class WinIconOwnerSlotChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string config = "reference/win-icon-owner-slot.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
            .Replace("[Options]", "[Options]\nSimul.LoseOnKO = 1\nTeam.LifeShare = 0\nTeam.SingleVsTeamLife = 100"));
        string original = File.ReadAllText(Path.Combine(game, setup.Player1));
        foreach (var (name, owner, temporarySide, expected) in new[]
        {
            ("opponent", 2, 2, RoundWinMethod.Normal),
            ("opponent-flipped", 2, 1, RoundWinMethod.Normal),
            ("teammate", 3, 1, RoundWinMethod.Teammate),
            ("teammate-flipped", 3, 2, RoundWinMethod.Teammate),
            ("self", 1, 1, RoundWinMethod.Suicide)
        })
        {
            int home = owner == 2 ? 2 : 1;
            string request = $$"""
                [Statedef -4]
                if !IsHelper && PlayerNo = 1 && RoundState = 2 && InputTime(w) = 1 {
                    LifeSet { redirectid: (Player(2), ID); value: 60; }
                    SelfState { value: 9483; readplayerid: (Player({{owner}}), ID); ctrl: 0; }
                }
                """;
            string fatal = $$"""
                [Statedef 9483; type: S; movetype: I; physics: N; ctrl: 0;]
                if PlayerNo = 1 && Time = 1 && RoundState = 2 {
                    ModifyPlayer { redirectid: (Player({{owner}}), ID); teamside: {{temporarySide}}; }
                    DisplayToClipboard {
                        text: "%d:%d:%d:%d:%d:%d";
                        params: StateNo, (MoveType = I), PlayerNo, TeamSide, (Player({{owner}}), PlayerNo), (Player({{owner}}), TeamSide);
                    }
                    LifeSet { value: 0; }
                    ModifyPlayer { redirectid: (Player({{owner}}), ID); teamside: {{home}}; }
                }
                """;
            string victim = WriteActor("victim", owner == 1 ? request + "\n" + fatal : request);
            string author = owner == 1 ? victim : WriteActor("author", fatal);
            var match = (setup with
            {
                Player1 = victim, Player2 = owner == 2 ? author : setup.Player2, Config = config,
                Player1SimulPartners = owner == 3 ? [new(author, 1)] : null
            }).Load(game).Start(783);

            bool entered = false, awarded = false;
            for (int i = 0; i < 360 && !match.Complete; ++i)
            {
                var frame = match.Step(new(match.NextFrame, i == 0 ? InputBits.W : InputBits.None, InputBits.None));
                if (frame.Player1.DebugClipboard is [var marker] && marker == $"9483:1:1:1:{owner}:{temporarySide}")
                    entered = true;
                if (frame.Round.WinIcons is not { } icons || icons.Player2.Wins.Length == 0) continue;
                if (!entered || frame.Player1.Life != 0 || frame.Player2.Life != 60 ||
                    icons.Player1.Wins.Length != 0 || icons.Player2.Wins.Length != 1 ||
                    icons.Player2.Wins[0] is not { Quality: RoundWinQuality.Normal, Round: 1 } icon || icon.Method != expected)
                    throw new InvalidOperationException($"{name}: entered={entered}, expected {expected}, got {icons.Player2.Wins[0]}.");
                awarded = true;
                break;
            }
            if (!awarded) throw new InvalidOperationException($"{name}: no P2 win icon was awarded.");

            string WriteActor(string role, string script)
            {
                string stem = $"win-icon-{name}-{role}";
                string path = $"chars/hit-confirm/{stem}";
                File.WriteAllText(Path.Combine(game, path + ".def"),
                    original.Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {stem}.zss"));
                File.WriteAllText(Path.Combine(game, path + ".zss"), script);
                return path + ".def";
            }
        }
        Console.WriteLine("PASS non-hit KO icons use the author slot, not transient alliances");
    }
}
