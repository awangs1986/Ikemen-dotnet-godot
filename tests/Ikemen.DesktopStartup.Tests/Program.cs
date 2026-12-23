using Ikemen.Core;
using System.IO.Compression;
using System.Text;

if (args is ["--windows-launch", var upstream, var releaseDirectory, var receipt])
{
    WindowsLauncherChecks.Run(upstream, releaseDirectory, receipt);
    return;
}

if (args is ["--windows-launch-audio", var audioReleaseDirectory, var audioReceipt])
{
    WindowsLauncherChecks.RunStartupAudio(audioReleaseDirectory, audioReceipt);
    return;
}

if (args is ["--stock-title-demo", var contentRoot])
{
    SelectRosterChecks.CheckStockTitleDemo(contentRoot);
    return;
}

NativeModuleChecks.Run();
if (args is ["--native-modules-only"]) return;
NativeGameModeChecks.Run();
DesktopGameplayOptionChecks.Run();
KeyboardOverlayChecks.Run();
ReplayMenuPlaybackChecks.ReadDetachedServerMenu();
ReplaySessionSettingsChecks.KeepOverridesTemporary();
ReplaySessionSettingsChecks.CompareStrictSettings();
ReplaySessionSettingsChecks.ApplyBestEffort();
NetplaySessionSettingsChecks.Run();
NetworkAddressBookChecks.Run();

using (var errorStream = new StringWriter())
{
    DesktopStartup.WritePlatformBanner(errorStream);
    DesktopStartup.WritePlatformBanner(errorStream);
    var observed = OperatingSystem.IsWindows() ? "Ikemen, GO!\nVersion: v1.0.0 Build Time: 2026.09.12\n" : "";
    if (errorStream.ToString() != observed)
        throw new Exception("The platform startup banner must match the original stderr including LF.");
}
Console.WriteLine("PASS native platform banner matches the pinned desktop launcher");

var referenceHelp = File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "windows-help-h.out"));
foreach (var helpOption in new[] { "-h", "-?", "-%" })
{
    using var input = new StringReader("\nsecond line");
    using var output = new StringWriter();
    if (!DesktopStartup.TryShowHelp(["-config", "not-present.ini", helpOption], input, output)
        || output.ToString() != referenceHelp || input.ReadLine() != "second line")
        throw new Exception($"Help alias {helpOption} must match native stdout and consume one line");
}
using (var input = new StringReader("untouched"))
using (var output = new StringWriter())
{
    if (DesktopStartup.TryShowHelp(["-height", "600"], input, output)
        || output.GetStringBuilder().Length != 0 || input.ReadLine() != "untouched")
        throw new Exception("Ordinary boot arguments must not trigger or consume help");
}

Console.WriteLine("PASS three early help aliases match native upstream bytes and prompt semantics");

using (var helpRoot = new FixtureDirectory())
{
    using var output = new StringWriter();
    var path = helpRoot.Path;
    if (!DesktopStartup.TryShowHelp(["-h"], TextReader.Null, output, path) || output.ToString() != referenceHelp)
        throw new Exception("Native help must succeed in an empty working directory");
    var entries = Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)
        .Select(entry => Path.GetRelativePath(path, entry).Replace('\\', '/')).Order().ToArray();
    if (!entries.SequenceEqual(new[] { "save", "save/logs", "save/replays" }))
        throw new Exception("Help must create only the original save directories");
    if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        foreach (var entry in entries)
            if ((File.GetUnixFileMode(Path.Combine(path, entry)) & UnixFileMode.StickyBit) == 0)
                throw new Exception($"New directory {entry} must preserve the upstream sticky bit");
}
using (var helpRoot = new FixtureDirectory())
{
    using var output = new StringWriter();
    var missingRoot = Path.Combine(helpRoot.Path, "missing");
    if (!DesktopStartup.TryShowHelp(["-h"], TextReader.Null, output, missingRoot) || Directory.Exists(missingRoot))
        throw new Exception("Help must succeed without creating a missing content root");
    helpRoot.Write("save/replays", "keep");
    if (!DesktopStartup.TryShowHelp(["-h"], TextReader.Null, output, helpRoot.Path)
        || !Directory.Exists(Path.Combine(helpRoot.Path, "save/logs"))
        || File.ReadAllText(Path.Combine(helpRoot.Path, "save/replays")) != "keep")
        throw new Exception("A failed replay directory creation must allow help and log directory creation");
}
Console.WriteLine("PASS help creates only the original save directories and tolerates creation errors");

