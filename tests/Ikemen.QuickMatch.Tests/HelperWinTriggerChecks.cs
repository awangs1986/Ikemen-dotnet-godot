using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperWinTriggerChecks
{
    internal static void Run(string game, string defender)
    {
        const string dir = "chars/hit-confirm/";
        const string actor = dir + "win-helper.def";
        const string stage = "stages/win-helper.def";
        const string config = "reference/win-helper.ini";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, defender))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = win-helper.cns")
            .Replace("anim = robot.air", "anim = win-helper.air"));
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p2startx = 52", "p2startx = 42\np4startx = 108"));
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            .Replace("[Options]", "[Options]\nSimul.LoseOnKO = 0"));
        File.WriteAllText(Path.Combine(game, dir + "win-helper.air"),
            File.ReadAllText(Path.Combine(game, dir + "robot.air")) + """


            [Begin Action 4310]
            Clsn1Default: 1
            Clsn1[0] = -8,-22,8,0
            0,0,0,0,-1
            """);

        Check("NA", null, "0:0:0:1");
        Check("SA", null, "0:1:0:1");
        Check("HA", null, "0:0:1:1");
        Check("HA", "SA", "0:0:1:1");
        Check("SA", "HA", "0:0:1:1");
        Console.WriteLine("PASS unshared helper targets decide WinSpecial/WinHyper on KO, including simultaneous hits and rollback");

        void Check(string first, string? second, string expected)
        {
            File.WriteAllText(Path.Combine(game, dir + "win-helper.cns"), """
                [Statedef -4]
                [State -4, first finisher]
                type = Helper
                trigger1 = !IsHelper && RoundState = 2 && NumHelper(4311) = 0
                id = 4311
                stateno = 4311
                inheritjuggle = 0

                [State -4, simultaneous finisher on the second defender]
                type = Helper
                trigger1 = !IsHelper && RoundState = 2 && PlayerNoExist(4) && NumHelper(4312) = 0
                id = 4312
                stateno = 4312
                inheritjuggle = 0

                [State -4, result on the untouched root]
                type = DisplayToClipboard
                trigger1 = !IsHelper && WinKO
                text = "%d:%d:%d:%d"
                params = NumTarget, WinSpecial, WinHyper, WinKO

                """ + Attack(4311, 2, first) + Attack(4312, 4, second ?? "NA"));

            var match = new MatchSetup(actor, defender, stage, "reference/fight.def", config)
            {
                MatchWins = 1,
                Player2SimulPartners = second is null ? null : [new(defender, 2, 0)],
            }.Load(game).Start(783);
            int count = second is null ? 1 : 2;
            var hit = match.Step(new(match.NextFrame, default, default));
            if (hit.Contacts.Count != count || hit.Contacts.Any(c => c.Guarded || c.Attacker != 1) ||
                !hit.Contacts.Select(c => c.Target).Order().SequenceEqual(count == 1 ? new[] { 2 } : new[] { 2, 4 }) ||
                hit.Player1.TargetIds is not null || hit.Helpers is not { } helpers || helpers.Count != count ||
                helpers.Any(h => h.Fighter.TargetIds is not [_]) ||
                helpers.Select(h => h.Fighter.TargetIds![0]).Distinct().Count() != count)
                throw new Exception($"Expected {count} independent helper contacts for {first}/{second}, got {hit.Contacts.Count}.");

            var pending = match.CaptureSnapshot();
            foreach (var run in new[] { match, pending.Restore() })
            {
                CombatFrame frame = hit;
                for (int i = 0; i < 24 && !run.Complete && frame.Player1.DebugClipboard is null; i++)
                    frame = run.Step(new(run.NextFrame, default, default));
                if (frame.Round is not { Finish: RoundFinish.Knockout, Winner: 0 } ||
                    frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                    throw new Exception($"{first}/{second}: expected KO {expected}, got {frame.Round.Finish} " +
                        $"{frame.Player1.DebugClipboard?.FirstOrDefault()} at tick {frame.Tick}.");
            }
        }
    }

    private static string Attack(int state, int slot, string attribute) => $"""
        [Statedef {state}]
        type = S
        movetype = A
        physics = N
        anim = 4310

        [State {state}, no push]
        type = PlayerPush
        trigger1 = 1
        value = 0

        [State {state}, strike a distinct defender]
        type = PosSet
        trigger1 = Time = 0
        x = (Player({slot}), Pos X)
        y = 0

        [State {state}, lethal contact]
        type = HitDef
        trigger1 = Time = 0
        attr = S, {attribute}
        hitflag = MAF
        damage = 5000,0
        pausetime = 0,0
        hitonce = 1
        ground.type = High
        ground.hittime = 24
        ground.velocity = 0,0
        sparkno = -1
        hitsound = -1

        """;
}
