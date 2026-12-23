using System.Reflection;
using Ikemen.Godot;

if (args is ["--capture-mp3", var source, var output])
{
    MpegCursorCapture.Run(source, output);
    return;
}
if (args.Length != 0) throw new ArgumentException("Expected --capture-mp3 INPUT.mp3 NEW_OUTPUT_DIRECTORY");

// Exercise the adapter's actual pure budget without instantiating an audio device
// or exposing a test-only hook on the production API.
var type = typeof(GodotDesktopMusic).Assembly.GetType("Ikemen.Godot.GodotBufferedMusic", throwOnError: true)!;
const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
var limit = type.GetMethod("MpegQueueLimit", flags)!.CreateDelegate<Func<int, double, int, double, double, int>>();
var room = type.GetMethod("PendingRoom", flags)!.CreateDelegate<Func<int, int, int, int>>();
int block = (int)type.GetField("BlockFrames", flags)!.GetRawConstantValue()!;

foreach (int rate in new[] { 32000, 44100, 48000 })
{
    int lead = limit(rate, 1, 60, .004, .006);
    Check(lead < rate / 4 && lead % block == 0, "must bound direct decoding in full blocks");
    Check(lead - block >= 2d * rate / 60 && lead - 2 * block < 2d * rate / 60,
        "reserve two process intervals and a source block for short mixes");
    Check(limit(rate, 1, 60, .006, .004) == lead, "phase within a cycle must not change the budget");
    foreach (var (since, until) in new[] { (0d, 0d), (-1d, .1), (.1, -1d),
        (double.NaN, .1), (.1, double.PositiveInfinity) })
        Check(limit(rate, 1, 60, since, until) == lead, "invalid mixer clock must use the process fallback");
    Check(limit(rate, 1, 60, .020, .022) > lead, "honor a longer driver cycle");
    Check(limit(rate, 1, 60, .8, .6) == rate / 4, "unstable timing must not exceed the old limit");
    Check(limit(rate, 1, 30, .004, .006) > lead, "slow render cap requires more lead");
    Check(limit(rate, double.MaxValue, 1, 1, 1) == rate / 4, "overflow must not truncate to negative");
    Check(limit(rate, 1, 0, 0, 0) == rate / 4, "missing callback cadence requires conservative buffering");

    int capacity = rate;
    int first = room(capacity, capacity, lead);
    Check(first == lead && room(capacity, capacity - first, lead) == 0, "immediate refill must not double prime");
    int consumed = block + block / 2;
    int afterPull = room(capacity, capacity - first + consumed, lead);
    Check(afterPull == consumed, "replace only the mixer draw");
    int pending = first - consumed + afterPull / block * block;
    Check(room(capacity, capacity - pending, lead) < block, "a partial block must not round up on a second fill");
    int faster = limit(rate, 2, 60, .004, .006);
    Check(faster > lead && room(capacity, capacity - lead, faster) == faster - lead,
        "raising pitch only adds the extra safety margin");
    Check(room(capacity, capacity - faster, lead) == 0, "a slower pitch must not discard queued audio");
    Check(room(block, block, lead) == block, "a small generator must not overflow");
}
Console.WriteLine("PASS pending MP3: host budget, driver clock fallback, repeated fills, pitch and capacity");

static void Check(bool valid, string failure)
{
    if (!valid) throw new InvalidDataException(failure);
}
