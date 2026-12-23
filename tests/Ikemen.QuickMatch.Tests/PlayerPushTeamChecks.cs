using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class PlayerPushTeamChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/push-team.def";
        const string attached = "stages/push-guest.def";
        string script = Path.Combine(game, "chars/hit-confirm/push-team.zss");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = push-team.zss"));
        File.WriteAllText(Path.Combine(game, attached), File.ReadAllText(Path.Combine(game, original.Stage))
            .Replace("[Info]", $"[Info]\nattachedchar = {original.Player2}"));
        var duel = original with { Player1 = probe };
        var simul = duel with { Player1SimulPartners = [new(original.Player1, 1)] };
        var guest = duel with { Stage = attached };

        // Two 24-wide bodies separated by 16 have 8 units of overlap. The second
        // placement repeats the contact, but deliberately does not reissue PlayerPush.
        Check(duel, 2, "", 24);
        Check(duel, 2, "PlayerPush { affectteam: Friendly; }", 16);
        Check(duel, 2, "PlayerPush { affectteam: B; } PlayerPush { redirectid: (Player(2), ID); affectteam: f; }", 16);
        Check(duel, 2, "PlayerPush { redirectid: 99999; affectteam: F; priority: (Var(55) := 1); }", 24);
        Check(simul, 3, "", 16);
        Check(simul, 3, "PlayerPush { affectteam: f; }", 24);
        Check(simul, 3, "PlayerPush { redirectid: (Player(3), ID); affectteam: Both; priority: 2; }", 24, pinRight: true);
        Check(simul, 3, "PlayerPush { value: 0; affectteam: B; }", 16);
        Check(guest, 9, "", 24);
        Check(guest, 9, "PlayerPush { redirectid: (Player(9), ID); affectteam: F; }", 16);
        // A temporarily neutral root and an attached neutral compare as partners.
        Check(guest, 9, "ModifyPlayer { teamside: 0; }", 16, neutral: true);
        Check(guest, 9, "ModifyPlayer { teamside: 0; } PlayerPush { affectteam: b; }", 24, neutral: true);

        void Check(MatchSetup setup, int other, string filter, int gap, bool pinRight = false, bool neutral = false)
        {
            File.WriteAllText(script, $$"""
                [StateDef -4]
                if RoundState = 2 && InputTime(m) = 1 {
                    Var(53) := 2;
                    {{filter}}
                }
                if Var(53) > 0 {
                    PosSet { x: -8; y: 0; }
                    PosSet { redirectid: (Player({{other}}), ID); x: 8; y: 0; }
                    Var(53) := Var(53) - 1;
                    DisplayToClipboard { text: "%d:%d:%d"; params: TeamSide, (Player({{other}}), TeamSide), Var(55); }
                }
                """);
            var match = setup.Load(game).Start(783);
            Step(match);
            var current = Step(match, InputBits.M);
            string marker = $"{(neutral ? 0 : 1)}:{(other == 9 ? 0 : other == 3 ? 1 : 2)}:0";
            if (current.Player1.DebugClipboard is not [var row] || row != marker ||
                pinRight && current.FindPlayer(other)?.Position.X != 8)
                throw new InvalidOperationException($"P{other} {filter}: expected {marker}, pinned={pinRight}, " +
                    $"got {string.Join(',', current.Player1.DebugClipboard ?? [])}, X={current.FindPlayer(other)?.Position.X}.");
            ExpectGap(current, other, gap, filter);
            if (neutral) return; // A neutral-only side can trigger the independent round-end check.
            var fork = match.CaptureSnapshot().Restore();
            foreach (var branch in new[] { match, fork })
                ExpectGap(Step(branch), other, other == 3 ? 16 : 24, $"reset after {filter}");
        }

        // Create a real hit. Only the attacker writes F, before contact, never during
        // the stop. A restored checkpoint must retain that veto until actionPrepare clears it.
        File.WriteAllText(script, """
            [StateDef -4]
            if StateNo = 200 && !MoveHit && !HitPauseTime {
                PosSet { x: -8; y: 0; }
                PosSet { redirectid: (Player(2), ID); x: 8; y: 0; }
                PlayerPush { affectteam: F; }
            }
            """);
        CheckStop(duel, 16);
        const string overrideProbe = "chars/hit-confirm/push-team-override.def";
        File.WriteAllText(Path.Combine(game, overrideProbe), File.ReadAllText(Path.Combine(game, probe))
            .Replace("st5 = push-team.zss", "st5 = push-team.zss\nst6 = push-team-override.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/push-team-override.cns"), """
            [Statedef -3]
            [State -3, explicitly restore enemy pushing in hitpause]
            type = PlayerPush
            trigger1 = HitPauseTime > 0
            ignorehitpause = 1
            affectteam = Enemy
            """);
        CheckStop(duel with { Player1 = overrideProbe }, 24);

        void CheckStop(MatchSetup setup, int pausedGap)
        {
            var fight = setup.Load(game).Start(783);
            Step(fight);
            var hit = Step(fight, InputBits.A);
            for (int i = 0; i < 8 && hit.Contacts.Count == 0; i++) hit = Step(fight);
            if (hit.Contacts is not [{ Attacker: 1, Target: 2, Guarded: false }] || hit.Player1.HitPauseTime <= 0)
                throw new InvalidOperationException("PlayerPush needs the actual unguarded hit and attacker hitpause.");
            ExpectGap(hit, 2, 16, "contact");
            var stopped = fight.CaptureSnapshot();
            foreach (var branch in new[] { fight, stopped.Restore() })
            {
                var tick = hit;
                for (int i = 0; i < 8 && tick.Player1.HitPauseTime > 0; i++)
                {
                    tick = Step(branch);
                    ExpectGap(tick, 2, pausedGap, "hitpause");
                }
                if (tick.Player1.HitPauseTime != 0) throw new InvalidOperationException("Hitpause did not expire.");
                ExpectGap(Step(branch), 2, 24, "first unpaused preparation");
            }
        }

        Reject("affectteam: Q;", "affectteam");
        Reject("redirectid: ID;", "value");
        Console.WriteLine("PASS PlayerPush uses current team filters, redirected priority, neutral slots, frame reset and hitpause snapshots");

        void Reject(string fields, string expectedField)
        {
            File.WriteAllText(script, $"[StateDef -4]\nPlayerPush {{ {fields} }}\n");
            try
            {
                duel.Load(game).Start(783);
                throw new InvalidOperationException($"PlayerPush accepted {fields}.");
            }
            catch (StateCompileException error) when (error.Diagnostic.Field == expectedField) { }
        }
    }

    private static CombatFrame Step(FightingMatch match, InputBits key = default) =>
        match.Step(new(match.NextFrame, key, default));

    private static void ExpectGap(CombatFrame frame, int slot, int expected, string context)
    {
        var target = frame.FindPlayer(slot) ?? throw new InvalidOperationException($"Missing P{slot}.");
        float actual = target.Position.X - frame.Player1.Position.X;
        if (actual != expected)
            throw new InvalidOperationException($"P1/P{slot} {context}: expected gap {expected}, got {actual} " +
                $"at GT={frame.ScriptGameTime}, hitpause={frame.Player1.HitPauseTime}.");
    }
}
