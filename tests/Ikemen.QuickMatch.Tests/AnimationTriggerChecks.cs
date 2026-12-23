using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class AnimationTriggerChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/animation-trigger-probe.def";
        string directory = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = animation-trigger-probe.zss")
            .Replace("anim = robot.air", "anim = animation-trigger-probe.air"));
        File.WriteAllText(Path.Combine(directory, "animation-trigger-probe.air"),
            File.ReadAllText(Path.Combine(directory, "robot.air")) + """

            [Begin Action 7101]
            0,0,0,0,2
            LoopStart
            0,0,0,0,3

            [Begin Action 7102]
            0,0,0,0,4
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(directory, "animation-trigger-probe.zss"), """
            [StateDef -4]
            if GameTime = 8 {
                TargetAdd { playerid: (P2, ID); }
                TargetState { value: 7110; }
            }

            [StateDef 7110; type: S; physics: N;]
            if Time = 0 {
                ChangeAnim2 { value: 7101; }
                var(0) := AnimLength;
                ChangeAnim2 { value: 7102; }
                ChangeAnim2 { value: 7199; }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d %d %d %d";
                    params: var(0), Anim, PrevAnim, AnimLength, AnimPlayerNo, SpritePlayerNo, InCustomAnim,
                        AnimExist(7101), SelfAnimExist(7101), AnimExist(1 / 0);
                }
            } else if Time = 1 {
                ChangeAnim2 { value: -2; }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d";
                    params: Anim, PrevAnim, AnimLength, AnimPlayerNo, SpritePlayerNo, InCustomAnim;
                }
            }
            """);
        var match = (original with { Player1 = probe }).Load(game).StartLive(783);
        for (int tick = 0; tick < 8; tick++) Step(match);
        Check(Step(match), "5 7102 7101 -1 1 2 1 1 0 (Undefined)");
        var checkpoint = match.CaptureSnapshot();
        Check(Step(match), "-2 7102 0 1 2 1");
        Check(Step(checkpoint.Restore()), "-2 7102 0 1 2 1");
        Console.WriteLine("PASS animation lifecycle triggers read the current AIR owner, authored length and previous action");
    }

    private static CombatFrame Step(FightingMatch match) => match.IntroPending ? match.StepIntro()
        : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));

    private static void Check(CombatFrame frame, string expected)
    {
        if (frame.Player2.DebugClipboard is not [var actual] || actual != expected)
            throw new Exception($"Expected animation lifecycle {expected}, got {frame.Player2.DebugClipboard?.FirstOrDefault()}.");
    }
}
