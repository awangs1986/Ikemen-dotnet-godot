using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Probe the real source opener without asking the host or any player to start playback.</summary>
public partial class DesktopBgmOpenCheck : Node
{
    public override void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length != 5 || args[0] != "-nosound" || args[1] != "-nojoy")
                throw new ArgumentException("Use --headless --audio-driver Dummy -- -nosound -nojoy ROOT LIST NEW_JSON");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var cases = File.ReadAllLines(args[3]);
            var rows = new List<object>();
            foreach (bool muted in new[] { true, false })
            {
                var plan = modes.Open(args[2], muted ? ["-nosound", "-nojoy"] : ["-nojoy"], persist: false);
                var host = new GodotDesktopMusic(this, plan);
                var setup = host.CaptureMatchSetup();
                var probe = setup.ProbeTrack!;
                // Use a real WAV decoder for the previous transport, not injected loop/readback fields.
                var seed = new BackgroundMusicTrack("tone.wav", "tone.wav", 71, 1, 100, 900, 173, 1, -1);
                var previous = probe(seed, default);
                if (previous.Transport is not { Length: > 900 })
                    throw new InvalidDataException("Seed WAV did not open.");
                foreach (var path in cases)
                {
                    var track = new BackgroundMusicTrack(path, path == "unresolved.wav" ? null : path,
                        37, 1, 77, 800, 199, 1, 4);
                    var actual = probe(track, previous);
                    var accepted = setup.CanOpenTrack(track);
                    CombatMusicScriptState? command = null;
                    if (muted)
                    {
                        host.ApplyCombatCommands([new CombatMusicCommand.Play(seed), new CombatMusicCommand.Play(track)]);
                        command = host.CaptureScriptState();
                    }
                    rows.Add(new { muted, path, accepted, previous, actual, command });
                }
                if (host.HasOpenedTrack || GetChildCount() != 0)
                    throw new InvalidOperationException("The decoder probe should not create any voices.");
            }
            using (var output = new FileStream(args[4], FileMode.CreateNew, System.IO.FileAccess.Write))
                JsonSerializer.Serialize(output, new { native = ClassDB.ClassExists("IkemenMusicStream"), rows });
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }
}
