using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ikemen.Core.States;

namespace Ikemen.Core.Content;

// Only the parts of the active host configuration read by Char.load and CharCompiler.Compile.
internal sealed class CharacterImportSettings
{
    private const string DefaultConfig = "upstream:src/resources/defaultConfig.ini";
    private readonly Dictionary<string, IniValue> common = new(StringComparer.Ordinal);
    internal Dictionary<string, string> SourceHashes { get; } = new(StringComparer.Ordinal);
    internal int BootLoadingMode { get; private set; }
    internal int PaletteLimit { get; private set; } = CharacterPaletteFiles.DefaultLimit;
    internal string Language { get; private set; } = "en";
    internal string MotifDirectory { get; private set; } = "";
    internal string FightDirectory { get; private set; } = "";
    internal CharacterScriptOptions ScriptOptions { get; private set; } = new();

    internal static CharacterImportSettings Read(CharacterFileSearch search, string? config,
        string? motifDefinition, string? fightDefinition, IReadOnlyList<CharacterSection>? sessionSettings = null)
    {
        var settings = new CharacterImportSettings();
        string motif = "data/ikemen1/system.def";
        var defaults = new[]
        {
            new IniValue("air", "data/common.air", DefaultConfig, 12),
            new IniValue("cmd", "data/common.cmd", DefaultConfig, 14),
            new IniValue("fx", "data/gofx/gofx.def", DefaultConfig, 21),
            new IniValue("const", "data/common.const", DefaultConfig, 16),
            new IniValue("states", "data/functions.zss, data/action.zss, data/demo.zss, data/dizzy.zss, data/guardbreak.zss, data/score.zss, data/system.zss, data/tag.zss, data/training.zss", DefaultConfig, 18),
        };
        foreach (var value in defaults) settings.common.Add(value.Key, value);

        byte[] Overlay(string path)
        {
            byte[] bytes = search.ReadBytes(path);
            string relative = search.Relative(path);
            settings.SourceHashes[relative] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            ApplySections(CharacterIni.Read(relative, bytes));
            return bytes;
        }

        void ApplySections(IEnumerable<CharacterSection> sections)
        {
            foreach (var section in sections)
            {
                if (section.Name == "common")
                    foreach (var pair in section.Values) settings.common[pair.Key] = pair.Value;
                if (section.Name == "config")
                {
                    settings.Language = section.Get("language")?.Text ?? settings.Language;
                    if (section.Get("palettemax") is IniValue limit)
                        settings.PaletteLimit = Math.Clamp(CharacterIni.ReadInteger(limit.Text), 0, ushort.MaxValue);
                    motif = section.Get("motif")?.Text ?? motif;
                    if (section.Get("bootloadingmode") is IniValue mode) settings.BootLoadingMode = CharacterIni.ReadInteger(mode.Text);
                }
                if (section.Name == "input")
                    settings.ScriptOptions = settings.ScriptOptions with
                    {
                        ControllerStickSensitivity = ReadFloat(section, "controllersticksensitivity",
                            settings.ScriptOptions.ControllerStickSensitivity),
                    };
                if (section.Name == "options")
                    settings.ScriptOptions = settings.ScriptOptions with
                    {
                        TurnsRecoveryBase = ReadFloat(section, "turns.recovery.base", settings.ScriptOptions.TurnsRecoveryBase),
                        TurnsRecoveryBonus = ReadFloat(section, "turns.recovery.bonus", settings.ScriptOptions.TurnsRecoveryBonus),
                        TeamLifeShare = ReadBool(section, "team.lifeshare", settings.ScriptOptions.TeamLifeShare),
                        DizzyEnabled = ReadBool(section, "dizzy", settings.ScriptOptions.DizzyEnabled),
                        GuardBreakEnabled = ReadBool(section, "guardbreak", settings.ScriptOptions.GuardBreakEnabled),
                        AutoGuardEnabled = ReadBool(section, "autoguard", settings.ScriptOptions.AutoGuardEnabled),
                        RedLifeEnabled = ReadBool(section, "redlife", settings.ScriptOptions.RedLifeEnabled),
                    };
                if (section.Name == "debug" && section.Get("clipboardrows") is { } rows &&
                    int.TryParse(rows.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count >= 0)
                    settings.ScriptOptions = settings.ScriptOptions with { ClipboardRows = count };
            }
        }

        byte[]? defaultsBytes = null, userBytes = null;
        if (search.Find("resources/defaultConfig.ini", new[] { "" }) is string external)
        {
            settings.common.Clear();
            defaultsBytes = Overlay(external);
        }
        if (config is not null)
        {
            string? file = search.Find(config, new[] { "" });
            if (file is not null) userBytes = Overlay(file);
        }
        settings.ScriptOptions = settings.ScriptOptions with
        {
            GameOptions = ScriptGameOptions.FromSources(defaultsBytes, userBytes),
        };
        if (sessionSettings is not null)
        {
            settings.common.Clear();
            ApplySections(sessionSettings);
        }
        string? motifPath = search.Find(motifDefinition ?? motif, new[] { "", "data" });
        if (motifPath is not null)
        {
            settings.MotifDirectory = Path.GetDirectoryName(motifPath)!;
            if (fightDefinition is null)
            {
                var files = CharacterIni.Read(search.Relative(motifPath), search.ReadBytes(motifPath))
                    .FirstOrDefault(s => s.Name == "files");
                fightDefinition = files?.Get("fight")?.Text;
            }
        }
        if (fightDefinition is not null &&
            search.Find(fightDefinition, new[] { settings.MotifDirectory, "", "data" }) is string fight)
            settings.FightDirectory = Path.GetDirectoryName(fight)!;
        settings.Language = DesktopStartup.GetLanguage(settings.Language, null);
        return settings;
    }

    private static float ReadFloat(CharacterSection section, string key, float fallback) =>
        float.TryParse(section.Get(key)?.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : fallback;

    internal static bool ReadBool(CharacterSection? section, string key, bool fallback) =>
        section?.Get(key)?.Text.ToLowerInvariant() switch
        {
            "1" or "t" or "true" or "yes" or "y" or "on" => true,
            "0" or "f" or "false" or "no" or "n" or "off" => false,
            _ => fallback,
        };

    internal IEnumerable<IniValue> Common(string kind)
    {
        var keys = common.Keys.Where(key => NumberedKey(key, kind))
            .OrderBy(key => CharacterIni.ReadInteger(key[kind.Length..]));
        foreach (string key in keys)
            foreach (string item in common[key].Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                yield return common[key] with { Text = item };
    }

    internal static bool NumberedKey(string key, string prefix)
        => key.StartsWith(prefix, StringComparison.Ordinal) && key[prefix.Length..].All(char.IsAsciiDigit);
}
