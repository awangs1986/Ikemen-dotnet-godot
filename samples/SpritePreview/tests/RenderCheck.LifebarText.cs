using System;
using System.Collections;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class RenderCheck
{
    private void CheckLifebarActionText(string root, string variant)
    {
        const string fighter = "chars/hit-confirm/arity.def";
        var definition = MatchDefinition.Load(root, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1);
        var startup = DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
        var layout = new FightScreenContent(startup, definition);
        var actions = definition.FightActions ?? throw new InvalidOperationException("Fixture has no Action layout.");
        Require(actions.Sprites is null, "Text-only fixture unexpectedly relies on a HUD SFF.");
        var hud = new Node();
        AddChild(hud);
        var presenter = new GodotFightActions(hud, actions, startup, layout);
        var match = definition.Start(783);
        string[] expected = variant switch
        {
            "text-only" or "font-override" or "font-missing" => ["READY"],
            "font-identity" => ["READY", "READY", "READY"],
            "different-caption" => ["GO", "READY"],
            _ => [],
        };
        int visibleTicks = 0;
        FightingMatch? replay = null;
        for (int tick = 0; tick < 9; tick++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            var visible = frame.ScriptGameTime >= 8 ? expected : Array.Empty<string>();
            var messages = frame.LifebarActions ?? [];
            Require(messages.Select(message => message.Caption).SequenceEqual(visible),
                $"Unexpected action captions at script tick {frame.ScriptGameTime}.");
            if (replay is not null)
            {
                var restored = replay.Step(new(replay.NextFrame, InputBits.None, InputBits.None));
                Require((restored.LifebarActions ?? []).SequenceEqual(messages),
                    "Default-font text action did not restore with its original cadence.");
            }
            if (frame.ScriptGameTime == 8) replay = match.CaptureSnapshot().Restore();
            presenter.Present(frame, new(320, 240));
            var captions = (IList)ReadField(presenter, "captions")!;
            Require(captions.Count == visible.Length, $"Unexpected number of live caption rows at tick {frame.ScriptGameTime}.");
            for (int index = 0; index < visible.Length; index++)
            {
                var caption = captions[index]!;
                var clip = (Control)ReadField(caption, "clip")!;
                if (variant == "font-missing")
                {
                    Require(!clip.Visible && messages[index].CaptionFont is { Number: 90909 },
                        "A missing font must suppress only the draw, not the queued caption.");
                    continue;
                }
                var style = (ScreenpackTextStyle)ReadField(caption, "style")!;
                var actualFonts = (GodotScreenpackText)ReadField(caption, "fonts")!;
                var value = (string)ReadField(caption, "value")!;
                bool validFont = variant switch
                {
                    "font-override" => style.Font is { Index: 2, Bank: 0, Alignment: 1,
                        Red: 3, Green: 0, Blue: 255, Alpha: 128 } &&
                        System.IO.Path.GetFileName(style.Font.File) == "probe-alternate.fnt",
                    "font-identity" when index < 2 => messages[index].CaptionFont?.Red == (index == 0 ? 300 : 255)
                        && style.Font is { Index: 1, Red: 255, Green: 255, Blue: 255, Alpha: 255 },
                    _ => style.Font is { Index: 1, Bank: 0, Alignment: 0, Red: 220, Green: 210, Blue: 200 },
                };
                Require(clip.Visible && value == visible[index] && validFont && actualFonts.Measure(style, value, 1) > 0,
                    "The real HUD caption row did not resolve and measure the authored Fight DEF font.");
            }
            if (visible.Length > 0) visibleTicks++;
        }
        Require(expected.Length == 0 ? visibleTicks == 0 : visibleTicks > 1,
            "The fixture did not reach or retain its expected real caption request.");
        GD.Print($"PASS LifebarAction {variant}: actual HUD caption rows and Fight DEF font without a sprite bank");
    }
}