using var root = new FixtureDirectory();
root.Write("probe37/config.ini", "[Config]\nMotif = data/port37-base/system.def\nSystem = probe37/read.lua\n");
root.Write("probe37/read.lua", "-- fixture entrypoint");
root.Write("data/port37-base/system.def", "[Info]\nname = Port37 base\n");
root.Write("data/port37-alpha/system.def", "[Info]\nname = Port37 alpha\n");
root.Write("data/port37-beta/system.def", "[Info]\nname = Port37 beta\n");

var both = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini",
    "-rubric", "port37-beta", "-r", "port37-alpha"], persist: false);
if (both.MotifPath != "data/port37-alpha/system.def" || both.MotifName != "Port37 alpha")
    throw new Exception("Motif.resolvePath expected -r to override -rubric");

Console.WriteLine("PASS -r overrides -rubric using content-root theme directories");

var configured = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini"], persist: false);
var alias = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-rubric", "port37-beta"],
    persist: false);
var canonical = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-r", "port37-alpha"],
    persist: false);
if (configured.MotifPath != "data/port37-base/system.def" || alias.MotifPath != "data/port37-beta/system.def"
    || canonical.MotifPath != both.MotifPath)
    throw new Exception("Expected separate default, alias and canonical loader paths");

Console.WriteLine("PASS configured motif fallback and standalone aliases");

CheckArchivedConfiguration();
CheckArchivedMotif(root);
CheckArchivedFontBackslash();
ScreenpackAssetChecks.Run(root);
SelectRosterChecks.Run(root);

var nativeDefault = System.IO.Path.Combine("save", "stats.json");
if (configured.CommandLine["-stats"] != nativeDefault || configured.StatsPath != nativeDefault)
    throw new Exception("The default stats path must be present in the script-visible flag table.");
root.Write("probe37/debug.ini", "[Config]\nMotif = data/port37-base/system.def\nSystem = probe37/read.lua\n[Debug]\nDumpLuaTables = 1\n");
root.Write("probe37/player-stats.json", "{\"wins\":9}\n");
var debugPlan = DesktopStartup.Load(root.Path, ["-config", "probe37/debug.ini", "-stats", "probe37/player-stats.json"], persist: true);
if (!Directory.Exists(System.IO.Path.Combine(root.Path, "debug")) || debugPlan.CommandLine["-stats"] != "probe37/player-stats.json"
    || File.ReadAllText(System.IO.Path.Combine(root.Path, "probe37/player-stats.json")) != "{\"wins\":9}\n")
    throw new Exception("Debug and custom stats paths must match the original startup side effects.");

Console.WriteLine("PASS native stats flag, custom stats contents and debug directory at boot");

const string pendingConfig = "probe37/stats-path-rejected.ini";
root.Write(pendingConfig, "[Config]\nSystem = probe37/read.lua\n");
var unresolvedConfig = System.IO.Path.Combine(root.Path, pendingConfig);
var originalConfig = File.ReadAllBytes(unresolvedConfig);
foreach (var rejectedStats in new[] { "", "save/logs", "probe37/absent/records.json" })
{
    try
    {
        DesktopStartup.Load(root.Path, ["-config", pendingConfig, "-stats", rejectedStats], persist: true);
        throw new Exception("Expected the launcher to reject the stats output path.");
    }
    catch (StartupStatsFileException error) when (error.Message.Contains($"'{rejectedStats}'", StringComparison.Ordinal))
    {
        if (!File.ReadAllBytes(unresolvedConfig).SequenceEqual(originalConfig))
            throw new Exception("Stats failure must precede config persistence.");
    }
}
Console.WriteLine("PASS rejected stats paths fail before config save");

