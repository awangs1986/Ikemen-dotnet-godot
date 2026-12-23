using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class StageBackgroundMotionChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string actor = "chars/hit-confirm/background-motion.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = background-motion.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/background-motion.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                ModifyStageBG {
                    id: 66; index: 0;
                    velocity.x: 2.5; velocity.y: -1.25;
                    start.x: 13.25; start.y: -7.5;
                    pos.y: StageBGVar(66,0,pos.x) + 1; pos.x: 9.5, (Var(21) := 77);
                }
                ModifyStageBG { id: 999; pos.x: (Var(21) := 55); }
            }
            if InputTime(m) = 3 { ModifyStageBG { id: 66; start.y: (Var(21) := Var(21) + 1); } }
            DisplayToClipboard {
                text: "%d:%d:%d:%d:%.2f|%.3f:%.3f:%.3f:%.3f:%.3f:%.3f|%.3f:%d|%T:%T:%T";
                params: StageBGVar(-1,1,id), StageBGVar(66,0,layerno), StageBGVar(66,0,tile.x),
                    StageBGVar(66,0,tile.y), StageBGVar(66,0,delta.y),
                    StageBGVar(66,0,pos.x), StageBGVar(66,0,pos.y), StageBGVar(66,0,start.x),
                    StageBGVar(66,0,start.y), StageBGVar(66,0,velocity.x), StageBGVar(66,0,velocity.y),
                    StageBGVar(66,1,velocity.x), Var(21),
                    StageBGVar(66,0,layerno), StageBGVar(66,0,tile.x), StageBGVar(66,0,pos.x);
            }
            """);

        // Same two authoring scales as the pinned v1.0.0 probe. StageBGVar
        // converts positions to the reader's units but ModifyStageBG does not.
        Check(320, "9.500:10.500", "12.000:9.250", "13.250:-7.500:2.500:-1.250|4.000", new(12, 9.25f));
        Check(640, "4.750:2.875", "6.000:2.250", "6.625:-3.750:1.250:-0.625|2.000", new(12, 4.5f));
        Console.WriteLine("PASS StageBGVar and ModifyStageBG coordinate spaces, ordered writes, draw delay and independent snapshots");

        void Check(int width, string firstPosition, string nextPosition, string coordinates, StageBackgroundPoint nextDraw)
        {
            string stage = $"stages/background-motion-{width}.def";
            File.WriteAllText(Path.Combine(game, stage), $$"""
                [Info]
                name = Movement
                [StageInfo]
                localcoord = {{width}},{{width * 3 / 4}}
                [BG First]
                type = normal
                spriteno = 0,0
                id = 66
                layerno = -1
                tile = 2,3
                delta = 0.6,0.75
                start = 10,-2
                [BG Second]
                type = normal
                spriteno = 0,0
                id = 66
                velocity = 4,1.5
                """);
            var match = (original with { Stage = stage, Player1 = actor }).Load(game).Start(783);
            var first = Step(match, InputBits.M);
            AssertFrame(first, firstPosition, default);
            var snapshot = match.CaptureSnapshot();
            foreach (var branch in new[] { match, snapshot.Restore() })
            {
                AssertFrame(Step(branch, InputBits.M), nextPosition, nextDraw);
                var both = Step(branch, InputBits.M);
                if (both.StageBackgroundLayers is not { } edits ||
                    edits[0].Start?.Y != 1 || edits[1].Start?.Y != 1)
                    throw new Exception("Editing all matching layers must evaluate each operand once.");
            }
            AssertFrame(Step(snapshot.Restore(), InputBits.None), nextPosition, nextDraw);

            void AssertFrame(CombatFrame frame, string position, StageBackgroundPoint drawOffset)
            {
                string wanted = $"66:-1:2:3:0.75|{position}:{coordinates}:0|int32:int32:float32";
                if (frame.Player1.DebugClipboard is not [var row] || row != wanted ||
                    frame.StageBackgroundLayers is not { Count: 1 } layers || layers[0].Start != new StageBackgroundPoint(13.25f, -7.5f) ||
                    layers[0].LinearOffset != drawOffset)
                    throw new Exception($"Stage {width}, tick {frame.Frame}: expected {wanted} / {drawOffset}, got " +
                        $"{string.Join(", ", frame.Player1.DebugClipboard ?? [])} / {frame.StageBackgroundLayers?[0]}.");
            }
        }
        static CombatFrame Step(FightingMatch session, InputBits input) => session.Step(new(session.NextFrame, input, default));
    }
}
