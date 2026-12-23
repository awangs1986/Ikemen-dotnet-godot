// Block timing and look-behind seeking follow go-meltysynth midifile_sequencer.go
// at aca4a036cb16. See licenses/go-meltysynth-LICENSE.txt.
using System;
using MeltySynth;

namespace Ikemen.Godot;

/// <summary>Renders the MIDI sequence with the original nanosecond and synthesis block clocks.</summary>
internal sealed class MidiSamplePlayer
{
    private const long Second = MidiSequence.NanosecondsPerSecond;
    private readonly MidiSequence sequence;
    private readonly Synthesizer synth;
    private readonly long blockDuration;
    private int nextMessage;
    private int blockOffset;
    private long time;

    internal MidiSamplePlayer(MidiSequence sequence, Synthesizer synthesizer)
    {
        this.sequence = sequence;
        synth = synthesizer;
        blockDuration = DurationOf(synth.BlockSize);
        Reset();
    }

    internal int Length => FramesAt(sequence.Duration);
    internal int Position => FramesAt(time + DurationOf(blockOffset));
    internal int SampleRate => synth.SampleRate;

    internal void Reset()
    {
        synth.Reset();
        time = 0;
        nextMessage = 0;
        blockOffset = synth.BlockSize;
    }

    internal void Seek(int frame)
    {
        if (frame < 0 || frame > Length) return;
        long target = DurationOf(frame);
        bool rewind = target < time;
        if (rewind) Reset();
        if (rewind || target > time + Second)
        {
            long syncBlock = Math.Max(0, target / Second - 1) * synth.SampleRate / synth.BlockSize;
            blockOffset = 0;
            time = DurationOf(syncBlock * synth.BlockSize);
            ProcessEvents();
            synth.NoteOffAll(false);
        }
        int skip = (int)(Math.Max(0, target - time) / (double)Second * synth.SampleRate);
        Discard(skip);
    }

    internal void Discard(int count)
    {
        Span<float> scratch = stackalloc float[512];
        while (count > 0)
        {
            int available = Math.Min(count, scratch.Length);
            Render(scratch[..available], scratch[..available]);
            count -= available;
        }
    }

    internal void Render(Span<float> left, Span<float> right)
    {
        int offset = 0;
        while (offset < left.Length)
        {
            if (blockOffset == synth.BlockSize)
            {
                ProcessEvents();
                blockOffset = 0;
                time += blockDuration;
            }
            int count = Math.Min(left.Length - offset, synth.BlockSize - blockOffset);
            synth.Render(left.Slice(offset, count), right.Slice(offset, count));
            blockOffset += count;
            offset += count;
        }
    }

    private void ProcessEvents()
    {
        var messages = sequence.Messages;
        while (nextMessage < messages.Count && messages[nextMessage].Time <= time)
        {
            var message = messages[nextMessage++];
            synth.ProcessMidiMessage(message.Status & 0x0F, message.Status & 0xF0, message.Data1, message.Data2);
        }
    }

    private int FramesAt(long nanoseconds)
    {
        // Split the product so long scores can be rejected by the PCM size check without overflowing.
        long seconds = nanoseconds / Second;
        return checked((int)(seconds * synth.SampleRate + nanoseconds % Second * synth.SampleRate / Second));
    }

    private long DurationOf(long frames) => frames * Second / synth.SampleRate;
}
