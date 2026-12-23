using System.Text;
using Ikemen.Core.Combat;

internal static class VariableOperandChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        string folder = Path.GetDirectoryName(original.Player1)!;
        string source = File.ReadAllText(Path.Combine(game, original.Player1));
        if (!source.Contains("st4 = round.cns", StringComparison.Ordinal))
            throw new InvalidOperationException("Missing state list anchor for variable expression checks.");

        Check(zss: false, shorthand: false, expected: "1 1 0 1 15 17 12 15 12 1 1 9");
        Check(zss: false, shorthand: true, expected: "1 1 0 1 15 17 12 15 12 1 1 9");
        Check(zss: true,  shorthand: false, expected: "0 0 0 1 5 7 2 5 1 1 1 8");

        void Check(bool zss, bool shorthand, string expected)
        {
            string file = zss ? "eager.zss" : shorthand ? "eager-short.cns" : "eager.cns";
            string player = Path.Combine(folder, file + ".def");
            var body = new StringBuilder("[Statedef -4]\n");

            void Write(string index, string expression, string kind = "VarSet")
            {
                if (zss)
                {
                    body.AppendLine($"{kind} {{ v: {index}; value: {expression}; }}");
                    return;
                }
                body.AppendLine($"[State -4, step]\ntype = {kind}\ntrigger1 = 1");
                body.AppendLine(shorthand
                    ? $"var({index}) = {expression}"
                    : $"v = {index}\nvalue = {expression}");
            }

            Write("40", "0");
            Write("41", "0");
            Write("42", "(Var(40) = 1) && ((Var(40) := Var(40) + 1) > 0)");
            Write("43", "(Var(41) = 0) || ((Var(41) := Var(41) + 1) > 0)");
            // Both dialects select slot 46. Only CNS runs the index RHS before the value.
            Write("44", "0");
            Write("45 + ((Var(44) = 0) || ((Var(44) := Var(44) + 10) > 0))", "Var(44) + 7");
            // Eager boolean operators must not evaluate the unselected Cond arm.
            Write("47", "Cond(Var(43), (Var(44) := Var(44) + 2), (Var(44) := 99))");
            Write("48", "Cond(Var(42), (Var(44) := 99), (Var(44) := Var(44) + 3))");
            // Decimal digits encode operand order and would also expose double evaluation.
            Write("49", "0");
            Write("50", "((Var(49) := Var(49) * 10 + 1) > 0) || ((Var(49) := Var(49) * 10 + 2) > 0)");
            Write("51", "Var(42) || Var(43)");
            Write("52", "8");
            Write("53", "0");
            Write("52", "((Var(43) != 0) || ((Var(53) := 1) > 0)) && (Var(53) = 1)", "VarAdd");

            const string format = "\"%d %d %d %d %d %d %d %d %d %d %d %d\"";
            const string args = "Var(40), Var(41), Var(42), Var(43), Var(44), Var(46), Var(47), " +
                "Var(48), Var(49), Var(50), Var(51), Var(52)";
            body.AppendLine(zss
                ? $"DisplayToClipboard {{ text: {format}; params: {args}; }}"
                : $"[State -4, inspect]\ntype = DisplayToClipboard\ntrigger1 = 1\ntext = {format}\nparams = {args}");
            File.WriteAllText(Path.Combine(game, folder, file), body.ToString());
            File.WriteAllText(Path.Combine(game, player), source.Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {file}"));
            var match = (original with { Player1 = player }).Load(game).Start(1907);
            for (int i = 0; i < 2; i++)
            {
                var sample = match.Step(new(match.NextFrame, default, default)).Player1.DebugClipboard;
                if (sample is not [var row] || row != expected)
                    throw new InvalidOperationException($"{file} frame {i}: expected {expected}; got {string.Join(", ", sample ?? [])}");
            }
            Console.WriteLine($"PASS {file}: variable operands, index-before-value, Cond, boolean order and add");
        }
    }
}
