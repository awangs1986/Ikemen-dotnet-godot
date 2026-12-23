using System;
using System.Collections;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class RenderCheck
{
    private void CheckLifebarActionPalFx(string root, string variant)
    {
        const string fighter = "chars/hit-confirm/arity.def";
        var definition = MatchDefinition.Load(root, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1);
        var startup = DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
        var layout = new FightScreenContent(startup, definition);
        var actions = definition.FightActions ?? throw new InvalidOperationException("Fixture has no Action layout.");
        var hud = new Node();
        AddChild(hud);
        var presenter = new GodotFightActions(hud, actions, startup, layout);
        var match = definition.Start(783);
        FightingMatch? replay = null;
        int sampled = 0;
        bool caption = variant.StartsWith("caption-", StringComparison.Ordinal) && variant != "caption-invalid-redirect";

        for (int tick = 0; tick < 9; tick++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (replay is not null)
            {
                var copy = replay.Step(new(replay.NextFrame, InputBits.None, InputBits.None));
                Require((copy.LifebarActions ?? []).SequenceEqual(frame.LifebarActions ?? []),
                    "Caption palette did not restore with its original age/expiry.");
            }
            if (frame.ScriptGameTime == 8) replay = match.CaptureSnapshot().Restore();
            presenter.Present(frame, new(320, 240));
            if (frame.ScriptGameTime < 8) continue;
            if (variant == "caption-invalid-redirect")
            {
                Require(frame.LifebarActions is null && hud.GetChildCount() == 0, "Invalid redirect queued a HUD action.");
                continue;
            }

            sampled++;
            var message = frame.LifebarActions!.Single();
            int? add = caption && (frame.ScriptGameTime < 10 || variant == "caption-no-time")
                ? variant == "caption-no-time" ? 30 : 32 : null;
            Require(message.CaptionPalette?.Add.Red == add && (message.Caption is not null) == caption,
                $"Incorrect timed/retained caption PalFX at script tick {frame.ScriptGameTime}.");
            var captionRow = ((IList)ReadField(presenter, "captions")!)[0]!;
            var captionCanvas = (Control)ReadField(captionRow, "canvas")!;
            if (add is { } active)
            {
                Require(captionCanvas.Material is ShaderMaterial material &&
                    material.GetShaderParameter("add_rgb").AsVector3().IsEqualApprox(new(active / 255f, 0, 0)),
                    $"The actual caption canvas did not receive the authored additive effect at {frame.ScriptGameTime}.");
            }
            else Require(captionCanvas.Material is null, "An expired/absent palette stayed bound to the caption canvas.");

            if (variant is "caption-two-ticks" or "sprite-operands" or "air-operands")
            {
                var artRow = ((IList)ReadField(presenter, "rows")!)[0]!;
                var front = ReadField(artRow, "Item2")!;
                var artwork = (Control)ReadField(front, "canvas")!;
                Require(artwork.Material is not ShaderMaterial artworkShader ||
                    artworkShader.GetShaderParameter("add_rgb").AsVector3().IsZeroApprox(),
                    "Caption palette changed the sprite or AIR front material.");
            }
        }
        Require(variant == "caption-invalid-redirect" || sampled >= 3, "The fixture did not traverse caption expiry.");
        GD.Print($"PASS LifebarAction {variant}: native-scheduled caption material only");
    }
}
