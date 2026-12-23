using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class CharacterPaletteVariableChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/palette-variables.def";
        string script = Path.Combine(game, "chars/hit-confirm/palette-variables.zss");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = palette-variables.zss"));
        File.WriteAllText(script, """
            [StateDef -4]
            if !IsHelper && TeamSide = 1 && InputTime(m) > 0 {
                if InputTime(m) = 1 {
                    PalFX { redirectid: (P2, ID); time: 3; add: 17,12,-11; mul: 200,220,240;
                        color: 128.5; hue: 127.5; invertall: 1; invertblend: 2; }
                    PalFX { time: -1; add: 7,0,0; }
                }
                if InputTime(m) = 3 {
                    PalFX { redirectid: (P2, ID); time: (P2, PalFXVar(time)) + 2;
                        add: (P2, PalFXVar(time)) + (P2, PalFXVar(add.r)),0,0; }
                }
                DisplayToClipboard {
                    text: "%d:%d|%d:%d:%d:%d:%d:%d:%d:%.2f:%.2f:%d:%d|%T:%T:%T";
                    params: PalFXVar(time), PalFXVar(add.r), (P2, PalFXVar(time)),
                        (P2, PalFXVar(add.r)), (P2, PalFXVar(add.g)), (P2, PalFXVar(add.b)),
                        (P2, PalFXVar(mul.r)), (P2, PalFXVar(mul.g)), (P2, PalFXVar(mul.b)),
                        (P2, PalFXVar(color)), (P2, PalFXVar(hue)),
                        (P2, PalFXVar(invertall)), (P2, PalFXVar(invertblend)),
                        (P2, PalFXVar(invertall)), (P2, PalFXVar(color)), (P2, PalFXVar(hue));
                }
            }
            """);

        var authored = setup with { Player1 = actor, Player2 = actor };
        var match = authored.Load(game).Start(783);
        const string neutral = "0:0:0:0:256:256:256:256.00:0.00:0:0";
        const string first = "2:17:12:-11:200:220:240:128.50:63.75:1:2";
        const string replacement = ":19:0:0:256:256:256:256.00:0.00:0:0";

        Check(match, "0:0|" + neutral, 17);
        Check(match, "-1:7|" + first, 17);
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            // The time operand observes a cleared duration. The add operand
            // sees the assigned duration and the last refresh's effective red.
            Check(run, "-1:7|" + first, 19);
            Check(run, "-1:7|1" + replacement, 19);
            Check(run, "-1:7|0" + replacement, null);
            Check(run, "-1:7|" + neutral, null);
        }

        File.WriteAllText(script, "[StateDef -4]\nVar(0) := PalFXVar(bg.invertblend);\n");
        try
        {
            authored.Load(game).Start(783);
            throw new Exception("A background-only unsupported PalFXVar compiled.");
        }
        catch (StateCompileException error) when (error.Diagnostic.SourceLine == 2 &&
            error.Message.Contains("bg.invertblend", StringComparison.Ordinal)) { }
        Console.WriteLine("PASS actor PalFXVar reads typed effective samples, redirected replacement clocks and snapshot replay");

        static void Check(FightingMatch run, string expected, int? effectiveRed)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default));
            expected += "|int32:float32:float32";
            if (frame.Player1.DebugClipboard is not [var row] || row != expected ||
                frame.Player2.PaletteEffect?.Add.Red != effectiveRed)
                throw new Exception($"PalFXVar frame {frame.Frame}: expected {expected} / {effectiveRed}, got " +
                    $"{string.Join(", ", frame.Player1.DebugClipboard ?? [])} / {frame.Player2.PaletteEffect?.Add.Red}.");
        }
    }
}
