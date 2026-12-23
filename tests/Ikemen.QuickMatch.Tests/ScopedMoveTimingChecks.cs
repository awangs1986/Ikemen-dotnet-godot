using System.Text.Json.Nodes;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ScopedMoveTimingChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string character = "chars/hit-confirm/scoped.def";
        const string close = "stages/scoped-close.def";
        string folder = Path.Combine(game, "chars", "hit-confirm");
        File.WriteAllText(Path.Combine(game, close), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -20").Replace("p2startx = 52", "p2startx = 20"));
        File.WriteAllText(Path.Combine(game, character), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st = moves.cns", "st = scoped.cns"));
        string moves = File.ReadAllText(Path.Combine(folder, "moves.cns"))
            .Replace("pausetime = 3,5", "pausetime = 3 + Random % 1,5")
            .Replace("guard.pausetime = 2,3", "; guard inherits hit pause");
        string script = Path.Combine(folder, "scoped.cns");
        File.WriteAllText(script, moves);
        var near = setup with { Player1 = character, Stage = close };
        var rule = new MoveTimingParameters { Character = character, State = 200, HitPause = new() { AttackerOnHit = 4 } };
        var parameters = new CombatParameters { Moves = new[] { rule } };
        var baseline = near.Load(game);
        var tuned = (near with { CombatParameters = parameters }).Load(game);
        var guardRule = rule with { HitPause = null, GuardHitTime = 11 };
        var guardTuned = (near with { CombatParameters = new() { Moves = new[] { guardRule } } }).Load(game);

        // Author the equivalent change in a separate definition, retaining the random draw.
        File.WriteAllText(script, moves.Replace("pausetime = 3 + Random % 1,5", "pausetime = 4 + Random % 1,5"));
        var authoredHit = near.Load(game);
        File.WriteAllText(script, moves.Replace("guard.hittime = 6", "guard.hittime = 11"));
        var authoredGuard = near.Load(game);
        File.WriteAllText(script, moves);

        string Trace(MatchDefinition definition, InputBits button = InputBits.A, bool guard = false, bool whiff = false)
        {
            var match = definition.StartTraining(783);
            while (match.IntroPending) match.StepIntro();
            if (guard) match.SetTrainingDummy(new(Guard: TrainingDummyGuard.All));
            var frames = new List<CombatFrame>();
            for (int tick = 0; tick < 45; tick++)
                frames.Add(match.Step(new(tick, tick == 6 ? button : InputBits.None, InputBits.None)));
            var contacts = frames.SelectMany(frame => frame.Contacts).ToArray();
            if (whiff ? contacts.Length != 0 : contacts.Length == 0 || contacts.Any(contact => contact.Guarded != guard))
                throw new Exception("Scoped timing fixture did not produce the intended contact outcome.");
            string path = Path.Combine(game, "scoped-trace.json");
            CombatTrace.WriteDetails(path, frames);
            return File.ReadAllText(path);
        }

        string normalHit = Trace(baseline), normalGuard = Trace(baseline, guard: true);
        string tunedHit = Trace(tuned), prolongedGuard = Trace(guardTuned, guard: true);
        if (tunedHit == normalHit || tunedHit != Trace(authoredHit) || Trace(tuned, guard: true) != normalGuard ||
            prolongedGuard == normalGuard || prolongedGuard != Trace(authoredGuard, guard: true) || Trace(guardTuned) != normalHit)
            throw new Exception("Move timing differs from the authored change or escaped the selected hit/guard branch.");
        if (Trace(tuned, InputBits.C) != Trace(baseline, InputBits.C))
            throw new Exception("Changing state 200 also changed the sweep in state 230.");
        var other = near with { Player1 = setup.Player1 };
        var far = near with { Stage = setup.Stage };
        if (Trace(other.Load(game)) != Trace((other with { CombatParameters = parameters }).Load(game)) ||
            Trace(far.Load(game), whiff: true) != Trace((far with { CombatParameters = parameters }).Load(game), whiff: true))
            throw new Exception("The move timing affected a different DEF or a whiff.");

        var list = new List<MoveTimingParameters> { rule, guardRule with { State = 230 } };
        var multiple = new CombatParameters { Moves = list };
        list.Reverse();
        var reordered = new CombatParameters { Moves = list };
        list.Clear();
        if (multiple != reordered || multiple.GetHashCode() != reordered.GetHashCode() || multiple.Moves?.Count != 2)
            throw new Exception("Rules must have order-independent value equality and be immutable after assignment.");
        string path = Path.Combine(game, "scoped-replay.json");
        DiagnosticReplay.Write(path, tuned, 783, new[] { new TwoPlayerInputFrame(0, InputBits.None, InputBits.None) });
        var replay = DiagnosticReplay.Read(path);
        if (replay.Match.CombatParameters != parameters || Trace(replay.LoadDefinition(game, tuned.Setup)) != tunedHit)
            throw new Exception("Replay did not restore the scoped hit timing.");
        var data = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        data["simulationVersion"] = 3;
        File.WriteAllText(path, data.ToJsonString());
        try { DiagnosticReplay.Read(path); throw new Exception("Version 3 silently accepted a scoped override."); }
        catch (InvalidDataException error) when (error.Message.Contains("combat parameters")) { }
        try
        {
            (near with { CombatParameters = new() { Moves = new[] { rule, guardRule } } }).Load(game);
            throw new Exception("Conflicting rules were accepted.");
        }
        catch (ArgumentException error) when (error.Message.Contains("Duplicate move timing")) { }
        Console.WriteLine("PASS scoped hit pause and guard recovery match authored traces and isolate guard, hit, whiff, other state and other DEF; replay retains the rule");
    }
}
