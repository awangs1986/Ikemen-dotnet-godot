using System.Security.Cryptography;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class QuickVersusCommitChecks
{
    internal sealed class Difference(string message) : Exception(message) { }

    internal static void Run(string game, MatchSetup setup)
    {
        const string fight = "reference/quickvs-commit.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Round]\n", "[Round]\nslow.time = 6\nslow.speed = .25\nko.displaytime = 12\n"));
        var duel = setup with { Fight = fight, ModeContext = new MatchModeContext(1, 2) { Name = "quickvs" } };
        var tape = CombatInputTape.Read(Path.Combine(AppContext.BaseDirectory, "keyboard.json"));
        CheckQuarterSpeed(game, duel, tape);
        CheckBaseline(game, setup, tape);
        var turns = duel with { Player2TurnsReserves = [new(duel.Player2, 2)] };
        foreach (var excluded in new[]
        {
            turns with { Player1SimulPartners = [new(duel.Player1, 2)] },
            turns with { Player1TagPartners = [new(duel.Player1, 2)] },
            turns with { ModeContext = new MatchModeContext(1, 2) { Name = "arcade" } }
        })
        {
            var other = excluded.Load(game).Start(tape.Seed);
            if (other.AllowsSplitQuickVersusActions(60, 60) || other.AllowsSplitArcadeActions)
                throw new Difference("A parallel partner or non-QuickVS Turns match entered the local split path.");
        }
        var external = turns.Load(game).Start(tape.Seed);
        external.UseSynchronizedMatchInput();
        if (external.AllowsSplitQuickVersusActions(60, 60))
            throw new Difference("Synchronized Turns entered the local split path.");
        CheckQuarterSpeed(game, turns, tape);
    }

    private static void CheckQuarterSpeed(string game, MatchSetup duel, CombatInputTape tape)
    {
        var match = duel.Load(game).Start(tape.Seed);
        var clock = new DesktopMatchClock(60, 60);
        bool splitLocal = match.AllowsSplitQuickVersusActions(60, 60);
        if (!splitLocal || match.AllowsSplitQuickVersusActions(60, 120) || match.AllowsSplitQuickVersusActions(60, 30))
            throw new Difference("Wrong local QuickVS rate selection.");
        int pass = 0;
        while (match.PresentationSpeedMultiplier == 1 && match.NextFrame < tape.Frames.Count)
        {
            match.AdvanceRoundPresentation(clock.RoundAnnouncementStep, clock.LogicPending, _ => { });
            match.AdvanceWorldPresentation(clock);
            match.Step(tape.Frames[(int)match.NextFrame]);
            clock.EndPass(match.PresentationSpeedMultiplier);
            pass++;
        }
        if (clock.ReadTiming().NextStep != .25f || !clock.LogicPending || clock.CompletesLogicTick)
            throw new Exception("The input tape did not produce a fresh quarter-speed tick.");

        int start = pass, gameTime = match.GameTime, matchTime = match.ReadMatchTime(false);
        long next = match.NextFrame;
        var phases = new List<(int Pass, CombatPhaseObservation Sample)>();
        match.PhaseObserved += sample => phases.Add((pass, sample));
        var publications = new List<int>();
        FightingMatch? restored = null;
        CombatFrame? committed = null;
        bool pending = false;
        var times = new List<(int Game, int Match, long Frame)>();
        for (; pass < start + 4; pass++)
        {
            match.AdvanceRoundPresentation(clock.RoundAnnouncementStep, clock.LogicPending, _ => { });
            if (pending)
            {
                var result = match.AdvancePendingLocalAction(clock.PositionInterpolation, clock.CompletesLogicTick);
                if (clock.CompletesLogicTick)
                {
                    committed = result;
                    pending = false;
                    publications.Add(pass);
                }
            }
            else
            {
                match.AdvanceWorldPresentation(clock);
                if (clock.LogicPending)
                {
                    var input = tape.Frames[(int)match.NextFrame];
                    if (splitLocal && match.ShouldSplitLocalAction(clock))
                    {
                        match.BeginLocalAction(input);
                        restored = match.CaptureSnapshot().Restore();
                        pending = true;
                    }
                    else
                    {
                        match.Step(input);
                        publications.Add(pass);
                    }
                }
            }
            times.Add((match.GameTime, match.ReadMatchTime(false), match.NextFrame));
            Console.WriteLine($"pass={pass} pending={pending} clocks={times[^1]} " +
                $"phases={string.Join(',', phases.Where(p => p.Pass == pass).Select(p => p.Sample.Phase))}");
            clock.EndPass(match.PresentationSpeedMultiplier);
        }
        int[] At(CombatPhase phase) => phases.Where(p => p.Sample.Phase == phase).Select(p => p.Pass).ToArray();
        if (!At(CombatPhase.Input).SequenceEqual([start]))
            throw new Difference("Expected exactly one latched input.");
        void CheckPass(CombatPhase phase, int[] actual)
        {
            if (!actual.SequenceEqual([start + 3]))
                throw new Difference($"QuickVS tick={next} input={start} {phase} expected={start + 3} " +
                    $"actual={string.Join(',', actual)} commit={string.Join(',', At(CombatPhase.Commit))}");
        }
        foreach (var phase in new[] { CombatPhase.CollisionBegin, CombatPhase.PrePush, CombatPhase.HitCheck, CombatPhase.Commit })
            CheckPass(phase, At(phase));
        int[] early = At(CombatPhase.Commit);
        early[0] -= 3;
        try
        {
            CheckPass(CombatPhase.Commit, early);
            throw new Exception("Missed a commit advanced by three passes.");
        }
        catch (Difference error) { Console.WriteLine($"PASS early-commit control: {error.Message}"); }
        if (!publications.SequenceEqual([start + 3]) ||
            times.Take(3).Any(t => t != (gameTime, matchTime, next)) ||
            times[3] != (gameTime + 1, matchTime + 1, next + 1))
            throw new Difference("Quarter-speed clocks or publication advanced on the wrong pass.");
        var speed = phases.Single(p => p.Sample.Phase == CombatPhase.Speed);
        if (speed.Sample.MatchTime != matchTime + 1 || speed.Sample.GameTime != gameTime + 1 ||
            phases.IndexOf(speed) <= phases.FindIndex(p => p.Sample.Phase == CombatPhase.Commit))
            throw new Difference("Speed was selected before committing both clocks.");
        if (restored is null || committed is null) throw new Difference("Missing pending KO snapshot.");
        var resumed = new List<CombatPhaseObservation>();
        restored.PhaseObserved += resumed.Add;
        foreach (float fraction in new[] { .5f, .75f, 1f })
        {
            restored.AdvanceRoundPresentation(1, false, _ => { });
            var frame = restored.AdvancePendingLocalAction(fraction, fraction == 1);
            if (fraction < 1 && resumed.Count > 0)
                throw new Difference("The restored match committed during an intermediate draw.");
            if (fraction == 1 && (frame.Input != committed.Input || frame.Tick != committed.Tick ||
                frame.RngState != committed.RngState || frame.SoundEvents.Count != committed.SoundEvents.Count ||
                !resumed.SequenceEqual(phases.Where(p => p.Pass == start + 3).Select(p => p.Sample))))
                throw new Difference("The restored KO suffix changed.");
        }
        Console.WriteLine("PASS pending KO snapshot, collision suffix and publication");
        Console.WriteLine($"PASS QuickVS tick={next} input={start} commit={start + 3} once");
        if (duel.Player2TurnsReserves is null) return;
        if (committed.Player2.Team is not { MemberIndex: 0 } outgoing || committed.Player2.Life != 0)
            throw new Difference("The KO pass replaced the outgoing member before collision.");
        for (int i = 0; i < 600 && !match.Complete; i++)
        {
            var input = new TwoPlayerInputFrame(match.NextFrame, InputBits.None, InputBits.None);
            var frame = match.Step(input);
            var replayed = restored.Step(input);
            if (frame.Player2.Team != replayed.Player2.Team || frame.Player2.Life != replayed.Player2.Life ||
                frame.RngState != replayed.RngState || frame.ScriptGameTime != replayed.ScriptGameTime)
                throw new Difference("Restoring the pending KO changed the Turns handoff.");
            if (frame.Player2.Team is not { MemberIndex: 1 } incoming) continue;
            if (frame.Player2.Life <= 0 || incoming.CharacterId == outgoing.CharacterId || frame.Round.Number != 2)
                throw new Difference("Wrong reserve, life or round after the KO.");
            Console.WriteLine($"PASS Turns KO: {outgoing.CharacterId} to {incoming.CharacterId} at {frame.ScriptGameTime}");
            return;
        }
        throw new Difference("No replacement after the Turns KO.");
    }

    private static void CheckBaseline(string game, MatchSetup setup, CombatInputTape tape)
    {
        // Original 343-tick Windows keyboard baseline, also used by the 30 and 120 FPS clients.
        var match = setup.Load(game).Start(tape.Seed);
        var frames = tape.Frames.Select(input => match.Step(input)).ToArray();
        string battle = Path.Combine(game, "quickvs-343-battle.json");
        string rounds = Path.Combine(game, "quickvs-343-rounds.json");
        CombatTrace.Write(battle, tape.Seed, frames);
        CombatTrace.WriteRounds(rounds, frames);
        static string Digest(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        // WinCounts tracks matches carried across rematches. The 2:0 result is the round score.
        var result = match.ReadRoundResult();
        if (frames.Length != 343 || !match.Complete || result != (1, new MatchWinCounts(2, 0)) ||
            Digest(battle) != "7ca7f24529ac6624d58e665418ccaabc9201557729b9ca6740e14e5e957d4dcf" ||
            Digest(rounds) != "befeaf5882107536a1a10f97c8bc2d78bd7c09d5f676033ed013edf3494888c7")
            throw new Difference($"Baseline ticks={frames.Length}, complete={match.Complete}, result={result}, " +
                $"battle={Digest(battle)}, rounds={Digest(rounds)}");
        Console.WriteLine("PASS 343 ticks, 2:0 and both baseline digests");
    }
}
