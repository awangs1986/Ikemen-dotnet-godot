// Ikemen GO v1.0.0 bytecode.go storyboard and motif.go Motif.step.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;

namespace Ikemen.Core.Combat;

public sealed record FightStoryboardFrame(long Serial, ScreenpackStoryboard Definition, StoryboardPlayback? Playback,
    BackgroundMusicTrack? StartedTrack, IReadOnlyList<StoryboardSound> Sounds, bool StopMusic);

public sealed partial class FightingMatch
{
    private Func<string, ScreenpackStoryboard?>? loadFightStoryboard;
    private ScreenpackStoryboard? fightStoryboardDefinition;
    private StoryboardPlayback? fightStoryboard;
    private FightStoryboardFrame? storyboardFrame;
    private long storyboardSerial;
    private InputBits storyboardSkip, storyboardCancel, storyboardButtons;
    private bool storyboardMusicStarted;

    /// <summary>Supplies the desktop content resolver; playback and time remain in the match snapshot.</summary>
    public void SetFightStoryboardLoader(Func<string, ScreenpackStoryboard?> load) => loadFightStoryboard = load;

    /// <summary>The current battle sample ran the storyboard's UI input pass, even if it ended the scene.</summary>
    public bool SampledFightStoryboard => storyboardFrame is not null;

    private void StartFightStoryboard(string path)
    {
        if (loadFightStoryboard is null) return;
        var authored = loadFightStoryboard(path) ??
            throw new InvalidDataException($"{path}: fight storyboard must contain a valid start scene.");
        // Go runs Storyboard.reset inside the controller, before later combat music commands
        // and before the storyboard's first scene can start its own track.
        if (authored.StopMusic) RequestMusic(new CombatMusicCommand.Stop());
        fightStoryboardDefinition = authored;
        fightStoryboard = new(authored);
        storyboardSerial++;
        storyboardSkip = ParseStoryboardButtons(authored.SkipKeys);
        storyboardCancel = ParseStoryboardButtons(authored.CancelKeys);
        storyboardMusicStarted = false;
    }

    private void AdvanceFightStoryboard(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners)
    {
        var held = input.Player1 | input.Player2;
        if (partners is not null)
            foreach (var partner in partners) held |= partner.Buttons;
        var pressed = held & ~storyboardButtons;
        storyboardButtons = held;
        storyboardFrame = null;
        if (fightStoryboard is not { Active: true } playing || fightStoryboardDefinition is not { } definition) return;
        // Go steps the UI command lists in both Motif.step and Storyboard.step.
        // In a battle storyboard the raw menu button is no longer a fresh edge.
        pressed &= ~InputBits.M;
        var music = playing.Time == 0 ? playing.Scene.Music : null;
        // A named replacement counts even when the file is missing. A blank scene does not.
        storyboardMusicStarted |= music is { FileName.Length: > 0 };
        var command = definition.CanCancel && (pressed & storyboardCancel) != 0 ? StoryboardCommand.Cancel :
            definition.CanSkip && (pressed & storyboardSkip) != 0 ? StoryboardCommand.SkipScene : StoryboardCommand.None;
        playing.Advance(command);
        storyboardFrame = new(storyboardSerial, definition, playing.Active ? playing.Copy() : null,
            music, playing.StartedSounds, !playing.Active && definition.StopMusic && storyboardMusicStarted);
        if (!playing.Active)
        {
            fightStoryboard = null;
            fightStoryboardDefinition = null;
        }
    }

    private static InputBits ParseStoryboardButtons(string keys)
    {
        InputBits result = InputBits.None;
        foreach (string key in keys.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            result |= key switch
            {
                "U" => InputBits.Up, "D" => InputBits.Down, "L" or "B" => InputBits.Left, "R" or "F" => InputBits.Right,
                "a" => InputBits.A, "b" => InputBits.B, "c" => InputBits.C, "x" => InputBits.X, "y" => InputBits.Y,
                "z" => InputBits.Z, "s" => InputBits.S, "d" => InputBits.D, "w" => InputBits.W, "m" => InputBits.M,
                _ => InputBits.None,
            };
        return result;
    }
}
