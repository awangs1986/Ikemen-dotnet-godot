// Startup behavior ported from Ikemen GO src/{main,config,motif,common}.go
// at 81c6da71d689625e20db79586815b695da00dd6d. See THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core.Content;

namespace Ikemen.Core;

public enum DesktopLaunchMode { Menu, QuickVersus, Storyboard }

public sealed class MissingSystemScriptException(string script, string path, IOException inner)
    : FileNotFoundException($"Cannot open the configured system script '{script}'.", path, inner)
{
    public const int ExitStatus = 2;
}

public sealed class StartupStatsFileException(string argument, Exception inner)
    : IOException($"Cannot open the startup stats file '{argument}': {inner.Message}", inner)
{
    public const int ExitStatus = 2;
}

public sealed class StartupStatsDecodeException(string path, string phase, Exception inner)
    : IOException($"Cannot {phase} the startup stats file '{path}': {inner.Message}", inner)
{
    public const int ExitStatus = 2;
}

public sealed class StartupConfigurationParseException(FormatException inner)
    : FormatException(inner.Message, inner)
{
    public const int ExitStatus = 2;
}

public sealed class StartupConfigurationSaveException(string path, Exception inner)
    : IOException($"Cannot save the startup config '{path}': {inner.Message}", inner)
{
    public const int ExitStatus = 2;
}

public sealed record DesktopVideoSettings(
    int GameWidth,
    int GameHeight,
    int WindowWidth,
    int WindowHeight,
    bool Fullscreen,
    bool Borderless,
    bool CenterWindow,
    bool KeepAspect,
    bool LinearWindowScale,
    int RenderFramerate,
    bool VSync)
{
    public bool StageModelsEnabled { get; init; } = true;
    public bool ModelShadowsEnabled { get; init; } = true;
    public int Msaa { get; init; }
    public string RenderMode { get; init; } = "OpenGL 3.3";
}

public sealed record DesktopStartupPlan(
    string ContentRoot,
    string ConfigPath,
    string MotifPath,
    string MotifName,
    string MotifSha256,
    string SystemScript,
    string StatsPath,
    string Platform,
    string ProcessArchitecture,
    IReadOnlyDictionary<string, string> CommandLine,
    DesktopConfiguration Configuration,
    DesktopVideoSettings Video,
    string Language,
    bool JoystickEnabled,
    DesktopLaunchMode LaunchMode,
    string? Storyboard)
{
    public DesktopConfiguration Motif { get; init; } = new();
    internal bool PersistStartupFiles { get; init; }
    internal Lazy<DesktopModuleSession>? NativeModules { get; init; }

    /// <summary>Enter the external module block once, after the stock startup prerequisites.</summary>
    public void LoadNativeModules() => _ = NativeModules?.Value;

    /// <summary>The stock frontend reads one JSON value when it loads unlock records.</summary>
    public void ValidateStartupStatsJson()
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(DesktopStartup.PhysicalPath(ContentRoot, StatsPath));
        }
        catch (Exception error) when (!PersistStartupFiles && error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Read-only probes do not create the default stats file before entering the frontend.
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new StartupStatsDecodeException(StatsPath, "read", error);
        }
        try
        {
            // Go's Decoder.Decode is called once, so trailing bytes are neither validated nor rewritten.
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 10000 });
            using var document = JsonDocument.ParseValue(ref reader);
        }
        catch (JsonException error)
        {
            throw new StartupStatsDecodeException(StatsPath, "parse", error);
        }
    }
    internal PreparedFightMedia BootFightMedia { get; } = new();

    /// <summary>Freezes the current settings before a background match load starts.</summary>
    public DesktopStartupPlan SnapshotForMatchLoad() => this with { Configuration = Configuration.Snapshot() };

    public bool IsFirstRun => Configuration.GetFlag("Config", "FirstRun");
    public int BootLoadingMode => Configuration.GetInt("Config", "BootLoadingMode");

    public void AcknowledgeFirstRun()
    {
        Configuration.SetOption("Config", "FirstRun", "0");
        SaveConfigurationChanges();
    }

    internal void SaveConfigurationChanges() => SaveConfigurationChanges(Configuration.Save);

    internal void SaveConfigurationChanges(Action<string> save)
    {
        try
        {
            // saveGameOption writes the path supplied to the launcher, not the spelling found
            // by the read-side case-insensitive search, and never makes its parent directories.
            if (ConfigPath.Length == 0)
                throw new FileNotFoundException("The config filename is empty.");
            var physical = DesktopStartup.PhysicalPath(ContentRoot, ConfigPath);
            if (Directory.Exists(physical))
                throw new IOException("The config path is a directory.");
            save(physical);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new StartupConfigurationSaveException(ConfigPath, error);
        }
    }
}

