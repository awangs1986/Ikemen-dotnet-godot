using System;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Godot;

public partial class LifeBarFlagsCheck : Node
{
    public override void _Ready()
    {
        try
        {
            string root = OS.GetCmdlineUserArgs()[0];
            const string normal = "chars/reference-walker/reference-walker.def";
            const string asserting = "chars/reference-walker/hidden-life.def";
            const string sprite = "chars/reference-walker/walker.sff";
            var match = MatchDefinition.Load(root, asserting, normal, "stages/reference-flat.def",
                "reference/fight.def", "reference/config.ini").Start(783);
            var parent = new Node2D();
            AddChild(parent);
            var archive = IndexedSpriteArchive.Decode(File.ReadAllBytes(Path.Combine(root, sprite)), sprite);
            var actions = new AirActionTable();
            var layout = new FightLifeBarLayout(default, new(0, 100), default, false, [], [new(0, null)], null);
            var definition = new FightScreenLifeBars(new(320, 240), archive, actions, layout, layout)
            {
                Players = [(1, layout), (2, layout), (3, layout)],
                Guard = new(layout, layout)
            };
            var hud = new GodotFightLifeBars(parent, definition);
            CombatFrame Next(FightingMatch m) => m.Step(new(m.NextFrame, default, default));
            CombatFrame Active(FightingMatch m)
            {
                for (int index = 0; index < 400; index++)
                {
                    var frame = Next(m);
                    if (frame.Player1.DebugClipboard is ["0"]) return frame;
                }
                throw new InvalidOperationException("Waiting for the first live tick.");
            }
            var opening = Active(match);
            Check(opening, false);
            Check(Next(match), true);
            var branch = match.CaptureSnapshot().Restore();
            var shown = Next(match);
            Check(shown, false);
            Check(Next(branch) with { Frame = shown.Frame + 1 }, false);
            var hidden = shown.Player1 with { Slot = 3, Tag = new(3, 0, false), HideLifeBar = true };
            var tag = shown with
            {
                Frame = shown.Frame + 2,
                Player1 = shown.Player1 with { Tag = new(3, 1, true) },
                Partners = [hidden]
            };
            Present(tag, false, true, true, true);
            Present(tag with { HideBars = true }, false, false, false, false);
            Present(tag, false, true, true, true);
            GD.Print("PASS NoLifeBarDisplay hides the scripted fighter life meter, follows Tag order, and clears without hiding guard");
            GetTree().Quit();

            void Check(CombatFrame frame, bool hidden)
            {
                if (frame.Player1.HideLifeBar != hidden || frame.Player2.HideLifeBar ||
                    frame.Player1.DebugClipboard is not [var flag] || flag != (hidden ? "1" : "0"))
                    throw new InvalidOperationException($"NoLifeBarDisplay at tick {frame.Tick}: expected {hidden}.");
                Present(frame, !hidden, true, false, true);
            }

            void Present(CombatFrame frame, bool first, bool second, bool partner, bool guard)
            {
                frame = frame with
                {
                    Player1 = frame.Player1 with { GuardMeter = new(500, 1000, false) },
                    // Both guard slots should remain displayed, including the active Tag member.
                    Player2 = frame.Player2 with { GuardMeter = new(500, 1000, false) },
                    Partners = frame.Partners is [var p] ? [p with { GuardMeter = new(500, 1000, false) }] : null
                };
                hud.Present(frame, new(640, 480));
                if (((Node2D)parent.GetChild(0)).Visible != first ||
                    ((Node2D)parent.GetChild(1)).Visible != second ||
                    ((Node2D)parent.GetChild(2)).Visible != partner ||
                    ((Node2D)parent.GetChild(3)).Visible != guard ||
                    ((Node2D)parent.GetChild(4)).Visible != guard)
                    throw new InvalidOperationException($"Life/guard visibility at tick {frame.Tick}.");
            }
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
