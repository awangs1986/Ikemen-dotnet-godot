using System.Text.Json;
using System.Text.Json.Nodes;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;

internal static class CollisionPhaseChecks
{
    internal sealed class Difference(string message) : Exception(message) { }

    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/phase.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = phase.zss"));
        var scenario = Path.Combine(game, "phase.json");
        File.WriteAllText(scenario, """
            {"schema":1,"id":"phase","entry":"game","limits":{"ui":0,"battle":2},
             "input":[],"stop":{"domain":"battle","tick":1}}
            """);
        Check(push: false);
        Check(push: true);
        CheckSplitAction(game, original with { Player1 = probe }, scenario);

        void Check(bool push)
        {
            // Use the same 24-wide bodies as PlayerPushTeamChecks. Both slots start 16 units apart.
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/phase.zss"), $$"""
                [StateDef -4]
                if RoundState = 2 && InputTime(m) = 1 {
                    {{(push ? "" : "PlayerPush { value: 0; }")}}
                    PosSet { x: -8; y: 0; }
                    PosSet { redirectid: (Player(2), ID); x: 8; y: 0; }
                }
                """);
            var definition = (original with { Player1 = probe }).Load(game);
            var samples = new List<CombatCollisionObservation>();
            byte[] Capture(bool observe)
            {
                var match = definition.Start(783);
                var output = Path.Combine(game, $"phase-{push}-{observe}.json");
                var run = BehaviorAcceptanceRun.Open(scenario, output);
                run.ObserveBattle(match.Step(new(0, default, default)), winnerTeam: null);
                TwoPlayerInputFrame input = new(1, InputBits.M, default);
                var frame = observe
                    ? match.StepWithCollisionObservation(input, null, MatchRoundClockOrder.Direct, samples.Add)
                    : match.Step(input);
                run.ObserveBattle(frame, winnerTeam: null);
                if (!run.Passed) throw new Exception("Collision trace did not reach its stop tick.");
                return File.ReadAllBytes(output);
            }

            var trace = Capture(true);
            if (!trace.SequenceEqual(Capture(false))) throw new Exception("Observation changed the main trace.");
            using var document = JsonDocument.Parse(trace);
            var before = samples.Single(s => s.Boundary == CombatCollisionBoundary.BeforePush);
            var after = samples.Single(s => s.Boundary == CombatCollisionBoundary.HitCheck);
            if (before.LogicalFrame != 1 || after.LogicalFrame != 1 || samples.IndexOf(before) >= samples.IndexOf(after) ||
                Gap(before) != 16 || Gap(after) != (push ? 24 : 16))
                throw new Exception($"Invalid push fixture: push={push}, gaps={Gap(before)} -> {Gap(after)}.");
            var rows = document.RootElement.GetProperty("observations");
            Verify(rows, "hit-check", after);
            Verify(rows, "collision", before);
            if (push)
            {
                // Change exactly one boundary in the trace. The same comparator must locate it.
                var changed = JsonNode.Parse(rows.GetRawText())!.AsArray();
                var collision = changed.Single(r => r!["tick"]!.GetValue<int>() == 1 &&
                    r["phase"]!.GetValue<string>() == "collision")!;
                var box = collision["values"]!["players"]![0]!["world_hurt"]![0]!;
                box["left"] = box["left"]!.GetValue<float>() + 1;
                try
                {
                    Verify(JsonSerializer.SerializeToElement(changed), "collision", before);
                    throw new Exception("Missed one-unit change to P1's hurt box.");
                }
                catch (Difference error) when (error.Message.StartsWith("tick=1 collision/P1/world_hurt[0] ", StringComparison.Ordinal))
                {
                    Console.WriteLine($"PASS negative control: {error.Message}");
                }
            }
            Console.WriteLine($"PASS push={push} gap={Gap(before)} -> {Gap(after)}, both stages and observer parity");

            static float Gap(CombatCollisionObservation sample) =>
                sample.Actors.Single(a => a.Slot == 2).Hurt!.Value.Transform.X -
                sample.Actors.Single(a => a.Slot == 1).Hurt!.Value.Transform.X;

            static void Verify(JsonElement rows, string phase, CombatCollisionObservation sample)
            {
                var players = rows.EnumerateArray()
                    .Single(row => row.GetProperty("tick").GetInt32() == 1 && row.GetProperty("phase").GetString() == phase)
                    .GetProperty("values").GetProperty("players");
                foreach (var actor in sample.Actors)
                {
                    var player = players[actor.Slot - 1];
                    if (actor.Hurt is not { BoxCount: > 0 } hurt) throw new Exception("Fixture needs a hurt box.");
                    Compare("world_hurt", hurt);
                    Compare("world_attack", actor.Attack!.Value);

                    void Compare(string name, CombatCollisionGeometry geometry)
                    {
                        var boxes = player.GetProperty(name);
                        if (boxes.GetArrayLength() != geometry.BoxCount) throw new Exception($"{phase}/{name} count");
                        for (int i = 0; i < geometry.BoxCount; i++)
                        {
                            var expected = geometry.Transform.ToWorld(geometry.Boxes[i]);
                            var box = boxes[i];
                            var actual = new AirBox(box.GetProperty("left").GetSingle(), box.GetProperty("top").GetSingle(),
                                box.GetProperty("right").GetSingle(), box.GetProperty("bottom").GetSingle());
                            if (actual != expected)
                                throw new Difference($"tick=1 {phase}/P{actor.Slot}/{name}[{i}] expected {expected}, got {actual}");
                        }
                    }
                }
            }
        }
    }

    private static void CheckSplitAction(string game, MatchSetup setup, string scenario)
    {
        var arcade = setup with { ModeContext = new MatchModeContext(1, 2) { Name = "arcade" } };
        var match = arcade.Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        var phases = new List<CombatCollisionBoundary>();
        void Observe(CombatCollisionObservation sample) => phases.Add(sample.Boundary);

        var action = match.BeginArcadeAction(new(1, InputBits.M, default), Observe);
        var branch = match.CaptureSnapshot().Restore();
        var draw = match.AdvancePendingArcadeAction(.25f, false, Observe);
        match.AdvancePendingArcadeAction(.5f, false, Observe);
        if (match.NextFrame != 1 || phases is not [CombatCollisionBoundary.ActorsUpdated, CombatCollisionBoundary.ActionEnd])
            throw new Exception("A draw pass advanced the pending collision.");

        // Probe the serializer independently. A draw sample must never expose
        // collision rows from the preceding completed tick, even if fed to it directly.
        var drawPath = Path.Combine(game, "draw-only.json");
        var probe = BehaviorAcceptanceRun.Open(scenario, drawPath);
        probe.ObserveBattle(action, winnerTeam: null);
        probe.ObserveBattle(draw, winnerTeam: null);
        using var draws = JsonDocument.Parse(File.ReadAllBytes(drawPath));
        if (draws.RootElement.GetProperty("observations").EnumerateArray()
            .Any(row => row.GetProperty("phase").GetString() is "collision" or "hit-check"))
            throw new Exception("A draw sample repeated the preceding collision.");

        byte[] Commit(FightingMatch current, string path)
        {
            phases.Clear();
            var frame = current.AdvancePendingArcadeAction(1, true, Observe);
            if (current.NextFrame != 2 || phases is not [CombatCollisionBoundary.BeforePush, CombatCollisionBoundary.HitCheck,
                CombatCollisionBoundary.ContactsResolved, CombatCollisionBoundary.FrameCaptured])
                throw new Exception("Expected one collision and one commit after the actor pass.");
            var run = BehaviorAcceptanceRun.Open(scenario, path);
            run.ObserveBattle(first, winnerTeam: null);
            run.ObserveBattle(frame, winnerTeam: null);
            return File.ReadAllBytes(path);
        }
        if (!Commit(match, Path.Combine(game, "draw.json")).SequenceEqual(Commit(branch, Path.Combine(game, "restored.json"))))
            throw new Exception("Repeated draws changed the trace from a pending snapshot.");
        Console.WriteLine("PASS split action, repeated draws and pending snapshot");
    }
}
