using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Use a stock content root, a playable WAV within it and optional startup arguments after --.</summary>
public partial class PauseMusicVolumeCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var setup = modes.Open(args[0], args[2..], persist: false);
            var config = setup.Configuration;
            if (config.MaximumBackgroundMusicVolume != 100 || config.BackgroundMusicGain(100) <= config.BackgroundMusicGain(50))
                throw new Exception("Use MaxBGMVolume=100 and an audible, unsaturated mixer.");
            var music = new GodotDesktopMusic(this, setup);
            var wave = new BackgroundMusicTrack(args[1], args[1], 80, 1, 0, 0, 0, 1, -1);

            Play(80);
            Check(80);
            music.SetMatchPauseVolume(50);
            Check(40);
            music.SetMatchPauseVolume(100);
            Check(80);

            Play(200);
            Check(100);
            music.SetMatchPauseVolume(50);
            Check(50);
            Set(80);
            music.SetMatchPauseVolume(50);
            Check(80); // Already paused: no second attenuation, no change to the restore slot.
            music.SetMatchPauseVolume(100);
            Check(100);

            Set(200);
            music.SetMatchPauseVolume(50);
            Check(50);
            Play(200);
            Check(100); // New stream during pause: halve raw 200, not an already clamped 100.
            music.SetMatchPauseVolume(100);
            Check(100);
            music.SetMatchPauseVolume(50);
            Check(50);
            Play(80);
            Check(40);
            music.SetMatchPauseVolume(100);
            Check(80); // The new stream, not the previous one, owns the restore slot.

            music.SetMatchPauseVolume(50);
            music.ApplyCombatCommands([new CombatMusicCommand.Modify(60, null, null, null, null)]);
            Check(60);
            music.SetMatchPauseVolume(100);
            Check(80);
            music.SetMatchPauseVolume(0);
            Check(0, paused: true);
            music.SetMatchPauseVolume(100);
            Check(80);
            music.SetMatchPauseVolume(100, paused: true);
            Set(70);
            Check(70);
            music.SetMatchPauseVolume(100, paused: false);
            Check(80);
            Set(0);
            music.SetMatchPauseVolume(50);
            Set(30);
            music.SetMatchPauseVolume(100);
            Check(0);
            music.Stop();
            GD.Print("PASS BGM cap, pause latch, live edits, replacement, zero and full-volume pause");
            GetTree().Quit();

            void Play(int value) => music.ApplyCombatCommands([new CombatMusicCommand.Play(wave with { Volume = value })]);
            void Set(int value) => music.ApplyCombatCommands([new CombatMusicCommand.SetVolume(value)]);

            void Check(int value, bool paused = false)
            {
                var voice = GetNode<AudioStreamPlayer>("BackgroundMusic");
                var state = music.CaptureScriptState();
                float gain = (float)config.BackgroundMusicGain(value);
                if (voice.Stream is not AudioStreamWav || voice.StreamPaused != paused ||
                    !Mathf.IsEqualApprox(voice.VolumeLinear, gain) || state.Volume != value)
                    throw new Exception($"Expected BGM {value}/{gain}/{paused}, got {state.Volume}/{voice.VolumeLinear}/{voice.StreamPaused}.");
            }
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }
}
