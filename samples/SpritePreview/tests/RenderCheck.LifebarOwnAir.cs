using System;
using System.Collections;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class RenderCheck
{
    private void CheckLifebarActionOwnAir(string root, string variant)
    {
        var definition = MatchDefinition.Load(root, "chars/hit-confirm/arity.def", "chars/hit-confirm/arity-opponent.def",
            "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 1);
        var actions = definition.FightActions ?? throw new InvalidOperationException("Fixture has no Action layout.");
        var hud = new Node();
        AddChild(hud);
        var presenter = new GodotFightActions(hud, actions, null, null);
        var match = definition.Start(783);
        FightingMatch? replay = null;
        bool invalid = variant == "invalid-redirect";
        bool redirected = variant == "redirected";
        bool ownerArt = redirected || variant == "own";
        bool animated = variant != "static-over-own";
        int side = redirected ? 2 : 1;
        var expected = ownerArt ? definition.GetFighterArt(side).Sprites : actions.Sprites;
        Require(expected is not null, "Expected real authored archive fixture missing.");
        int sampled = 0;
        for (int tick = 0; tick < 9; tick++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (replay is not null)
            {
                var copy = replay.Step(new(replay.NextFrame, InputBits.None, InputBits.None));
                Require((copy.LifebarActions ?? []).SequenceEqual(frame.LifebarActions ?? []),
                    "AIR source identity or cursor changed on snapshot restore.");
            }
            if (frame.ScriptGameTime == 8) replay = match.CaptureSnapshot().Restore();
            presenter.Present(frame, new(320, 240));
            if (frame.ScriptGameTime < 8 || invalid)
            {
                Require(frame.LifebarActions is null && hud.GetChildCount() == 0, "Invalid/unrun controller queued artwork.");
                continue;
            }
            var requested = frame.LifebarActions!.Single();
            int age = frame.ScriptGameTime - 8;
            Require(requested.Team == side && requested.AnimationTick == age && requested.UsesCharacterAnimation == ownerArt &&
                (requested.Animation == 4460) == animated &&
                (!ownerArt || ReferenceEquals(definition.GetFighterArt(side), requested.CharacterArt)), "Wrong queued AIR owner/recipient.");

            var row = ((IList)ReadField(presenter, "rows")!)[0]!;
            var front = ReadField(row, "Item2")!;
            var style = (ScreenpackSpriteStyle)ReadField(front, "style")!;
            int displayTick = (int)ReadField(front, "tick")!;
            bool transform = (bool)ReadField(front, "transformAir")!;
            var renderer = ReadField(front, "sprites")!;
            var library = ((Lazy<ScreenpackSprites?>)ReadField(renderer, "assets")!).Value!;
            var actual = library.Sample(style, displayTick, transform)?.Sprite;
            var pair = variant switch
            {
                "own" => age < 2 ? (0, 0) : (20, 1),
                "redirected" => age < 2 ? (20, 0) : (20, 2),
                _ => (0, 1),
            };
            var scale = redirected ? 0.5f : 1f;
            Require(ReferenceEquals(library.Archive, expected) && actual is not null &&
                ReferenceEquals(actual, expected!.Find(pair.Item1, pair.Item2)) &&
                style.Scale == new System.Numerics.Vector2(scale) && displayTick == age && transform == animated,
                $"Wrong real HUD SFF/AIR sample or scale at age {age}: {actual?.Group}/{actual?.Number}, {style.Scale}.");
            sampled++;
        }
        Require(invalid || sampled >= 3, "The fixture did not advance to the second authored AIR frame.");
        GD.Print($"PASS LifebarAction {variant}: exact archive, AIR cursor and receiver-root scale");
    }
}
