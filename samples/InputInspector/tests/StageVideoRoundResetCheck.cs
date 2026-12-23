using System;
using System.IO;
using System.IO.Compression;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Run with the repository duel.zip and a two-second WebM with audio. No GPU required.</summary>
public partial class StageVideoRoundResetCheck : Node
{
    public override void _Ready()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var args = OS.GetCmdlineUserArgs();
            ZipFile.ExtractToDirectory(args[0], folder.FullName);
            File.Copy(args[1], Path.Combine(folder.FullName, "stages/round-reset.webm"));
            Check(folder.FullName, roundTicks: 180, loop: false, reset: true);
            Check(folder.FullName, roundTicks: 12, loop: false, reset: true);
            Check(folder.FullName, roundTicks: 180, loop: true, reset: true);
            Check(folder.FullName, roundTicks: 12, loop: false, reset: false);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private void Check(string root, int roundTicks, bool loop, bool reset)
    {
        const string actor = "chars/hit-confirm/robot.def";
        const string config = "reference/config.ini";
        string label = $"video-{roundTicks}-{(loop ? 1 : 0)}-{(reset ? 1 : 0)}";
        string stage = $"stages/{label}.def";
        string basis = File.ReadAllText(Path.Combine(root, "stages/robot-duel.def"));
        File.WriteAllText(Path.Combine(root, stage), basis.Replace("resetBG = 1", $"resetBG = {(reset ? 1 : 0)}") + $$"""

            [BG Movie]
            type = video
            id = 42
            layerno = 0
            path = round-reset.webm
            loop = {{(loop ? 1 : 0)}}
            """);
        var setup = new MatchSetup(actor, actor, stage, "reference/fight.def", config, roundTicks)
        {
            MatchWins = 2,
            ModeContext = new MatchModeContext(1, 1) { Player2StartingStats = new(3, null, null, null, null) },
        };
        var definition = setup.Load(root);
        var match = definition.Start(783);
        var background = ScreenpackBackground.LoadStage(root, stage, "en");
        if (background.ResetBetweenRounds != reset || background.StageVideos.Count != 1 ||
            background.StageVideos[0].Media.Loop != loop)
            throw new InvalidDataException($"{label}: stage did not select the requested video settings.");
        var screen = new Control();
        AddChild(screen);
        var view = new GodotScreenpackBackdrop(DesktopStartup.Load(root, ["-config", config], persist: false));
        try
        {
            view.AttachStage(screen, background, null, definition.Stage);
            ulong? voice = null, first = null, previous = null;
            int? firstChange = null;
            for (int tick = 0; tick < 450 && !match.Complete; tick++)
            {
                var frame = match.Step(new(match.NextFrame, default, default));
                view.AdvanceStage(frame);
                if (frame.StageBackgroundPaused || frame.StageBackgroundLayers?[0].PlaybackTicks is not int time || time < 0)
                    continue;
                var player = screen.GetNodeOrNull<AudioStreamPlayer>("StageBackground/BackgroundVideoAudio")
                    ?? throw new InvalidOperationException($"{label}: no video audio player.");
                voice ??= player.GetInstanceId();
                if (player.GetInstanceId() != voice)
                    throw new InvalidOperationException($"{label}: stage player was replaced.");
                ulong? stream = player.Stream?.GetInstanceId();
                if (frame.Round.Number == 1)
                {
                    first ??= stream ?? throw new InvalidOperationException($"{label}: movie never started.");
                    if (stream != first) firstChange ??= time;
                    previous = stream;
                    continue;
                }

                // A loop must actually cross EOF before reset; a short round must not.
                bool longRound = roundTicks == 180;
                bool finished = longRound && !loop;
                if (frame.Round.Number != 2 || first is null ||
                    (longRound ? firstChange is not (>= 110 and <= 130) : firstChange.HasValue) ||
                    (previous is null) != finished)
                    throw new InvalidOperationException($"{label}: wrong precondition at {tick}, first change={firstChange}, prior stream={previous}.");
                if (finished ? stream is not null : stream is null || (stream != previous) != reset)
                    throw new InvalidOperationException($"{label}: wrong round-two stream at {tick}: {previous} -> {stream}.");
                GD.Print($"PASS {label}: first change={firstChange}, round 2 at {tick}, stream {previous} -> {stream}");
                return;
            }
            throw new InvalidOperationException($"{label}: no active second round.");
        }
        finally
        {
            view.ReleaseStageMedia();
            screen.QueueFree();
        }
    }
}
