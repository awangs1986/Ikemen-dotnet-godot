using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core.Combat;

// Only the Windows headless, pinned startup-clock diagnostic may opt in.
// The host supplies the event, never an expected outcome or replacement input.
internal sealed class TitleEvidence : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private const int MaxRows = 32768;
    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly FileStream output;
    private readonly string trace;
    private readonly BehaviorAcceptanceRun acceptance;
    private readonly Func<int> sessionClock;
    private int sequence;
    private Exception? fault;

    public int? InputTick => acceptance.PendingUiObservationTick;

    private TitleEvidence(string trace, BehaviorAcceptanceRun acceptance, Func<int> sessionClock)
    {
        this.trace = trace;
        this.acceptance = acceptance;
        this.sessionClock = sessionClock;
        output = new FileStream(trace + ".title.jsonl", FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public static TitleEvidence? Open(BehaviorAcceptanceRun? run, string? clockHash, string? scenario,
        string? trace, Func<int> sessionClock)
    {
        string? enabled = Environment.GetEnvironmentVariable("IKEMEN_TITLE_EVIDENCE");
        if (enabled is null) return null;
        if (enabled != "1" || clockHash is null || run is not { CaptureOpening: true, UsesDelayInput: false,
                UsesRollbackInput: false, CapturePause: false, CapturePostmatch: false } ||
            !OperatingSystem.IsWindows() || Environment.UserInteractive || Godot.DisplayServer.GetName() != "headless" ||
            !Environment.GetCommandLineArgs().TakeWhile(arg => arg != "--").Contains("--headless") ||
            scenario is null || trace is null || !Path.IsPathFullyQualified(trace) || Path.Exists(trace))
            throw new InvalidOperationException("Title sampling requires a fresh headless offline startup-clock capture.");
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (process.SessionId != 0) throw new InvalidOperationException("Title sampling requires Windows Session 0.");
        string fullPath = Path.GetFullPath(trace);
        if (Environment.GetEnvironmentVariable("IKEMEN_STARTUP_PROBE") is { Length: > 0 } probe &&
            string.Equals(Path.GetFullPath(probe), fullPath + ".title.jsonl", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Separate startup and title evidence files are required.");
        using var source = File.OpenRead(scenario);
        string scenarioHash = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
        var evidence = new TitleEvidence(fullPath, run, sessionClock);
        evidence.Record("opened", new { schema = 1, scenarioSha256 = scenarioHash, clockSha256 = clockHash });
        return evidence;
    }

    public void Record(string phase, object sample)
    {
        // Godot can catch input callback exceptions. Remember the first failure and reject the run at close.
        if (fault is not null) return;
        try
        {
            if (sequence >= MaxRows) throw new InvalidDataException("Too many title samples.");
            byte[] row = JsonSerializer.SerializeToUtf8Bytes(new
            {
                seq = sequence, phase, uiTick = InputTick, sessionClock = sessionClock(), sample
            }, Json);
            if (row.Length >= MaxBytes - output.Position) throw new InvalidDataException("Title evidence too large.");
            output.Write(row);
            output.WriteByte((byte)'\n');
            sequence++;
        }
        catch (Exception error) { fault = error; }
    }

    public void Complete()
    {
        if (fault is null)
        {
            if (!acceptance.Passed || sequence <= 1) throw new InvalidDataException("No complete title capture.");
            using var input = File.OpenRead(trace);
            string traceHash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
            Record("closed", new { precedingRows = sequence, traceSha256 = traceHash });
        }
        if (fault is not null) throw new IOException("Incomplete title evidence.", fault);
        output.Flush(true);
    }

    public void Dispose() => output.Dispose();
}
