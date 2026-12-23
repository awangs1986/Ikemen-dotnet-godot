using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class RenderCheck
{
    private void CheckLifebarActionAir(string root, string variant)
    {
        const string fighter = "chars/hit-confirm/arity.def";
        var definition = MatchDefinition.Load(root, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1);
        var actions = definition.FightActions ?? throw new InvalidOperationException("Fixture has no authored Action layout.");
        Require(actions.Sprites is not null && actions.Actions[4460].Elements.Count == 2, "Fixture AIR/SFF missing");
        var hud = new Node();
        AddChild(hud);
        var presenter = new GodotFightActions(hud, actions);
        var match = definition.Start(783);
        CombatFrame first;
        do
        {
            first = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (first.ScriptGameTime >= 8) break;
            presenter.Present(first, new(320, 240));
            Require(hud.GetChildCount() == 0, "An action appeared before the script call.");
        } while (match.NextFrame < 15);
        Require(first.ScriptGameTime == 8, "Fixture never reached the authored action tick.");
        bool animation = variant == "air";
        bool none = variant == "no-art";
        var replay = match.CaptureSnapshot().Restore();
        for (int age = 0; age < 4; age++)
        {
            var frame = age == 0 ? first : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (age > 0)
            {
                var restored = replay.Step(new(replay.NextFrame, InputBits.None, InputBits.None));
                Require((frame.LifebarActions ?? []).SequenceEqual(restored.LifebarActions ?? []),
                    "The action animation advanced differently after checkpoint restoration.");
            }
            presenter.Present(frame, new(320, 240));
            if (none)
            {
                Require(frame.LifebarActions is null && hud.GetChildCount() == 0,
                    "A no-art controller queued a HUD row.");
                continue;
            }
            var message = frame.LifebarActions!.Single();
            Require(message.Team == 1 && message.AnimationTick == age &&
                message.Animation == (animation ? 4460 : (int?)null), $"Incorrect queued action at age {age}: {message}.");

            // Follow the actual presenter's front canvas into the same sprite sampler used by its draw callback.
            // No GPU readback is required, and no substitute presentation implementation is used.
            var rows = (IList)ReadField(presenter, "rows")!;
            var row = rows[0]!;
            var front = ReadField(row, "Item2")!;
            var style = (ScreenpackSpriteStyle)ReadField(front, "style")!;
            int displayTick = (int)ReadField(front, "tick")!;
            bool transformAir = (bool)ReadField(front, "transformAir")!;
            var renderer = ReadField(front, "sprites")!;
            var library = ((Lazy<ScreenpackSprites?>)ReadField(renderer, "assets")!).Value!;
            var actual = library.Sample(style, displayTick, transformAir)?.Sprite;
            int expectedGroup = animation && age < 2 ? 0 : 20;
            Require(displayTick == age && transformAir == animation &&
                actual is { Number: 0 } && actual.Group == expectedGroup &&
                ReferenceEquals(actual, actions.Sprites!.Find(expectedGroup, 0)),
                $"Wrong artwork selected at age {age}: style {style}, sprite {actual?.Group}/{actual?.Number}.");
        }
        GD.Print($"PASS LifebarAction {variant}: real HUD front request, archive sampling and snapshot cadence");
    }

    private static object? ReadField(object target, string field) =>
        (target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing host field {field}.")).GetValue(target);
}
