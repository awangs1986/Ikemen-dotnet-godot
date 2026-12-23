using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class UndefinedNumericChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string probe = folder + "/undefined-num.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = undefined-num.cns"));
        File.WriteAllText(Path.Combine(game, folder, "undefined-num.cns"), """
            [Statedef -4]
            [State -4, infinite float]
            type = VarSet
            trigger1 = 1
            fv = 0
            value = Exp(1000.0)

            [State -4, native type after undefined arithmetic]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%T:%v %T:%v %T:%v %T:%v"
            params = fvar(0)-fvar(0), fvar(0)-fvar(0), (fvar(0)-fvar(0))+1, (fvar(0)-fvar(0))+1, -(fvar(0)-fvar(0)), -(fvar(0)-fvar(0)), (fvar(0)-fvar(0))+1.5, (fvar(0)-fvar(0))+1.5
            """);
        var match = (original with { Player1 = probe }).Load(game).Start(1729);
        var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        const string expected = "main.UndefinedFormatter:(Undefined) int32:1 int32:0 float32:1.5";
        if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
            throw new Exception($"Expected '{expected}', got '{frame.Player1.DebugClipboard?.FirstOrDefault()}'.");
        Console.WriteLine("PASS a float NaN is Undefined before later integer or mixed arithmetic selects its type");
    }
}