CheckSelectedIniFailure();

static void CheckSelectedIniFailure()
{
    using var fixture = new FixtureDirectory();
    const string malformed = "[Unclosed\n";
    const string path = "bad.ini";
    string[] flags = ["-config", path];
    string stats = Path.Combine(fixture.Path, "save/stats.json");
    fixture.Write(path, malformed);

    ExpectInvalidIni(() => DesktopStartup.ReadHostSettings(fixture.Path, flags));
    if (File.Exists(stats))
        throw new Exception("Preflight must not initialize stats.");
    try
    {
        DesktopStartup.Load(fixture.Path, ["-config", path, "-stats", "save/logs"], persist: true);
        throw new Exception("A rejected stats path must take precedence over a malformed INI.");
    }
    catch (StartupStatsFileException) { }

    ExpectInvalidIni(() => DesktopStartup.Load(fixture.Path, flags, persist: true), OperatingSystem.IsLinux());
    if (File.ReadAllText(stats) != "{}" || File.ReadAllText(Path.Combine(fixture.Path, path)) != malformed)
        throw new Exception("A malformed selected INI must fail after stats creation and before config save.");

    fixture.Write("external/script/main.lua", "-- entrypoint");
    fixture.Write("data/ikemen1/system.def", malformed);
    ExpectInvalidIni(() => DesktopStartup.Load(fixture.Path, [], persist: false));
    fixture.Write("data/ikemen1/system.def", "[Info]\nname = Valid\n");
    fixture.Write("resources/defaultConfig.ini", malformed);
    ExpectInvalidIni(() => DesktopStartup.Load(fixture.Path, [], persist: false));
    Console.WriteLine("PASS selected startup INI failure status, diagnostics, ordering and parser isolation");

    static void ExpectInvalidIni(Action load, bool classified = false)
    {
        const string message = "Unclosed INI section: [Unclosed";
        try
        {
            load();
            throw new Exception("Expected an unclosed INI section to fail.");
        }
        catch (FormatException error) when (error.Message == message)
        {
            if (classified)
            {
                if (error is not StartupConfigurationParseException || StartupConfigurationParseException.ExitStatus != 2
                    || error.InnerException is not FormatException cause || cause.Message != message)
                    throw new Exception("Expected the Linux startup status and original parser diagnostic.", error);
            }
            else if (error.GetType() != typeof(FormatException))
                throw new Exception("Unrelated formats must retain the original exception.", error);
        }
    }
}

var typedSave = DesktopStartup.Load(root.Path, ["-config", "probe37/debug.ini"], persist: false);
foreach (var path in new[] { "", "save/logs", "probe37/absent-config/options.ini" })
{
    var unwritable = typedSave with { ConfigPath = path };
    foreach (var save in new Action[] { new DesktopGameplayOptions(unwritable).Save, unwritable.AcknowledgeFirstRun })
    {
        try
        {
            save();
            throw new Exception("Explicit save accepted an unusable config path.");
        }
        catch (StartupConfigurationSaveException error) when (error.Message.Contains($"'{path}'", StringComparison.Ordinal))
        {
        }
    }
}
if (Directory.Exists(System.IO.Path.Combine(root.Path, "probe37/absent-config")))
    throw new Exception("The explicit save must not create a config path's parent.");
Console.WriteLine("PASS explicit launcher settings and first-run acknowledgement reject unusable config targets");

