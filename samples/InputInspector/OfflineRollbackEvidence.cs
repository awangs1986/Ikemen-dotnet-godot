using System;
using System.IO;
using System.Text.Json;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

/// <summary>One private offline run. Live publication and simulated passes are separate records.</summary>
internal sealed class OfflineRollbackEvidence : IDisposable
{
    private readonly OfflineRollbackMatch driver;
    private StreamWriter? output;
    private int rows;

    private OfflineRollbackEvidence(StreamWriter writer, OfflineRollbackMatch audit)
    {
        output = writer;
        driver = audit;
        driver.Observed += Record;
    }

    public static OfflineRollbackEvidence? Open(string root, OfflineRollbackMatch audit)
    {
        if (Environment.GetEnvironmentVariable("IKEMEN_OFFLINE_REPLAY_EVIDENCE") != "1" ||
            !OperatingSystem.IsWindows() || Environment.UserInteractive || Godot.DisplayServer.GetName() != "headless")
            return null;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (process.SessionId != 0 || !Path.IsPathFullyQualified(root)) return null;
        try
        {
            var file = new FileStream(Path.Combine(root, "offline-observations.jsonl"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return new(new StreamWriter(file), audit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Godot.GD.PushWarning($"Offline observation file unavailable: {ex.Message}");
            return null;
        }
    }

    private void Record(OfflineRollbackObservation item) =>
        Write(item.Checkpoint ? "save" : item.Replay ? "replay" : "live", item);

    public void Publish(CombatFrame? frame, int? sessionClock, bool settlement) =>
        Write(settlement ? "settlement" : "publish", new
        {
            sessionClock, Tick = frame?.Tick, Input = frame?.Input,
            ScriptGameTime = frame?.ScriptGameTime, RngState = frame?.RngState,
            driver.Match.GameTime, MatchTime = driver.Match.ReadMatchTime(collisionTickPending: false)
        });

    private void Write(string phase, object sample)
    {
        if (output is null) return;
        try
        {
            if (rows >= 16384) throw new IOException("Offline observation row limit.");
            output.WriteLine(JsonSerializer.Serialize(new { seq = rows, phase, sample }));
            rows++;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Godot.GD.PushWarning($"Offline observation stopped: {ex.Message}");
            Stop();
        }
    }

    private void Stop()
    {
        driver.Observed -= Record;
        try { output?.Dispose(); }
        catch (IOException ex) { Godot.GD.PushWarning($"Offline observation flush failed: {ex.Message}"); }
        output = null;
    }

    public void Dispose()
    {
        Write("closed", new { driver.LivePasses, preceding = rows });
        Stop();
    }
}
