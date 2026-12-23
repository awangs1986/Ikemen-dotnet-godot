using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SharedChangeAnimChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/shared-changeanim.def";
        const string fight = "reference/shared-changeanim.def";
        var folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        var reference = Path.GetDirectoryName(Path.Combine(game, fight))!;
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = shared-changeanim.zss")
            .Replace("anim = robot.air", "anim = shared-changeanim-own.air"));
        File.WriteAllText(Path.Combine(folder, "shared-changeanim-own.air"),
            File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n[Begin Action 99]\n0,3,0,0,-1\n");
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Files]", "[Files]\nfightfx.air = shared-changeanim.air\nfightfx.sff = shared-changeanim.sff"));
        File.Copy(Path.Combine(folder, "robot.sff"), Path.Combine(reference, "shared-changeanim.sff"));
        File.WriteAllText(Path.Combine(reference, "shared-changeanim.air"), """
            [Begin Action 40]
            0,0,0,0,30

            [Begin Action 70]
            0,1,0,0,30
            0,2,0,0,30
            """);
        File.WriteAllText(Path.Combine(folder, "shared-changeanim.zss"), """
            [Statedef -4]
            if GameTime = 6 { ChangeState { value: 1822; } }
            if GameTime = 7 { ChangeAnim { value: F40; } }
            if GameTime = 8 { ChangeAnim { value: F70; } }
            if GameTime = 9 { ChangeAnim { value: F99; } }
            if GameTime = 10 { ChangeAnim { value: F99; elem: 2; } }
            if GameTime = 11 { ChangeAnim { value: S0; } }
            [Statedef 1822; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]
            """);

        var match = (setup with { Player1 = actor, Fight = fight }).Load(game).StartLive(783);
        while (match.IntroPending) match.StepIntro();
        var expected = new (int Action, bool Shared, int Sprite)[]
        {
            (40, true, 0), (70, true, 1), (70, true, 1), (70, true, 2), (0, false, 0)
        };
        var samples = new List<(int Action, bool Shared, int Sprite)>();
        for (int pass = 0; pass < 30 && samples.Count < expected.Length; pass++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (frame.ScriptGameTime is < 7 or > 11) continue;
            var player = frame.Player1;
            samples.Add((player.Action, player.FightFxArt, player.Presented?.Element?.Number ?? -1));
        }
        if (!samples.SequenceEqual(expected))
            throw new InvalidOperationException($"ChangeAnim shared action/sprite sequence differs: {string.Join(", ", samples)}.");
        Console.WriteLine("PASS ChangeAnim selects shared AIR, seeks the retained action when a shared action is missing and returns to home art");
    }
}
