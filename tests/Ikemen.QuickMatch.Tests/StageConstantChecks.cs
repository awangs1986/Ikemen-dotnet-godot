using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageConstantChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/stage-const.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-const.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-const.zss"), """
            [StateDef -4]
            map(SlowDownTime) := StageConst(SlowDown);
            DisplayToClipboard {
                text: "%.2f %.2f %.3f %.2f %.2f";
                params: StageConst(SLOWDOWN), Map(SlowDownTime), StageConst(SlowDown) / 2, StageConst(Signed.Value), StageConst(Missing);
            }
            """);

        // The released interactive stage has no Constants section. Both siblings were sampled with the same Go match setup.
        Check("missing", "", "0.00 0.00 0.000 0.00 0.00");
        Check("authored", """
            [Constants]
            SlowDown = 7.25
            slowdown = 12345
            Signed.Value = -2.75
            """, "7.25 7.25 3.625 -2.75 0.00");
        Check("localized", """
            [Constants]
            SlowDown = 3.5
            Signed.Value = 18
            [en.Constants]
            slowdown = 1.25
            """, "1.25 1.25 0.625 0.00 0.00");
        Console.WriteLine("PASS StageConst reads the active stage's case-insensitive float constants and returns float zero for a missing key");

        void Check(string name, string constants, string expected)
        {
            string stage = $"stages/stage-const-{name}.def";
            File.WriteAllText(Path.Combine(game, stage), $"[Info]\nname = {name}\nattachedchar = {probe}\n\n" + constants);
            var definition = (original with { Stage = stage }).Load(game);
            if (definition.StageAttachments is not [{ Slot: 9, CompileDiagnostic: null }])
                throw new Exception($"The StageConst probe did not compile: {definition.StageAttachments.Single().CompileDiagnostic?.Message}.");
            var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
            var opening = match.Advance(new(0, InputBits.None, InputBits.None));
            var replayed = match.Fork().Advance(new(1, InputBits.None, InputBits.None));
            foreach (var frame in new[] { opening, replayed })
            {
                if (frame.Combat?.FindPlayer(9)?.DebugClipboard is not [var observed] || observed != expected)
                    throw new Exception($"Unexpected {name} StageConst values: {frame.Combat?.FindPlayer(9)?.DebugClipboard?.FirstOrDefault()}.");
            }
        }
    }
}
