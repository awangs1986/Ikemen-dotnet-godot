using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ikemen.Godot;

/// <summary>Monotonic diagnostic readings for one headless menu launch. No decisions or refresh counts.</summary>
public sealed class StartupClockTape
{
    internal const ulong IntervalUs = 20_000;
    private const int MaxBytes = 1_048_576;
    private const int MaxReads = 8192;
    private readonly record struct Reading(string Role, string Phase, int Ordinal, ulong Microseconds);
    private readonly Reading[] readings;
    private readonly string scenarioHash;
    private readonly string tapeHash;
    public string Sha256 => tapeHash.ToLowerInvariant();
    private readonly string receipt;
    private int cursor;
    private bool completed;

    private StartupClockTape(Reading[] readings, string scenarioHash, string tapeHash, string receipt)
    {
        this.readings = readings;
        this.scenarioHash = scenarioHash;
        this.tapeHash = tapeHash;
        this.receipt = receipt;
    }

    internal static StartupClockTape? FromEnvironment(Func<bool> permitted)
    {
        string? file = Environment.GetEnvironmentVariable("IKEMEN_STARTUP_CLOCK");
        string? pin = Environment.GetEnvironmentVariable("IKEMEN_STARTUP_CLOCK_SHA256");
        if (file is null && pin is null) return null;
        if (!permitted())
            throw new InvalidOperationException("A startup clock requires Windows Session 0 and an explicit headless game launch.");
        return Open(file, pin, Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_SCENARIO"),
            Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_TRACE"));
    }

    private static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    internal static StartupClockTape Open(string? file, string? pin, string? scenario, string? trace)
    {
        if (string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file) ||
            string.IsNullOrWhiteSpace(pin) || pin.Length != 64 ||
            string.IsNullOrWhiteSpace(scenario) || !Path.IsPathFullyQualified(scenario) ||
            string.IsNullOrWhiteSpace(trace) || !Path.IsPathFullyQualified(trace))
            throw new InvalidDataException("A pinned clock, absolute acceptance scenario and fresh trace are required.");
        string output = Path.GetFullPath(trace) + ".startup-clock.json";
        if (Path.Exists(trace) || Path.Exists(output))
            throw new IOException("Startup clock evidence must be new.");
        using var input = File.OpenRead(file);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid startup clock size.");
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        string id = Hash(bytes);
        if (!string.Equals(pin, id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Startup clock SHA-256 mismatch.");
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
        var root = doc.RootElement;
        ExactFields(root, "schema", "scenario_sha256", "reads");
        if (root.GetProperty("schema").GetInt32() != 1) throw new InvalidDataException("Unknown startup clock schema.");
        using var scene = File.OpenRead(scenario);
        string binding = Convert.ToHexString(SHA256.HashData(scene));
        if (!string.Equals(root.GetProperty("scenario_sha256").GetString(), binding, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Startup clock scenario SHA-256 mismatch.");
        scene.Position = 0;
        using var header = JsonDocument.Parse(scene);
        var h = header.RootElement;
        if (h.GetProperty("schema").GetInt32() != 1 || h.GetProperty("entry").GetString() != "game" ||
            !h.TryGetProperty("ui_from_startup", out var ui) || ui.ValueKind != JsonValueKind.True ||
            h.TryGetProperty("delay_input", out _) || h.TryGetProperty("rollback_input", out _))
            throw new InvalidDataException("Startup clock requires an offline game scenario observing startup.");
        var rows = root.GetProperty("reads");
        int count = rows.GetArrayLength();
        if (count is < 3 or > MaxReads) throw new InvalidDataException("Invalid startup clock read count.");
        var result = new Reading[count];
        int i = 0;
        ulong previous = 0;
        foreach (var item in rows.EnumerateArray())
        {
            ExactFields(item, "role", "phase", "ordinal", "elapsed_us");
            var reading = new Reading(item.GetProperty("role").GetString() ?? "", item.GetProperty("phase").GetString() ?? "",
                item.GetProperty("ordinal").GetInt32(), item.GetProperty("elapsed_us").GetUInt64());
            if (reading.Microseconds < previous || reading.Microseconds > ulong.MaxValue - IntervalUs ||
                i == 0 && reading.Microseconds != 0)
                throw new InvalidDataException($"Invalid elapsed time at read {i}.");
            previous = reading.Microseconds;
            result[i++] = reading;
        }
        return new(result, binding, id, output);
    }

    private static void ExactFields(JsonElement item, params string[] keys)
    {
        var remaining = new HashSet<string>(keys, StringComparer.Ordinal);
        foreach (var field in item.EnumerateObject())
            if (!remaining.Remove(field.Name)) throw new InvalidDataException("Unexpected or repeated clock field: " + field.Name);
        if (remaining.Count != 0) throw new InvalidDataException("Missing startup clock field.");
    }

    // Hold the same scenario bytes while the regular acceptance reader opens the file.
    public FileStream LockScenario(string? scenario, string? trace)
    {
        if (scenario is null || trace is null || Path.GetFullPath(trace) + ".startup-clock.json" != receipt)
            throw new InvalidDataException("Startup clock acceptance identity changed.");
        var input = File.OpenRead(scenario);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(input)) != scenarioHash)
                throw new InvalidDataException("Startup scenario changed before acceptance.");
            return input;
        }
        catch { input.Dispose(); throw; }
    }

    internal ulong Read(string role, string phase, int ordinal)
    {
        if (completed || cursor == readings.Length)
            throw new InvalidDataException($"Startup clock exhausted at {role}/{phase}/{ordinal}.");
        var row = readings[cursor];
        if (row.Role != role || row.Phase != phase || row.Ordinal != ordinal)
            throw new InvalidDataException($"Startup clock read {cursor} expected {role}/{phase}/{ordinal}, got {row.Role}/{row.Phase}/{row.Ordinal}.");
        cursor++;
        return row.Microseconds;
    }

    internal void Finish()
    {
        if (completed || cursor != readings.Length)
            throw new InvalidDataException($"Startup clock consumption {cursor}/{readings.Length}.");
        using var output = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, new { schema = 1, source = "diagnostic", scenario_sha256 = scenarioHash,
            clock_sha256 = tapeHash, read_count = cursor });
        completed = true;
    }
}
