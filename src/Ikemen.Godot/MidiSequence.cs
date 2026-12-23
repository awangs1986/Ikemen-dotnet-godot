// MIDI event timing follows go-meltysynth midifile.go at aca4a036cb16.
// See licenses/go-meltysynth-LICENSE.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Ikemen.Godot;

internal sealed class MidiSequence
{
    internal readonly record struct Message(long Time, byte Status, byte Data1, byte Data2);

    private readonly record struct TrackEvent(int Tick, byte Status, byte Data1 = 0, byte Data2 = 0, int Tempo = 0);

    internal const long NanosecondsPerSecond = 1_000_000_000;
    internal long Duration { get; }
    internal IReadOnlyList<Message> Messages { get; }

    private MidiSequence(long duration, List<Message> messages)
    {
        Duration = duration;
        Messages = messages;
    }

    internal static MidiSequence Read(ReadOnlySpan<byte> bytes)
    {
        var file = new MidiReader(bytes);
        var header = file.Chunk("MThd"u8);
        if (header.Remaining != 6) throw new InvalidDataException("Invalid MIDI header size.");
        int format = header.UInt16();
        int tracks = header.UInt16();
        int resolution = header.UInt16();
        if (format > 1 || tracks == 0 || resolution is 0 or > short.MaxValue)
            throw new InvalidDataException("Expected format 0 or 1 MIDI with a positive division in ticks per quarter note.");
        if (tracks > file.Remaining / 12)
            throw new InvalidDataException("MIDI track count exceeds the available data.");

        var pending = new PriorityQueue<(List<TrackEvent> Track, int Index), (int Tick, int Track)>();
        for (int track = 0; track < tracks; track++)
        {
            List<TrackEvent> events = ReadTrack(file.Chunk("MTrk"u8));
            pending.Enqueue((events, 0), (events[0].Tick, track));
        }

        var messages = new List<Message>();
        long now = 0;
        int previousTick = 0;
        double tempo = 120;
        while (pending.TryDequeue(out var cursor, out var priority))
        {
            TrackEvent next = cursor.Track[cursor.Index];
            try
            {
                // Each merged event truncates its own delta to whole nanoseconds, including end-of-track.
                double elapsed = 60.0 / (resolution * tempo) * (next.Tick - previousTick);
                double deltaNs = NanosecondsPerSecond * elapsed;
                if (!double.IsFinite(deltaNs) || deltaNs < long.MinValue || deltaNs > long.MaxValue)
                    throw new InvalidDataException("MIDI timing overflow.");
                now = checked(now + (long)deltaNs);
            }
            catch (OverflowException error)
            {
                throw new InvalidDataException("MIDI timing overflow.", error);
            }
            previousTick = next.Tick;
            if (next.Tempo != 0)
                tempo = 60_000_000.0 / next.Tempo;
            else if (next.Status < 0xF0)
                messages.Add(new(now, next.Status, next.Data1, next.Data2));

            int index = cursor.Index + 1;
            if (index < cursor.Track.Count)
                pending.Enqueue((cursor.Track, index), (cursor.Track[index].Tick, priority.Track));
        }
        return new(now, messages);
    }

    private static List<TrackEvent> ReadTrack(MidiReader track)
    {
        var events = new List<TrackEvent>();
        int tick = 0;
        byte runningStatus = 0;
        while (track.Remaining > 0)
        {
            try { tick = checked(tick + track.Variable()); }
            catch (OverflowException error) { throw new InvalidDataException("MIDI timing overflow.", error); }
            byte first = track.Byte();
            if (first >= 0xF0)
            {
                runningStatus = 0;
                if (first == 0xFF)
                {
                    byte type = track.Byte();
                    ReadOnlySpan<byte> payload = track.Take(track.Variable());
                    if (type == 0x2F && payload.Length == 0)
                    {
                        events.Add(new(tick, 0xFF));
                        return events;
                    }
                    if (type == 0x2F) throw new InvalidDataException("Invalid MIDI end-of-track event.");
                    if (type == 0x51)
                    {
                        if (payload.Length != 3) throw new InvalidDataException("Invalid MIDI tempo event.");
                        int tempo = payload[0] << 16 | payload[1] << 8 | payload[2];
                        if (tempo == 0) throw new InvalidDataException("MIDI tempo must be positive.");
                        events.Add(new(tick, 0xFF, Tempo: tempo));
                    }
                }
                else if (first is 0xF0 or 0xF7) track.Take(track.Variable());
                else throw new InvalidDataException("Unsupported MIDI system message in a track.");
                continue;
            }

            byte data1;
            if (first >= 0x80)
            {
                runningStatus = first;
                data1 = track.DataByte();
            }
            else
            {
                if (runningStatus == 0) throw new InvalidDataException("MIDI data byte has no running status.");
                data1 = first;
            }
            byte data2 = (runningStatus & 0xF0) is 0xC0 or 0xD0 ? (byte)0 : track.DataByte();
            events.Add(new(tick, runningStatus, data1, data2));
        }
        throw new InvalidDataException("MIDI track has no end-of-track event.");
    }

    private ref struct MidiReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> rest = bytes;

        internal int Remaining => rest.Length;

        internal ReadOnlySpan<byte> Take(int length)
        {
            if (length < 0 || length > rest.Length) throw new InvalidDataException("Truncated MIDI data.");
            var value = rest[..length];
            rest = rest[length..];
            return value;
        }

        internal MidiReader Chunk(ReadOnlySpan<byte> type)
        {
            if (!Take(4).SequenceEqual(type)) throw new InvalidDataException("Unexpected MIDI chunk type.");
            return new(Take(BinaryPrimitives.ReadInt32BigEndian(Take(4))));
        }

        internal byte Byte() => Take(1)[0];
        internal int UInt16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

        internal byte DataByte()
        {
            byte value = Byte();
            if (value >= 0x80) throw new InvalidDataException("Invalid MIDI channel data byte.");
            return value;
        }

        internal int Variable()
        {
            int result = 0;
            for (int i = 0; i < 4; i++)
            {
                byte value = Byte();
                result = result << 7 | (value & 0x7F);
                if (value < 0x80) return result;
            }
            throw new InvalidDataException("Invalid variable-length MIDI number.");
        }
    }
}
