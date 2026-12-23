using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class WindowsLauncherChecks
{
    // Release archive pinned by baseline.lock.json. This is the Windows executable inside it.
    private const string OriginalExeSha256 = "c869a7fb0112257a6a581fa2d66ca76a9860b5b6ec500be38f8e480f6bf79cf7";

    internal static void Run(string upstream, string releaseDirectory, string receipt)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new InvalidOperationException("Run the native Windows x64 launcher checks on Windows x64.");
        string launcher = Path.Combine(releaseDirectory, "Ikemen.exe");
        string game = Path.Combine(releaseDirectory, "IkemenGame.exe");
        if (Digest(File.ReadAllBytes(upstream)) != OriginalExeSha256)
            throw new InvalidDataException("The executable differs from the frozen Windows release.");
        var cases = new Dictionary<string, object>();
        foreach (string flag in new[] { "-h", "-?", "-%" })
        {
            using var originalRoot = new FixtureDirectory();
            using var launcherRoot = new FixtureDirectory();
            using var hostRoot = new FixtureDirectory();
            var original = Capture(upstream, [flag], originalRoot.Path);
            var port = Capture(launcher, [flag], launcherRoot.Path);
            var host = Capture(game, ["--headless", "--quiet", "--", "--ikemen-root", hostRoot.Path, flag], hostRoot.Path);
            if (!original.SameResult(port) || !original.SameResult(host) || original.ExitCode != 0)
                throw new InvalidDataException($"Native help streams, files or exit code differ for {flag}.");
            cases.Add(flag, new {upstream = original, port, godot = host});
        }

        using var valid = new FixtureDirectory();
        valid.Write("folder with spaces/settings.ini",
                    "[Config]\nSystem = external/script/main.lua\nMotif = data/system.def\n[Debug]\nDumpLuaTables = 1\n");
        valid.Write("data/system.def", "[Info]\nname = Launch reader\n");
        var boot = Capture(launcher, ["--godot", "--headless", "--quiet", "--quit-after", "4", "--",
            "-config", "folder with spaces/settings.ini"], valid.Path);
        if (boot.ExitCode != 0 || !Directory.Exists(Path.Combine(valid.Path, "debug"))
            || File.ReadAllText(Path.Combine(valid.Path, "save/stats.json")) != "{}")
            throw new InvalidDataException("The game did not load the caller's content and persist in the launch directory.");

        var audioBoot = CheckStartupAudio(launcher);

        using var missing = new FixtureDirectory();
        missing.Write("folder with spaces/settings.ini", "[Config]\nSystem = folder with spaces/absent.lua\n");
        var failed = Capture(launcher, ["--godot", "--headless", "--quiet", "--", "-config", "folder with spaces/settings.ini"], missing.Path);
        if (failed.ExitCode != 2 || !failed.Stderr.Contains("absent.lua"))
            throw new InvalidDataException("Missing System did not propagate its filename and native exit status.");

        missing.Write("folder with spaces/absent.lua", "-- unregistered physical file");
        var unregistered = Capture(launcher, ["--godot", "--headless", "--quiet", "--", "-config", "folder with spaces/settings.ini"], missing.Path);
        if (unregistered.ExitCode != 2 || !unregistered.Stderr.Contains("absent.lua"))
            throw new InvalidDataException("An unregistered physical script must not select a native mode.");

        using var file = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, new { os = Environment.OSVersion.VersionString, architecture = "x64",
            original = OriginalExeSha256, launcherSha256 = Digest(File.ReadAllBytes(launcher)),
            gameSha256 = Digest(File.ReadAllBytes(game)), cases, validBoot = boot, audioBoot, missingScript = failed, unregisteredSystem = unregistered },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Console.WriteLine("PASS Windows help byte streams and launch directory, default and custom audio boot, and failure return");
    }

    internal static void RunStartupAudio(string releaseDirectory, string receipt)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new InvalidOperationException("Run launcher audio checks on native Windows x64.");
        string launcher = Path.Combine(releaseDirectory, "Ikemen.exe");
        var audioBoot = CheckStartupAudio(launcher);
        using var file = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, new { launcherSha256 = Digest(File.ReadAllBytes(launcher)), audioBoot });
        Console.WriteLine("PASS Windows launcher startup audio and Unicode log path");
    }

    private static Observation CheckStartupAudio(string launcher)
    {
        using var audioRoot = new FixtureDirectory();
        audioRoot.Write("audio.ini", "[Config]\nSystem = external/script/main.lua\nMotif = data/system.def\n"
            + "[Sound]\nSampleRate = 48000\n[Debug]\nDumpLuaTables = 1\n");
        audioRoot.Write("data/system.def", "[Info]\nname = Launch reader\n");
        string appData = Path.Combine(audioRoot.Path, "audio profile 音 🎵");
        var audioBoot = Capture(launcher, ["--godot", "--headless", "--quiet", "--quit-after", "4", "--",
            "-config", "audio.ini"], audioRoot.Path, appData);
        string godotLog = Path.Combine(appData, "Godot", "app_userdata", "Ikemen", "logs", "godot.log");
        if (audioBoot.ExitCode != 0 || !File.Exists(godotLog) || !Directory.Exists(Path.Combine(audioRoot.Path, "debug"))
            || File.ReadAllText(Path.Combine(audioRoot.Path, "save/stats.json")) != "{}")
            throw new InvalidDataException($"The launcher did not start with the 48000 Hz audio profile: {audioBoot.Stderr}");

        return audioBoot;
    }

    private sealed record Observation(string[] Command, int Pid, ushort ProcessMachine, ushort NativeMachine,
        int ExitCode, string StdoutBase64, string StderrBase64, string[] Directories, string[] Files)
    {
        internal string Stderr => Encoding.UTF8.GetString(Convert.FromBase64String(StderrBase64));
        internal bool SameResult(Observation other) => ExitCode == other.ExitCode && StdoutBase64 == other.StdoutBase64
            && StderrBase64 == other.StderrBase64 && Directories.SequenceEqual(other.Directories)
            && Files.SequenceEqual(other.Files);
    }

    private static Observation Capture(string exe, string[] args, string cwd, string? appData = null)
    {
        var info = new ProcessStartInfo(Path.GetFullPath(exe)) { WorkingDirectory = cwd, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        if (appData is not null) info.Environment["APPDATA"] = appData;
        using var process = Process.Start(info)!;
        if (!IsWow64Process2(process.Handle, out ushort processMachine, out ushort nativeMachine) ||
            (processMachine == 0 ? nativeMachine : processMachine) != 0x8664)
            throw new InvalidDataException("Expected an x64 process.");
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        Task readOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        Task readErr = process.StandardError.BaseStream.CopyToAsync(stderr);
        process.StandardInput.BaseStream.WriteByte(10);
        process.StandardInput.Close();
        if (!process.WaitForExit(25000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Private test process did not exit.");
        }
        Task.WaitAll(readOut, readErr);
        string[] Relative(IEnumerable<string> paths) => paths.Select(p => Path.GetRelativePath(cwd, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray();
        return new([Path.GetFileName(exe), ..args.Select(a => a == cwd ? "<content-root>" : a)], process.Id, processMachine,
            nativeMachine, process.ExitCode, Convert.ToBase64String(stdout.ToArray()), Convert.ToBase64String(stderr.ToArray()),
            Relative(Directory.GetDirectories(cwd, "*", SearchOption.AllDirectories)), Relative(Directory.GetFiles(cwd, "*", SearchOption.AllDirectories)));
    }

    private static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);
}
