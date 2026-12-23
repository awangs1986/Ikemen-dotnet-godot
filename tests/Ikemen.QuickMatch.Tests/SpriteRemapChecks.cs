using Ikemen.Core.Animation;
using Ikemen.Core.Combat;

internal static class SpriteRemapChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.Combine(game, Path.GetDirectoryName(setup.Player1)!);
        string fighter = Path.ChangeExtension(setup.Player1, ".remap.def");
        string target = Path.ChangeExtension(setup.Player1, ".remap-target.def");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, fighter), definition
            .Replace("cns = body.cns", "cns = remap-body.cns")
            .Replace("anim = robot.air", "anim = remap.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = remap.cns\nst6 = remap.zss"));
        File.WriteAllText(Path.Combine(game, target), definition
            .Replace("anim = robot.air", "anim = remap.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = remap-target.cns"));
        File.WriteAllText(Path.Combine(folder, "remap-body.cns"), File.ReadAllText(Path.Combine(folder, "body.cns")) + """

            [RemapPreset Trail]
            0,0 = 0,1
            0,1 = 11,0
            """);
        File.WriteAllText(Path.Combine(folder, "remap.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """

            [Begin Action 1896]
            Clsn2Default: 1
            Clsn2[0] = -10,-22,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(folder, "remap.cns"), """
            [Statedef -4]
            [State -4, Count active ticks]
            type = VarAdd
            trigger1 = RoundState = 2
            v = 58
            value = 1

            [State -4, Start an indefinite element]
            type = ChangeAnim
            trigger1 = var(58) = 1
            value = 1896

            [State -4, Record the selected sprite]
            type = AfterImage
            trigger1 = var(58) = 1
            time = 12
            length = 6
            timegap = 1
            framegap = 1

            [State -4, Install a one-hop mapping]
            type = RemapSprite
            trigger1 = var(58) = 1
            preset = "Trail"

            [State -4, Copy the current animation]
            type = Projectile
            trigger1 = var(58) = 1
            projanim = 100001
            projid = 11
            projremovetime = 20
            attr = S, NP
            hitflag = MAF

            [State -4, Use a separate animation]
            type = Projectile
            trigger1 = var(58) = 1
            projanim = 1896
            projid = 12
            projremovetime = 20
            attr = S, NP
            hitflag = MAF

            [State -4, Omit the source number]
            type = RemapSprite
            trigger1 = var(58) = 2
            source = 0
            dest = 0,2

            [State -4, Redirect a mapping using the caller's variable]
            type = RemapSprite
            trigger1 = var(58) = 3
            redirectid = EnemyNear, ID
            source = 0,0
            dest = 0,var(58) - 1
            """);
        File.WriteAllText(Path.Combine(folder, "remap.zss"), """
            [Statedef -2]
            if var(58) = 3 {
                RemapSprite { dest: 0,2; source: 0,0; preset: "Trail"; reset: 1; }
            }
            if var(58) = 4 {
                RemapSprite { preset: "trail"; reset: 1; }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "remap-target.cns"), """
            [Statedef -4]
            [State -4, Select a stable sprite before redirection]
            type = ChangeAnim
            trigger1 = RoundState = 2
            trigger1 = Anim != 1896
            value = 1896
            """);

        var match = (setup with { Player1 = fighter, Player2 = target }).Load(game).Start(783);
        Check(match, 1, new(0, 1), null);
        var saved = match.CaptureSnapshot();
        CheckContinuation(match);
        CheckContinuation(saved.Restore());
        Console.WriteLine("PASS CNS and ZSS RemapSprite priority, redirect, recorded sprites, projectile fallback and snapshot");

        static void CheckContinuation(FightingMatch session)
        {
            var second = Check(session, 2, new(0, 1), null);
            if (second.Player1.AfterImages?.FirstOrDefault().SpriteRemap != new SpriteNumber(0, 1))
                throw new InvalidOperationException("The second tick should display the first sprite selection in the trail.");
            Check(session, 3, new(0, 2), new(0, 2));
            var fourth = Check(session, 4, null, new(0, 2));
            if (fourth.Player1.AfterImages?.FirstOrDefault().SpriteRemap != new SpriteNumber(0, 2))
                throw new InvalidOperationException("Reset must preserve previously recorded trail sprite selections.");
        }

        static CombatFrame Check(FightingMatch session, int index, SpriteNumber? first, SpriteNumber? second)
        {
            var frame = session.Step(new(session.NextFrame, default, default));
            if (frame.Player1.Presented?.SpriteRemap != first || frame.Player2.Presented?.SpriteRemap != second ||
                frame.Player1.Animation?.Element is not { Group: 0, Number: 0 } ||
                frame.Player1.Presented?.Element is not { Group: 0, Number: 0 })
                throw new InvalidOperationException($"RemapSprite tick {index} should preserve the authored AIR and select {first} and {second}.");
            if (frame.Projectiles.Single(p => p.Id == 11).Presented?.SpriteRemap != new SpriteNumber(0, 1) ||
                frame.Projectiles.Single(p => p.Id == 12).Presented?.SpriteRemap is not null)
                throw new InvalidOperationException($"Unexpected projectile sprite selection on tick {index}.");
            return frame;
        }
    }
}
