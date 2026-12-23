using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;
using Ikemen.Godot;

public partial class NetplayButtonAssistReplayCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string content = OS.GetCmdlineUserArgs()[0];
            await Check(content);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task Check(string content)
    {
        var args = OS.GetCmdlineUserArgs();
        string output = args[1];
        Directory.CreateDirectory(output);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", startup => startup);
        string ini = Path.Combine(output, "net.ini");
        File.WriteAllText(ini, File.ReadAllText(Path.Combine(content, "save/config.ini")) +
            "\n[Input]\nButtonAssist = 1\n[Netplay]\nRollbackNetcode = 0\n");
        string liveTrace = Path.Combine(output, "live.json"), replayTrace = Path.Combine(output, "replay.json");
        DesktopStartupPlan Plan(string trace) => modes.Open(content,
            ["-config", ini, "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                "-s", "stages/robot-duel.def", "-rounds", "1", "-draws", "0", "-time", "1",
                "-ikemen-trace", trace], persist: false);
        var plan = Plan(liveTrace);
        var context = new MatchModeContext(1, 1) { Name = "netplayversus" };
        var devices = DefaultInputBindings.CreateSource();
        if (!plan.Configuration.ButtonAssist) throw new Exception("The replay fixture must enable button assist.");
        using var action = new StringName(GodotInputSource.ActionName(1, InputBits.A));
        using var direction = new StringName(GodotInputSource.ActionName(1, InputBits.Right));
        int port;
        using (var reserve = new TcpListener(IPAddress.Loopback, 0))
        {
            reserve.Start();
            port = ((IPEndPoint)reserve.LocalEndpoint).Port;
        }
        string hostRoot = Path.Combine(output, "host");
        var liveFrames = new List<TwoPlayerInputFrame>();
        ReplaySync timing;
        using (var host = new DesktopNetplaySession(plan with { ContentRoot = hostRoot }, devices, port, null, 0))
        using (var guest = new DesktopNetplaySession(plan with { ContentRoot = Path.Combine(output, "guest") },
            devices, port, "127.0.0.1", 0, recordPublicReplay: false))
        {
            await Until(() => host.CompleteConnection() & guest.CompleteConnection());
            if (host.UsesRollback || guest.UsesRollback) throw new Exception("Expected a real TCP delay connection.");
            timing = host.Timing;
            var selection = QuickVersusMatch.Load(plan, plan.CommandLine, default, context);
            using var battle = new VersusBattle(this, plan, selection, devices, displayHud: false, diagnosticOptions: true,
                battleSeed: timing.Seed, preMatchTime: timing.PreMatchTime, networkInput: ReadConfirmed);
            Input.ActionPress(action);
            Input.ActionPress(direction);
            try
            {
                await Until(() =>
                {
                    _ = guest.ReadBattleInput(-1, true);
                    return battle.Advance(60, out _);
                });
            }
            finally
            {
                Input.ActionRelease(action);
                Input.ActionRelease(direction);
            }
            TwoPlayerInputFrame? ReadConfirmed(long tick, bool active)
            {
                var input = host.ReadBattleInput(tick, active);
                if (input is { } sample) liveFrames.Add(sample);
                return input;
            }
        }
        if (liveFrames.Count < 60 || liveFrames[0].Player1 != InputBits.Right ||
            liveFrames[1].Player1 != (InputBits.Right | InputBits.A))
            throw new Exception("Expected a deferred physical press and a full live match in the recorded input.");

        var recorded = new List<TwoPlayerInputFrame>();
        string file = Directory.EnumerateFiles(Path.Combine(hostRoot, "save", "replays"), "*.replay").Single();
        using (var stream = File.OpenRead(file))
        {
            var reader = new PublicReplayReader(stream);
            if (reader.ReadSync() != timing) throw new Exception("The recording lost its negotiated seed or clock.");
            var slots = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
            ReplayFrameReadResult result;
            while ((result = reader.ReadFrame(slots)) == ReplayFrameReadResult.Frame)
            {
                if (recorded.Count == liveFrames.Count || slots.Skip(2).Any(slot => slot != default))
                    throw new Exception("Unexpected frame or controller outside the real TCP match.");
                var expected = liveFrames[recorded.Count];
                var decoded = DesktopNetplaySession.ToCombatInput(new(recorded.Count, 1, slots[0], 2, slots[1]), expected.Tick);
                if (decoded != expected) throw new Exception($"Saved inputs differ on confirmed sample {recorded.Count}.");
                recorded.Add(decoded);
            }
            if (result != ReplayFrameReadResult.EndOfFile || recorded.Count != liveFrames.Count)
                throw new Exception("Recording did not retain exactly the live confirmed frames.");
        }
        int next = 0;
        var playbackPlan = Plan(replayTrace);
        var playback = QuickVersusMatch.Load(playbackPlan, playbackPlan.CommandLine, default, context);
        using (var battle = new VersusBattle(this, playbackPlan, playback, devices, displayHud: false, diagnosticOptions: true,
            battleSeed: timing.Seed, preMatchTime: timing.PreMatchTime, replayInput: ReadRecorded))
        {
            for (int i = 0; i <= recorded.Count && !battle.Advance(60, out _); i++) { }
            if (!battle.IsComplete || battle.EndedAtReplayEof || next != recorded.Count)
                throw new Exception("Playback did not finish the same match with its recorded inputs.");
        }
        if (!File.ReadAllBytes(liveTrace).SequenceEqual(File.ReadAllBytes(replayTrace)))
            throw new Exception("Live and replay combat traces differ.");
        GD.Print($"PASS recorded TCP button assist: {recorded.Count} confirmed frames and identical full native battle replay");

        TwoPlayerInputFrame? ReadRecorded(long tick)
        {
            if (next == recorded.Count) return null;
            if (recorded[next].Tick != tick) throw new Exception($"The replay requested the wrong tick {tick}.");
            return recorded[next++];
        }
    }

    private async Task Until(Func<bool> ready)
    {
        var limit = Stopwatch.StartNew();
        while (!ready())
        {
            if (limit.ElapsedMilliseconds > 15000) throw new TimeoutException("The TCP replay fixture did not finish.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
