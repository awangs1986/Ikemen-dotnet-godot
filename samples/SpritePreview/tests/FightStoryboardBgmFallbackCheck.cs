using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class FightStoryboardBgmFallbackCheck : Node
{
    public override void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            var startup = DesktopStartup.Load(args[0], ["-config", "reference/config.ini"], false);
            var definitions = MatchDefinition.Load(args[0], "chars/kfm/kfm.def", "chars/kfm/kfm.def",
                "stages/kfm.def", "data/fight.def", config: "reference/config.ini", motifDefinition: "data/ikemen1/system.def");
            var match = definitions.StartLive(123);
            match.SetFightStoryboardLoader(path => ScreenpackStoryboard.LoadFightScript(startup, path));
            var audio = new GodotDesktopMusic(this, startup);
            var batch = new GodotAudioStartBatch();
            BackgroundMusicTrack? submittedStage = null;
            string? prior = null, atEntry = null, afterExit = null;
            bool priorPlaying = false, entryPlaying = false, afterPlaying = false;
            int entry = -1, exit = -1;
            for (int tick = 0; tick < 380; tick++)
            {
                CombatFrame frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                // Same reference-change gate as InputInspector VersusBattle.
                var nextStage = !ReferenceEquals(submittedStage, match.StageMusic) ? match.StageMusic : null;
                submittedStage = match.StageMusic;
                audio.PresentCombatMusic(frame, nextStage, batch);
                var active = audio.CaptureScriptState().FileName;
                bool playing = GetChildren().OfType<AudioStreamPlayer>().Any(node => node.Playing);
                if (frame.Storyboard is { } overlay)
                {
                    if (entry < 0)
                    {
                        entry = match.GameTime;
                        atEntry = active;
                        entryPlaying = playing;
                        GD.Print($"fight-story-entry game={entry}; track={atEntry ?? "<none>"}; playing={entryPlaying}; request={overlay.StartedTrack?.FileName ?? "<none>"}");
                    }
                    if (overlay.Playback is null) exit = match.GameTime;
                }
                else if (entry < 0)
                {
                    prior = active;
                    priorPlaying = playing;
                }
                if (exit >= 0 && match.GameTime >= exit + 12)
                {
                    afterExit = active;
                    afterPlaying = playing;
                    break;
                }
            }
            GD.Print($"fight-story-result {args[1]} stop={args[2]}; prior={prior ?? "<none>"}/{priorPlaying}; entry={entry}/{atEntry ?? "<none>"}/{entryPlaying}; exit={exit}/{afterExit ?? "<none>"}/{afterPlaying}");
            if (prior != "reference/stage.wav" || !priorPlaying)
                throw new InvalidOperationException("Live stage track not established before overlay.");
            if (args[1] != "uninterrupted")
            {
                bool stop = args[2] == "1";
                string? expectedDuring = args[1] switch
                {
                    "missing" => "absent.wav",
                    "valid" => "reference/overlay.wav",
                    "blank" => stop ? null : "reference/stage.wav",
                    _ => throw new ArgumentException(args[1]),
                };
                string? expectedAfter = stop ? null : expectedDuring;
                bool playingDuring = args[1] != "missing" && expectedDuring is not null;
                bool playingAfter = !stop && playingDuring;
                if (entry < 0 || exit <= entry || atEntry != expectedDuring || entryPlaying != playingDuring
                    || afterExit != expectedAfter || afterPlaying != playingAfter)
                    throw new InvalidOperationException($"Native expected entry {expectedDuring ?? "<none>"}/{playingDuring} and after {expectedAfter ?? "<none>"}/{playingAfter}.");
            }
            else if (entry >= 0)
                throw new InvalidOperationException("Uninterrupted control unexpectedly started an overlay.");
            GetTree().Quit(0);
        }
        catch (Exception ex)
        {
            GD.PushError(ex.ToString());
            GetTree().Quit(1);
        }
    }
}