public static class DesktopStartup
{
    internal const string ReleaseVersion = "v1.0.0";
    internal const string ReleaseBuildTime = "2026.09.12";
    private const string DefaultConfigPath = "save/config.ini";
    private static int bannerWritten;

    /// <summary>Windows stdout_windows.go init and LogMessage, using the pinned release's link-time identity.</summary>
    public static void WritePlatformBanner(TextWriter error)
    {
        if (OperatingSystem.IsWindows() && System.Threading.Interlocked.Exchange(ref bannerWritten, 1) == 0)
            error.Write($"Ikemen, GO!\nVersion: {ReleaseVersion} Build Time: {ReleaseBuildTime}\n");
    }

    public static bool TryShowHelp(IReadOnlyList<string> arguments, TextReader input, TextWriter output) =>
        TryShowHelp(arguments, input, output, writableContentRoot: null);

    public static bool TryShowHelp(IReadOnlyList<string> arguments, TextReader input, TextWriter output,
                                   string? writableContentRoot)
    {
        if (!DesktopCommandLine.RequestsHelp(DesktopCommandLine.Parse(arguments)))
            return false;

        if (writableContentRoot is not null && Directory.Exists(writableContentRoot))
            PrepareSaveDirectories(Path.GetFullPath(writableContentRoot));
        using var resource = typeof(DesktopStartup).Assembly.GetManifestResourceStream("Ikemen.Core.LauncherHelp.txt");
        using var reader = new StreamReader(resource ?? throw new InvalidOperationException("Missing launcher help"));
        output.Write(reader.ReadToEnd());
        output.Flush();
        input.ReadLine();
        return true;
    }

    public static DesktopStartupPlan Load(string contentRoot, IReadOnlyList<string> arguments, bool persist,
        string? systemLocale = null) =>
        ReadPlan(contentRoot, arguments, persist, systemLocale, (root, _, identifier) => RequireScriptFile(root, identifier));

    /// <summary>Reads the effective video settings before creating a desktop window.</summary>
    public static DesktopVideoSettings ReadVideoSettings(string contentRoot, IReadOnlyList<string> arguments)
    {
        return ReadHostSettings(contentRoot, arguments).Video;
    }

    /// <summary>Reads settings needed before the host initializes its window or audio.</summary>
    public static (DesktopVideoSettings Video, int AudioSampleRate) ReadHostSettings(
        string contentRoot, IReadOnlyList<string> arguments)
    {
        var options = DesktopCommandLine.Parse(arguments);
        var config = DesktopConfiguration.Load(Path.GetFullPath(contentRoot),
            options.GetValueOrDefault("-config", DefaultConfigPath));
        return (GetVideoSettings(config, options), config.AudioSampleRate);
    }