if (OperatingSystem.IsLinux())
{
    const string originalName = "probe37/OriginalCase.INI";
    const string requestedName = "probe37/originalcase.ini";
    const string content = "[Config]\nSystem = probe37/read.lua\nMotif = data/port37-base/system.def\n[Options]\nTime = 31\n";
    root.Write(originalName, content);
    var caseRead = DesktopStartup.Load(root.Path, ["-config", requestedName], persist: false);
    var caseOptions = new DesktopGameplayOptions(caseRead);
    if (caseOptions.Get(DesktopGameplayOption.RoundTime) != 31 || !caseOptions.Adjust(DesktopGameplayOption.RoundTime, -1))
        throw new Exception("Case-insensitive read must keep the source file's effective timer.");
    caseOptions.Save();
    if (File.ReadAllText(System.IO.Path.Combine(root.Path, originalName)) != content ||
        new DesktopGameplayOptions(DesktopStartup.Load(root.Path, ["-config", requestedName], persist: false))
            .Get(DesktopGameplayOption.RoundTime) != 30)
        throw new Exception("An explicit save must use the requested spelling independently of read fallback.");
    Console.WriteLine("PASS Linux launcher reads a case alias without overwriting it on save");
}

const string decodeStats = "probe37/decode-stats.json";
foreach (var (contents, parses) in new (string, bool)[]
{
    ("", false), ("{\"broken\": }", false), ("{}", true), ("{}\ntrailing", true), ("null", true), ("[1,2]", true),
})
{
    root.Write(decodeStats, contents);
    var statsPlan = DesktopStartup.Load(root.Path, ["-config", "probe37/debug.ini", "-stats", decodeStats], persist: true);
    try
    {
        statsPlan.ValidateStartupStatsJson();
        if (!parses) throw new Exception("Expected the frontend to reject the first stats JSON value.");
    }
    catch (StartupStatsDecodeException error) when (!parses && error.Message.Contains(decodeStats, StringComparison.Ordinal))
    {
    }
    if (File.ReadAllText(System.IO.Path.Combine(root.Path, decodeStats)) != contents)
        throw new Exception("Reading startup stats must not rewrite the source file.");
}
Console.WriteLine("PASS startup frontend decodes exactly the first JSON value without rewriting records");

if (OperatingSystem.IsLinux())
{
    string[] localeKeys = ["LC_ALL", "LC_MESSAGES", "LANG"];
    string?[] previousLocale = localeKeys.Select(Environment.GetEnvironmentVariable).ToArray();
    try
    {
        root.Write("probe37/system-locale.ini", "[Config]\nSystem = probe37/read.lua\nMotif = data/port37-base/system.def\nLanguage = system\n");
        foreach (var (all, messages, lang, expected) in new (string?, string?, string?, string)[]
        {
            ("zh_CN.UTF-8", "fr_FR.UTF-8", "ja_JP.UTF-8", "zh"),
            ("  ", "fr_FR.UTF-8", "ja_JP.UTF-8", "fr"),
            (null, null, "ja_JP.UTF-8", "ja"),
            ("POSIX", "fr_FR.UTF-8", "ja_JP.UTF-8", "en"),
            ("!", "fr_FR.UTF-8", "ja_JP.UTF-8", "en"),
            (null, null, null, "en"),
        })
        {
            Environment.SetEnvironmentVariable("LC_ALL", all);
            Environment.SetEnvironmentVariable("LC_MESSAGES", messages);
            Environment.SetEnvironmentVariable("LANG", lang);
            var locale = DesktopStartup.DetectSystemLocale("en_US");
            var plan = DesktopStartup.Load(root.Path, ["-config", "probe37/system-locale.ini"], persist: false, systemLocale: locale);
            if (plan.Language != expected || plan.Configuration.GetValue("Config", "Language") != "system")
                throw new Exception($"Expected Linux system locale {expected}, got {plan.Language}.");
        }
    }
    finally
    {
        for (int i = 0; i < localeKeys.Length; i++)
            Environment.SetEnvironmentVariable(localeKeys[i], previousLocale[i]);
    }
    Console.WriteLine("PASS Linux startup language respects LC_ALL, LC_MESSAGES and LANG");
}

