using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class LegacyCnsParameterChecks
{
    internal static void Run(string game, string fighter)
    {
        const string positive = """
            [Statedef -2]
            [State -2, HitDef leftovers]
            type = HitDef
            trigger1 = 0
            attr = S, NA
            air.pausetime = ThisIsNotARealTrigger
            juggle = ThisIsNotARealTrigger
            [State -2, Projectile leftovers]
            type = Projectile
            trigger1 = 0
            attr = S, NA
            projanim = 0
            air.pausetime = ThisIsNotARealTrigger
            [State -2, VelSet leftover]
            type = VelSet
            trigger1 = RoundState = 2
            x = 1.25
            time = ThisIsNotARealTrigger
            [State -2, Explod leftover]
            type = Explod
            trigger1 = 0
            anim = 0
            life = ThisIsNotARealTrigger
            """;
        string original = File.ReadAllText(Path.Combine(game, fighter));
        var savedError = Console.Error;
        using var warnings = new StringWriter();
        try
        {
            Console.SetError(warnings);
            var match = Load("legacy-controller-fields", "cns", positive).Start(1729);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            if (Math.Abs(frame.Player1.Velocity.X - 1.25f) > 0.0001f)
                throw new InvalidOperationException("Discarding a legacy field also changed genuine VelSet.x.");
        }
        finally
        {
            Console.SetError(savedError);
        }
        foreach (var token in new[] {"hitdef air.pausetime", "hitdef juggle", "projectile air.pausetime", "velset time", "explod life"})
            if (!warnings.ToString().Contains(token, StringComparison.Ordinal))
                throw new InvalidOperationException($"No source warning for {token}.");
        Reject("recognized-bad-expression", "cns", positive.Replace("x = 1.25", "x = ThisIsNotARealTrigger"), "x");
        Reject("unsupported-legacy-field", "cns", positive.Replace("\ntime = ThisIsNotARealTrigger",
            "\nnot_a_go_parameter = 1"), "not_a_go_parameter");
        Reject("strict-zss-field", "zss", "[Statedef -2]\nVelSet { x: 1.25; time: 0; }\n", "time");
        const string numberedTrigger = """
            [Statedef -2]
            [State -2, Ordered trigger groups]
            type = VelSet
            GROUPS
            x = 3
            """;
        string Gates(string order) => numberedTrigger.Replace("GROUPS", order);
        void Observe(string name, string order, float velocity)
        {
            var match = Load(name, "cns", Gates(order)).Start(1729);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            if (Math.Abs(frame.Player1.Velocity.X - velocity) > 0.0001f)
                throw new InvalidOperationException($"Unexpected X velocity in {name}.");
        }
        Observe("bad-trigger-gap", "trigger1 = 1\ntrigger3 = (", 3);
        Observe("bad-trigger-late-fill", "trigger1 = 0\ntrigger3 = (\ntrigger2 = 1", 3);
        Observe("valid-trigger-gap", "trigger1 = 0\ntrigger3 = 1", 0);
        Reject("bad-trigger-filled", "cns", Gates("trigger1 = 1\ntrigger2 = 1\ntrigger3 = ("), "trigger3");
        Reject("empty-trigger-gap", "cns", Gates("trigger1 = 1\ntrigger3 = "), "trigger3");
        Reject("bad-trigger-false-presence", "cns", Gates("trigger1 = 1\ntrigger2 = 0\ntrigger3 = ("), "trigger3");
        Reject("bad-trigger-repeated-after-fill", "cns",
            Gates("trigger1 = 0\ntrigger3 = (\ntrigger2 = 1\ntrigger3 = ("), "trigger3");
        Console.WriteLine("PASS CNS numbered trigger gaps obey source order; empty or reachable malformed fields still reject");
        Console.WriteLine("PASS original legacy CNS leftovers warn without evaluation; recognized values and strict ZSS remain checked");

        MatchDefinition Load(string name, string extension, string test)
        {
            string directory = Path.GetDirectoryName(fighter)!;
            string def = Path.Combine(directory, name + ".def");
            string state = name + "." + extension;
            File.WriteAllText(Path.Combine(game, def), original.Replace("st4 = round.cns", "st4 = round.cns\nst5 = " + state));
            File.WriteAllText(Path.Combine(game, directory, state), test);
            return MatchDefinition.Load(game, def, fighter, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini");
        }

        void Reject(string name, string extension, string test, string field)
        {
            try
            {
                Load(name, extension, test);
                throw new InvalidOperationException($"Invalid field {field} was accepted in {extension}.");
            }
            catch (StateCompileException error) when (error.Diagnostic.Field == field && error.Diagnostic.SourceLine > 0)
            {
            }
        }
    }
}
