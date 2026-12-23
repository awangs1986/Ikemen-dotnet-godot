using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class SignTriggerChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/sign-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = sign-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/sign-probe.zss"), """
            [StateDef -4]
            Map(SignedValue) := -.25;
            LifeSet { value: 70; }
            DisplayToClipboard {
                text: "%d %d %d %d %d %d %d %d";
                params: Sign(-10), Sign(-0.0), Sign(.25), Sign(Map(SignedValue)), Sign(1 / 0),
                    Sign((Player(8), Life)), (Player(2), Sign(Life - 80)), Sign((Player(2), Life) - 80);
            }
            """);
        var match = new RollbackMatch((original with { Player1 = probe }).Load(game).StartRollback(783, 0, 0), 60);
        var first = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
        var restored = match.Fork().Advance(new(1, InputBits.None, InputBits.None)).Combat;
        // The fixed Go script sees integer signs, including for fractional operands. A missing value remains undefined.
        const string originalValues = "-1 0 1 -1 (Undefined) (Undefined) -1 1";
        if (first?.Player1.DebugClipboard is not [originalValues] || restored?.Player1.DebugClipboard is not [originalValues])
            throw new Exception($"Incorrect Sign result: {first?.Player1.DebugClipboard?.FirstOrDefault()}.");
        Console.WriteLine("PASS Sign returns integer signs, propagates undefined and evaluates its argument in the caller's context");
    }
}