var quick = DesktopStartup.Load(root.Path, ["p1", "p2", "-p1", ".pal", "4", "-nojoy",
    "-width", "-10", "-config", "probe37/config.ini", "-storyboard", "opening.def"], persist: false);
if (quick.LaunchMode != DesktopLaunchMode.QuickVersus || quick.Video.GameWidth != -10
    || quick.JoystickEnabled || quick.CommandLine["-p1"] != "p1" || quick.CommandLine["-p1.pal"] != "4")
    throw new Exception("Expected original positional slots, PowerShell flag suffixes and negative values");

Console.WriteLine("PASS physical argument shape preserves positional, split suffix and negative input");

foreach (var (token, value) in new (string, bool)[]
{
    ("-1_0", true), ("-1_2.3e-4_5", true), ("-0x_1.Cp-1_0", true), ("-InFiNiTy", true),
    ("-0x1.fffffffffffff7p1023", true), ("-0x1.fffffffffffff8p1023", false),
    ("-0x1p-99999", true), ("-0xp1", false), ("-0x1p0_", false),
    ("-1e9999", false), ("-0e9999", true), ("-1e-9999", true),
    ("-1 ", false), ("-1\n", false), ("-1__0", false), ("-NaN", false)
})
{
    var parsed = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-time", token, "-windowed"], persist: false);
    if (parsed.CommandLine["-time"] != (value ? token : "") || parsed.CommandLine.ContainsKey(token) == value ||
        parsed.CommandLine["-windowed"] != "true")
        throw new Exception($"Original CLI token classification for {System.Text.Json.JsonSerializer.Serialize(token)} differs.");
}
var suffixLineBreak = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-p1", ".ai\n", "-windowed"],
    persist: false);
if (suffixLineBreak.CommandLine["-p1"] != ".ai\n" || suffixLineBreak.CommandLine.ContainsKey("-p1.ai\n"))
    throw new Exception("A PowerShell split suffix must match to the exact end of the argument.");
Console.WriteLine("PASS CLI values keep original spelling, strict negative float grammar/range and exact suffix matching");

using (var startupVideo = new FixtureDirectory())
{
    const string configPath = "window settings/custom.ini";
    const string content = """
        [Config]
        System = user-mode.lua
        Motif = missing.def
        [Video]
        GameWidth = 960
        GameHeight = 540
        WindowWidth = 820
        WindowHeight = 458
        Fullscreen = 1
        """;
    startupVideo.Write(configPath, content);
    var video = DesktopStartup.ReadVideoSettings(startupVideo.Path,
        ["-config", configPath, "-width", "1024", "-height", "768", "-windowed"]);
    if ((video.GameWidth, video.GameHeight) != (1024, 768)
        || (video.WindowWidth, video.WindowHeight) != (820, 458) || video.Fullscreen
        || Directory.Exists(Path.Combine(startupVideo.Path, "save"))
        || File.ReadAllText(Path.Combine(startupVideo.Path, configPath)) != content)
        throw new Exception("Initial video settings must follow the caller's INI and CLI without opening game content or saving.");
}
Console.WriteLine("PASS initial window settings read the caller's INI and CLI without startup side effects");

root.Write("probe37/options.ini", """
    [Config]
    Motif = data/port37-base/system.def
    System = probe37/read.lua
    Language = pt-BR
    ScreenshotFolder = shots\old
    [Video]
    GameWidth = 640
    GameWidth = 800
    WindowWidth = 1024
    GameHeight = invalid
    Fullscreen = true
    Framerate = 999
    [Options]
    Difficulty = 99
    """);
var configuration = DesktopStartup.Load(root.Path, [
    "-config", "probe37/options.ini", "-windowed", "-width", "960",
], persist: true);
if (configuration.Video.GameWidth != 960 || configuration.Video.GameHeight != 720
    || configuration.Video.WindowWidth != 1024 || configuration.Video.WindowHeight != 0
    || configuration.Video.Fullscreen || configuration.Video.RenderFramerate != 840)
    throw new Exception("Expected Go CLI, typed INI fallback and window dimensions to agree");
