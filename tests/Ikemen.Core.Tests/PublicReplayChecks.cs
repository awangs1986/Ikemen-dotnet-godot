using Ikemen.Core;
using Ikemen.Core.Replay;

static class PublicReplayChecks
{
    // Produced by the pinned Go writeReplayHeader, writeReplaySync and writeReplayInput functions.
    private const string GoReplay = """
        SUtSUExDRkcCABIBAAB7ImZvcm1hdF92ZXJzaW9uIjoyLCJzeW5jX3ZlcnNpb24iOjEsInN0cmljdCI6W3sicGF0aCI6IlZpZGVv
        LkZpZ2h0QXNwZWN0V2lkdGgiLCJ2YWx1ZSI6IjQifSx7InBhdGgiOiJFeGFtcGxlLueVjOmdoiIsInZhbHVlIjoiw6nwn5CIXHUy
        MDI4XHUyMDI5XHUwMDNjXHUwMDNlXHUwMDI2XCJcXFx0XGJcblxyXGZcdTAwMDBcdTAwMWZ/In1dLCJob3N0IjpbeyJwYXRoIjoi
        T3B0aW9ucy5MaWZlIiwidmFsdWUiOiIxMjAifV0sImNvbnRlbnRfZmluZ2VycHJpbnQiOiJzdG9jay3OlCJ9SUtSUExTWU4EAwIB
        6f///xgAgOz/AAF/ACB/AQD/7IAAAAAAAAAAAP8/ChQe9uziAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA//8FBigAAAAAAAAAAAAA
        AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAASUtSUExTWU78////EwEAAAAA
        AAAAAAAAAAAAAAAAAAAAgAAAAAYHCAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=
        """;

    public static void ReadGoHeader()
    {
        using var recording = new MemoryStream(Convert.FromBase64String(GoReplay));
        var reader = new PublicReplayReader(recording);
        var expected = OriginalHeader();
        if (reader.Header.FormatVersion != 2 || reader.Header.SyncVersion != 1
            || reader.Header.ContentFingerprint != expected.ContentFingerprint
            || !reader.Header.Strict.SequenceEqual(expected.Strict)
            || !reader.Header.Host.SequenceEqual(expected.Host))
            throw new InvalidOperationException("The original replay settings or content fingerprint changed.");
        Console.WriteLine("PASS: public replay reads the original Go header and its Unicode settings");
    }

    public static void ReadGoFrames()
    {
        using var recording = new MemoryStream(Convert.FromBase64String(GoReplay));
        var reader = new PublicReplayReader(recording);
        var slots = new ReplayControllerInput[ReplayControllerInput.ControllerCount];

        if (reader.ReadFrame(slots) != ReplayFrameReadResult.SyncMarker
            || reader.ReadSync() != new ReplaySync(0x01020304, -23))
            throw new InvalidOperationException("The first original replay synchronization did not round trip.");
        if (reader.ReadFrame(slots) != ReplayFrameReadResult.Frame || !slots.SequenceEqual(FirstFrame()))
            throw new InvalidOperationException("The first original replay frame changed signed axes or slot order.");
        if (reader.ReadFrame(slots) != ReplayFrameReadResult.Frame || slots.Any(input => input != default))
            throw new InvalidOperationException("The neutral original replay frame inherited prior inputs.");
        if (reader.ReadFrame(slots) != ReplayFrameReadResult.SyncMarker || reader.ReadSync() != new ReplaySync(-4, 275))
            throw new InvalidOperationException("The second original replay synchronization did not round trip.");
        if (reader.ReadFrame(slots) != ReplayFrameReadResult.Frame || !slots.SequenceEqual(LastFrame()))
            throw new InvalidOperationException("The original replay frame after resynchronization changed.");
        if (reader.ReadFrame(slots) != ReplayFrameReadResult.EndOfFile || slots.Any(input => input != default))
            throw new InvalidOperationException("EOF was reported as a repeated input frame.");
        Console.WriteLine("PASS: public replay reads both upstream synchronization records and all eight signed input slots");
    }

    public static void WriteGoBytes()
    {
        using var recording = new MemoryStream();
        var writer = new PublicReplayWriter(recording, OriginalHeader());
        writer.WriteSync(new(0x01020304, -23));
        writer.WriteFrame(FirstFrame());
        writer.WriteFrame(new ReplayControllerInput[ReplayControllerInput.ControllerCount]);
        writer.WriteSync(new(-4, 275));
        writer.WriteFrame(LastFrame());

        if (!recording.ToArray().SequenceEqual(Convert.FromBase64String(GoReplay)))
            throw new InvalidOperationException("The C# recording differs from the original Go bytes.");
        Console.WriteLine("PASS: C# writes the original header, synchronization records and frames byte for byte");
    }

