using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class LegacyCommandBufferChecks
{
    internal static void Run(string game, string fighter)
    {
        const string player = "chars/hit-confirm/command-pause.def";
        const string stage = "stages/command-pause.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string template = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("cmd = fighter.cmd", "cmd = command-pause.cmd")
            .Replace("cns = body.cns", "cns = command-pause.cns");
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        File.WriteAllText(Path.Combine(folder, "command-pause.cmd"), File.ReadAllText(Path.Combine(folder, "fighter.cmd")) + "\n" + """
            [Command]
            name = "probe"
            command = m
            buffer.time = 1

            [Command]
            name = "no_hit"
            command = m
            buffer.time = 1
            buffer.hitpause = 0

            [Command]
            name = "no_end"
            command = m
            buffer.time = 1
            buffer.pauseend = 0
            """);
        Check("mugenversion = 0.5", expectedFreeTicks: 2);
        Check("mugenversion = 1.0", expectedFreeTicks: 1);
        Check("ikemenversion = 1.0.0", expectedFreeTicks: 1);
        Check("mugenversion = 0.5", expectedFreeTicks: 0, buffer: false);
        Console.WriteLine("PASS versioned WinMUGEN hitpause command tail, per-command flags, disabled buffering and snapshot");

        void Check(string version, int expectedFreeTicks, bool buffer = true)
        {
            File.WriteAllText(Path.Combine(game, player), template.Replace("mugenversion = 1.0", version));
            File.WriteAllText(Path.Combine(folder, "command-pause.cns"), File.ReadAllText(Path.Combine(folder, "body.cns"))
                + $"\n[Constants]\ninput.pauseonhitpause = {(buffer ? 1 : 0)}\n");
            var match = MatchDefinition.Load(game, player, fighter, stage, "reference/fight.def", "reference/config.ini").Start(783);
            for (int tick = 0; tick < 12; tick++)
            {
                var frame = match.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None, default));
                if (frame.Contacts is not [{ Attacker: 1, Target: 2, Guarded: false }]) continue;
                var press = match.Step(new(match.NextFrame, InputBits.M, default)).Player1.ScriptStart!;
                if (press.HitPauseTime <= 0 || !new[] { "probe", "no_hit", "no_end" }.All(name => press.CompletedCommands.Contains(name)))
                    throw new Exception($"{version}: M must complete all three commands during hitpause.");
                var snapshot = match.CaptureSnapshot();
                Continue(match);
                Continue(snapshot.Restore());
                return;
            }
            throw new Exception($"{version}: missing sweep contact for the command buffer.");

            void Continue(FightingMatch branch)
            {
                int free = 0;
                for (int tick = 0; tick < 10; tick++)
                {
                    var sample = branch.Step(new(branch.NextFrame, default, default)).Player1.ScriptStart!;
                    if (sample.HitPauseTime == 0) free++;
                    if (sample.Commands.Contains("probe") != (buffer && free <= expectedFreeTicks) ||
                        sample.Commands.Contains("no_hit") || sample.Commands.Contains("no_end") != (buffer && free == 0) ||
                        sample.CompletedCommands.Contains("probe"))
                        throw new Exception($"{version}, buffer={buffer}, pause={sample.HitPauseTime}, free={free}: " +
                            $"unexpected active commands [{string.Join(",", sample.Commands)}].");
                    if (free == 3) return;
                }
                throw new Exception($"{version}: command expiry after hitpause was not observed.");
            }
        }
    }
}
