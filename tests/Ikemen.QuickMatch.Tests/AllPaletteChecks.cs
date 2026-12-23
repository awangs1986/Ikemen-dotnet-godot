using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class AllPaletteChecks
{
    internal const string Script = """
        [Statedef -4]
        if RoundState = 2 {
            VarAdd { v: 58; value: 1; }
            PowerSet { value: 1000 + PalFXVar(all.time) * 20 + PalFXVar(all.add.r) + PalFXVar(all.invertblend) * 100; }
        }
        if TeamSide = 1 && var(58) = 1 {
            AllPalFX { time: 7; mul: 64, 64, 64; }
            AllPalFX { time: 4; add: 10, 20, 30; sinadd: 20, 0, 0, 4; invertall: 1; invertblend: 2; }
            BgPalFX { time: -1; add: 1, 3, 5; }
        }
        if TeamSide = 1 && var(58) = 5 {
            AllPalFX { time: -2; color: 128; hue: 64; }
        }
        if TeamSide = 1 && var(58) = 7 {
            AllPalFX { add: 99, 99, 99; }
        }
        """;

    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string fighter = Path.Combine(folder, "all-palette.def");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, fighter),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = all-palette.zss"));
        File.WriteAllText(Path.Combine(game, folder, "all-palette.zss"), Script);

        var match = (setup with { Player1 = fighter, Player2 = fighter }).Load(game).Start(783);
        int[] power = [1000, 1170, 1170, 1130, 1090, 960, 960, 1000];
        FighterPaletteEffect?[] expected =
        [
            First(10), First(30), First(10), First(-10),
            new(default, new(256, 256, 256), .5f, .125f, false),
            new(default, new(256, 256, 256), .5f, .125f, false),
            null, null,
        ];

        FightingMatchSnapshot? saved = null;
        for (int index = 0; index < expected.Length; index++)
        {
            Check(match, index);
            if (index == 1) saved = match.CaptureSnapshot();
        }
        var restored = saved!.Restore();
        for (int index = 2; index < expected.Length; index++) Check(restored, index);

        var local = new FighterPaletteEffect(new(20, 38, 8), new(128, 256, 128), .5f, .25f, false);
        var stacked = FighterPaletteEffect.WithAll(local, First(10));
        if (stacked is not { Add: { Red: 30, Green: 58, Blue: 38 }, Multiply: { Red: 128 },
                            Color: .5f, Hue: .25f, Invert: true, InvertBlend: 1 })
            throw new InvalidOperationException($"AllPalFX did not stack on a local sprite: {stacked}.");
        var subtract = FighterPaletteEffect.WithAll(null, First(10), subtract: true, hasBlendAlpha: true);
        if (subtract is not { Add: { Red: 0, Green: 0, Blue: 0 }, Multiply: { Red: 246, Green: 236, Blue: 226 },
                            Invert: false, InvertBlend: 1 })
            throw new InvalidOperationException($"AllPalFX did not use subtractive synthesis: {subtract}.");
        Console.WriteLine("PASS AllPalFX replacement, signed duration, defaults, cross-fighter reads, stacking and snapshot restoration");

        static FighterPaletteEffect First(int red) =>
            new(new(red, 20, 30), new(256, 256, 256), 1, 0, true) { InvertBlend = 1 };

        void Check(FightingMatch session, int index)
        {
            var frame = session.Step(new(session.NextFrame, default, default));
            if (frame.AllPalette != expected[index] || frame.Player1.Hit.Power != power[index] ||
                (index is 1 or 2 or 3 or 5 or 7 && frame.Player2.Hit.Power != power[index]) ||
                frame.StagePalette?.Global?.Add.Red != 1)
                throw new InvalidOperationException($"AllPalFX sample {index}: {frame.AllPalette}, powers " +
                    $"{frame.Player1.Hit.Power}/{frame.Player2.Hit.Power}, BG {frame.StagePalette?.Global}.");
        }
    }
}