if (configuration.Language != "pt" || configuration.Configuration.GetValue("Options", "Difficulty") != "8"
    || configuration.Configuration.GetValue("Config", "ScreenshotFolder") != "shots/old/")
    throw new Exception("Expected Go config normalization before save");
var reloaded = DesktopStartup.Load(root.Path, ["-config", "probe37/options.ini"], persist: false);
if (reloaded.Video.GameWidth != 640 || !reloaded.Video.Fullscreen
    || !File.ReadAllText(System.IO.Path.Combine(root.Path, "probe37/options.ini")).Contains("; Game native width"))
    throw new Exception("Expected the first file value and upstream comments to survive startup persistence");

Console.WriteLine("PASS typed settings normalize, CLI stays separate and persisted defaults reload");

root.Write("probe37/case.ini", """
    [config]
    motif = data/port37-base/system.def
    system = probe37/read.lua
    [video]
    gamewidth = 700
    GameWidth = invalid
    """);
var caseAliases = DesktopStartup.Load(root.Path, ["-config", "probe37/case.ini"], persist: false);
if (caseAliases.Video.GameWidth != 700 || caseAliases.MotifName != "Port37 base")
    throw new Exception("Expected case-insensitive field assignment and invalid-shadow fallback");

Console.WriteLine("PASS case-insensitive typed field assignment preserves the last valid value");

if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
{
    var original = Path.Combine(AppContext.BaseDirectory, "original-case.ini");
    root.Write("probe37/format.ini", File.ReadAllText(original));
    DesktopStartup.Load(root.Path, ["-config", "probe37/format.ini"], persist: true);
    var result = File.ReadAllBytes(Path.Combine(root.Path, "probe37/format.ini"));
    var digest = Sha256(result);
    var originalDigest = OperatingSystem.IsWindows()
        ? "66c7f61452037843884a93a30f236a460e1481bb25f6c3c9ecd01300a538e1b8"
        : "142b7e8c386819c3bd55e65a747272ccf78f3d0f87a1db13f443d6c66bfa3473";
    if (digest != originalDigest)
        throw new Exception($"Persisted config bytes differ from the original engine on this host: {digest}");
    Console.WriteLine("PASS saved configuration matches the independent same-platform original file byte for byte");
}

var extras = "before = yes\n" + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "original-case.ini"))
    + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "extra-options.ini"));
root.Write("probe37/extras.ini", extras);
var withExtras = DesktopStartup.Load(root.Path, ["-config", "probe37/extras.ini"], persist: true);
if (withExtras.Configuration.GetValue("Caption", "display:中文") != " Ready; go! "
    || withExtras.Configuration.GetValue("Caption", "secondary=key") != "quoted"
    || withExtras.Configuration.GetValue("Caption", "multiline") != "first\n  second ` line"
    || withExtras.Configuration.GetValue("Caption", "continued") != "thisvalue")
    throw new Exception("Expected quoted keys, comments, multiline and continued INI values to match go-ini");
var savedExtras = File.ReadAllBytes(Path.Combine(root.Path, "probe37/extras.ini"));
var expectedExtras = OperatingSystem.IsWindows() ? "ed492244ba75a08f3ff59e1c0533920e8d9183bd66288586c5fc02e124461127"
    : OperatingSystem.IsLinux() ? "f03102fe6558f5af2f5e88214ae4d5b8c64d998420da88b0fa2df2093b590597" : null;
if (expectedExtras is not null && Sha256(savedExtras) != expectedExtras)
    throw new Exception("Saved global keys, empty sections or UTF-8 alignment differ from the same-platform original file");
Console.WriteLine("PASS quoted and extended INI values survive a native-format save");

