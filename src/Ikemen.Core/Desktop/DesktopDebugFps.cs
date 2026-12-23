// Ikemen GO v1.0.0 system.go:334-335,857, system_sdl.go:350-362, script.go:3605-3612 and external/script/debug.lua:205-207.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Diagnostics;

namespace Ikemen.Core;

/// <summary>Measures live gameplay FPS using the same exponential moving average as upstream UpdateDebugFPS.</summary>
public sealed class DesktopDebugFps
{
    private const float HistoryWeight = 0.95f;
    private const float SampleWeight = 0.05f;

    private readonly float frequency;
    private readonly Func<long> clock;
    private long previousCounter;
    private bool hasSample;
    private float value;

    public DesktopDebugFps() : this(Stopwatch.Frequency, Stopwatch.GetTimestamp) { }

    public DesktopDebugFps(long frequency, Func<long>? clock = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        this.frequency = frequency;
        this.clock = clock ?? Stopwatch.GetTimestamp;
    }

    /// <summary>Current EMA-smoothed gameplay FPS (upstream <c>sys.gameFPS</c> / <c>getGameFPS()</c>).</summary>
    public float Value => value;

    /// <summary>Samples the configured high-resolution clock for one rendered frame.</summary>
    public float Update() => Update(clock());

    /// <summary>Updates the smoothed FPS from an explicit performance-counter reading.</summary>
    public float Update(long counter)
    {
        if (!hasSample)
        {
            previousCounter = counter;
            hasSample = true;
            return value;
        }

        float diff = counter - previousCounter;
        if (diff > 0)
        {
            float instantFps = frequency / diff;
            value = (value * HistoryWeight) + (instantFps * SampleWeight);
        }

        previousCounter = counter;
        return value;
    }

    /// <summary>Clears the previous timestamp and smoothed FPS reading.</summary>
    public void Reset()
    {
        previousCounter = 0;
        hasSample = false;
        value = 0;
    }

    /// <summary>Formats <c>external/script/debug.lua:206</c> <c>engineInfo()</c>.</summary>
    public string FormatEngineInfo(int roundTime, int vsync, int ticksPerSecond, int gameSpeedPercent) =>
        FormatEngineInfo(roundTime, vsync, ticksPerSecond, gameSpeedPercent, value);

    /// <summary>Formats <c>external/script/debug.lua:206</c> <c>engineInfo()</c> for an explicit FPS value.</summary>
    public static string FormatEngineInfo(int roundTime, int vsync, int ticksPerSecond, int gameSpeedPercent, float gameFps) =>
        FormattableString.Invariant(
            $"Frames: {roundTime}, VSync: {vsync}; Speed: {ticksPerSecond}/{gameSpeedPercent}%; FPS: {gameFps:F1}");
}
