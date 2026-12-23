using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FallDefenseChecks
{
    internal static void Run(string game, string fighter)
    {
        const string fixture = "chars/hit-confirm/fall-defense.def";
        const string stage = "stages/fall-defense.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fixture)!);
        File.WriteAllText(Path.Combine(game, fixture), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("cns = body.cns", "cns = fall-body.cns")
            .Replace("st4 = round.cns", "st4 = fall-defense.cns"));
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -14
            p2startx = 14
            """);
        string body = File.ReadAllText(Path.Combine(folder, "body.cns"));
        foreach (var (data, assertion, life) in new[]
        {
            ("", "", 70),
            ("fall.defence_up = 100", "", 85),
            ("fall.defence_up = 100", "nofalldefenceup", 40),
        })
        {
            File.WriteAllText(Path.Combine(folder, "fall-body.cns"), body.Replace("[Data]", $"[Data]\n{data}"));
            File.WriteAllText(Path.Combine(folder, "fall-defense.cns"), """
                [Statedef -3]
                [State -3, enter the follow-up attack]
                type = ChangeState
                trigger1 = PlayerNo = 1 && StateNo = 0 && RoundState = 2
                value = 1800

                [State -3, enter the knockdown reaction]
                type = ChangeState
                trigger1 = PlayerNo = 2 && StateNo = 0 && RoundState = 2
                value = 5070

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 200
                [State 1800, hit after the knockdown reaction begins]
                type = HitDef
                trigger1 = Time = 2
                attr = S, NA
                hitflag = MAF
                damage = 90, 0
                pausetime = 0, 0

                [Statedef 5070]
                type = S
                movetype = H
                physics = N
                anim = 0
                ctrl = 0
                """ + (assertion.Length == 0 ? "" : $"\n[State 5070, suppress fall defense]\ntype = AssertSpecial\ntrigger1 = 1\nflag = {assertion}\n"));
            var match = MatchDefinition.Load(game, fixture, fixture, stage, "reference/fight.def",
                "reference/config.ini").Start(783);
            for (int i = 0; i < 3; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var frame = match.Step(new(3, InputBits.None, InputBits.None));
            if (frame.Player2.Life != life)
                throw new Exception($"Expected {life} life after hitting a fallen fighter, got {frame.Player2.Life}.");
        }
        Console.WriteLine("PASS knockdown defense reduces follow-up damage using the authored factor and can be suppressed");
        CheckRepeatedFall(game, fixture, stage, folder);
    }

    private static void CheckRepeatedFall(string game, string fighter, string stage, string folder)
    {
        const string script = """
            [Statedef -3]
            [State -3, start the follow-up]
            type = ChangeState
            trigger1 = PlayerNo = 1 && StateNo = 0 && RoundState = 2
            value = 1800

            [State -3, start the first fall]
            type = ChangeState
            trigger1 = PlayerNo = 2 && StateNo = 0 && RoundState = 2
            value = 5070

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 200
            [State 1800, strike after the second fall]
            type = HitDef
            trigger1 = Time = 2
            attr = S, NA
            hitflag = MAFD
            damage = 10, 0
            pausetime = 0, 0

            [Statedef 5070]
            type = L
            movetype = H
            physics = N
            anim = 0
            ctrl = 0
            [State 5070, set the remaining time]
            type = GetHitVarSet
            trigger1 = Time = 0
            down.recovertime = 15
            down.recover = 0
            $priorFilter
            [State 5070, fall again]
            type = ChangeState
            trigger1 = Time = 1
            value = 5100

            [Statedef 5100]
            type = L
            movetype = H
            physics = N
            anim = 0
            ctrl = 0
            """;
        foreach (var (filter, duration, expectedHit) in new[]
        {
            ("", 0, false),
            ("value = A, SA", 1, false),
            ("value = A, SA", 30, true),
            ("slot = 0\nplayerno = 1\nplayerid = ID", 30, false),
        })
        {
            string priorFilter = duration == 0 ? "" : $"""
                [State 5070, author a preceding filter]
                type = HitBy
                trigger1 = Time = 0
                {filter}
                time = {duration}
                """;
            File.WriteAllText(Path.Combine(folder, "fall-defense.cns"), script.Replace("$priorFilter", priorFilter));
            var match = MatchDefinition.Load(game, fighter, fighter, stage, "reference/fight.def",
                "reference/config.ini").Start(783);
            var first = match.Step(new(0, InputBits.None, InputBits.None)).Player2;
            var repeated = match.Step(new(1, InputBits.None, InputBits.None)).Player2;
            if (first is not { State: 5070, Recovery: { DownTime: 15, FallCount: 1 } } ||
                repeated is not { State: 5100, Recovery: { DownTime: 7, FallCount: 2 } })
                throw new Exception($"The first fall must leave 15 ticks, then the second must halve it to 7. " +
                    $"Got {first.State}/{first.Recovery.DownTime}/{first.Recovery.FallCount} and " +
                    $"{repeated.State}/{repeated.Recovery.DownTime}/{repeated.Recovery.FallCount}.");
            var strike = match.Step(new(2, InputBits.None, InputBits.None));
            bool hit = strike.Contacts.Any(contact => contact.Attacker == 1 && contact.Target == 2);
            if (hit != expectedHit)
                throw new Exception($"Repeated fall with preceding HitBy duration {duration}: " +
                    $"expected follow-up contact {expectedHit}, got {hit}.");
        }
        Console.WriteLine("PASS repeated ground falls halve the recovery time and preserve active HitBy restrictions");
    }
}
