using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TransformSpriteChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string caller = Path.Combine(folder, "transform-sprite-a.def");
        string target = Path.Combine(folder, "transform-sprite-b.def");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, caller),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = transform-sprite.zss"));
        File.WriteAllText(Path.Combine(game, target), source.Replace("localcoord = 320,240", "localcoord = 640,480")
            .Replace("anim = robot.air", "anim = transform-sprite.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = transform-sprite.cns"));
        File.WriteAllText(Path.Combine(game, folder, "transform-sprite.air"),
            File.ReadAllText(Path.Combine(game, folder, "robot.air")) + """

            [Begin Action 8832]
            0,0,1,2,1
            0,0,3,4,1
            """);
        File.WriteAllText(Path.Combine(game, folder, "transform-sprite.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                AfterImage { time: 12; length: 6; timegap: 1; framegap: 1; }
                TransformSprite { xshear: 0.25; }
                TransformSprite {
                    projection: Perspective2;
                    focallength: var(25);
                    xshear: (var(25) := var(25) + 10);
                    window: (var(25) := 2), 3, 7, 11;
                    redirectid: (P2, ID);
                }
                TransformSprite { redirectid: -999; focallength: (var(25) := 99); }
                ModifyShadow {
                    redirectid: (P2, ID); projection: perspective2; xshear: 0.5; keeptransform: 0;
                    window: -7,3,11,19; offset: 2,5;
                }
                ModifyShadow { redirectid: (P2, ID); offset: 4; window: (var(25) := 99),9; }
                ModifyReflection { projection: orthographic; focallength: 90; offset: -5,6; window: 2,4,6,8; }
                ModifyReflection { window: 0,0,0,0; }
                ModifyReflection { redirectid: -999; offset: (var(25) := 100); }
                ModifyShadow { redirectid: (P2, ID); animplayerno: 2; anim: 8832; }
                ModifyShadow { redirectid: (P2, ID); anim: 99999; animelem: 2; }
                ModifyReflection {
                    anim: S8832; animelem: 99; spriteplayerno: var(26); animplayerno: (var(26) := 2);
                }
                ModifyReflection { redirectid: -999; anim: (var(25) := 101); }
                DisplayToClipboard { text: "%d"; params: var(25); }
            }
            if InputTime(m) = 2 {
                ModifyShadow { anim: -2; }
                ModifyReflection { anim: -1; }
            }
            """);
        File.WriteAllText(Path.Combine(game, folder, "transform-sprite.cns"), """
            [Statedef -4]
            [State -4, Override shear only]
            type = TransformSprite
            trigger1 = InputTime(m) = 1
            xshear = -0.5
            """);

        var definition = (setup with { Player1 = caller, Player2 = target }).Load(game);
        var match = definition.Start(783);
        var frame = match.Step(new(match.NextFrame, InputBits.M, InputBits.M));
        var first = frame.Player1;
        var second = frame.Player2;
        float scale = first.StageScale;
        var expectedCaller = new FighterSpriteTransform(default, 0.25f, 12 * scale, FighterSpriteProjection.Perspective2);
        var expectedTarget = new FighterSpriteTransform(
            new(2 * scale * second.Facing, 3 * scale, 7 * scale * second.Facing, 11 * scale),
            -0.5f, 2048 * second.StageScale, FighterSpriteProjection.Orthographic);
        if (first.SpriteTransform != expectedCaller || second.SpriteTransform != expectedTarget ||
            first.DebugClipboard is not ["12"] || first.LocalScale == second.LocalScale)
            throw new Exception($"TransformSprite failed caller/target ownership or evaluation order: {first.SpriteTransform}, {second.SpriteTransform}.");

        if (first.ShadowStyle is not null || second.ReflectionStyle is not null ||
            second.ShadowStyle?.Transform is not { Projection: FighterSpriteProjection.Perspective2, XShear: 0.5f, KeepTransform: false } ||
            first.ReflectionStyle?.Transform is not { Projection: FighterSpriteProjection.Orthographic, FocalLength: 90 })
            throw new Exception("TransformSprite cast overrides did not retain independent fields, redirection, and orthographic mode.");

        float ratio = first.LocalScale / second.LocalScale;
        if (second.ShadowStyle is not { } shadow || first.ReflectionStyle is not { } reflection ||
            shadow.OffsetX != 4 * scale || shadow.OffsetY != 5 * scale ||
            shadow.Window != new FighterSpriteWindow(-7 * ratio, 3 * ratio, 11 * ratio, 19 * ratio) ||
            reflection.OffsetX != -5 * scale || reflection.OffsetY != 6 * scale || reflection.Window != default)
            throw new Exception("Cast offsets or windows lost redirect scale, short-packet behavior or explicit reset.");

        if (shadow.Artwork is not { Action: 8832, AnimationSlot: 2, SpriteSlot: 1, AnimationScale: 1,
                Presented: { ElementIndex: 1, Element: { OffsetX: 3, OffsetY: 4 } } } cast ||
            reflection.Artwork is not { Action: 8832, AnimationSlot: 2, SpriteSlot: 2, Library: "s",
                Presented: { ElementIndex: 0, Element: { OffsetX: 1, OffsetY: 2 } } } mirror ||
            cast.CharacterArt != definition.GetFighterArt(1) || mirror.CharacterArt != definition.GetFighterArt(2) ||
            mirror.AnimationScale != 1 / ratio || first.Action == 8832 || second.Action == 8832)
            throw new Exception("Cast AIR, element, caller SFF, selector order or foreign scale changed the body.");

        var snapshot = match.CaptureSnapshot();
        var continued = snapshot.Restore();
        var blank = continued.Step(new(continued.NextFrame, InputBits.M, default));
        if (blank.Player1.ShadowStyle?.Artwork is not { Action: -2, Presented: null } ||
            blank.Player1.ReflectionStyle is not null || blank.Player2.ShadowStyle is not null ||
            blank.Player1.Action == -2 || blank.Player1.Presented?.Element is null)
            throw new Exception("Blank casts, missing actions and restored body animation must stay distinct.");
        Console.WriteLine("PASS independent one-tick cast AIR, SFF, element, blank and redirected owner");
        CheckFollowing(match);
        CheckFollowing(snapshot.Restore());
        Console.WriteLine("PASS TransformSprite CNS/ZSS field order, redirection, pose reset and snapshot isolation");

        string probe = Path.Combine(folder, "cast-prefix.def");
        File.WriteAllText(Path.Combine(game, probe),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = cast-prefix.zss"));
        File.WriteAllText(Path.Combine(game, folder, "cast-prefix.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                ModifyShadow { anim: F8832; animplayerno: 2; spriteplayerno: 1; animelem: 2; }
                ModifyReflection { redirectid: (P2, ID); anim: F8832; animplayerno: 2; spriteplayerno: 2; }
            }
            """);
        var noAlias = (setup with { Player1 = probe, Player2 = target }).Load(game).Start(783).Step(new(0, InputBits.M, default));
        if (noAlias.Player1.ShadowStyle?.Artwork is not null || noAlias.Player2.ReflectionStyle?.Artwork is not null)
            throw new Exception("An unavailable F action silently fell back to private AIR.");
        string donor = Path.Combine(folder, "cast-prefix-donor.def");
        File.WriteAllText(Path.Combine(game, donor), File.ReadAllText(Path.Combine(game, target))
            .Replace("[Info]", "[Info]\nfightfx.prefix = \"S\""));
        var aliased = (setup with { Player1 = probe, Player2 = donor }).Load(game);
        var casts = aliased.Start(783).Step(new(0, InputBits.M, default));
        if (casts.Player1.ShadowStyle?.Artwork is not
                { Library: "s", AnimationSlot: 2, SpriteSlot: 1, Presented: { Element: { OffsetX: 3 } } } aliasedShadow ||
            casts.Player2.ReflectionStyle?.Artwork is not
                { Library: "s", AnimationSlot: 2, SpriteSlot: 2, Presented: { Element: { OffsetX: 1 } } } aliasedReflection ||
            aliasedShadow.CharacterArt != aliased.GetFighterArt(1) ||
            aliasedReflection.CharacterArt != aliased.GetFighterArt(2))
            throw new Exception("Cast F alias did not resolve through the AIR donor independently of actor and SFF.");
        Console.WriteLine("PASS FightFX F aliases for private shadow/reflection donors without unrequested fallback");

        void CheckFollowing(FightingMatch replay)
        {
            var next = replay.Step(new(replay.NextFrame, default, default));
            if (next.Player1.SpriteTransform is not null || next.Player2.SpriteTransform is not null)
                throw new Exception("TransformSprite parameters survived a subsequent active tick.");
            if (next.Player1.ReflectionStyle is not null || next.Player2.ShadowStyle is not null)
                throw new Exception("Cast window or offset leaked into the following active tick.");
            if (next.Player1.AfterImages?.Any(pose => pose.SpriteTransform == expectedCaller) != true)
                throw new Exception("The afterimage lost its recorded TransformSprite parameters.");
        }
    }
}
