using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.States;

internal static class StagePaletteControlChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string stage = "stages/bg-palette-ctrl.def";
        const string actor = "chars/hit-confirm/bg-palette-ctrl.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Palette controller phases
            attachedchar = chars/hit-confirm/bg-palette-ctrl.def
            [BG A]
            type = normal
            spriteno = 0,0
            id = 66
            [BG B]
            type = normal
            spriteno = 0,1
            id = 67
            [BGCtrlDef Palette]
            ctrlid = 66
            [BGCtrl Pulse]
            type = PalFX
            time = 1,4
            sctrlid = 70
            add = 10,-20,30
            mul = 256,192,128
            sinadd = 32,16,-8,2
            sinmul = -64,32,-16,-4
            sincolor = 64,2
            sinhue = 128,4
            color = 192
            hue = 64
            invertall = 1
            invertblend = -2
            [BGCtrl Disable]
            type = Enable
            time = 5
            value = 0
            """);
        if (ScreenpackBackground.LoadStage(game, stage, "en").Unsupported.Count != 0)
            throw new Exception("The presenter still reports supported stage PalFX as an unknown controller.");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-palette-ctrl.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-palette-ctrl.zss"), """
            [StateDef -4]
            if StageTime = 3 && (Player(1), Life) != 42 {
                ModifyBGCtrl {
                    id: 70; add: 10,9; sinmul: 64,24; sinhue: 128,2;
                    invertall: 0; invertblend: 1;
                }
            }
            """);
        var setup = (original with { Stage = stage }).Load(game);
        var match = new RollbackMatch(setup.StartRollback(783, 0, 0), 60);
        if (match.Advance(new(0, InputBits.None, InputBits.None)).Combat?.StagePalette is not null)
            throw new Exception("Palette control must not start before its window.");
        const float half = .176776695f;
        Check(match, 1, new(32, -9, 25), new(256, 192, 128), .75f + half, .125f, true, 3);
        Check(match, 2, new(-12, -31, 35), new(320, 160, 144), .75f - half, .375f, true, 3);
        var fork = match.Fork();
        fork.Match.SetDebugLife(42, 1);
        Check(match, 3, new(32, -9, 25), new(256, 192, 128), .75f + half, .125f, true, 3);
        Check(match, 4, new(-12, -2, 35), new(192, 168, 112), .75f - half, .125f - half, false, 1);
        // The last coefficients persist and timers keep advancing even on a disabled layer.
        Check(match, 5, new(32, 20, 25), new(256, 192, 128), .75f + half, .125f + half, false, 1);
        Check(match, 6, new(-12, -2, 35), new(320, 216, 144), .75f - half, .125f - half, false, 1);
        Check(fork, 3, new(32, -9, 25), new(256, 192, 128), .75f + half, .125f, true, 3);
        Check(fork, 4, new(-12, -31, 35), new(192, 224, 112), .75f - half, -.125f, true, 3);
        Console.WriteLine("PASS BGCtrl PalFX target, four phases, partial retune, persistence and rollback");

        static void Check(RollbackMatch match, int tick, PaletteEffectRgb add, PaletteEffectRgb mul,
            float color, float hue, bool invert, int blend)
        {
            var frame = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat;
            if (frame?.StagePalette is not { Global: null, Layers.Count: 1 } palette ||
                !palette.Layers.TryGetValue(0, out var current) || current is not { } sample ||
                sample.Add != add || sample.Multiply != mul || sample.Invert != invert || sample.InvertBlend != blend ||
                MathF.Abs(sample.Color - color) > .00001f || MathF.Abs(sample.Hue - hue) > .00001f)
                throw new Exception($"Unexpected stage palette at {tick}: {frame?.StagePalette?.Layers.Values.FirstOrDefault()}.");
        }
    }
}
