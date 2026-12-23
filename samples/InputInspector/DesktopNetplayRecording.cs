// Ikemen GO v1.0.0 external/script/main.lua: main.f_connect and src/netplay.go: NetConnection.Synchronize.
// See ../../src/Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.IO;
using Godot;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

/// <summary>Writes the public replay belonging to one greeted desktop connection.</summary>
internal sealed class DesktopNetplayRecording : IDisposable
{
    private readonly FileStream stream;
    private PublicReplayWriter? writer;
    private bool closed;

    private DesktopNetplayRecording(FileStream stream) => this.stream = stream;

    internal static DesktopNetplayRecording? TryOpen(string root)
    {
        try
        {
            string directory = Path.Combine(root, "save", "replays");
            Directory.CreateDirectory(directory);
            string name = DateTime.Now.ToString("yyyy-MM-dd_HH'h'mm'm'ss's'", CultureInfo.InvariantCulture);
            string path = Path.Combine(directory, name + ".replay");
            for (int index = 2; ; index++)
            {
                try { return new(new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read)); }
                catch (IOException) when (File.Exists(path))
                {
                    // Two connections can start in the same second. Preserve the existing recording.
                    path = Path.Combine(directory, $"{name}-{index}.replay");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning(error.Message);
            return null;
        }
    }

    internal void WriteHeader(PublicReplayHeader header)
    {
        try { writer = new PublicReplayWriter(stream, header); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Stop(error); }
    }

    internal void WriteSync(ReplaySync timing)
    {
        try { writer?.WriteSync(timing); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Stop(error); }
    }

    internal void WriteFrame(NetplayInputFrame frame)
    {
        if (writer is not { } output) return;
        Span<ReplayControllerInput> slots = stackalloc ReplayControllerInput[ReplayControllerInput.ControllerCount];
        for (int index = 0; index < slots.Length; index++) slots[index] = frame.ForSlot(index + 1);
        try { output.WriteFrame(slots); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Stop(error); }
    }

    private void Stop(Exception error)
    {
        GD.PushWarning(error.Message);
        Dispose();
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        writer = null;
        try { stream.Dispose(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { GD.PushWarning(error.Message); }
    }
}
