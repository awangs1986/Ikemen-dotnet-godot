using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class MathTriggerChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/math-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = math-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/math-probe.zss"), """
            [StateDef -4]
            LifeSet { value: 70; }
            DisplayToClipboard {
                text: "%d %d %d %d %d %d %d %d %d %d %T %T %T";
                params: Abs(E - 2.7182818) < 0.000001, Abs(Exp(1) - E) < 0.000001,
                    Abs(Ln(E) - 1) < 0.000001, Log(2, 8) = 3,
                    Abs(ACos(0) - Pi / 2) < 0.000001, Abs(ASin(1) - Pi / 2) < 0.000001,
                    Abs(ATan(1) - Pi / 4) < 0.000001, Abs(Tan(Pi / 4) - 1) < 0.000001,
                    Abs(Rad(180) - Pi) < 0.000001, Abs(Deg(Pi) - 180) < 0.0001,
                    E, Clamp(2, 0, 3), Lerp(0, 4, 0.5);
            }
            AppendToClipboard {
                text: "\n%.0f %.0f %.0f %.0f %.0f %.0f %d %.0f %d";
                params: Clamp(1, 5, 0), Clamp(6, 5, 0), Lerp(4, 8, -2), Lerp(4, 8, 2),
                    (P2, Exp(Life - 70)), (P2, Deg(Rad(Life))), Ln((P2, Life)) > Ln(Life),
                    Log((Var(0) := 2), (Var(0) := Var(0) + 6)), Var(0);
            }
            AppendToClipboard {
                text: " | %v %v %v %v %v %v %v %v %v %v";
                params: Ln(0), Log(-1, 12), ACos(2), ASin(-2), ATan(1 / 0),
                    Clamp(0, 1 / 0, 2), Lerp(0, 1, 1 / 0), Exp(1 / 0), Log(1, 2), Exp(1000);
            }
            """);

        var match = new RollbackMatch((original with { Player1 = probe }).Load(game).StartRollback(783, 0, 0), 60);
        var frame = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
        if (frame?.Player1.DebugClipboard is not [
            "1 1 1 1 1 1 1 1 1 1 float32 float32 float32",
            "5 0 4 8 1 70 1 3 8 | (Undefined) (Undefined) (Undefined) (Undefined) (Undefined) (Undefined) (Undefined) (Undefined) +Inf +Inf"])
            throw new Exception($"Math trigger results differ: {string.Join(" | ", frame?.Player1.DebugClipboard ?? [])}.");
        Console.WriteLine("PASS stock math triggers preserve numeric types, domains, argument order and redirection");
    }
}
