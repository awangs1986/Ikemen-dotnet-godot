using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Runs a real battle with confirmed input temporarily unavailable at each step.</summary>
public partial class ConfirmedBattleInputCheck : Node
{
    public override void _Ready()
    {
        try
        {
            Run();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private void Run()
    {
        const int hostRate = 120;
        string content = OS.GetCmdlineUserArgs()[0];
        string trace = Path.Combine(content, "confirmed-battle.json");
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", startup => startup);
        var plan = modes.Open(content,
            ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
             "-s", "stages/robot-duel.def", "-rounds", "1", "-draws", "0", "-time", "1", "-ikemen-trace", trace],
            persist: false);
        var selection = QuickVersusMatch.Load(plan, plan.CommandLine, default, new(1, 1) { Name = "netplayversus" });
        var devices = DefaultInputBindings.CreateSource(plan);
        CheckPresentationPhases();
        CheckChallengerLeadIn();
        using (var replay = new VersusBattle(this, plan, selection, devices, displayHud: true, battleSeed: 783,
                   replayInput: _ => null))
        {
            if (!replay.Advance(hostRate, out int presentations) || presentations != 1 || !replay.EndedAtReplayEof)
                throw new Exception("An exhausted replay must still complete with replay EOF.");
        }
        var confirmed = new List<TwoPlayerInputFrame>();
        long? requested = null;
        bool available = false;
        using var battle = new VersusBattle(this, plan, selection, devices,
            displayHud: true, diagnosticOptions: true, battleSeed: 783, synchronizedInput: ReadConfirmed);

        for (int hostTick = 0; hostTick < 600; hostTick++)
        {
            int before = battle.ElapsedMatchTicks;
            int seed = battle.RngState;
            bool settling = battle.IsComplete;
            requested = null;
            ExpectWaiting();
            if (requested is not { } tick) continue;

            for (int wait = 0; wait < 2; wait++)
            {
                requested = null;
                ExpectWaiting();
                if (requested != tick) throw new Exception($"The battle did not wait on the same input tick {tick}.");
            }

            available = true;
            int priorSamples = confirmed.Count;
            bool finished = battle.Advance(hostRate, out int presented, liveSettlement: true);
            available = false;
            if (presented != 1 || confirmed.Count != priorSamples + 1 || confirmed[^1].Tick != tick)
                throw new Exception($"The confirmed sample for tick {tick} did not release exactly one presentation.");
            if (!finished) continue;
            if (!settling || tick != -1 || confirmed[0].Tick != -1 || battle.EndedAtReplayEof)
                throw new Exception("The opening and settlement must each consume confirmed input without replay EOF.");
            using var captured = JsonDocument.Parse(File.ReadAllBytes(trace));
            var frames = captured.RootElement.GetProperty("frames").EnumerateArray().ToArray();
            var samples = confirmed.Where(sample => sample.Tick >= 0).ToArray();
            if (frames.Length == 0 || frames.Length != samples.Length)
                throw new Exception("Confirmed combat input did not produce one frame per sample.");
            for (int i = 0; i < frames.Length; i++)
            {
                var input = frames[i].GetProperty("input");
                if (samples[i].Tick != i || frames[i].GetProperty("frame").GetInt32() != i ||
                    input[0].GetInt32() != (int)samples[i].Player1 || input[1].GetInt32() != (int)samples[i].Player2)
                    throw new Exception($"Combat frame {i} did not consume its original confirmed input.");
            }
            GD.Print($"PASS Confirmed battle inputs hold opening, {frames.Length} combat frames and settlement until ready");
            return;

            void ExpectWaiting()
            {
                if (battle.Advance(hostRate, out int presented, liveSettlement: true) || presented != 0 ||
                    battle.EndedAtReplayEof || battle.IsComplete != settling || battle.ElapsedMatchTicks != before ||
                    battle.RngState != seed)
                    throw new Exception("The battle advanced before input was confirmed.");
            }
        }
        throw new Exception("The confirmed battle never completed settlement.");

        void CheckChallengerLeadIn()
        {
            var local = modes.Open(content,
                ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                 "-s", "stages/robot-duel.def", "-framerate", "60"], persist: false);
            var localMatch = QuickVersusMatch.Load(local, local.CommandLine, default, new(1, 1) { Name = "arcade" });
            using var live = new VersusBattle(this, local, localMatch, devices, displayHud: true, battleSeed: 783);
            int requests = 0;
            live.TryLocalChallenger = (sender, _) =>
            {
                requests++;
                sender.BeginChallengerLeadIn();
                return true;
            };
            for (int tick = 0; tick < 600 && !live.MotifActivity.Challenger; tick++)
                live.Advance(60, out _);
            int trigger = live.GameTime;
            if (requests != 1 || live.MotifActivity is not { Challenger: true, Menu: false })
                throw new InvalidOperationException("Challenger was not visible immediately after the accepted pass.");
            if (live.AdvanceChallengerLeadIn(601, freezeAfter: false) || live.GameTime != trigger + 1 ||
                !live.AdvanceChallengerLeadIn(602, freezeAfter: true) || live.GameTime != trigger + 2)
                throw new InvalidOperationException("The two live Challenger passes did not precede the pause.");
            int seed = live.RngState;
            if (live.AdvanceChallengerLeadIn(603, freezeAfter: true) || live.GameTime != trigger + 2 ||
                live.RngState != seed || requests != 1 || live.MotifActivity is not { Challenger: true, Menu: false })
                throw new InvalidOperationException("The frozen Challenger consumed input, RNG or a second request.");
            GD.Print("PASS Challenger activation, two live passes, single pause and stable handoff seed");
        }

        void CheckPresentationPhases()
        {
            var authored = modes.Open(content,
                ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                 "-s", "stages/robot-duel.def", "-framerate", "120"], persist: false);
            var timing = new DesktopGameplayOptions(authored);
            timing.ApplyStartupFramerate();
            GodotDesktopBootstrap.ApplyWindow(GetWindow(), authored);
            AssertCap("frontend", 60);
            using (var offline = new VersusBattle(this, authored, selection, devices, displayHud: true, battleSeed: 783))
            {
                AssertCap("offline combat", 120);
                offline.BeginMatchPause(100);
                if (offline.MotifActivity is not { Menu: true, Challenger: false })
                    throw new InvalidOperationException("Pause did not publish the Menu motif.");
                AssertCap("paused combat", 60);
                offline.EndMatchPause();
                AssertCap("resumed combat", 120);
                offline.BeginChallengerPause();
                if (offline.MotifActivity is not { Menu: false, Challenger: true })
                    throw new InvalidOperationException("A Challenger interruption is not a pause menu.");
                offline.EndMatchPause();
                if (offline.MotifActivity.Menu || offline.MotifActivity.Challenger)
                    throw new InvalidOperationException("Motif pause flags survived resume.");
            }
            AssertCap("restored frontend", 60);
            using (var playback = new VersusBattle(this, authored, selection, devices, displayHud: true, battleSeed: 783,
                       replayInput: _ => null))
                AssertCap("public replay", 60);
            AssertCap("restored frontend after replay", 60);
            GD.Print("PASS Desktop render rate follows frontend, combat, pause, resume, replay and disposal");
        }

        static void AssertCap(string phase, int expected)
        {
            if (Engine.MaxFps != expected)
                throw new Exception($"{phase} render cap is {Engine.MaxFps}, expected {expected}.");
        }

        TwoPlayerInputFrame? ReadConfirmed(long tick)
        {
            requested = tick;
            if (!available) return null;
            // A confirmed sample already passed the sender's local input handling.
            var input = new TwoPlayerInputFrame(tick, tick == 0 ? InputBits.Right | InputBits.A : InputBits.None,
                tick == 1 ? InputBits.Left | InputBits.B : InputBits.None);
            confirmed.Add(input);
            return input;
        }
    }
}
