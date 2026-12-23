using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class LifebarActionFontChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/action-font.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = action-font.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/action-font.zss"), """
            [StateDef -4]
            if PlayerNo = 1 && GameTime = 8 {
                LifebarAction { redirectid: -999; text: "SKIP"; font.no: (Var(45) := 1); }
                LifebarAction { text: "READY"; }
                LifebarAction { text: "READY"; font.color: 255; }
                LifebarAction { text: "READY"; font.color: 255,255,255,255; }
                LifebarAction { text: "READY"; font.color: 300; }
                LifebarAction {
                    text: "READY";
                    refreshtype: (Var(44) := Var(43) + 1) * 0 + 2;
                    font.color: (Var(43) := Var(42) + 1),-2,512,128;
                    palfx.mul: 200,220,240;
                    palfx.time: (Var(42) := Var(41) + 1);
                    font.align: (Var(41) := Var(40) + 1);
                    font.bank: (Var(40) := Var(39) + 1);
                    font.no: (Var(39) := 2);
                }
                DisplayToClipboard { text: "%d %d"; params: Var(44), Var(45); }
            }
            if PlayerNo = 1 && GameTime = 9 {
                LifebarAction { text: "READY"; font.color: 300; refreshtype: 1; }
            }
            """);
        var match = (original with { Player1 = probe }).Load(game).StartLive(783);
        for (int tick = 0; tick < 8; tick++) Step(match);
        var first = Step(match);
        if (first.ScriptGameTime != 8 || first.Player1.DebugClipboard?.LastOrDefault() != "7 0")
            throw new Exception("LifebarAction did not evaluate font, PalFX, color and refresh in native order.");
        Check(first);
        var restored = match.CaptureSnapshot().Restore();
        var second = Step(match);
        Check(second);
        if (!(second.LifebarActions ?? []).SequenceEqual(Step(restored).LifebarActions ?? []))
            throw new Exception("LifebarAction lost font identity or refresh state after restore.");
        Console.WriteLine("PASS LifebarAction native font packet order, raw RGBA identity, refresh and snapshot");

        static CombatFrame Step(FightingMatch run) => run.IntroPending
            ? run.StepIntro() : run.Step(new(run.NextFrame, InputBits.None, InputBits.None));

        static void Check(CombatFrame frame)
        {
            if (frame.LifebarActions is not [
                    { Caption: "READY", CaptionFont: { Number: 2, Bank: 3, Alignment: 4, ColorSet: true,
                        Red: 6, Green: -2, Blue: 512, Alpha: 128 } },
                    { CaptionFont: { Red: 300, Green: 255, Blue: 255, Alpha: 255 } },
                    { CaptionFont: { ColorSet: true, Red: 255, Green: 255, Blue: 255, Alpha: 255 } },
                    { CaptionFont: null }])
                throw new Exception("The queue must compare raw font options, not identical clamped or default colors.");
        }
    }
}
