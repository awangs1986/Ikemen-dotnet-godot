using System;
using System.IO;
using MeltySynth;

namespace Ikemen.Godot;

/// <summary>Shares the parsed score and sound bank between independent synthesizers.</summary>
internal sealed class MidiMusicDecoder(MidiSequence sequence, SoundFont font, int sampleRate)
{
    internal static MidiMusicDecoder Open(byte[] data, string soundFont, int sampleRate)
    {
        using var fontFile = File.OpenRead(soundFont);
        // Like Bgm.Open, resolve and parse the bank before attempting to replace the MIDI source.
        SoundFont bank;
        try { bank = new SoundFont(fontFile); }
        catch (OverflowException error)
        {
            throw new InvalidDataException("SoundFont data exceeds the supported size.", error);
        }

        try { return new(MidiSequence.Read(data), bank, sampleRate); }
        catch (Exception error) when (error is InvalidDataException or OverflowException)
        {
            throw new RejectedMusicSource(error.Message, error);
        }
    }

    internal MidiSamplePlayer CreatePlayer()
    {
        try
        {
            var player = new MidiSamplePlayer(sequence, new Synthesizer(font, sampleRate));
            _ = player.Length;
            return player;
        }
        catch (OverflowException error)
        {
            throw new InvalidDataException("MIDI exceeds the supported PCM timeline length.", error);
        }
    }
}