    internal static DesktopStartupPlan ReadPlan(string contentRoot, IReadOnlyList<string> arguments, bool persist,
        string? systemLocale, Action<string, string, string> selectSystem)
    {
        var options = DesktopCommandLine.Parse(arguments);
        if (DesktopCommandLine.RequestsHelp(options))
            throw new ArgumentException("Present launcher help through TryShowHelp before loading content", nameof(arguments));
        var root = Path.GetFullPath(contentRoot);
        var configPath = options.GetValueOrDefault("-config", DefaultConfigPath);
        options.TryAdd("-stats", Path.Combine("save", "stats.json"));
        var statsPath = options["-stats"];
        if (persist)
            InitializeSaveDirectory(root, statsPath);
        // Preserve the Linux launcher's failure status without reproducing its pre-render panic.
        var config = DesktopConfiguration.Load(root, configPath, classifySelectedIniFailure: OperatingSystem.IsLinux());
        if (persist)
        {
            config.TrySave(PhysicalPath(root, configPath));
            if (config.GetFlag("Debug", "DumpLuaTables"))
                TryCreateStartupDirectory(root, "debug");
        }
        var systemScript = config.GetValue("Config", "System");
        selectSystem(root, configPath, systemScript);
        var motif = options.GetValueOrDefault("-r",
            options.GetValueOrDefault("-rubric", config.GetValue("Config", "Motif")));
        var motifPath = DesktopMotifFile.Resolve(root, motif);
        var motifBytes = DesktopMotifFile.Read(root, motifPath);
        var motifText = ScreenpackInfoBox.ReadRawTextSections(System.Text.Encoding.UTF8.GetString(motifBytes));
        var motifInfo = DesktopConfiguration.Parse(motifText, firstWins: true);
        var name = motifInfo.GetValue("Info", "name");
        return new DesktopStartupPlan(root, configPath, motifPath, name,
            Convert.ToHexString(SHA256.HashData(motifBytes)).ToLowerInvariant(),
            systemScript, statsPath, PlatformName(),
            RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            new ReadOnlyDictionary<string, string>(options), config,
            GetVideoSettings(config, options), GetLanguage(config.GetValue("Config", "Language"), systemLocale),
            !options.ContainsKey("-nojoy"), GetLaunchMode(options), options.GetValueOrDefault("-storyboard")) { Motif = motifInfo, PersistStartupFiles = persist };
    }

    private static void RequireScriptFile(string root, string systemScript)
    {
        var scriptPath = PhysicalPath(root, systemScript);
        try
        {
            using var script = File.OpenRead(scriptPath);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new MissingSystemScriptException(systemScript, scriptPath, error);
        }
    }

    public static string DefaultContentRoot(string? executable = null)
    {
        var binaryDirectory = executable is null ? AppContext.BaseDirectory
            : Path.GetDirectoryName(Path.GetFullPath(executable))!;
        if (OperatingSystem.IsMacOS())
        {
            var directory = new DirectoryInfo(binaryDirectory);
            if (directory.Name == "MacOS" && directory.Parent?.Name == "Contents"
                && directory.Parent.Parent is { } bundle && bundle.Name.EndsWith(".app", StringComparison.Ordinal)
                && bundle.Parent is { } bundleParent)
                return bundleParent.FullName;
        }
        return Directory.GetCurrentDirectory();
    }

    private static DesktopVideoSettings GetVideoSettings(DesktopConfiguration config, Dictionary<string, string> options)
    {
        var gameWidth = OptionInt32(options, "-width", config.GetInt("Video", "GameWidth"));
        var gameHeight = OptionInt32(options, "-height", config.GetInt("Video", "GameHeight"));
        var windowWidth = config.GetInt("Video", "WindowWidth");
        var windowHeight = config.GetInt("Video", "WindowHeight");
        if (windowWidth <= 0 && windowHeight <= 0)
            (windowWidth, windowHeight) = (gameWidth, gameHeight);
        return new DesktopVideoSettings(gameWidth, gameHeight, windowWidth, windowHeight,
            config.GetFlag("Video", "Fullscreen") && !options.ContainsKey("-windowed"),
            config.GetFlag("Video", "Borderless"), config.GetFlag("Video", "WindowCentered"),
            config.GetFlag("Video", "KeepAspect"), config.GetFlag("Video", "WindowScaleMode"),
            config.GetInt("Video", "Framerate"), config.GetFlag("Video", "VSync"))
        {
            StageModelsEnabled = config.GetFlag("Video", "EnableModel"),
            ModelShadowsEnabled = config.GetFlag("Video", "EnableModelShadow"),
            Msaa = config.GetInt("Video", "MSAA"),
            RenderMode = config.GetValue("Video", "RenderMode"),
        };
    }

    public static (string Driver, string? Warning) ResolveRenderingDriver(string renderMode) =>
        renderMode switch
        {
            "Vulkan 1.3" => ("vulkan", null),
            "OpenGL 3.3" or "OpenGL ES 3.2" => ("opengl3", null),
            _ => ("opengl3", $"Unsupported Video.RenderMode '{renderMode}'; falling back to OpenGL 3.3."),
        };

