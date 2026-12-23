using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FightFxAnimationPrefixChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/fx-animation.def";
        const string donor = "chars/hit-confirm/fx-donor.def";
        const string fight = "reference/fx-animation-fight.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        var character = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, actor), character
            .Replace("[Info]", "[Info]\nikemenversion = 1.0\nfightfx.prefix = \"s\"")
            .Replace("anim = robot.air", "anim = fx-animation.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = fx-animation.zss"));
        File.WriteAllText(Path.Combine(game, donor), character
            .Replace("[Info]", "[Info]\nfightfx.prefix = probe")
            .Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(folder, "fx-animation.air"),
            File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n[Begin Action 8711]\n0,0,10,0,30\n");
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Files]", "[Files]\nfx1 = fx-animation-pack.def"));
        File.Copy(Path.Combine(folder, "robot.sff"), Path.Combine(game, "reference/fx-animation.sff"), true);
        File.WriteAllText(Path.Combine(game, "reference/fx-animation-pack.def"),
            "[Info]\nprefix = probe\nlocalcoord = 320,240\nfx.scale = 3\n[Files]\nair = fx-animation.air\nsff = fx-animation.sff\n");
        File.WriteAllText(Path.Combine(game, "reference/fx-animation.air"), "[Begin Action 8711]\n0,0,30,0,30\n");
        File.WriteAllText(Path.Combine(folder, "fx-animation.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 91; anim: F8711; spriteplayerno: 2; removetime: -1; }
                Explod { id: 92; anim: F8711; animplayerno: 2; removetime: -1; }
                Explod { id: 93; anim: S8711; removetime: -1; }
                Projectile { projid: 94; projanim: F8711; offset: 0,-30; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 91; anim: F8711; animplayerno: 2; }
                ModifyExplod { id: 92; anim: F8711; }
            }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d"; params:
                    ExplodVar(91,0,animplayerno), ExplodVar(91,0,spriteplayerno),
                    ExplodVar(92,0,animplayerno), ExplodVar(92,0,spriteplayerno),
                    ExplodVar(93,0,animplayerno), ExplodVar(93,0,spriteplayerno); }
            }
            """);
        var match = (setup with { Player1 = actor, Player2 = donor, Fight = fight }).Load(game).Start(783);
        var first = Step(match, 91, 92);
        if (first.Projectiles.Single(p => p.Id == 94) is not { FightEffects: false, EffectLibrary: null } shot ||
            shot.Presented?.Element?.OffsetX != 10)
            throw new Exception("F-prefixed projectile ignored the owner's private AIR alias.");
        var branch = match.CaptureSnapshot().Restore();
        Step(match, 92, 91);
        Step(branch, 92, 91);
        Console.WriteLine("PASS FightFX animation aliases use AIR donor, preserve script owners, resolve private SFF and survive ModifyExplod/restore");

        static CombatFrame Step(FightingMatch run, int localId, int sharedId)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default));
            var local = frame.Explods.Single(e => e.Id == localId);
            var shared = frame.Explods.Single(e => e.Id == sharedId);
            var own = frame.Explods.Single(e => e.Id == 93);
            int? sprite = localId == 91 ? 2 : null;
            if (frame.Player1.DebugClipboard is not ["0:0:0:0:1:1"] ||
                local.FightEffects || local.ForeignSpriteSlot != sprite || local.Presented.Element?.OffsetX != 10 ||
                local.Scale.X != (sprite == 2 ? .5f : 1) ||
                shared is not { FightEffects: true, EffectLibrary: "probe", ForeignSpriteSlot: null, Scale.X: 3 } ||
                shared.Presented.Element?.OffsetX != 30 || own.FightEffects || own.Presented.Element?.OffsetX != 10)
                throw new Exception($"Wrong FightFX alias on frame {frame.Frame}: {frame.Player1.DebugClipboard?.FirstOrDefault()}, {local}, {shared}.");
            return frame;
        }
    }
}
