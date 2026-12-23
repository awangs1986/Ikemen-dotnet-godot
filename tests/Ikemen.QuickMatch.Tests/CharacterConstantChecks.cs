using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class CharacterConstantChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        CheckDataAndFriction(game, original);
        string folder = Path.Combine(game, "chars/hit-confirm");
        string source = File.ReadAllText(Path.Combine(game, original.Player1));
        string body = File.ReadAllText(Path.Combine(folder, "body.cns"));
        const string first = "chars/hit-confirm/character-const-first.def";
        const string second = "chars/hit-confirm/character-const-second.def";
        File.WriteAllText(Path.Combine(game, first), source.Replace("cns = body.cns", "cns = character-const-first.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = character-const-probe.zss"));
        File.WriteAllText(Path.Combine(game, second), source.Replace("cns = body.cns", "cns = character-const-second.cns")
            .Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(folder, "character-const-first.cns"), body + """

            [Constants]
            velocity.walk.back = -2.25
            OnlyOnFirst = 6.5
            movement.air.gethit.Custom = 1.5
            """);
        File.WriteAllText(Path.Combine(folder, "character-const-second.cns"), body.Replace("life = 130", "life = 220")
            .Replace("air.gethit.trip.groundlevel = 0", "air.gethit.trip.groundlevel = 0\nair.gethit.groundlevel = 62") + """

            [Constants]
            OnlyOnSecond = 3.75
            movement.air.gethit.Custom = -3.75
            """);
        File.WriteAllText(Path.Combine(folder, "character-const-probe.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%.2f %.2f %.2f %.2f %.2f %.2f %.2f %.2f %d %d %.2f %.2f";
                params: Const(VELOCITY.WALK.FWD), Const(velocity.walk.fwd.x), Const(velocity.walk.back),
                    Const(velocity.walk.back.x), Const(onlyonfirst), (Player(2), Const(onlyonfirst)),
                    (Player(2), Const(onlyonsecond)), (Player(2), Const(Movement.Air.GetHit.Custom)),
                    Const(data.life), (Player(2), Const(data.life)),
                    (Player(2), Const(movement.air.gethit.groundlevel)), (Player(2), Const(movement.down.bounce.offset.y));
            }
            """);
        var definition = (original with { Player1 = first, Player2 = second }).Load(game);
        var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        var observed = match.Advance(new(0, InputBits.None, InputBits.None)).Combat?.Player1.DebugClipboard;
        // Go reads missing custom names as float zero. Recovery constants have dedicated opcodes and scale
        // the redirected subject's authored or default values into the original actor's coordinates.
        const string expected = "0.00 2.75 -2.25 -2.00 6.50 0.00 3.75 -3.75 130 220 31.00 20.00";
        if (observed is not [expected])
            throw new Exception($"Unexpected character constants: {observed?.FirstOrDefault()}.");
        Console.WriteLine("PASS Const reads custom values from the active subject and keeps built-in velocity components distinct");
    }

    private static void CheckDataAndFriction(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string first = folder + "/authored-first.def", second = folder + "/authored-second.def";
        string source = File.ReadAllText(Path.Combine(game, original.Player1));
        string body = File.ReadAllText(Path.Combine(game, folder, "body.cns"));
        File.WriteAllText(Path.Combine(game, first), source.Replace("cns = body.cns", "cns = authored-first.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = authored-check.cns"));
        File.WriteAllText(Path.Combine(game, second), source.Replace("cns = body.cns", "cns = authored-second.cns")
            .Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(game, folder, "authored-first.cns"), body + """

            [Constants]
            data.airjuggle = 9000
            data.ko.echo = 7
            """);
        File.WriteAllText(Path.Combine(game, folder, "authored-check.cns"), """
            [Statedef -4]
            [State -4, built-in defaults on owner]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%v:%v:%v:%v:%v:%v:%v:%v:%v"
            params = Const(data.fall.defence_up), Const(data.airjuggle), Const(data.sparkno), Const(data.guard.sparkno), Const(data.ko.echo), Const(data.volume), Const(data.intpersistindex), Const(data.floatpersistindex), Const(data.liedown.time)

            [State -4, redirected values and types]
            type = AppendToClipboard
            trigger1 = 1
            text = "|%v:%.3f:%v:%v:%v:%v:%v:%v:%v:%.2f:%.2f|%T:%T:%T"
            params = (Player(2), Const(data.fall.defence_up)), (Player(2), Const(data.fall.defence_mul)), (Player(2), Const(data.airjuggle)), (Player(2), Const(data.sparkno)), (Player(2), Const(data.guard.sparkno)), (Player(2), Const(data.ko.echo)), (Player(2), Const(data.volume)), (Player(2), Const(data.intpersistindex)), (Player(2), Const(data.floatpersistindex)), (Player(2), Const(movement.stand.friction)), (Player(2), Const(movement.crouch.friction)), Const(data.liedown.time), Const(data.fall.defence_mul), Const(movement.stand.friction)
            """);

        Check("volumescale = 51\nvolume = -3", 130);
        Check("volume = -3\nvolumescale =", 255);
        Check("volume = -3\nvolumescale = 0", 0);
        Console.WriteLine("PASS legacy Const reads authored data, volume precedence, blank persistence and unscaled friction on the redirected fighter");

        void Check(string volume, int gain)
        {
            string values = "[Data]\nfall.defence_up = 25\nairjuggle = 11\nsparkno = 7\nguard.sparkno = 13\nko.echo = -2\n"
                + volume + "\nintpersistindex =\nfloatpersistindex = 22";
            File.WriteAllText(Path.Combine(game, folder, "authored-second.cns"), body.Replace("[Data]", values)
                .Replace("stand.friction = .85", "stand.friction = .61")
                .Replace("crouch.friction = .82", "crouch.friction = .48"));
            var match = (original with { Player1 = first, Player2 = second }).Load(game).Start(1729);
            var actual = match.Step(new(match.NextFrame, InputBits.None, InputBits.None)).Player1.DebugClipboard;
            string expected = $"50:15:2:40:0:256:2147483647:2147483647:12|25:0.800:11:7:13:-2:{gain}:0:22:0.61:0.48|int32:float32:float32";
            if (actual is not [var result] || result != expected)
                throw new Exception($"Expected '{expected}', got '{string.Join(" / ", actual ?? [])}'.");
        }
    }
}
