using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Ikemen.Core;

// Godot release templates change their working directory before loading managed scripts.
// Capture the directory used by the Windows caller while it is still the actual process CWD.
var contentRoot = Directory.GetCurrentDirectory();
if (OperatingSystem.IsWindows()) AttachConsole(uint.MaxValue);
DesktopStartup.WritePlatformBanner(Console.Error);

string[] hostOptions = [];
var original = args;
if (args.FirstOrDefault() == "--godot")
{
    int boundary = Array.IndexOf(args, "--", 1);
    if (boundary < 0)
    {
        Console.Error.WriteLine("Expected --godot HOST_OPTIONS -- IKEMEN_OPTIONS.");
        return 2;
    }
    hostOptions = args[1..boundary];
    original = args[(boundary + 1)..];
}
if (DesktopStartup.TryShowHelp(original, Console.In, Console.Out, contentRoot)) return 0;

var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "IkemenGame.exe"))
{
    WorkingDirectory = contentRoot,
    UseShellExecute = false
};
foreach (string option in hostOptions) start.ArgumentList.Add(option);
start.ArgumentList.Add("--");
start.ArgumentList.Add("--ikemen-launch-root");
start.ArgumentList.Add(contentRoot);
foreach (string option in original) start.ArgumentList.Add(option);
try
{
    var initial = ReadInitialSettings(contentRoot, original);
    // Godot arguments must precede its user-argument separator.
    if (initial is { } settings && !hostOptions.Contains("--headless")
        && !original.Contains("-ikemen-inspector"))
    {
        int insertAt = hostOptions.Length;
        if (!hostOptions.Contains("--rendering-driver"))
        {
            var (driver, warning) = DesktopStartup.ResolveRenderingDriver(settings.Video.RenderMode);
            if (warning is not null) Console.Error.WriteLine(warning);
            start.ArgumentList.Insert(insertAt, "--rendering-driver");
            start.ArgumentList.Insert(insertAt + 1, driver);
            insertAt += 2;
        }
        if (!hostOptions.Contains("--resolution"))
        {
            start.ArgumentList.Insert(insertAt, "--resolution");
            start.ArgumentList.Insert(insertAt + 1,
                FormattableString.Invariant($"{Math.Max(1, settings.Video.WindowWidth)}x{Math.Max(1, settings.Video.WindowHeight)}"));
        }
    }

    using var audio = initial is { } audioSettings && !original.Contains("-ikemen-inspector")
        ? StartupAudioProfile.Create(start, audioSettings.AudioSampleRate) : null;
    using var process = Process.Start(start)!;
    process.WaitForExit();
    return process.ExitCode;
}
catch (Win32Exception error)
{
    Console.Error.WriteLine($"Unable to start {start.FileName}: {error.Message}");
    return 2;
}

catch (Exception error) when (error is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Unable to prepare Godot startup audio settings: {error.Message}");
    return 2;
}

static (DesktopVideoSettings Video, int AudioSampleRate)? ReadInitialSettings(string root, string[] options)
{
    try
    {
        return DesktopStartup.ReadHostSettings(root, options);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or FormatException)
    {
        // The game owns configuration errors and their console output and exit codes.
        return null;
    }
}

[DllImport("kernel32.dll", SetLastError = true)]
static extern bool AttachConsole(uint processId);
