// Port of the desktop configuration loading order in Ikemen GO src/config.go:222.
// See THIRD-PARTY-NOTICES.txt.
// The INI writer adapts gopkg.in/ini.v1 v1.67.0 file.go, Copyright 2017 Unknwon.
// Changes include C# streaming I/O and atomic replacement. See Resources/go-ini-LICENSE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Ikemen.Core;

public sealed class DesktopConfiguration
{
    private readonly Dictionary<string, Dictionary<string, string>> _sections = new(StringComparer.Ordinal)
    {
        [""] = new(StringComparer.Ordinal)
    };
    private readonly Dictionary<(string Section, string Key), string> _comments = new();
    private readonly Dictionary<(string Section, string Key), string> _normalized = new();
    private readonly HashSet<string> _removedSourceSections = new(StringComparer.OrdinalIgnoreCase);
    private DesktopConfiguration? _defaultSource;
    private DesktopConfiguration? _userSource;
    private DesktopConfiguration? _persistentSource;
    // setGameSpeed writes the runtime configuration struct, not the INI rows.
    internal long? RuntimeGameSpeed { get; set; }

    private static bool IsGameSpeed(string section, string key) =>
        section.Equals("Options", StringComparison.OrdinalIgnoreCase) &&
        key.Equals("GameSpeed", StringComparison.OrdinalIgnoreCase);
    internal bool IsSessionConfiguration => _persistentSource is not null;

    internal DesktopConfiguration Snapshot()
    {
        var copy = new DesktopConfiguration
        {
            _defaultSource = _defaultSource,
            _userSource = _userSource,
            _persistentSource = _persistentSource,
            RuntimeGameSpeed = RuntimeGameSpeed,
        };
        foreach (var (section, entries) in _sections)
            foreach (var (key, value) in entries)
                copy.Set(section, key, value, firstWins: false);
        foreach (var (key, value) in _normalized) copy._normalized.Add(key, value);
        copy._removedSourceSections.UnionWith(_removedSourceSections);
        return copy;
    }

    /// <summary>The configured linear WAV level supplied to each voice when there is no shared mixer.</summary>
    public float SoundEffectGain => (float)SoundMixerGain;

    /// <summary>The WAV and master gain used for double-precision sample processing.</summary>
    public double SoundMixerGain => Math.Max(0, 0.5 *
        (GetInt("Sound", "WavVolume") * (double)GetLong("Sound", "MasterVolume") * 0.0001));

    public bool AudioDucking => GetFlag("Sound", "AudioDucking");
    public bool ButtonAssist => GetFlag("Input", "ButtonAssist");
    public bool DarkenDebugCollisions => GetFlag("Debug", "ClsnDarken");
    public bool MacOSUseCommandKey => GetFlag("Debug", "MacOSUseCommandKey");
    public int AudioSampleRate => GetInt("Sound", "SampleRate");
    public int PauseMasterVolume => GetInt("Sound", "PauseMasterVolume");
    public int MaximumBackgroundMusicVolume => GetInt("Sound", "MaxBGMVolume");
    public bool BackgroundMusicRamBuffer => GetFlag("Sound", "BGMRAMBuffer");

    public bool FilterTrueColorSprites => GetFlag("Video", "RGBSpriteBilinearFilter");

    /// <summary>The original BGM mixer applies a base-two gain and mutes at and below its silence threshold.</summary>
    public double BackgroundMusicGain(int fileVolume)
    {
        double master = GetLong("Sound", "MasterVolume") / 100d;
        double authored = Math.Min(fileVolume, MaximumBackgroundMusicVolume) / 100d;
        double exponent = Math.Min(1, -5 + GetInt("Sound", "BGMVolume") * .06 * master * authored);
        return exponent <= -5 ? 0 : Math.Pow(2, exponent);
    }

    public string GetValue(string section, string key)
    {
        TryGetValue(section, key, out var value);
        return value;
    }