    public static void RejectInvalidRecordings()
    {
        var recording = Convert.FromBase64String(GoReplay);
        AssertInvalid(() => new PublicReplayReader(new MemoryStream(recording[..7])), "Missing replay header");
        AssertInvalid(() => new PublicReplayReader(new MemoryStream(recording[..20])), "Truncated replay header settings");

        var wrongFormat = recording.ToArray();
        wrongFormat["IKRPLCFG".Length] = 1;
        AssertInvalid(() => new PublicReplayReader(new MemoryStream(wrongFormat)), "Unsupported replay format version");

        var wrongSync = recording.ToArray();
        int syncVersion = wrongSync.AsSpan().IndexOf("\"sync_version\":1"u8) + "\"sync_version\":".Length;
        wrongSync[syncVersion] = (byte)'2';
        AssertInvalid(() => new PublicReplayReader(new MemoryStream(wrongSync)), "Unsupported replay sync config version");

        int firstMarker = recording.AsSpan().IndexOf("IKRPLSYN"u8);
        using var partialSync = new MemoryStream(recording[..(firstMarker + "IKRPLSYN".Length + 4)]);
        var syncReader = new PublicReplayReader(partialSync);
        AssertInvalid(() => syncReader.ReadSync(), "Truncated replay synchronization record");

        using var partialFrame = new MemoryStream(recording[..^1]);
        var frameReader = new PublicReplayReader(partialFrame);
        var controllers = FirstFrame();
        frameReader.ReadSync();
        frameReader.ReadSync();
        AssertInvalid(() => frameReader.ReadFrame(controllers), "Truncated replay input frame");
        if (controllers.Any(input => input != default))
            throw new InvalidOperationException("A partial frame left controller input available.");
        Console.WriteLine("PASS: malformed replay versions and truncated headers, synchronization and frames are rejected");
    }

    public static void FindNextSynchronization()
    {
        var recording = Convert.FromBase64String(GoReplay);
        int firstMarker = recording.AsSpan().IndexOf("IKRPLSYN"u8);
        using var offset = new MemoryStream();
        offset.Write(recording[..firstMarker]);
        offset.Write(new byte[8187]);
        offset.Write(recording[firstMarker..]);
        var reader = new PublicReplayReader(offset);
        if (reader.ReadSync() != new ReplaySync(0x01020304, -23))
            throw new InvalidOperationException("Expected to recover the first synchronization after extra bytes.");
        if (reader.ReadSync() != new ReplaySync(-4, 275))
            throw new InvalidOperationException("Expected to find the later synchronization after unread frame data.");
        AssertInvalid(() => reader.ReadSync(), "Replay sync marker not found");
        if (reader.ReadFrame(FirstFrame()) != ReplayFrameReadResult.Frame)
            throw new InvalidOperationException("Looking for an absent synchronization consumed the next frame.");
        Console.WriteLine("PASS: synchronization recovery keeps the stream cursor at the boundary it finds");
    }

    public static void ReadOptionalContinuation()
    {
        var recording = Convert.FromBase64String(GoReplay);
        using var complete = new MemoryStream(recording);
        var reader = new PublicReplayReader(complete);
        reader.ReadSync();
        if (!reader.TryReadNextSync(out var second) || second != new ReplaySync(-4, 275))
            throw new InvalidOperationException("A valid continuation must skip the remaining complete input records.");
        long tail = complete.Position;
        if (reader.TryReadNextSync(out _) || complete.Position != tail)
            throw new InvalidOperationException("A complete tail without synchronization must leave the cursor unchanged.");
        if (reader.ReadFrame(FirstFrame()) != ReplayFrameReadResult.Frame || reader.TryReadNextSync(out _))
            throw new InvalidOperationException("The complete tail must remain readable, and clean EOF has no continuation.");

        using var partialFrame = new MemoryStream(recording[..^1]);
        var frameReader = new PublicReplayReader(partialFrame);
        frameReader.ReadSync();
        frameReader.ReadSync();
        AssertInvalid(() => frameReader.TryReadNextSync(out _), "Truncated replay input frame");

        using var partialSync = new MemoryStream(recording[..(int)(tail - sizeof(int))]);
        var syncReader = new PublicReplayReader(partialSync);
        syncReader.ReadSync();
        AssertInvalid(() => syncReader.TryReadNextSync(out _), "Truncated replay synchronization record");
        Console.WriteLine("PASS: optional replay continuation finds a valid marker, distinguishes complete input tails, and rejects partial records");
    }

    private static void AssertInvalid(Action read, string expected)
    {
        try
        {
            read();
        }
        catch (InvalidDataException error) when (error.Message.Contains(expected, StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException($"Expected replay error '{expected}'.");
    }

    private static PublicReplayHeader OriginalHeader() => new(
    [
        new("Video.FightAspectWidth", "4"),
        new("Example.界面", "é🐈\u2028\u2029<>&\"\\\t\b\n\r\f\0\u001f\u007f"),
    ],
    [new("Options.Life", "120")], "stock-Δ");

    private static ReplayControllerInput[] FirstFrame() =>
    [
        new(InputBits.Right | InputBits.A, new(-128, -20, -1, 0, 1, 127)),
        new(InputBits.M, new(127, 1, 0, -1, -20, -128)),
        default,
        new((InputBits)16383, new(10, 20, 30, -10, -20, -30)),
        default,
        default,
        default,
        new((InputBits)(-1), new(5, 6, 40, 0, 0, 0)),
    ];

    private static ReplayControllerInput[] LastFrame() =>
    [
        default,
        default,
        new((InputBits)short.MinValue, new(0, 0, 0, 6, 7, 8)),
        default,
        default,
        default,
        default,
        default,
    ];
}
