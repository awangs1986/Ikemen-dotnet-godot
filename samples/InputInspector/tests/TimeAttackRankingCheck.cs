using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class TimeAttackRankingCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var root = OS.GetCmdlineUserArgs()[0];
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", startup => startup);
            var startup = modes.Open(root, [], persist: false);
            var devices = DefaultInputBindings.CreateSource(startup);
            var assets = new ScreenpackAssets(startup);
            var roster = SelectRoster.Load(startup);
            var names = new List<string>();
            var cues = new List<ScreenpackSoundCue>();

            var activity = new Ikemen.Core.Combat.MatchMotifActivity();
            var (entry, surface) = Open(1);
            Assert(activity.Hiscore && !activity.Menu && !activity.Challenger,
                "Opening the ranking did not activate only the Hiscore motif.");
            Press(entry, Key.Down);
            Press(entry, Key.Z);
            Press(entry, Key.Down);
            Press(entry, Key.Z);
            Press(entry, Key.Z);
            Press(entry, Key.Up);
            Press(entry, Key.Z);
            Assert(names.Count == 0, "Name was saved before the third glyph was confirmed.");
            Press(entry, Key.Z);
            Assert(names is ["BAA"], "Down, Backspace and final confirmation must persist exactly BAA.");
            Assert(cues.Count == 8 && cues[0] == new ScreenpackSoundCue(100, 0)
                && cues[3] == new ScreenpackSoundCue(100, 2) && cues[7] == new ScreenpackSoundCue(100, 1),
                "The original move, backspace, and confirm cues must accompany their actions.");
            Assert(activity.Hiscore, "Confirming initials cleared Hiscore before its fade.");
            Finish(entry);
            Assert(!activity.Hiscore, "Hiscore remained active after the ranking finished.");
            Assert(names.Count == 1, "The accepted initials were saved again during the result tail.");
            surface.QueueFree();

            (entry, surface) = Open(1);
            Press(entry, Key.Down);
            Press(entry, Key.Escape);
            Finish(entry);
            Assert(names.Count == 1, "Esc changed the ranking name.");
            surface.QueueFree();

            (entry, surface) = Open(1);
            Finish(entry);
            Assert(names.Count == 1, "Letting an untouched timer expire saved the initially displayed glyph.");
            surface.QueueFree();

            (entry, surface) = Open(1);
            Press(entry, Key.Down);
            Finish(entry);
            Assert(names is ["BAA", "B"], "Timeout must save an edited but unfinished name once.");
            surface.QueueFree();

            (entry, surface) = Open(-1);
            Press(entry, Key.Z);
            Finish(entry);
            Assert(names.Count == 2, "Closing the read-only ranking changed a name.");
            surface.QueueFree();

            (entry, surface) = Open(1);
            Press(entry, Key.Down);
            for (int tick = 0; tick < 9; tick++)
                Assert(!entry.Advance(), "The timer expired before its authored interval.");
            Press(entry, Key.Escape);
            Finish(entry);
            Assert(names is ["BAA", "B", "B"], "Original name entry can expire during the exit fade.");
            surface.QueueFree();

            // The public narrow row API still drives the same view, independently
            // of the published Int64 rows used by the campaign and title menu.
            var legacy = new Control();
            AddChild(legacy);
            var narrow = new GodotScreenpackTimeAttackRanking(legacy, assets,
                new ScreenpackTimeAttackRanking(startup, "arcade", "score"),
                [new("OLD", 67.25, ["kfm_zss"], 300)], -1, roster, cues.Add);
            narrow.Present(0, false, null, 0);
            legacy.QueueFree();

            (entry, surface) = Open(-1, 3800000000L);
            Press(entry, Key.Z);
            Finish(entry);
            Assert(names is ["BAA", "B", "B"], "Browsing a wide published score changed the saved initials.");
            GD.Print("PASS narrow ranking view and wide read-only table");
            GD.Print("PASS authored Time Attack initials, backspace, cancel, timeout and read-only ranking");
            GetTree().Quit();

            (TimeAttackRanking, Control) Open(int place, long score = 0)
            {
                var next = new Control();
                AddChild(next);
                next.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                new GodotScreenpackBackdrop(assets).Attach(next, "hiscorebg");
                return (new(next, startup, devices, assets, [new(score, 67.25, 0, 0, 0, "OLD", ["kfm_zss"], 0, 0)],
                    place, roster, cues.Add, names.Add, score == 0 ? null : new ScreenpackTimeAttackRanking(startup, "arcade", "score"),
                    activity: activity), next);
            }
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void Press(TimeAttackRanking screen, Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        Assert(screen.HandlePress(input), $"Ranking did not consume {key}.");
        Assert(!screen.Advance(), $"Ranking skipped its post-input fade after {key}.");
    }

    private static void Finish(TimeAttackRanking screen)
    {
        for (int tick = 0; tick < 300 && !screen.Advance(); tick++)
        {
            if (tick == 299) throw new InvalidOperationException("Ranking did not exit.");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
