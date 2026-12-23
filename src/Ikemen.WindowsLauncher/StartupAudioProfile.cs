using System.Diagnostics;

// Godot loads this file before constructing AudioServer. Keep it outside the
// installed package and the caller's content root so launches cannot race.
internal sealed class StartupAudioProfile(DirectoryInfo directory) : IDisposable
{
    private readonly DirectoryInfo root = directory;

    internal static StartupAudioProfile? Create(ProcessStartInfo child, int sampleRate)
    {
        if (sampleRate == 44100)
            return null;

        bool windows = OperatingSystem.IsWindows();
        string key = windows ? "APPDATA" : "XDG_DATA_HOME";
        child.Environment.TryGetValue(key, out var priorDataRoot);
        if (!windows && string.IsNullOrEmpty(priorDataRoot)
            && child.Environment.TryGetValue("HOME", out var home)
            && !string.IsNullOrEmpty(home))
            priorDataRoot = Path.Combine(home, ".local", "share");

        string userData = Path.Combine(windows ? "Godot" : "godot", "app_userdata", "Ikemen");
        var profile = new StartupAudioProfile(Directory.CreateTempSubdirectory("ikemen-audio-"));
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(profile.root.FullName, userData)).FullName;
            string settings = FormattableString.Invariant($"[audio]\ndriver/mix_rate={sampleRate}\n");
            // Keep standard Godot log discovery even though the startup override is isolated.
            if (!string.IsNullOrEmpty(priorDataRoot) && Path.IsPathFullyQualified(priorDataRoot))
            {
                string log = Path.Combine(priorDataRoot, userData, "logs", "godot.log");
                if (windows) log = log.Replace('\\', '/');
                // Godot's project config expects quoted UTF-8, including literal Unicode.
                string encoded = log.Replace("\\", "\\\\").Replace("\"", "\\\"")
                    .Replace("\b", "\\b").Replace("\f", "\\f").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
                settings += $"\n[debug]\nfile_logging/log_path=\"{encoded}\"\n";
            }

            File.WriteAllText(Path.Combine(folder, "ikemen-launch-audio-v1.cfg"), settings);
            child.Environment[key] = profile.root.FullName;
            return profile;
        }
        catch
        {
            profile.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            root.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Unable to remove temporary Godot startup audio settings: {error.Message}");
        }
    }
}
