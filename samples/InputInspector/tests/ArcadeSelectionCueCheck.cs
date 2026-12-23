using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Steps the Arcade scene's keyboard and observes its requests to the motif sound bank.</summary>
public partial class ArcadeSelectionCueCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", startup => startup);
            var startup = modes.Open(OS.GetCmdlineUserArgs()[0], [], persist: false);
            var devices = DefaultInputBindings.CreateSource(startup);
            var cues = new List<ScreenpackSoundCue>();
            ArcadeEncounter? selected = null;
            int returns = 0;
            var assets = new ScreenpackAssets(startup);
            var music = new GodotDesktopMusic(this, startup);
            var move = new ScreenpackSoundCue(17, 2);
            var random = new ScreenpackSoundCue(17, 3);
            var done = new ScreenpackSoundCue(17, 4);
            var leave = new ScreenpackSoundCue(17, 5);
            if (OS.GetCmdlineUserArgs().Contains("--roster-exit-fade"))
            {
                CheckExitFade();
                GetTree().Quit();
                return;
            }
            using (var cancelled = OpenArcade())
            {
                cancelled.Tick();
                SendKey(Key.D, true);
                cancelled.Tick();
                SendKey(Key.D, false);
                cancelled.Tick();

                // Button C both confirms and cancels in this theme. Movement and selection are processed first.
                SendKey(Key.S, true);
                Press(cancelled, Key.H);
                if (returns != 0) throw new InvalidOperationException("The roster must finish processing the pending tick before leaving.");
                cancelled.Tick(); // Poll the down/cancel refresh together.
                SendKey(Key.S, false);
                cancelled.Tick(); // Apply that refresh before asserting its cues.
                ExpectCues(move, move, random, done, leave);
                if (returns != 1 || selected is not null)
                    throw new InvalidOperationException("The authored roster cancel must return before opening a fight.");
            }
            cues.Clear();

            using var flow = OpenArcade();
            flow.Tick();
            SendKey(Key.D, true);
            flow.Tick();
            SendKey(Key.D, false);
            flow.Tick();
            ExpectCues(move);
            SendKey(Key.S, true);
            flow.Tick();
            SendKey(Key.S, false);
            flow.Tick(); // Apply the sampled Down on the next roster update.
            ExpectCues(move, move, random);
            for (int tick = 0; tick < 4; tick++)
            {
                flow.Tick();
                ExpectCues(move, move, random);
            }

            Press(flow, Key.F);
            flow.Tick();
            flow.Tick();
            ExpectCues(move, move, random, random, done);
            flow.Tick();
            flow.Tick();
            // Omitted select.bgm is seeded as a silent track (commit 29a480a2, matching defaultMotif.ini [Music]),
            // consuming one Park–Miller draw when Open() enters selection; the second shuffle draw is therefore Rider.
            if (selected?.Player != "chars/hit-confirm/rider.def")
                throw new InvalidOperationException($"After the silent select.bgm draw, the second Park–Miller shuffle draw is Rider and must be the confirmed fighter, got {selected?.Player}.");
            GD.Print("PASS Arcade roster cancel, movement, random preview cadence and confirmation on the refresh tick");

            void CheckExitFade()
            {
                using var arcade = OpenArcade();
                arcade.Tick();
                SendKey(Key.D, true);
                arcade.Tick();
                SendKey(Key.D, false);
                arcade.Tick();

                // Enter the random cell on the escape tick to anchor the subsequent draws at ticks five and ten.
                SendKey(Key.S, true);
                Press(arcade, Key.Escape);
                arcade.Tick();
                SendKey(Key.S, false);
                arcade.Tick();
                var fadeCue = new ScreenpackSoundCue(17, 6);
                if (returns != 0) throw new InvalidOperationException("A configured 10-tick roster fade must retain the selection after Escape.");
                ExpectCues(move, move, random, leave, fadeCue);

                var fade = FindChildren("ArcadeRosterExitFade", "ColorRect", true, false).OfType<ColorRect>().SingleOrDefault()
                    ?? throw new InvalidOperationException("A cancelling roster must present its authored color fade.");
                for (int elapsed = 0; elapsed < 10; elapsed++)
                {
                    var color = fade.Color;
                    if (returns != 0 || !fade.IsVisibleInTree() || color.R8 != 12 || color.G8 != 34 ||
                        color.B8 != 56 || color.A8 != elapsed * 255 / 10)
                        throw new InvalidOperationException($"Roster fade tick {elapsed} presented {color} or left selection early.");
                    if (elapsed == 3) Press(arcade, Key.Escape); // A repeated Escape must not restart the active fade.
                    arcade.Tick();
                }
                ExpectCues(move, move, random, leave, fadeCue, random, random);
                if (returns != 1 || selected is not null || fade.IsVisibleInTree())
                    throw new InvalidOperationException("The final fade tick must consume its random preview and return without starting a fight.");
                GD.Print("PASS Arcade retains the roster for ten authored color frames, including random draws on ticks five and ten");
            }

            ArcadeFlow OpenArcade()
            {
                var arcade = new ArcadeFlow(startup, devices, 1, 783,
                    _ => AddSurface(new VBoxContainer()), _ => AddSurface(new Control()),
                    assets, cues.Add, music, () => returns++,
                    (encounter, _, _, _, _) => selected = encounter, ArcadeFlow.Mode.Arcade);
                arcade.Open();
                return arcade;
            }

            void ExpectCues(params ScreenpackSoundCue[] expected)
            {
                if (!cues.SequenceEqual(expected))
                    throw new InvalidOperationException($"Expected selection cues {string.Join(", ", expected)}, got {string.Join(", ", cues)}.");
            }
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private T AddSurface<T>(T surface) where T : Control
    {
        AddChild(surface);
        return surface;
    }

    private static void Press(ArcadeFlow arcade, Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        if (!arcade.HandlePress(input)) throw new InvalidOperationException($"Arcade did not consume {key}.");
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
