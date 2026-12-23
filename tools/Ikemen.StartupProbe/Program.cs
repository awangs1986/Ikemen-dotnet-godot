using System.Text.Json;
using Ikemen.Core;

DesktopStartup.WritePlatformBanner(Console.Error);

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: Ikemen.StartupProbe CONTENT_ROOT [original Ikemen GO arguments]");
    return 2;
}

var originalArgs = args[1..];
var persist = originalArgs.Length > 0 && originalArgs[0] == "--persist";
if (persist)
    originalArgs = originalArgs[1..];

try
{
    var bareHelp = args[0].StartsWith('-');
    var helpArgs = bareHelp ? args : originalArgs;
    var writableHelpRoot = bareHelp ? Directory.GetCurrentDirectory() : persist ? args[0] : null;
    if (DesktopStartup.TryShowHelp(helpArgs, Console.In, Console.Out, writableHelpRoot))
        return 0;

    var startup = DesktopStartup.Load(args[0], originalArgs, persist);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        path = startup.MotifPath,
        name = startup.MotifName,
        motif_sha256 = startup.MotifSha256,
        platform = startup.Platform,
        process_architecture = startup.ProcessArchitecture,
        config = startup.ConfigPath,
        flags = startup.CommandLine,
        video = startup.Video,
        language = startup.Language,
        joystick_enabled = startup.JoystickEnabled,
        launch_mode = startup.LaunchMode.ToString(),
        system_script = startup.SystemScript,
        stats_path = startup.StatsPath,
    }));
    return 0;
}
catch (MissingSystemScriptException error)
{
    Console.Error.WriteLine(error.Message);
    return MissingSystemScriptException.ExitStatus;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