    /// <summary>Finds the final assignment, preserving the distinction between a blank and an omitted key.</summary>
    public bool TryGetValue(string section, string key, out string value)
    {
        bool found = false;
        value = "";
        foreach (var candidate in ValuesForAssignment(section, key))
        {
            value = candidate;
            found = true;
        }
        return found;
    }

    internal IEnumerable<KeyValuePair<string, string>> SectionEntries(string section)
    {
        foreach (var (name, entries) in _sections)
            if (SameSection(name, section))
                foreach (var entry in entries)
                    yield return entry;
    }

    internal IEnumerable<KeyValuePair<string, string>> OriginalSectionAssignments(string section)
    {
        foreach (var entry in (_defaultSource ?? this).SectionEntries(section))
            yield return entry;
        if (_userSource is not null)
            foreach (var entry in _userSource.SectionEntries(section))
                yield return entry;
    }

    internal IEnumerable<string> SectionNames => _sections.Keys;

    internal bool HasSection(string section) => _sections.Keys.Any(name => SameSection(name, section));

    internal void RemoveSection(string section)
    {
        string normalizedSection = ProfileSection(section);
        _removedSourceSections.Add(normalizedSection);
        foreach (string name in _sections.Keys.Where(name => name.Equals(section, StringComparison.OrdinalIgnoreCase)).ToArray())
            _sections.Remove(name);
        foreach (var name in _comments.Keys.Where(name => name.Section.Equals(section, StringComparison.OrdinalIgnoreCase)).ToArray())
            _comments.Remove(name);
        foreach (var name in _normalized.Keys.Where(name => name.Section.Equals(normalizedSection, StringComparison.OrdinalIgnoreCase)).ToArray())
            _normalized.Remove(name);
    }

    internal int GetInt(string section, string key) => unchecked((int)GetLong(section, key));

    internal long GetLong(string section, string key)
    {
        // Go parses signed INI integers at 64 bits before assignment to int32 or normalization.
        long value = 0;
        foreach (var candidate in ValuesForAssignment(section, key))
            if (long.TryParse(candidate.AsSpan().Trim(), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var number))
                value = number;
        return value;
    }

