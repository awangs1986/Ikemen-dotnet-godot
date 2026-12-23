using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodArtChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-art-first.def";
        const string donor = "chars/hit-confirm/explod-art-second.def";
        const string fight = "reference/explod-art.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        string air = File.ReadAllText(Path.Combine(folder, "robot.air"));
        File.WriteAllText(Path.Combine(game, actor), source.Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("anim = robot.air", "anim = explod-art-first.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-art.zss"));
        File.WriteAllText(Path.Combine(game, donor), source.Replace("localcoord = 320,240", "localcoord = 640,480")
            .Replace("anim = robot.air", "anim = explod-art-second.air"));
        File.WriteAllText(Path.Combine(folder, "explod-art-first.air"), air + "\n[Begin Action 8860]\n0,0,10,0,30\n");
        File.WriteAllText(Path.Combine(folder, "explod-art-second.air"), air + "\n[Begin Action 8860]\n0,0,20,0,30\n");
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Files]", "[Files]\nfightfx.air = explod-art.air\nfightfx.sff = explod-art.sff"));
        File.Copy(Path.Combine(folder, "robot.sff"), Path.Combine(game, "reference/explod-art.sff"), true);
        File.WriteAllText(Path.Combine(game, "reference/explod-art.air"), "[Begin Action 8860]\n0,0,30,0,30\n");
        File.WriteAllText(Path.Combine(folder, "explod-art.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 91; anim: S8860; animplayerno: 2; removetime: -1; }
                Explod { id: 92; anim: 8860; spriteplayerno: 2; ownpal: 1; removetime: -1; }
                Explod { id: 93; redirectid: (P2,ID); anim: 8860; spriteplayerno: 1; removetime: -1; }
                Explod { id: 94; anim: 8860; animplayerno: 8; removetime: -1; }
                Explod { id: 95; anim: F8860; animplayerno: 2; spriteplayerno: 2; removetime: -1; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 91; anim: 8860; spriteplayerno: Var(27); animplayerno: (Var(27) := 2); }
                ModifyExplod { id: 92; anim: 8860; }
                ModifyExplod { id: 93; redirectid: (P2,ID); anim: 8860; animplayerno: 1; }
                ModifyExplod { id: 999; animplayerno: (Var(27) := 7); anim: (Var(27) := 99); }
                ModifyExplod { id: 999; bindtime: 0; spriteplayerno: (Var(27) := 98); anim: 8860; }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 91; anim: 8861; spriteplayerno: 8; }
                ModifyExplod { id: 92; animplayerno: 2; spriteplayerno: 2; }
            }
            if InputTime(m) = 4 {
                ModifyExplod { id: 91; anim: 8860; animplayerno: -1; spriteplayerno: 0; }
                ModifyExplod { id: 92; anim: 8861; }
            }
            if InputTime(m) = [1,3] {
                DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d:%d:%d:%d:%d";
                    params: ExplodVar(91,0,animplayerno), ExplodVar(91,0,spriteplayerno), ExplodVar(91,0,anim),
                        ExplodVar(92,0,animplayerno), ExplodVar(92,0,spriteplayerno),
                        (P2,ExplodVar(93,0,animplayerno)), (P2,ExplodVar(93,0,spriteplayerno)),
                        ExplodVar(95,0,animplayerno), ExplodVar(95,0,spriteplayerno), Var(27); }
            }
            """);

        var match = (setup with { Player1 = actor, Player2 = donor, Fight = fight }).Load(game).Start(783);
        var first = Step(match);
        Check(first, "2:1:8860:1:2:2:1:0:0:0");
        CheckArt(first, 91, 1, null, 20, 1);
        CheckArt(first, 92, 1, 2, 10, .5f);
        CheckArt(first, 93, 2, 1, 20, 2);
        if (first.Explods.Any(e => e.Id == 94) ||
            first.Explods.Single(e => e.Id == 95) is not { FightEffects: true, ForeignSpriteSlot: null, Presented.Element.OffsetX: 30 })
            throw new Exception("Invalid Explod owner fell back silently or common AIR did not select FightFX.");

        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            var second = Step(run);
            Check(second, "2:2:8860:1:1:1:2:0:0:7");
            CheckArt(second, 91, 1, 2, 20, .5f);
            CheckArt(second, 92, 1, null, 10, 1);
            CheckArt(second, 93, 2, null, 10, 1);
            var third = Step(run);
            Check(third, "1:8:8861:1:1:1:2:0:0:7");
            CheckArt(third, 91, 1, 2, 20, .5f);
            CheckArt(third, 92, 1, null, 10, 1);
            var fourth = Step(run);
            CheckArt(fourth, 91, 1, null, 10, 1);
            if (fourth.Explods.Any(e => e.Id == 92))
                throw new Exception("An unavailable AIR action retained the old Explod.");
        }
        Console.WriteLine("PASS Explod independent AIR/SFF, FightFX, redirects, selector ordering and invalid changes");

        static CombatFrame Step(FightingMatch match) => match.Step(new(match.NextFrame, InputBits.M, default));

        static void Check(CombatFrame frame, string row)
        {
            if (frame.Player1.DebugClipboard is not [var actual] || actual != row)
                throw new Exception($"Wrong Explod source on frame {frame.Frame}: expected {row}, got {string.Join(", ", frame.Player1.DebugClipboard ?? [])}.");
        }

        static void CheckArt(CombatFrame frame, int id, int owner, int? foreign, int x, float scale)
        {
            var effect = frame.Explods.Single(e => e.Id == id);
            if (effect.OwnerSlot != owner || effect.ForeignSpriteSlot != foreign || effect.FightEffects ||
                effect.Presented.Element?.OffsetX != x || effect.Scale.X != scale || effect.Scale.Y != scale)
                throw new Exception($"Wrong art for {id} at {frame.Frame}: owner {effect.OwnerSlot}, foreign {effect.ForeignSpriteSlot}, " +
                    $"x {effect.Presented.Element?.OffsetX}, scale {effect.Scale}.");
        }
    }
}
