using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class ExplodPalFxChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-palfx.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-palfx.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-palfx.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Var(25) := 0;
                Explod { id: 88; anim: 0; ownpal: 1; removetime: -1;
                    palfx.time: 4; palfx.add: (Var(25) := Var(25)+1),2,3;
                    palfx.sinadd: 30,0,0,4; palfx.color: 192; palfx.hue: 64; }
                Explod { id: 88; anim: 0; ownpal: 0; removetime: -1;
                    palfx.time: 4; palfx.add: (Var(25) := Var(25)+1),2,3; }
                Explod { id: 88; anim: 0; ownpal: 1; removetime: -1;
                    palfx.time: 4; palfx.add: (Var(25) := Var(25)+1),2,3;
                    palfx.sinadd: 30,0,0,4; palfx.color: 192; palfx.hue: 64; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 88;
                    palfx.mul: (Var(25) := Var(25)*2),256,256;
                    palfx.add: (Var(25) := Var(25)+1),7,8; }
                ModifyExplod { id: 999; palfx.add: (Var(25) := 99),0,0; }
            }
            if InputTime(m) = 6 {
                ModifyExplod { id: 88; index: 2; palfx.time: 1; }
            }
            DisplayToClipboard { text: "%d"; params: Var(25); }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        Step(match, InputBits.M, "3", Sample(1), Sample(3));
        var branch = match.CaptureSnapshot().Restore();
        Step(match, InputBits.M, "20", Sample(34, 10), Sample(35, 20));
        Step(match, InputBits.M, "20", Sample(4, 10), Sample(5, 20));
        Step(match, InputBits.M, "20", Sample(-26, 10), Sample(-25, 20));
        Step(match, InputBits.M, "20", null, null);
        Step(match, InputBits.M, "20", null, Sample(5, 20));
        Step(match, InputBits.M, "20", null, null);
        Step(branch, InputBits.None, "3", Sample(31), Sample(33));
        Console.WriteLine("PASS Explod ownpal per-field evaluation, shared exclusion, waves, countdown, reactivation and independent snapshot");

        static FighterPaletteEffect Sample(int red, int mul = 256) =>
            new(mul == 256 ? new(red, 2, 3) : new(red, 7, 8), new(mul, 256, 256), .75f, .125f, false);

        static void Step(FightingMatch match, InputBits input, string counter, FighterPaletteEffect? first, FighterPaletteEffect? last)
        {
            var frame = match.Step(new(match.NextFrame, input, default));
            var effects = frame.Explods.Where(e => e.Id == 88).OrderBy(e => e.Instance).ToArray();
            if (frame.Player1.DebugClipboard is not [var value] || value != counter ||
                effects.Length != 3 || effects[0].PaletteEffect != first || effects[1].PaletteEffect is not null ||
                effects[2].PaletteEffect != last)
                throw new Exception($"Explod PalFX at {frame.Input.Tick}: expected {counter}, {first}, shared, {last}; got " +
                    $"{frame.Player1.DebugClipboard?.FirstOrDefault()}, {string.Join("; ", effects.Select(e => e.PaletteEffect))}.");
        }
    }
}