    internal float GetFloat(string section, string key, float fallback)
    {
        float value = fallback;
        foreach (var candidate in ValuesForAssignment(section, key))
            if (float.TryParse(candidate, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && float.IsFinite(number))
                value = number;
        return value;
    }

    /// <summary>GetKeyboardState only polls a Keys profile with a negative Joystick value.</summary>
    public bool IsKeyboardInputEnabled(int profile) =>
        profile > 0 && GetLong($"Keys_P{profile}", "Joystick") < 0;

    /// <summary>The input slot in the original SDL controller table, not an editor or rumble device.</summary>
    public int? JoypadInputDevice(int profile)
    {
        if (profile <= 0) return null;
        // input_sdl.go: MaxPlayerNo = 2 * MaxSimul + MaxAttachedChar. Check the
        // host-width config value first so e.g. 2^32 + 11 cannot alias slot 11.
        const int controllerSlots = 2 * 4 + 4;
        long device = GetLong($"Joystick_P{profile}", "Joystick");
        return device is >= 0 and < controllerSlots ? (int)device : null;
    }

    /// <summary>Returns the configured rumble device for a one-based desktop input profile.</summary>
    public (int Device, bool RumbleEnabled)? JoypadRumbleProfile(int profile)
    {
        if (profile <= 0) return null;
        string section = $"Joystick_P{profile}";
        // Preserve representable selections (including disconnected pads) for the editor,
        // but do not wrap a wider signed INI value to a different controller.
        long device = GetLong(section, "Joystick");
        return device is >= 0 and <= int.MaxValue ? ((int)device, GetFlag(section, "RumbleOn")) : null;
    }

    internal bool GetFlag(string section, string key)
    {
        var value = false;
        foreach (var candidate in ValuesForAssignment(section, key))
        {
            value = candidate.Trim() switch
            {
                "1" or "t" or "T" or "true" or "TRUE" or "True" => true,
                "0" or "f" or "F" or "false" or "FALSE" or "False" => false,
                _ => value,
            };
        }
        return value;
    }

    internal IEnumerable<string> ValuesForAssignment(string section, string key)
    {
        if (RuntimeGameSpeed is { } speed && IsGameSpeed(section, key))
        {
            yield return speed.ToString(CultureInfo.InvariantCulture);
            yield break;
        }
        if (!_removedSourceSections.Contains(ProfileSection(section)))
        {
            foreach (var value in (_defaultSource ?? this).RawMatches(section, key))
                yield return value;
            if (_userSource is not null)
                foreach (var value in _userSource.RawMatches(section, key))
                    yield return value;
        }
        if (_normalized.TryGetValue(NormalizedName(section, key), out var updated))
            yield return updated;
    }

    private IEnumerable<string> RawMatches(string section, string key)
    {
        foreach (var (candidateSection, values) in _sections)
            if (SameSection(candidateSection, section))
                foreach (var (candidateKey, value) in values)
                    if (string.Equals(candidateKey, key, StringComparison.OrdinalIgnoreCase))
                        yield return value;
    }

    private static string ReadDefaultText(string root)
    {
        var external = DesktopStartup.ExistingFile(root, "resources/defaultConfig.ini");
        if (external is not null)
            return File.ReadAllText(DesktopStartup.PhysicalPath(root, external));
        return EmbeddedDefaults();
    }

    private static string EmbeddedDefaults()
    {
        using var resource = typeof(DesktopConfiguration).Assembly.GetManifestResourceStream("Ikemen.Core.DefaultConfig.ini");
        using var reader = new StreamReader(resource ?? throw new InvalidOperationException("Missing defaults"));
        return reader.ReadToEnd();
    }

    internal string GetDefault(string section, string key) => _defaultSource?.GetValue(section, key) ?? "";

    public (float Stick, float Trigger) ControllerSensitivity =>
        (GetFloat("Input", "ControllerStickSensitivity", .5f), GetFloat("Input", "XinputTriggerSensitivity", .5f));

    internal static DesktopConfiguration Load(string root, string path, bool classifySelectedIniFailure = false)
    {
        string text = ReadDefaultText(root);
        string? user = DesktopStartup.ExistingFile(root, path) is { } existing
            ? File.ReadAllText(DesktopStartup.PhysicalPath(root, existing)) : null;
        if (user is null && DesktopMotifFile.ArchiveSeparator(DesktopStartup.Slash(path)) >= 0
            && DesktopMotifFile.Find(root, path) is { } member)
            user = Encoding.UTF8.GetString(DesktopMotifFile.Read(root, member));
        return FromSources(text, user, classifySelectedIniFailure);
    }

    // Standalone character scripts use the bytes hashed at import, not a later
    // reread from disk. Keep the normal desktop overlay and normalization rules.
    internal static DesktopConfiguration FromSources(string? defaults, string? user, bool classifySelectedIniFailure = false)
    {
        string text = defaults ?? EmbeddedDefaults();
        var merged = Parse(text, firstWins: false);
        merged._defaultSource = Parse(text, firstWins: false);
        if (user is not null)
        {
            try
            {
                merged._userSource = Parse(user, firstWins: true);
            }
            catch (FormatException error) when (classifySelectedIniFailure)
            {
                throw new StartupConfigurationParseException(error);
            }
            foreach (var (section, values) in merged._userSource._sections)
            {
                merged.Section(section);
                foreach (var (key, value) in values)
                    merged.Set(section, key, value, firstWins: false);
            }
        }

        merged.Normalize();
        return merged;
    }

    internal static DesktopConfiguration Parse(string text, bool firstWins)
    {
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        var config = new DesktopConfiguration();
        var section = "";
        var comment = new StringBuilder();

        while (reader.ReadLine() is { } raw)
        {
            var line = raw.TrimStart();
            if (line.Length == 0)
                continue;
            if (line[0] is ';' or '#')
            {
                // LoadINIText normalizes source lines to LF on every desktop.
                comment.Append(line).Append('\n');
                continue;
            }
            if (line[0] == '[')
            {
                var closing = line.LastIndexOf(']');
                if (closing < 0)
                    throw new FormatException($"Unclosed INI section: {line}");
                section = line[1..closing];
                config.Section(section);
                TakeInlineComment(line[(closing + 1)..], comment);
                config.RememberComment(section, "", comment);
                continue;
            }
            var (key, valueOffset) = ReadKey(line);
            if (valueOffset < 0) continue;
            var value = ReadValue(line[valueOffset..], reader, comment);
            if (config.Set(section, key, value, firstWins))
                config.RememberComment(section, key, comment);
            else
                comment.Clear();
        }
        return config;
    }

    private void RememberComment(string section, string key, StringBuilder comment)
    {
        if (comment.Length > 0)
        {
            _comments[(section, key)] = comment.ToString().Trim();
            comment.Clear();
        }
        else _comments.Remove((section, key));
    }

    private Dictionary<string, string> Section(string section)
    {
        if (!_sections.TryGetValue(section, out var values))
        {
            values = new Dictionary<string, string>(StringComparer.Ordinal);
            _sections.Add(section, values);
        }
        return values;
    }

    private bool Set(string section, string key, string value, bool firstWins)
    {
        var values = Section(section);
        if (firstWins)
            return values.TryAdd(key, value);
        values[key] = value;
        return true;
    }

    private static (string Key, int ValueOffset) ReadKey(string line)
    {
        var quote = line.StartsWith("\"\"\"", StringComparison.Ordinal) && line.Length > 6 ? "\"\"\""
            : line[0] is '"' or '`' ? line[..1] : "";
        int position = 0;
        string? quotedKey = null;
        if (quote.Length != 0)
        {
            int close = line.IndexOf(quote, quote.Length, StringComparison.Ordinal);
            if (close < 0) throw new FormatException($"Missing closing INI key quote: {line}");
            quotedKey = line[quote.Length..close].Trim();
            position = close + quote.Length;
        }
        int delimiter = line.IndexOfAny(['=', ':'], position);
        return delimiter <= 0 ? ("", -1) : (quotedKey ?? line[..delimiter].Trim(), delimiter + 1);
    }

    private static string TakeInlineComment(string value, StringBuilder comment)
    {
        var at = value.IndexOfAny([';', '#']);
        if (at < 0) return value;
        comment.Append(value.AsSpan(at));
        return value[..at].TrimEnd();
    }

    private static string ReadValue(string input, StringReader reader, StringBuilder comment)
    {
        var value = input.TrimStart();
        var quote = value.StartsWith("\"\"\"", StringComparison.Ordinal) ? "\"\"\""
            : value.StartsWith('`') ? "`" : "";
        if (quote.Length != 0)
        {
            var tail = value[quote.Length..];
            int close = tail.LastIndexOf(quote, StringComparison.Ordinal);
            if (close >= 0) return tail[..close];
            var result = new StringBuilder(tail);
            while (reader.ReadLine() is { } next)
            {
                result.Append('\n');
                close = next.LastIndexOf(quote, StringComparison.Ordinal);
                if (close >= 0)
                {
                    TakeInlineComment(next[(close + quote.Length)..], comment);
                    return result.Append(next.AsSpan(0, close)).ToString();
                }
                result.Append(next);
            }
            throw new FormatException("Missing closing quote in multiline INI value");
        }

        value = value.TrimEnd();
        if (value.EndsWith('\\'))
        {
            var joined = new StringBuilder(value[..^1]);
            while (reader.ReadLine() is { } next)
            {
                string part = next.Trim();
                if (!part.EndsWith('\\')) return joined.Append(part).ToString();
                joined.Append(part.AsSpan(0, part.Length - 1));
            }
            return joined.ToString();
        }
        value = TakeInlineComment(value, comment);
        if (value.Length >= 2 && value[0] is '\'' or '"' && value.IndexOf(value[0], 1) == value.Length - 1)
            return value[1..^1];
        return value;
    }

    /// <summary>Copies the effective settings for a temporary gameplay session.</summary>
    internal DesktopConfiguration CopyForSession()
    {
        var copy = new DesktopConfiguration
        {
            _defaultSource = _defaultSource,
            _userSource = _userSource,
            _persistentSource = _persistentSource ?? this,
            RuntimeGameSpeed = RuntimeGameSpeed,
        };
        foreach (var (section, entries) in _sections)
            copy._sections[section] = new(entries, entries.Comparer);
        foreach (var (name, value) in _normalized)
            copy._normalized.Add(name, value);
        copy._removedSourceSections.UnionWith(_removedSourceSections);
        return copy;
    }

    internal void Normalize()
    {
        // Match the assignment order and bounds in Config.normalize.
        Limit("Config", "Players", 1, 8);
        Limit("Options", "Difficulty", 1, 8);
        Limit("Options", "GameSpeed", -9, 9);
        Limit("Options", "GameSpeedStep", 1, 60);
        Limit("Options", "Simul.Max", GetInt("Options", "Simul.Min"), 4);
        Limit("Options", "Simul.Min", 2, 4);
        Limit("Options", "Tag.Max", GetInt("Options", "Tag.Min"), 4);
        Limit("Options", "Tag.Min", 2, 4);
        Limit("Video", "Framerate", 1, 840);
        Limit("Netplay", "ListenPort", 1, 65535);
        var folder = GetValue("Config", "ScreenshotFolder").Trim().Replace('\\', '/');
        if (folder.Length > 0)
            SetNormalized("Config", "ScreenshotFolder", folder.EndsWith('/') ? folder : folder + "/");

        if (GetInt("Sound", "SampleRate") is not (22050 or 44100 or 48000))
            SetInt("Sound", "SampleRate", 44100);
        Limit("Input", "SOCDResolution", 0, 4);
        Limit("Input", "UiRepeatDelay", 0, int.MaxValue);
        Limit("Input", "UiRepeatRate", 1, int.MaxValue);
        Limit("Sound", "AudioResampleQuality", 1, 16);
        Limit("Sound", "MaxBGMVolume", 100, 250);
        float panningRange = Math.Clamp(GetFloat("Sound", "PanningRange", 30), 0, 100);
        SetNormalized("Sound", "PanningRange", panningRange.ToString(CultureInfo.InvariantCulture));
        Limit("Sound", "PauseMasterVolume", 0, 100);
        Limit("Sound", "WavChannels", 1, 256);

        if (GetInt("Video", "MSAA") is not (0 or 2 or 4 or 6 or 8 or 16 or 32))
            SetInt("Video", "MSAA", 0);
        if (GetInt("Video", "ImageSuballocThresholdKB") < 0)
            SetInt("Video", "ImageSuballocThresholdKB", 256);
        if (GetInt("Video", "ImageSuballocBlockSizeMB") < 1)
            SetInt("Video", "ImageSuballocBlockSizeMB", 64);
    }

    private void Limit(string section, string key, int low, int high)
    {
        var value = GetInt(section, key);
        SetInt(section, key, value < low ? low : value > high ? high : value);
    }

    private void SetInt(string section, string key, int value) =>
        SetNormalized(section, key, value.ToString(CultureInfo.InvariantCulture));

    internal void SetOption(string section, string key, string text)
    {
        if (IsGameSpeed(section, key)) RuntimeGameSpeed = null;
        if (IsUnderscoredProfile(section) && !_sections.Keys.Contains(section, StringComparer.OrdinalIgnoreCase))
            section = section.Replace('_', ' ');
        SetNormalized(section, key, text);

        // The INI reader accepts differently cased section and key spellings.
        // Update those rows too so a later alias cannot restore a stale value on reload.
        foreach (var (sectionName, values) in _sections)
        {
            if (!SameSection(sectionName, section)) continue;
            foreach (var existingKey in values.Keys.Where(name => name.Equals(key, StringComparison.OrdinalIgnoreCase)).ToArray())
                values[existingKey] = text;
        }
    }

    private static (string Section, string Key) NormalizedName(string section, string key) =>
        (ProfileSection(section).ToUpperInvariant(), key.ToUpperInvariant());

    private static bool SameSection(string first, string second) =>
        string.Equals(ProfileSection(first), ProfileSection(second), StringComparison.OrdinalIgnoreCase);

    private static string ProfileSection(string name) => name.StartsWith("Keys P", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Joystick P", StringComparison.OrdinalIgnoreCase) ? name.Replace(' ', '_') : name;

    private static bool IsUnderscoredProfile(string name) => name.StartsWith("Keys_P", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Joystick_P", StringComparison.OrdinalIgnoreCase);

    private void SetNormalized(string section, string key, string value)
    {
        _normalized[NormalizedName(section, key)] = value;
        Set(section, key, value, firstWins: false);
    }

    private static string ConfigValueForSave(string value)
    {
        if (value is "true" or "false")
            return value == "true" ? "1" : "0";
        if (value.Contains('\n') || value.Contains('`'))
            return "\"\"\"" + value + "\"\"\"";
        if (value.Contains(';') || value.Contains('#'))
            return $"`{value}`";
        if (value.Length != value.Trim().Length)
            return $"\"{value}\"";
        return value;
    }

    private static string KeyForSave(string key)
    {
        if (key.IndexOfAny(['"', '=', ':']) >= 0) return $"`{key}`";
        if (key.Contains('`')) return "\"\"\"" + key + "\"\"\"";
        return key;
    }

    private void WriteComment(TextWriter writer, string section, string key)
    {
        if (!_comments.TryGetValue((section, key), out var comment)) return;
        // go-ini splits its stored LF-normalized comment on the platform line
        // break. On Windows, interior LFs therefore remain inside the comment.
        foreach (var line in comment.Split(writer.NewLine, StringSplitOptions.None))
            writer.WriteLine(line[0] + " " + line[1..].Trim());
    }

    internal void TrySave(string path)
    {
        // The original loadConfig returns the effective options even if its implicit save fails.
        try
        {
            Save(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    internal void SaveMapEntry(string section, string key, string? value, string path)
    {
        var entries = Section(section);
        bool existed = entries.TryGetValue(key, out var previous);
        if (value is null) entries.Remove(key);
        else entries[key] = value;
        try
        {
            Save(path);
        }
        catch
        {
            if (existed) entries[key] = previous!;
            else entries.Remove(key);
            throw;
        }
        if (value is null) _comments.Remove((section, key));
    }

    public void Save(string path)
    {
        if (_persistentSource is { } persistent)
        {
            persistent.Save(path);
            return;
        }

        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temporary = Path.Combine(parent, Path.GetRandomFileName());
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew))
            using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
            {
                bool firstSection = true;
                foreach (var (section, values) in _sections)
                {
                    if (section.Length == 0 && values.Count == 0) continue;
                    if (!firstSection) writer.WriteLine();
                    firstSection = false;
                    if (section.Length > 0)
                    {
                        WriteComment(writer, section, "");
                        writer.WriteLine($"[{section}]");
                    }
                    int width = values.Count == 0 ? 0
                        : values.Keys.Max(key => Encoding.UTF8.GetByteCount(KeyForSave(key)));
                    foreach (var (key, value) in values)
                    {
                        WriteComment(writer, section, key);
                        var spelling = KeyForSave(key);
                        writer.Write(spelling);
                        writer.Write(new string(' ', width - Encoding.UTF8.GetByteCount(spelling)));
                        writer.WriteLine($" = {ConfigValueForSave(value)}");
                    }
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
