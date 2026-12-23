using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Godot;

public partial class VersusMode
{
    private ReplayEdgeEvidence? replayEdgeEvidence;

    private sealed class ReplayEdgeEvidence(string path, long first, long last) : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        private const int MaxBytes = 128 * 1024;
        private FileStream? output;
        private object? sample;
        private int bytes;
        private bool stopped;

        public static ReplayEdgeEvidence? Open()
        {
            string? path = System.Environment.GetEnvironmentVariable("IKEMEN_REPLAY_EDGE_EVIDENCE");
            if (string.IsNullOrWhiteSpace(path)) return null;
            string[]? window = System.Environment.GetEnvironmentVariable("IKEMEN_REPLAY_EDGE_SAMPLES")?.Split(':');
            if (!Path.IsPathFullyQualified(path) || window is not [var first, var last] ||
                !long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out long start) ||
                !long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out long end) ||
                end < start || end - start >= 128)
            {
                GD.PushWarning("Replay edge evidence requires a new absolute file path and an inclusive range of at most 128 samples.");
                return null;
            }
            return new(path, start, end);
        }

        public bool Captures(long sampleIndex) => !stopped && sampleIndex >= first && sampleIndex <= last;

        public void Observe(object value) => sample = value;

        public void Commit(int sessionClock, int presentations, string? stage)
        {
            if (sample is not { } row || stopped) return;
            sample = null;
            try
            {
                byte[] data = JsonSerializer.SerializeToUtf8Bytes(new { sessionClock, presentations, stage, sample = row }, Json);
                if (data.Length + 1 > MaxBytes - bytes)
                {
                    GD.PushWarning("Replay edge evidence reached its output limit.");
                    Dispose();
                    return;
                }
                output ??= new(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read);
                output.Write(data);
                output.WriteByte((byte)'\n');
                bytes += data.Length + 1;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                GD.PushWarning($"Replay edge evidence stopped: {error.Message}");
                Dispose();
            }
        }

        public void Dispose()
        {
            stopped = true;
            try { output?.Dispose(); }
            catch (IOException error) { GD.PushWarning($"Replay edge evidence could not flush: {error.Message}"); }
            output = null;
        }
    }
}