    private static int OptionInt32(Dictionary<string, string> options, string flag, int fallback)
    {
        if (!options.TryGetValue(flag, out var text))
            return fallback;
        if (!System.Numerics.BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            return 0;
        if (value < int.MinValue)
            return int.MinValue;
        if (value > int.MaxValue)
            return int.MaxValue;
        return (int)value;
    }

    /// <summary>Uses the platform's preference order for the original system language option.</summary>
    public static string DetectSystemLocale(string? desktopLocale = null)
    {
        if (!OperatingSystem.IsLinux())
            return desktopLocale ?? CultureInfo.CurrentCulture.Name;

        // The Godot Linux locale reports LANG; the original also gives LC_ALL and LC_MESSAGES priority.
        foreach (var key in new[] { "LC_ALL", "LC_MESSAGES", "LANG" })
        {
            var value = Environment.GetEnvironmentVariable(key)?.Trim();
            if (!string.IsNullOrEmpty(value))
                return value;
        }
        return "";
    }

    internal static string GetLanguage(string value, string? systemLocale)
    {
        var language = value.Trim().ToLowerInvariant();
        if (language == "system")
        {
            language = (systemLocale ?? DetectSystemLocale()).Trim().ToLowerInvariant();
            if (language is "" or "c" or "posix" || language.Length < 2
                || language[0] is < 'a' or > 'z' || language[1] is < 'a' or > 'z')
                return "en";
        }
        return language.Length >= 2 ? language[..2] : language.Length == 0 ? "en" : language;
    }

    private static DesktopLaunchMode GetLaunchMode(Dictionary<string, string> options)
    {
        var quickVersus = options.ContainsKey("-p1") && options.ContainsKey("-p2");
        if (quickVersus && !options.ContainsKey("-loadmotif"))
            return DesktopLaunchMode.QuickVersus;
        if (options.ContainsKey("-storyboard"))
            return DesktopLaunchMode.Storyboard;
        return quickVersus ? DesktopLaunchMode.QuickVersus : DesktopLaunchMode.Menu;
    }

    private static void PrepareSaveDirectories(string root)
    {
        foreach (var directory in new[] { "save", "save/replays", "save/logs" })
            TryCreateStartupDirectory(root, directory);
    }

    private static void TryCreateStartupDirectory(string root, string directory)
    {
        const UnixFileMode mode = UnixFileMode.StickyBit
            | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        try
        {
            var path = PhysicalPath(root, directory);
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(path);
            else
                Directory.CreateDirectory(path, mode);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // main.go ignores MkdirAll errors and continues booting.
        }
    }

    private static void InitializeSaveDirectory(string root, string statsPath)
    {
        PrepareSaveDirectories(root);
        try
        {
            // Go treats an explicitly empty -stats argument as an empty filename, not the game root.
            if (statsPath.Length == 0)
                throw new FileNotFoundException("The stats filename is empty.");
            var physical = PhysicalPath(root, statsPath);
            if (Directory.Exists(physical))
                throw new IOException("The stats path is a directory.");

            if (!File.Exists(physical))
            {
                try
                {
                    using var file = new FileStream(physical, FileMode.CreateNew);
                    file.Write("{}"u8);
                }
                catch (IOException) when (File.Exists(physical))
                {
                    // Another startup created the same stats file.
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new StartupStatsFileException(statsPath, error);
        }
    }

    internal static string PhysicalPath(string root, string path) => Path.GetFullPath(path, root);

    internal static string? ExistingFile(string root, string logical)
    {
        var full = PhysicalPath(root, logical);
        if (File.Exists(full))
            return Slash(logical);

        // Reuse the translated FileExist directory fallback once direct stat misses.
        var search = new CharacterFileSearch(root);
        if (search.ExistingFile(full) is not { } found)
            return null;
        return Slash(Path.IsPathFullyQualified(logical) ? found : search.Relative(found));
    }

    internal static string Slash(string path) => path.Replace(Path.DirectorySeparatorChar, '/');

    private static string PlatformName()
    {
        if (OperatingSystem.IsWindows())
            return "windows";
        return OperatingSystem.IsMacOS() ? "macos" : "linux";
    }
}
