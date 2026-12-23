using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class PaletteWaveChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string player = "chars/hit-confirm/palfx-wave.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, player), definition
            .Replace("[Info]", "[Info]\nikemenversion = 1.0.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = palfx-wave.zss"));
        File.WriteAllText(Path.Combine(folder, "palfx-wave.zss"), """
            [Statedef -4]
            if InputTime(m) = 1 {
                PalFX { time: 5; sinadd: var(30)*10,16,-8,(var(30):=var(30)+2);
                    sinmul: 0,var(31)*3,0,(var(31):=var(31)-2);
                    sincolor: var(32)*8,(var(32):=var(32)+2);
                    sinhue: var(33)*10,(var(33):=var(33)-2); }
            }
            if InputTime(m) = 5 {
                var(34) := -6;
                PalFX { time: 2; sinadd: 111,0,0,(var(34):=var(34)+4); }
            }
            DisplayToClipboard { text: "%d:%d:%d:%d:%d"; params: var(30),var(31),var(32),var(33),var(34); }
            """);

        var match = (setup with { Player1 = player }).Load(game).Start(783);
        Sample(match, 0);
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            Sample(run, 1);
            Sample(run, 0);
            Sample(run, -1);
            // A sign probe of -2 followed by +2 gives a disabled cycle, not a reversed two-tick wave.
            Sample(run, 0, replaced: true);
            Sample(run, 0, replaced: true);
        }

        const string stage = "stages/palfx-wave.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        File.WriteAllText(Path.Combine(game, player), definition.Replace("st4 = round.cns", "st4 = palfx-wave.cns"));
        const string marker = "[State 230, release]";
        File.WriteAllText(Path.Combine(folder, "palfx-wave.cns"), File.ReadAllText(Path.Combine(folder, "round.cns"))
            .Replace(marker, """
            palfx.time = 4
            palfx.sinadd = var(30)*10,16,-8,(var(30):=var(30)+2)
            palfx.sinmul = 2,0,0,-4

            [State 230, preserve cycle length without reusing its sign]
            type = ModifyHitDef
            trigger1 = Time = 0
            palfx.sinmul = 10,0,0

            """ + "\n" + marker));
        var hit = MatchDefinition.Load(game, player, setup.Player2, stage, "reference/fight.def", "reference/config.ini").Start(783);
        for (int tick = 0; tick < 12; tick++)
        {
            var frame = hit.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None, default));
            if (frame.Contacts is not [{ Attacker: 1, Target: 2, Guarded: false }]) continue;
            var initial = hit.Step(new(hit.NextFrame, default, default)).Player2.PaletteEffect;
            var peak = hit.Step(new(hit.NextFrame, default, default)).Player2.PaletteEffect;
            if (initial is not { Add.Red: 0, Multiply.Red: 255 } || peak is not { Add.Red: 40, Multiply.Red: 265 })
                throw new Exception($"HitDef wave or partial edit lost its cycle: {initial}, {peak}.");
            Console.WriteLine("PASS PalFX signed cycles evaluate before amplitudes, preserve edited periods and restore their phase");
            return;
        }
        throw new Exception("The palette wave sweep did not connect.");

        static void Sample(FightingMatch run, int direction, bool replaced = false)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default)).Player1;
            string values = replaced ? "4:-4:4:-4:2" : "4:-4:4:-4:0";
            var expected = new FighterPaletteEffect(new(40 * direction, 16 * direction, -8 * direction),
                new(256, 256 + 12 * direction, 256), 1 + direction * .125f, direction * 40 / 512f, false);
            // sin(pi) is not exactly zero; hue retains that tiny residual without a base color bias.
            if (frame.DebugClipboard is not [var row] || row != values || frame.PaletteEffect is not { } effect ||
                (effect with { Hue = expected.Hue }) != expected || !(Math.Abs(effect.Hue - expected.Hue) <= 1e-7f))
                throw new Exception($"Palette cycle expected {values} / {expected}; got " +
                    $"{string.Join(", ", frame.DebugClipboard ?? [])} / {frame.PaletteEffect}.");
        }
    }
}
