using System.Text.Json;
using Ikemen.Core;

AssertFrame(0, new TwoPlayerInputFrame(0, InputBits.Right | InputBits.A, InputBits.None), 24, 0);
Console.WriteLine("PASS: upstream Right + A is 24 for P1, P2 remains neutral");

InputBits[] upstreamKeys =
[
    InputBits.Up, InputBits.Down, InputBits.Left, InputBits.Right,
    InputBits.A, InputBits.B, InputBits.C, InputBits.X, InputBits.Y, InputBits.Z,
    InputBits.S, InputBits.D, InputBits.W, InputBits.M,
];
if (Enum.GetUnderlyingType(typeof(InputBits)) != typeof(short)
    || !upstreamKeys.Select(key => (short)key).SequenceEqual(
        new short[] { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192 }))
{
    throw new InvalidOperationException("InputBits differs from Ikemen GO's signed 16-bit wire layout");
}
Console.WriteLine("PASS: all 14 positions share the upstream signed 16-bit wire layout");

LocalButtonAssistChecks.Run();
DesktopRefreshChecks.Run();
PublicReplayChecks.ReadGoHeader();
PublicReplayChecks.ReadGoFrames();
PublicReplayChecks.WriteGoBytes();
PublicReplayChecks.RejectInvalidRecordings();
PublicReplayChecks.FindNextSynchronization();
PublicReplayChecks.ReadOptionalContinuation();
await NetplayConnectionChecks.HostExchangesGreeting();
await NetplayConnectionChecks.GuestRetriesAfterBadGreeting();
await NetplayConnectionChecks.HostRejectsAndCanListenAgain();
await NetplayConnectionChecks.HostCanCancelAtBothStages();
await NetplayConnectionChecks.SilentGuestTimesOut();
await NetplayConnectionChecks.GuestCanCancelWhileGreeting();
await NetplaySynchronizationChecks.SynchronizeHostSettingsAndTiming();
await NetplaySynchronizationChecks.RejectsIncompatibleSettings();
await NetplaySynchronizationChecks.GuestRepliesToUnsupportedVersion();
await NetplaySynchronizationChecks.GuestClosesBeforeAcknowledgingUnusableSettings();
await NetplayDelayInputChecks.ExchangesConfirmedFramesBySlot();
await NetplayDelayInputChecks.RestartsAtTheConfirmedClockAndResetsOnLoading();
await NetplayDelayInputChecks.DrainsBoundedBacklogWithoutReadingAnalogAsStop();
await NetplayDelayInputChecks.WaitsForSlowerVersusLoaderAfterPeerStopsInput();
await NetplayDelayInputChecks.RejectsDifferentConfirmedClocks();
await NetplayDelayInputChecks.DoesNotPublishPartialFrameOnDisconnect();
await NetplayDelayInputChecks.ConfirmsSingleFinalFrameBeforePeerCloses();
await NetplayDelayInputChecks.RejectsUnconfirmedFinalFrame();
await RollbackPeerChecks.ExchangesDelayedInputs();
await RollbackPeerChecks.ResendsWhileReceivingOtherInputs();

if (args.Length == 0)
{
    return;
}

if (args.Length != 2)
{
    throw new ArgumentException("Expected the 30 FPS and 120 FPS Godot validation logs");
}

(short Player1, short Player2)[] expectedTransitions =
[
    (0, 0), (24, 0), (24, 0), (8, 0), (8, 36), (9, 36), (9, 0), (0, 0),
];
var slower = ReadTrace(args[0]);
var faster = ReadTrace(args[1]);

foreach (var trace in new[] { slower, faster })
{
    if (trace.Frames.Length != 60)
    {
        throw new InvalidOperationException($"Expected 60 physics frames, got {trace.Frames.Length}");
    }
    for (var index = 0; index < trace.Frames.Length; index++)
    {
        var expected = index < expectedTransitions.Length ? expectedTransitions[index] : (0, 0);
        AssertFrame(index, trace.Frames[index], (short)expected.Item1, (short)expected.Item2);
    }
}

if (slower.RenderFrames >= 60 || faster.RenderFrames <= 60 || !slower.Frames.SequenceEqual(faster.Frames))
{
    throw new InvalidOperationException(
        $"Expected equal physics input at distinct render rates, got {slower.RenderFrames} and {faster.RenderFrames} render frames");
}

Console.WriteLine("PASS: keyboard and joypad events map to the two players with correct press, hold and release masks");
Console.WriteLine(
    $"PASS: ordinary .NET read 60 identical Godot physics frames at {slower.RenderFrames} and {faster.RenderFrames} render frames");

static void AssertFrame(long tick, TwoPlayerInputFrame frame, short player1, short player2)
{
    if (frame.Tick != tick || (short)frame.Player1 != player1 || (short)frame.Player2 != player2)
    {
        throw new InvalidOperationException($"Tick {tick}: expected [{player1}, {player2}], got {frame}");
    }
}

static (TwoPlayerInputFrame[] Frames, int RenderFrames) ReadTrace(string path)
{
    const string framePrefix = "INPUT_FRAME ";
    const string renderPrefix = "RENDER_FRAMES ";
    var lines = File.ReadAllLines(path);
    var frames = lines.Where(line => line.StartsWith(framePrefix, StringComparison.Ordinal))
        .Select(line => JsonSerializer.Deserialize<TwoPlayerInputFrame>(line.AsSpan(framePrefix.Length)))
        .ToArray();
    int renderFrames = int.Parse(lines.Single(line => line.StartsWith(renderPrefix, StringComparison.Ordinal))
        .AsSpan(renderPrefix.Length));

    return (frames, renderFrames);
}