static void CheckArchivedConfiguration()
{
    using var root = new FixtureDirectory();
    const string settings = "\uFEFF[Options]\r\nLife = 77\r\nLife = 12\r\nDifficulty = 99\r\n"
        + "[Sound]\r\nSampleRate = 48000\r\n[Caption]\r\nTitle = 测试\r\n";
    root.Write("external/script/main.lua", "-- entrypoint");
    root.Write("data/ikemen1/system.def", "[Info]\nname = ZIP config test\n");
    root.Write("save/loose.ini", settings);
    root.Write("save/invalid.zip", "not a ZIP");
    string archivePath = Path.Combine(root.Path, "save/overlay.zip");
    using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
    using (var entry = archive.CreateEntry("Sub/Settings.ini").Open())
        entry.Write(Encoding.UTF8.GetBytes(settings));
    var original = File.ReadAllBytes(archivePath);

    const string member = "save/overlay.zip/sub/settings.ini";
    foreach (string path in new[] { "save/loose.ini", member, "save/overlay.zip/sub/absent.ini", "save/invalid.zip/sub/settings.ini" })
    {
        bool found = path is "save/loose.ini" or member;
        string[] flags = ["-config", path];
        var host = DesktopStartup.ReadHostSettings(root.Path, flags);
        var plan = DesktopStartup.Load(root.Path, flags, persist: path == member);
        if (host.AudioSampleRate != (found ? 48000 : 44100) || plan.ConfigPath != path
            || new DesktopGameplayOptions(plan).LifePercentage != (found ? 77 : 100)
            || found && (plan.Configuration.GetValue("Options", "Difficulty") != "8"
                || plan.Configuration.GetValue("Caption", "Title") != "测试"))
            throw new Exception($"Incorrect startup configuration overlay for {path}.");
    }
    if (!File.ReadAllBytes(archivePath).SequenceEqual(original))
        throw new Exception("Implicit config save changed the source ZIP.");
    Console.WriteLine("PASS -config loose and archived UTF-8 overlays, missing/invalid fallback and read-only ZIP");
}

static void CheckArchivedMotif(FixtureDirectory root)
{
    const string archived = "[Info]\r\nname = \"Archived title\"\r\nname = Repeated title\r\n";
    const string rootTheme = "[Info]\nname = Root archive\n";
    const string fallback = "[Info]\nname = Loose fallback\n";
    const string config = "probe37/zip.ini";
    root.Write(config, "[Config]\nMotif = data/themes.zip/scenes/system.def\nSystem = probe37/read.lua\n");
    root.Write("system.def", fallback);

    WriteThemeZip("data/themes.zip", "Scenes/System.Def", archived);
    WriteThemeZip("themes.zip", "Scenes/System.Def", rootTheme);
    WriteThemeZip("data/collection.zip", "System.Def", archived);

    AssertTheme("data/themes.zip/scenes/system.def", "Archived title", archived);
    AssertTheme("themes.zip/scenes/system.def", "Root archive", rootTheme, "-r", "themes.zip/scenes/system.def");
    AssertTheme("data/collection.zip/system.def", "Archived title", archived, "-rubric", "collection.zip");
    AssertTheme("data/collection.zip/system.def", "Archived title", archived,
        "-r", "collection.zip/system.def", "-rubric", "themes.zip/scenes/system.def");
    AssertTheme("system.def", "Loose fallback", fallback, "-r", "data/themes.zip/missing.def");

    File.Delete(Path.Combine(root.Path, "system.def"));
    root.Write("data/theme-b.def", fallback);
    AssertTheme("data/theme-b.def", "Loose fallback", fallback, "-rubric", "theme-b.def ");
    AssertTheme("data/theme-b.def", "Loose fallback", fallback, "-r", "theme-b.def ; note");
    AssertTheme("data/theme-b.def", "Loose fallback", fallback, "-r", "'theme-b.def'");
    AssertTheme("themes.zip/scenes/system.def", "Root archive", rootTheme, "-r", "themes.zip/scenes/system.def ");
    Console.WriteLine("PASS ZIP and loose motif selection preserves bytes, flag precedence and the downstream path fallback");
    return;

    void WriteThemeZip(string path, string entry, string content)
    {
        using var archive = ZipFile.Open(Path.Combine(root.Path, path), ZipArchiveMode.Create);
        using var stream = archive.CreateEntry(entry).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }

    void AssertTheme(string path, string name, string content, params string[] flags)
    {
        var startup = DesktopStartup.Load(root.Path, ["-config", config, .. flags], persist: false);
        if (startup.MotifPath != path || startup.MotifName != name
            || startup.MotifSha256 != Sha256(Encoding.UTF8.GetBytes(content)))
            throw new Exception($"Expected theme {path} with its original name and bytes, got {startup.MotifPath}");
    }
}

