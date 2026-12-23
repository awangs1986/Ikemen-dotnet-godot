using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

using Ikemen.Core;

/// <summary>Records completed motif reads for one isolated offline acceptance content root.</summary>
internal sealed class DesktopContentReadEvidence : IDisposable
{
    private readonly IDisposable subscription;
    private readonly string root;
    private readonly string trace;
    private readonly FileStream output;
    private readonly List<object> rows = [];
    private bool closed;
    private Exception? fault;

    public DesktopContentReadEvidence(DesktopStartupPlan startup, string scenario, string trace)
    {
        using var process = Process.GetCurrentProcess();
        root = startup.ContentRoot;
        this.trace = trace;
        if (!OperatingSystem.IsWindows() || Environment.UserInteractive || process.SessionId != 0 ||
            startup.LaunchMode != DesktopLaunchMode.Menu || !Path.IsPathFullyQualified(trace) ||
            !Path.IsPathFullyQualified(scenario) || !Path.IsPathFullyQualified(root))
            throw new InvalidOperationException("Expected a private Windows Session 0 menu capture.");
        var folder = new FileInfo(trace).Directory!;
        if (folder.Parent?.Name != "evidence" || folder.Parent.Parent is not { } job ||
            !string.Equals(Path.TrimEndingDirectorySeparator(root), Path.Combine(job.FullName, "content", folder.Name),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(scenario, Path.Combine(folder.FullName, "scenario.json"), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(trace, Path.Combine(folder.FullName, "trace.json"), StringComparison.OrdinalIgnoreCase) ||
            Path.Exists(trace) || !File.Exists(scenario))
            throw new InvalidOperationException("Expected adjacent private evidence and content directories.");
        foreach (var start in new[] { folder, new DirectoryInfo(root) })
            for (DirectoryInfo? dir = start; dir is not null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Redirected capture directory.");
        output = new FileStream(trace + ".reads.json", FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try { subscription = DesktopContentReads.Subscribe(startup, Observe); }
        catch { output.Dispose(); throw; }
    }

    private void Observe(string path, ReadOnlySpan<byte> bytes, int? prefix, bool archive)
    {
        lock (rows)
        {
            if (closed || fault is not null) return;
            try
            {
                var relative = Path.GetRelativePath(root, Path.GetFullPath(path, root)).Replace('\\', '/');
                if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('/').Contains("..")) return;
                var parts = relative.Split('/');
                if (parts[0].ToLowerInvariant() is not ("data" or "chars" or "font" or "stages" or "sound" or "video") &&
                    !(parts.Length == 1 && relative.EndsWith(".def", StringComparison.OrdinalIgnoreCase))) return;
                if (rows.Count >= 32768) throw new InvalidDataException("Content read sample limit reached.");
                var callers = new StackTrace(1, false).GetFrames().Select(f => f.GetMethod())
                    .Where(m => m?.DeclaringType is { } t && t.Assembly == typeof(DesktopContentReads).Assembly &&
                        t != typeof(DesktopContentReads) && t.DeclaringType != typeof(DesktopContentReads) && t.Name != "DesktopMotifFile")
                    .Take(3).Select(m => m!.DeclaringType!.Name + "." + m.Name).ToArray();
                rows.Add(new { seq = rows.Count, path = relative, prefix, archive, bytes = bytes.Length,
                    sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), callers });
            }
            catch (Exception error) { fault = error; }
        }
    }

    public void Complete()
    {
        lock (rows)
        {
            if (closed || rows.Count == 0 || fault is not null) throw new IOException("Incomplete content observation.", fault);
            closed = true;
            using var input = File.OpenRead(trace);
            JsonSerializer.Serialize(output, new { schema = 1, trace_sha256 = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(), rows });
            output.Flush(true);
        }
    }

    public void Dispose()
    {
        lock (rows)
        {
            subscription.Dispose();
            closed = true;
            output.Dispose();
        }
    }
}
