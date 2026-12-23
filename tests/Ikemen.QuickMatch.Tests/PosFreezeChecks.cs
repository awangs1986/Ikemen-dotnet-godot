using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class PosFreezeChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/posfreeze.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = posfreeze.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);

        foreach (var (name, directive, expected) in new[]
        {
            ("omitted", "", -1),
            ("default self", "type = PosFreeze", 0),
            ("opponent", "type = PosFreeze\nredirectid = EnemyNear, ID\nvalue = TeamSide = 1", 1),
            ("false", "type = PosFreeze\nredirectid = EnemyNear, ID\nvalue = TeamSide = 2", -1),
            ("invalid", "type = PosFreeze\nredirectid = 98761\nvalue = (Var(23) := 1)", -1),
        })
        {
            File.WriteAllText(Path.Combine(folder, "posfreeze.cns"), """
                [Statedef -3]
                [State -3, set motion]
                type = StateTypeSet
                trigger1 = RoundState = 2 && GameTime = 10
                physics = N
                [State -3, leave vertical clearance]
                type = PosSet
                trigger1 = RoundState = 2 && GameTime = 10
                y = -30
                [State -3, set initial velocity]
                type = VelSet
                trigger1 = RoundState = 2 && GameTime = 10
                x = 3
                y = -2
                """ + (directive.Length == 0 ? "" : "\n[State -3, hold position]\n" + directive +
                    "\ntrigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 11\n") + "\n" + """
                [State -3, invalid redirect must not write the variable]
                type = DisplayToClipboard
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 11
                text = "%d"
                params = Var(23)
                """);

            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 6; i++) Step(match, i);
            var before = Step(match, 6);
            var held = Step(match, 7);
            var restored = match.CaptureSnapshot().Restore();
            var after = Step(match, 8);
            var replay = Step(restored, 8);
            if (held.Player1.DebugClipboard is not ["0"])
                throw new InvalidOperationException($"PosFreeze {name} evaluated an invalid target's expression.");
            Check(before.Player1.Position, held.Player1.Position, after.Player1.Position, replay.Player1.Position, 3, 0);
            Check(before.Player2.Position, held.Player2.Position, after.Player2.Position, replay.Player2.Position, -3, 1);

            void Check(CombatVector a, CombatVector b, CombatVector c, CombatVector replayPosition, int dx, int slot)
            {
                var advanced = new CombatVector(dx, -2, 0);
                if (b != (slot == expected ? a : Add(a, advanced)) ||
                    c != Add(b, advanced) || c != replayPosition)
                    throw new InvalidOperationException($"PosFreeze {name}, slot {slot}: {a} -> {b} -> {c}, restored {replayPosition}.");
            }
        }
        Console.WriteLine("PASS PosFreeze halts only the intended player and resumes motion after a snapshot");
    }

    private static CombatFrame Step(FightingMatch match, int tick) =>
        match.Step(new(tick, InputBits.None, InputBits.None));

    private static CombatVector Add(CombatVector a, CombatVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
}
