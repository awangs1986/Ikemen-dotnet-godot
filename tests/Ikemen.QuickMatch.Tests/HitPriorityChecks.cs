using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitPriorityChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/priority.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = priority.cns")
            .Replace("anim = robot.air", "anim = priority.air"));
        File.WriteAllText(Path.Combine(folder, "priority.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,120,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1

            [Begin Action 1801]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,20,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        foreach (var (name, seed, priority, protect, once, shortSide, attacks, rng, life1, life2) in new[]
        {
            ("ordinary trade", 783, "3, Hit", "0,0", 1, 0, "2,1", 783, 105, 113),
            ("protected P1 wins", 783, "3, Hit", "3,0", 1, 0, "1", 13159881, 130, 113),
            ("protected P2 wins", 100000, "3, Hit", "3,0", 1, 0, "2", 1680700000, 105, 130),
            ("not single hit", 783, "3, Hit", "3,0", 0, 0, "2", 783, 105, 130),
            ("unequal priorities", 783, "ifelse(TeamSide = 1,4,3), Hit", "3,0", 1, 0, "1", 783, 130, 113),
            ("dodge", 783, "3, Dodge", "3,0", 1, 0, "", 783, 130, 130),
            ("P2 whiffs after P1 counter is considered", 783, "3, Hit", "3,0", 1, 2, "1", 13159881, 130, 113),
            ("P1 whiffs before P2 gains protection", 783, "3, Hit", "3,0", 1, 1, "2", 783, 105, 130),
            ("P2 whiffs without counter protection", 783, "3, Hit", "0,0", 1, 2, "1", 783, 130, 113),
        })
        {
            File.WriteAllText(Path.Combine(folder, "priority.cns"), $"""
                [Statedef -3]
                [State -3, start both attacks]
                type = ChangeState
                trigger1 = StateNo = 0 && RoundState = 2 && GameTime = 10
                value = 1800
                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 1800
                ctrl = 0
                [State 1800, shorten only the selected attack]
                type = ChangeAnim
                trigger1 = Time = 0 && TeamSide = {shortSide}
                value = 1801
                [State 1800, simultaneous attack]
                type = HitDef
                trigger1 = Time = 1
                attr = S, NA
                hitflag = MAF
                priority = {priority}
                damage = ifelse(TeamSide = 1,17,25),0
                hitonce = {once}
                unhittabletime = {protect}
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(seed);
            for (int i = 0; i < 7; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            void Check(FightingMatch replay)
            {
                var clash = replay.Step(new(7, InputBits.None, InputBits.None));
                var next = replay.Step(new(8, InputBits.None, InputBits.None));
                string order = string.Join(",", clash.Contacts.Select(x => x.Attacker));
                if (order != attacks || clash.RngState != rng || next.RngState != rng ||
                    next.Player1.Life != life1 || next.Player2.Life != life2 || next.Contacts.Count != 0)
                    throw new InvalidOperationException($"Priority {name}: attacks '{order}', RNG {clash.RngState}/{next.RngState}, lives {next.Player1.Life},{next.Player2.Life}.");
            }
        }
        Console.WriteLine("PASS equal-priority protected clashes draw once, stop the second hit and replay identically");
        CheckThrowUnhittableTime(game, fighter);
    }

    private static void CheckThrowUnhittableTime(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/throw-unhittable.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = throw-unhittable.cns")
            .Replace("anim = robot.air", "anim = throw-unhittable.air"));
        File.WriteAllText(Path.Combine(folder, "throw-unhittable.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1850]
            Clsn1Default: 1
            Clsn1[0] = -20,-40,160,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1

            [Begin Action 1851]
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1

            [Begin Action 1852]
            Clsn1Default: 1
            Clsn1[0] = -200,-60,200,0
            0,0,0,0,-1
            """);

        int FirstCounterHitTick(string unhittableLine)
        {
            File.WriteAllText(Path.Combine(folder, "throw-unhittable.cns"), $"""
                [Statedef -3]
                [State -3, P1 throw]
                type = ChangeState
                trigger1 = !IsHelper && TeamSide = 1 && StateNo = 0 && RoundState = 2 && GameTime = 10
                value = 1850
                [State -3, P2 helper]
                type = Helper
                trigger1 = !IsHelper && TeamSide = 2 && NumHelper(1852) = 0 && RoundState = 2 && GameTime >= 12
                id = 1852
                stateno = 1852
                pos = 0,0
                [Statedef 1850]
                type = S
                movetype = A
                physics = N
                anim = 1850
                ctrl = 0
                [State 1850, throw]
                type = HitDef
                trigger1 = Time = 0
                attr = S, NT
                hitflag = M
                priority = 7, Hit
                damage = 1,0
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                {unhittableLine}
                [Statedef 1852]
                type = S
                movetype = A
                physics = N
                anim = 1852
                ctrl = 0
                [State 1852, poke]
                type = HitDef
                trigger1 = 1
                attr = S, NA
                hitflag = MAF
                damage = 1,0
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            int throwTick = -1;
            for (int tick = 0; tick < 60; tick++)
            {
                var frame = match.Step(new(tick, InputBits.None, InputBits.None));
                if (throwTick < 0 && frame.Contacts.Any(c => c.Attacker == 1 && c.Target == 2))
                    throwTick = tick;
                else if (throwTick >= 0 && frame.Contacts.Any(c => c.Target == 1 && c.Attacker != 1))
                    return tick - throwTick;
            }
            throw new InvalidOperationException($"FC-02 setup failed (unhittable='{unhittableLine}'): throwTick={throwTick}.");
        }

        int oneArg = FirstCounterHitTick("unhittabletime = 20");
        int twoArg = FirstCounterHitTick("unhittabletime = 20, 1");
        int zeroArg = FirstCounterHitTick("");
        if (oneArg != 20 || twoArg != 20 || zeroArg < 1 || zeroArg > 5)
            throw new InvalidOperationException($"FC-02 throw unhittabletime delta ticks: 1-arg={oneArg}, 2-arg={twoArg}, 0-arg={zeroArg}.");
        Console.WriteLine($"PASS FC-02 throw 1-arg unhittabletime keeps attacker protected (1-arg={oneArg}, 2-arg={twoArg}, 0-arg={zeroArg})");
    }
}