static void CheckArchivedFontBackslash()
{
    using var fontRoot = new FixtureDirectory();
    fontRoot.Write("probe37/font.ini", "[Config]\nMotif = data/font-theme/system.def\nSystem = probe37/read.lua\n");
    fontRoot.Write("probe37/read.lua", "-- fixture entrypoint");
    fontRoot.Write("data/font-theme/system.def", "[Info]\nname = Font ZIP test\n");
    const string fontDef = "[Fnt v2]\nfntversion = 2,00\nname = Test\n[Def]\ntype = truetype\nfile = face.ttf\nsize = 12,12\n";
    byte[] faceBytes = Encoding.ASCII.GetBytes("TTF-PAYLOAD-CHECK");
    string zipPath = Path.Combine(fontRoot.Path, "data/motif.zip");
    using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        using (var defEntry = archive.CreateEntry("font/test.def").Open())
            defEntry.Write(Encoding.UTF8.GetBytes(fontDef));
        using (var ttfEntry = archive.CreateEntry("font/face.ttf").Open())
            ttfEntry.Write(faceBytes);
    }

    // Loose directory whose name ends with .zip must still fall back to filesystem reads.
    fontRoot.Write("data/folder.zip/font/test.def", fontDef);
    File.WriteAllBytes(Path.Combine(fontRoot.Path, "data/folder.zip/font/face.ttf"), faceBytes);

    var startup = DesktopStartup.Load(fontRoot.Path, ["-config", "probe37/font.ini"], persist: false);
    string fullZipDef = Path.GetFullPath("data/motif.zip/font/test.def", fontRoot.Path);
    var zipped = ScreenpackFont.LoadResolved(startup, fullZipDef, -1);
    if (!zipped.HasGlyphPayload || !zipped.TrueTypeData.Span.SequenceEqual(faceBytes)
        || !zipped.FilePath.Replace('\\', '/').EndsWith("data/motif.zip/font/face.ttf", StringComparison.OrdinalIgnoreCase))
        throw new Exception($"Archived font failed to resolve payload from full path '{fullZipDef}'.");

    string fullMissing = Path.GetFullPath("data/motif.zip/font/missing.def", fontRoot.Path);
    try
    {
        _ = ScreenpackFont.LoadResolved(startup, fullMissing, -1);
        throw new Exception("Missing archive font member must throw FileNotFoundException.");
    }
    catch (FileNotFoundException) { }

    string fullFolderDef = Path.GetFullPath("data/folder.zip/font/test.def", fontRoot.Path);
    var looseFolder = ScreenpackFont.LoadResolved(startup, fullFolderDef, -1);
    if (!looseFolder.HasGlyphPayload || !looseFolder.TrueTypeData.Span.SequenceEqual(faceBytes))
        throw new Exception("Directory named *.zip must keep loose-file fallback.");

    Console.WriteLine("PASS FC-01 archived fonts load via backslash Path.GetFullPath, reject missing members, and keep folder.zip fallback");
}

static string Sha256(byte[] bytes) =>
    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

sealed class FixtureDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("ikemen-startup-").FullName;

    public void Write(string relative, string content)
    {
        string path = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
