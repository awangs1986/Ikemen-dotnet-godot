using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Replay;

// Runs on production match, command, snapshot and public replay paths; no Godot/device initialization.
internal static class CommandIngressChecks
{
    private const int Seed = 314159;
    private const string Probe = "chars/hit-confirm/ingress.def";

    internal static void Run(string game, string fighter)
    {
        var setup = new MatchSetup(fighter, fighter, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini");
        var folder = Path.GetDirectoryName(Path.Combine(game, Probe))!;
        File.WriteAllText(Path.Combine(game, Probe), SingleCommandFixture.DetachUnusedMoves(game, fighter, "ingress")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = ingress.zss")
            .Replace("cmd = fighter.cmd", "cmd = ingress.cmd"));
        File.WriteAllText(Path.Combine(folder, "ingress.cmd"), """
            [Command]
            name = "single"
            command = a
            buffer.time = 1
            [Command]
            name = "finish"
            command = ~3x, a
            time = 8
            buffer.time = 3
            [Command]
            name = "alternate"
            command = ~3x, b
            time = 8
            buffer.time = 3
            """);
        var duel = setup with { Player1 = Probe, Player2 = Probe };
        MatchDefinition Build(bool scripted)
        {
            File.WriteAllText(Path.Combine(folder, "ingress.zss"), $$"""
                [Statedef -4]
                AssertSpecial { flag: noaicheat; }
                {{(scripted ? "if InputTime(m) = 1 { AssertInput { flag: a; } }" : "")}}
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d %d %d %d %d %d %d %d";
                    params: InputTime(U), InputTime(D), InputTime(L), InputTime(R),
                        InputTime(a), InputTime(b), InputTime(c), InputTime(x), InputTime(y), InputTime(z),
                        InputTime(s), InputTime(d), InputTime(w), InputTime(m);
                }
                """);
            return duel.Load(game);
        }
        var plain = Build(false);
        var script = Build(true);
        CheckSources(plain, script);
        CheckCpu(plain);
        CombatSnapshotChecks.CheckIndependentCommandBuffers(game);
        ShiftInputChecks.Run(game, setup);
        AiAssertionChecks.Run(game, setup);
        LegacyCommandBufferChecks.Run(game, fighter);
    }

    private sealed record Observation(long Frame, int Rng, string P1, string P2, string Names1, string Names2);

    private static Observation Read(string route, CombatFrame frame)
    {
        static string Commands(FighterFrame actor)
        {
            var start = actor.ScriptStart!;
            return string.Join(',', start.Commands) + "/" + string.Join(',', start.CompletedCommands);
        }
        var sample = new Observation(frame.Frame, frame.RngState, frame.Player1.DebugClipboard!.Single(),
            frame.Player2.DebugClipboard!.Single(), Commands(frame.Player1), Commands(frame.Player2));
        Console.WriteLine(JsonSerializer.Serialize(new { route, sample, frame.Input.Player1, frame.Input.Player2 }));
        return sample;
    }

    // Independently reconstruct signed durations from the raw, non-opposing pad samples.
    private sealed class History
    {
        // duel.zip reference/fight.def: start.waittime=1, ctrl.time=2, plus the startup tick.
        private readonly int[] values = Enumerable.Repeat(-(1 + 2 + 1), 14).ToArray();
        internal void Compare(string name, long tick, InputBits buttons, string observed)
        {
            for (int k = 0; k < values.Length; k++)
                values[k] = ((int)buttons & (1 << k)) == 0 ? Math.Min(0, values[k]) - 1 : Math.Max(0, values[k]) + 1;
            string expected = string.Join(" ", values);
            if (expected != observed)
                throw new InvalidOperationException($"{name} #{tick}: expected {expected}, observed {observed}");
        }
    }

    private static void CheckSources(MatchDefinition plain, MatchDefinition scripted)
    {
        var inputs = Enumerable.Range(0, 24).Select(tick => new TwoPlayerInputFrame(tick,
            tick switch
            {
                1 or 2 => InputBits.Right, 3 => InputBits.M, 4 => InputBits.A,
                7 or 8 or 9 => InputBits.X, 11 => InputBits.A, 19 => InputBits.W, _ => default
            }, tick switch
            {
                1 or 2 => InputBits.Left, 6 => InputBits.M, 7 => InputBits.A,
                10 or 11 or 12 => InputBits.X, 14 => InputBits.A, 23 => InputBits.D, _ => default
            })).ToArray();
        using var stream = new MemoryStream();
        var writer = new PublicReplayWriter(stream, new PublicReplayHeader(contentFingerprint: "ingress"));
        var controllers = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
        writer.WriteSync(new(Seed, 0));
        foreach (var row in inputs)
        {
            controllers[0] = new(row.Player1, default);
            controllers[1] = new(row.Player2, default);
            writer.WriteFrame(controllers);
        }
        writer.WriteSync(new(Seed + 1, 0));
        writer.WriteFrame(new ReplayControllerInput[controllers.Length]);
        stream.Position = 0;
        var reader = new PublicReplayReader(stream);
        var sync = reader.ReadSync();
        Require(sync == new ReplaySync(Seed, 0), "First seed");
        var human = plain.Start(Seed);
        var script = scripted.Start(Seed);
        var replay = plain.Start(sync.Seed);
        var p1 = new History();
        var p2 = new History();
        FightingMatchSnapshot? checkpoint = null;
        var expected = new List<Observation>();
        foreach (var row in inputs)
        {
            if (row.Tick == 11) checkpoint = human.CaptureSnapshot();
            var direct = human.Step(row);
            var observed = Read("player", direct);
            expected.Add(observed);
            p1.Compare("P1", row.Tick, row.Player1, observed.P1);
            p2.Compare("P2", row.Tick, row.Player2, observed.P2);
            var masked = row.Tick switch
            {
                4 => row with { Player1 = InputBits.None },
                7 => row with { Player2 = InputBits.None },
                _ => row
            };
            var assertion = script.Step(masked);
            Require(assertion.Input == masked && Read("assert-input", assertion) == observed, $"Assertion #{row.Tick}");
            Require(reader.ReadFrame(controllers) == ReplayFrameReadResult.Frame, $"Replay #{row.Tick}");
            var fromReplay = new TwoPlayerInputFrame(row.Tick, controllers[0].Buttons, controllers[1].Buttons);
            Require(fromReplay == row && Read("replay", replay.Step(fromReplay)) == observed, $"Replay command #{row.Tick}");
            Require(direct.Player1.ScriptStart!.CompletedCommands.Contains("single") == (row.Tick is 4 or 11)
                && direct.Player2.ScriptStart!.CompletedCommands.Contains("single") == (row.Tick is 7 or 14)
                && direct.Player1.ScriptStart.CompletedCommands.Contains("finish") == (row.Tick == 11)
                && direct.Player2.ScriptStart.CompletedCommands.Contains("finish") == (row.Tick == 14),
                $"Duplicate or absent completion #{row.Tick}");
        }
        Require(reader.ReadFrame(controllers) == ReplayFrameReadResult.SyncMarker && controllers.All(c => c == default),
            "Previous P2 D survived the replay sync");
        Require(reader.ReadSync() == new ReplaySync(Seed + 1, 0)
            && reader.ReadFrame(controllers) == ReplayFrameReadResult.Frame && controllers.All(c => c == default),
            "Next match inherited prior buttons");
        Array.Fill(controllers, new(InputBits.W, default));
        Require(reader.ReadFrame(controllers) == ReplayFrameReadResult.EndOfFile && controllers.All(c => c == default),
            "Replay EOF leaked a previous input");
        foreach (bool changed in new[] { false, true, false })
        {
            var branch = checkpoint!.Restore();
            foreach (var row in inputs.Skip(11))
            {
                var current = branch.Step(changed && row.Tick == 11 ? row with { Player1 = InputBits.B } : row);
                var sample = Read(changed ? "restore-b" : "restore-a", current);
                var old = expected[(int)row.Tick];
                Require(changed ? sample.P2 == old.P2 && sample.Names2 == old.Names2 &&
                    !current.Player1.ScriptStart!.Commands.Contains("finish") &&
                    current.Player1.ScriptStart.Commands.Contains("alternate") == (row.Tick is >= 11 and <= 13)
                    : sample == old, $"Restore #{row.Tick}, changed={changed}");
            }
        }
        Console.WriteLine("PASS player/script/replay 24 ticks per lane, 3x13 restore tails, sync/EOF, changed final key");
    }

    private static void CheckCpu(MatchDefinition plain)
    {
        var first = plain.Start(Seed, 8, 0);
        var second = plain.Start(Seed, 8, 0);
        var counters = new History();
        var p2 = new History();
        int directions = 0, buttons = 0;
        for (int tick = 0; tick < 300; tick++)
        {
            var input = new TwoPlayerInputFrame(tick, InputBits.M, tick == 2 ? InputBits.W : default);
            var frame = first.Step(input);
            var other = second.Step(input with { Player1 = default });
            var sample = Read("cpu", frame);
            Require(frame.Input == other.Input && Read("cpu-no-pad", other) == sample, $"P1 pad affected CPU #{tick}");
            counters.Compare("CPU", tick, frame.Input.Player1, sample.P1);
            p2.Compare("P2", tick, input.Player2, sample.P2);
            if (((int)frame.Input.Player1 & 15) != 0) directions++;
            if (((int)frame.Input.Player1 & ~15) != 0) buttons++;
        }
        Require(directions > 0 && buttons > 0, "No independent AI samples");
        Console.WriteLine($"PASS AI 300 paired ticks: directions={directions}, buttons={buttons}");
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
