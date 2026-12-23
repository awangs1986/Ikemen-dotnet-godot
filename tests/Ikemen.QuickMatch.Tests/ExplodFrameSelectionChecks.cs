using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodFrameSelectionChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/explod-frame.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("anim = robot.air", "anim = explod-frame.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-frame.zss"));
        File.WriteAllText(Path.Combine(folder, "explod-frame.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """

            [Begin Action 8853]
            0,0,10,0,3
            0,0,20,0,4
            0,0,30,0,5
            """);
        File.WriteAllText(Path.Combine(folder, "explod-frame.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 76; anim: 8853; animelem: 2; animelemtime: 1; animfreeze: 1;
                    postype: none; vel: 2,0; bindtime: 0; removetime: -1; }
                Explod { id: 76; anim: 8853; animelem: 99; animelemtime: 1; animfreeze: 1; removetime: -1; }
                Explod { id: 77; anim: 8853; animelem: 2; animelemtime: 4; animfreeze: 1; removetime: 2; }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 76; index: 1; animfreeze: 0;
                    animelemtime: ExplodVar(76, 1, animelem) - 1; animelem: 3; }
            }
            if InputTime(m) = 4 {
                ModifyExplod { id: 76; index: 1; animfreeze: 1; }
            }
            if InputTime(m) = 5 {
                Var(30) := 0;
                ModifyExplod { id: 76; animelem: (Var(30) := Var(30) + 1); }
                ModifyExplod { id: 999; animelemtime: (Var(30) := 99); }
            }
            if NumExplod(76) > 0 {
                DisplayToClipboard { text: "%d:%d:%d:%d";
                    params: ExplodVar(76, 0, animelem), ExplodVar(76, 1, animelem),
                        ExplodVar(76, 1, animelemtime), Var(30); }
            }
            """);

        var match = (setup with { Player1 = probe }).Load(game).Start(783);
        var first = Step(match);
        Check(first, 0, 1, 1, "2:1:1:0");
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            var second = Step(run);
            Check(second, 1, 1, 1, "2:1:1:0");
            if (second.Explods.First(e => e.Id == 76).Position.X != first.Explods.First(e => e.Id == 76).Position.X + 2)
                throw new Exception("Freezing an Explod AIR frame incorrectly stopped its velocity.");
            Check(Step(run), 2, 3, 2, "2:3:2:0");
            // The script sees the advanced time before this tick's frozen update restores the requested pose.
            Check(Step(run), 3, 3, 2, "2:3:3:0");
            Check(Step(run), 4, 1, 0, "1:1:0:1");
        }
        Console.WriteLine("PASS Explod element/time selection, freeze, movement, lifetime, indexed modification and snapshot");

        static CombatFrame Step(FightingMatch match) => match.Step(new(match.NextFrame, InputBits.M, default));

        static void Check(CombatFrame frame, int age, int element, int time, string row)
        {
            var effects = frame.Explods.Where(e => e.Id == 76).ToArray();
            var timed = frame.Explods.SingleOrDefault(e => e.Id == 77);
            if (effects.Length != 2 || effects[0].Age != age || effects[1].Age != age ||
                effects[0].Presented.ElementIndex != (age == 4 ? 0 : 1) ||
                effects[0].Presented.ElementTime != (age == 4 ? 0 : 1) ||
                effects[1].Presented.ElementIndex != element - 1 || effects[1].Presented.ElementTime != time ||
                effects[1].Presented.Element?.OffsetX != 10 * element ||
                (age < 2 ? timed?.Presented is not { ElementIndex: 1, ElementTime: 0 } : timed is not null) ||
                frame.Player1.DebugClipboard is not [var actual] || actual != row)
                throw new Exception($"Wrong Explod frame at age {age}: {string.Join(", ", frame.Player1.DebugClipboard ?? [])}; " +
                    string.Join(", ", frame.Explods.Select(e => $"{e.Id}@{e.Age}={e.Presented.ElementIndex + 1}:{e.Presented.ElementTime}")));
        }
    }
}
