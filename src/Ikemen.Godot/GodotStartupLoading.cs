using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Presents the Screenpack's loading caption and counts the timed startup refreshes.</summary>
public sealed class GodotStartupLoading : IDisposable
{
    private const ulong RefreshIntervalMicroseconds = StartupClockTape.IntervalUs;
    private readonly StartupClockTape? diagnosticClock;
    private readonly Node host;
    private readonly ColorRect surface;
    private readonly bool headless;
    private readonly string? probePath;
    private readonly List<Checkpoint>? checkpoints;
    private ulong nextRefresh;

    public static StartupClockTape? RequestedClock(string[] gameArgs) => StartupClockTape.FromEnvironment(() =>
    {
        if (!OperatingSystem.IsWindows() || System.Environment.UserInteractive ||
            DisplayServer.GetName() != "headless" || gameArgs.Contains("-ikemen-inspector") ||
            !System.Environment.GetCommandLineArgs().TakeWhile(s => s != "--").Contains("--headless")) return false;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.SessionId == 0;
    });

    public GodotStartupLoading(Node host, DesktopStartupPlan startup) : this(host, startup, null) { }

    public GodotStartupLoading(Node host, DesktopStartupPlan startup, StartupClockTape? diagnosticClock)
    {
        this.host = host;
        this.diagnosticClock = diagnosticClock;
        headless = DisplayServer.GetName() == "headless";
        if (diagnosticClock is not null && (!headless || startup.LaunchMode != DesktopLaunchMode.Menu))
            throw new InvalidOperationException("A diagnostic startup clock is restricted to the headless menu.");
        probePath = System.Environment.GetEnvironmentVariable("IKEMEN_STARTUP_PROBE");
        if (!string.IsNullOrWhiteSpace(probePath)) checkpoints = [];
        nextRefresh = (diagnosticClock?.Read("initial", "startup", 0) ?? Time.GetTicksUsec()) + RefreshIntervalMicroseconds;
        surface = new ColorRect { Name = "DesktopLoading", Color = Colors.Black, ZIndex = 4096 };
        host.AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        GodotScreenpackMenuFooter.AttachText(surface, ScreenpackMenuStyle.ReadStartupCaption(startup),
            new(startup), "ScreenpackLoadingCaption");
    }

    public int Refreshes { get; private set; }

    // Motif.drawLoading presents the caption before loading its heavy resources.
    // This one-off presentation does not advance the original session clock.
    public ValueTask PresentInitial() => PresentFrame();

    public ValueTask RefreshAtCheckpoint() => RefreshAtCheckpoint("unclassified");

    public async ValueTask RefreshAtCheckpoint(string phase, int ordinal = 0)
    {
        ulong clock = diagnosticClock?.Read("check", phase, ordinal) ?? Time.GetTicksUsec();
        ulong deadline = nextRefresh;
        int before = Refreshes;
        bool due = clock >= deadline;
        if (due)
        {
            await PresentFrame();
            Refreshes++;
            nextRefresh = (diagnosticClock?.Read("reset", phase, ordinal) ?? Time.GetTicksUsec()) + RefreshIntervalMicroseconds;
        }
        checkpoints?.Add(new(phase, ordinal, clock, deadline, due, before, Refreshes, nextRefresh));
    }

    public void WriteProbe()
    {
        diagnosticClock?.Finish();
        if (checkpoints is null) return;
        using var file = new FileStream(probePath!, FileMode.CreateNew, System.IO.FileAccess.Write);
        using var writer = new StreamWriter(file);
        writer.WriteLine("phase\tordinal\ttimer_us\tdeadline_us\tdue\trefreshes_before\trefreshes_after\tnext_deadline_us");
        foreach (var row in checkpoints)
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{row.Phase}\t{row.Ordinal}\t{row.Clock}\t{row.Deadline}\t{(row.Due ? 1 : 0)}\t{row.Before}\t{row.After}\t{row.NextDeadline}"));
    }

    private readonly record struct Checkpoint(string Phase, int Ordinal, ulong Clock, ulong Deadline,
        bool Due, int Before, int After, ulong NextDeadline);

    private async ValueTask PresentFrame()
    {
        if (headless)
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
        else
            await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    public void Dispose()
    {
        surface.Hide();
        surface.QueueFree();
    }
}
