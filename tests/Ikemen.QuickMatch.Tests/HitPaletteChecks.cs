using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class HitPaletteChecks
{
    internal static void Run(string game, string fighter)
    {
        const string attack = "chars/hit-confirm/hit-palette.def";
        const string recipient = "chars/hit-confirm/hit-palette-override.def";
        const string stage = "stages/hit-palette.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string character = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(game, attack), character.Replace("st4 = round.cns", "st4 = hit-palette.cns"));
        File.WriteAllText(Path.Combine(game, recipient),
            character.Replace("st4 = round.cns", "st4 = round.cns\nst5 = hit-palette-override.cns"));
        File.WriteAllText(Path.Combine(folder, "hit-palette-override.cns"), """
            [Statedef -4]
            [State -4, intercept sweep]
            type = HitOverride
            trigger1 = 1
            attr = S, NA
            time = -1
            stateno = 5000
            """);
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        string sweep = File.ReadAllText(Path.Combine(folder, "round.cns"));
        const string palette = """
            palfx.time = 3
            palfx.add = 13, -6, 32
            palfx.color = 144.5
            palfx.hue = 80.25
            palfx.invertall = 1
            palfx.invertblend = 2
            """;
        const string modify = """
            [State 230, patch just the multipliers]
            type = ModifyHitDef
            trigger1 = Time = 0
            palfx.mul = 101,128,333
            """;
        const string ignored = """
            [State 230, original ModifyProjectile does not dispatch palFX.runSub]
            type = ModifyProjectile
            trigger1 = Time = 0
            id = 42
            palfx.time = 0
            """;
        const string marker = "[State 230, release]";
        string authored = sweep.Replace(marker, palette + "\n\n" + marker);
        string patched = authored.Replace(marker, modify + "\n\n" + marker);
        string shot = authored.Replace("type = HitDef", "type = Projectile\nprojanim = 230\nprojid = 42")
            .Replace("attr = S, NA", "attr = S, NP").Replace(marker, ignored + "\n\n" + marker);
        var defaults = new FighterPaletteEffect(new(13, -6, 32), new(255, 255, 255),
            144.5f / 256, 80.25f / 512, true) { InvertBlend = 2 };
        var withEdit = defaults with { Multiply = new(101, 128, 333) };
        Check(Load(authored), defaults);
        Check(Load(patched), withEdit);
        Check(Load(patched), null, guarded: true);
        Check(Load(patched, recipient), null);
        Check(Load(authored.Replace("palfx.time = 3", "palfx.time = -1")), null);
        Check(Load(shot), defaults, projectileId: 42);

        try
        {
            Load(patched.Replace("palfx.mul = 101,128,333", "palfx.mul = 101,128"));
            throw new Exception("A short ModifyHitDef palette multiplier compiled.");
        }
        catch (StateCompileException error) when (error.Diagnostic.Field == "palfx.mul") { }
        Console.WriteLine("PASS hit palette delay, defaults, partial edits, projectile, guard, override and snapshot replay");

        MatchDefinition Load(string script, string? defender = null)
        {
            File.WriteAllText(Path.Combine(folder, "hit-palette.cns"), script);
            return MatchDefinition.Load(game, attack, defender ?? fighter, stage, "reference/fight.def", "reference/config.ini");
        }

        static void Check(MatchDefinition definition, FighterPaletteEffect? expected,
            bool guarded = false, int? projectileId = null)
        {
            var match = definition.Start(783);
            for (int tick = 0; tick < 12; tick++)
            {
                var frame = match.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None,
                    guarded ? InputBits.Right : InputBits.None));
                if (frame.Player1.PaletteEffect is not null || frame.Player2.PaletteEffect is not null)
                    throw new Exception($"Palette changed before the first post-contact refresh at {tick}.");
                if (frame.Contacts is not [{ Attacker: 1, Target: 2 } contact]) continue;
                if (contact.Guarded != guarded || contact.ProjectileId != projectileId)
                    throw new Exception($"Unexpected hit palette contact: {contact}.");
                var snapshot = match.CaptureSnapshot();
                foreach (var run in new[] { match, snapshot.Restore() })
                {
                    for (int age = 1; age <= 5; age++)
                    {
                        var next = run.Step(new(run.NextFrame, default, default));
                        var wanted = age <= 3 ? expected : null;
                        if (next.Player1.PaletteEffect is not null || next.Player2.PaletteEffect != wanted)
                            throw new Exception($"Contact {contact}, age {age}: expected {wanted}, got {next.Player2.PaletteEffect}.");
                    }
                }
                return;
            }
            throw new Exception($"Missing palette contact (guard={guarded}, projectile={projectileId}).");
        }
    }
}
