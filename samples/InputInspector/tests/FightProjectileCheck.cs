using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

/// <summary>Samples real projectile collisions and confirms the rendered travel and removal art.</summary>
public partial class FightProjectileCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string game = args[1];
            bool clash = args.Contains("--projectile-clash-check");
            bool mirrored = args.Contains("--projectile-mirror-check");
            int Reflect(int x) => mirrored ? 320 - x : x;
            VerifyRuntime(game, clash, mirrored);
            const int groundLine = 210;
            const int projectileRow = groundLine - 15 + 3;
            const int sparkRow = groundLine - 28 + 2;
            var green = Color8(51, 209, 165);
            for (int wait = 0; wait < 120; wait++)
            {
                await DrawFrame();
                // The round introduction already draws both fighters. Anchor the samples to the spawn art.
                using var image = GetViewport().GetTexture().GetImage();
                if (!SameColor(Pixel(image, Reflect(143), projectileRow), green)) continue;
                Capture(game, 0, Reflect(143), projectileRow);
                int impact = clash ? 3 : 7;
                int sparkX = Reflect(204);
                Color firstSpark = Color8(254, 200, 40);
                Color lastSpark = Color8(245, 245, 97);
                for (int tick = 1; tick <= impact; tick++)
                {
                    await DrawFrame();
                    if (!clash && tick == impact - 1)
                        RequireColor(Capture(game, tick, sparkX, sparkRow), firstSpark, "impact spark on the contact frame");
                }
                if (!clash)
                    RequireColor(Capture(game, impact, sparkX, sparkRow), lastSpark, "impact spark's second AIR element");
                int x = clash ? 161 : Reflect(200);
                Color finishing = clash ? Color8(208, 72, 170) : Color8(226, 116, 65);
                RequireColor(Capture(game, impact, x, projectileRow), finishing, "collision animation");
                await DrawFrame();
                if (!clash && SameColor(Capture(game, impact + 1, sparkX, sparkRow), lastSpark))
                    throw new InvalidDataException("The impact spark outlived its two AIR ticks.");
                await DrawFrame();
                if (SameColor(Capture(game, impact + 2, x, projectileRow), finishing))
                    throw new InvalidDataException("The Projectile removal animation outlived its two AIR ticks.");
                GD.Print(clash ? "PASS authored Projectile mirrored clash and cancel animation"
                    : "PASS authored Projectile hit, damage, impact spark and removal frames");
                GetTree().Quit();
                return;
            }
            throw new InvalidDataException("The first in-flight sprite did not appear at the expected position.");
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyRuntime(string game, bool clash, bool mirrored)
    {
        const string robot = "chars/hit-confirm/robot.def";
        var match = MatchDefinition.Load(game, robot, robot, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").Start(783);
        var observations = new List<object>();
        string? failure = null;
        int owner = mirrored ? 2 : 1;
        int target = mirrored ? 1 : 2;
        int facing = mirrored ? -1 : 1;
        for (int tick = 0; tick < 10; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            var effects = frame.Projectiles;
            var sparks = frame.Explods.Where(effect => effect.Action == 933).ToArray();
            var contacts = frame.Contacts.Where(contact => contact.ProjectileId is not null).ToArray();
            observations.Add(new
            {
                frame = tick, tick = frame.Tick, life = new[] { frame.Player1.Life, frame.Player2.Life },
                states = new[] { frame.Player1.State, frame.Player2.State },
                projectiles = effects.Select(projectile => new
                {
                    slot = projectile.OwnerSlot, id = projectile.Id, status = (int)projectile.Status,
                    age = projectile.Age, hits = projectile.Hits, action = projectile.Action,
                    draw_element = projectile.Presented?.ElementIndex,
                    position = new[] { projectile.Position.X, projectile.Position.Y, projectile.Position.Z },
                    velocity = new[] { projectile.Velocity.X, projectile.Velocity.Y, projectile.Velocity.Z }, facing = projectile.Facing
                }),
                sparks = sparks.Select(spark => new
                {
                    slot = spark.OwnerSlot, id = spark.Id, action = spark.Action,
                    draw_element = spark.Presented.ElementIndex, age = spark.Age + 1,
                    position = new[] { spark.Position.X, spark.Position.Y, spark.Position.Z },
                    facing = spark.Facing, layer = spark.Layer, priority = spark.Priority
                }),
                contacts = contacts.Select(contact => new { contact.Attacker, contact.Target, contact.Guarded, contact.ProjectileId })
            });
            int collision = clash ? 2 : 6;
            int expectedCount = tick < collision + 3 ? (clash ? 2 : 1) : 0;
            if (effects.Count != expectedCount) failure ??= $"frame {tick}: expected {expectedCount} projectiles, got {effects.Count}.";
            if (tick == collision && !clash && (contacts.Length != 1 || contacts[0].Attacker != owner
                || contacts[0].Target != target || contacts[0].ProjectileId != 26 || contacts[0].Guarded))
                failure ??= $"frame {tick}: expected a projectile contact from P{owner} to P{target}.";
            else if ((clash || tick != collision) && contacts.Length != 0)
                failure ??= $"frame {tick}: unexpected Projectile contact.";
            var attackingFighter = mirrored ? frame.Player2 : frame.Player1;
            var defendingFighter = mirrored ? frame.Player1 : frame.Player2;
            if (attackingFighter.Life != 130 || defendingFighter.Life != (clash || tick <= collision ? 130 : 100))
                failure ??= $"frame {tick}: Projectile damage did not respect its owner and hit frame.";
            if (!clash && tick >= collision && tick < collision + 2)
            {
                var spark = sparks.Length == 1 ? sparks[0] : null;
                if (spark is null || spark.Id != -1 || !spark.FightEffects || spark.Layer != 1 ||
                    spark.OwnerSlot != owner || spark.Position != new CombatVector(42 * facing, -28, 0) ||
                    spark.Facing != facing || spark.Presented.ElementIndex != tick - collision)
                    failure ??= $"frame {tick}: unexpected Projectile impact spark {spark}.";
            }
            else if (sparks.Length != 0)
                failure ??= $"frame {tick}: unexpected Projectile impact spark.";
            if (effects.Count == 0) continue;
            var leading = effects[0];
            float expectedX = (-22 + Math.Min(tick, collision) * 10) * facing;
            var status = tick < collision ? ProjectileStatus.Active : clash ? ProjectileStatus.Cancelled : ProjectileStatus.Hit;
            int action = tick <= collision ? 930 : clash ? 932 : 931;
            if (leading.OwnerSlot != owner || leading.Id != 26 || leading.Position.X != expectedX || leading.Position.Y != -15
                || leading.Status != status || leading.Action != action)
                failure ??= $"frame {tick}: unexpected Projectile lifecycle sample {leading}.";
            if (clash && effects.Count == 2 && (effects[1].OwnerSlot != 2 || effects[1].Facing != -1
                || effects[1].Position.X != -expectedX || effects[1].Status != status))
                failure ??= $"frame {tick}: mirrored Projectile clash changed the second owner.";
            if (attackingFighter.Hit.MoveHit != 0)
                failure ??= $"frame {tick}: a Projectile incorrectly set the owner's ordinary MoveHit.";
        }
        File.WriteAllText(Path.Combine(game, "projectile-trace.json"), JsonSerializer.Serialize(observations));
        if (failure is not null) throw new InvalidDataException(failure);
    }

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private Color Capture(string game, int tick, int x, int y)
    {
        using var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(Path.Combine(game, $"projectile-{tick}.png"));
        if (error != Error.Ok) throw new IOException($"Unable to save Projectile frame {tick}: {error}.");
        return Pixel(image, x, y);
    }

    private static Color Pixel(Image image, int x, int y) =>
        image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static Color Color8(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

    private static bool SameColor(Color a, Color b) =>
        Math.Abs(a.R8 - b.R8) <= 1 && Math.Abs(a.G8 - b.G8) <= 1 && Math.Abs(a.B8 - b.B8) <= 1;

    private static void RequireColor(Color actual, Color expected, string checkpoint)
    {
        if (!SameColor(actual, expected))
            throw new InvalidDataException($"Expected {checkpoint} color {expected}, got {actual}.");
    }
}
