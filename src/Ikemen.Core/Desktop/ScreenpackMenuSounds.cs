// Ikemen GO v1.0.0 motif.go TitleInfoProperties, OptionInfoProperties and defaultMotif.ini.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Ikemen.Core.Audio;

namespace Ikemen.Core;

/// <summary>A group and number in the Screenpack's SND bank.</summary>
public readonly record struct ScreenpackSoundCue(int Group, int Number)
{
    public bool IsEnabled => Group >= 0 && Number >= 0;
}

/// <summary>The effective desktop menu cues for the selected Screenpack language.</summary>
public sealed class ScreenpackMenuSounds
{
    private sealed record PreparedBank(SoundBank? Bank);
    private static readonly ConditionalWeakTable<DesktopStartupPlan, PreparedBank> banks = new();
    private const string Done = "cursor.done";
    private static readonly ScreenpackSoundCue Disabled = new(-1, 0);
    private readonly Dictionary<string, ScreenpackSoundCue> titleConfirm = new(StringComparer.OrdinalIgnoreCase);
    private readonly CueSet title;
    private readonly CueSet options;
    private readonly CueSet replay;
    private readonly CueSet pause, trainingPause;

    /// <summary>The motif's SND path. An explicitly empty [Files] snd uses no bank.</summary>
    public string BankReference { get; }

    public static ScreenpackMenuSounds Load(DesktopStartupPlan startup) => new(startup.Motif, startup.Language);

    /// <summary>Prepares the optional motif SND once per desktop startup, without allocating playback voices.</summary>
    public static SoundBank? PrepareBank(DesktopStartupPlan startup, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(warn);
        return banks.GetValue(startup, plan =>
        {
            string reference = Load(plan).BankReference;
            if (string.IsNullOrWhiteSpace(reference)) return new PreparedBank(null);
            var assets = new ScreenpackAssets(plan);
            try
            {
                string path = assets.RequirePath(reference);
                var loaded = SoundBank.Read(path, assets.ReadResolved(path));
                foreach (string warning in loaded.Warnings) warn(warning);
                return new PreparedBank(loaded);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                // The original reports a bad optional bank, then uses empty menu cues until restart.
                warn(error.Message);
                return new PreparedBank(null);
            }
        }).Bank;
    }

    public static ScreenpackMenuSounds Parse(string definition, string language) =>
        new(DesktopConfiguration.Parse(definition, firstWins: true), language);

    public ScreenpackSoundCue Move(string section) => For(section).Move;
    public ScreenpackSoundCue Cancel(string section) => For(section).Cancel;

    public ScreenpackSoundCue Confirm(string section, string? itemId = null)
    {
        if (IsTitle(section))
        {
            if (itemId is not null && titleConfirm.TryGetValue(itemId, out var item)) return item;
            if (titleConfirm.TryGetValue("default", out var fallback)) return fallback;
        }
        return For(section).Confirm;
    }

    private ScreenpackMenuSounds(DesktopConfiguration motif, string language)
    {
        language = language.Trim().ToLowerInvariant();
        if (language.Length > 2) language = language[..2];
        string reference = "system.snd";
        foreach (var (key, value) in Entries("Files"))
            if (key.Equals("snd", StringComparison.OrdinalIgnoreCase))
                reference = value;
        BankReference = reference;

        title = ReadCues("Title Info", titleConfirm);
        options = ReadCues("Option Info", null);
        replay = ReadCues(ScreenpackReplayMenu.Section, null);
        pause = ReadCues("Pause Menu", null);
        trainingPause = ReadCues(ScreenpackTrainingPause.Section, null, pause);

        CueSet ReadCues(string section, Dictionary<string, ScreenpackSoundCue>? confirmItems, CueSet? inherited = null)
        {
            var (move, confirm, cancel) = inherited ?? new CueSet(new(100, 0), new(100, 1), new(100, 2));
            foreach (var (key, value) in Entries(section))
            {
                switch (key.ToLowerInvariant())
                {
                    case "cursor.move.snd":
                        Assign(value, ref move, Disabled);
                        break;
                    case "cursor.done.snd" when confirmItems is null:
                        Assign(value, ref confirm, Disabled);
                        break;
                    case "cancel.snd":
                        Assign(value, ref cancel, Disabled);
                        break;
                    default:
                        if (confirmItems is null || ConfirmItem(key) is not { } id) break;
                        ScreenpackSoundCue cue = default;
                        if (Assign(value, ref cue, default)) confirmItems[id] = cue;
                        break;
                }
            }
            return new(move, confirm, cancel);
        }

        IEnumerable<KeyValuePair<string, string>> Entries(string section)
        {
            foreach (var entry in FirstKeys(section)) yield return entry;
            if (language.Length == 2)
                foreach (var entry in FirstKeys($"{language}.{section}")) yield return entry;
        }

        IEnumerable<KeyValuePair<string, string>> FirstKeys(string section)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in motif.SectionEntries(section))
                if (seen.Add(entry.Key)) yield return entry;
        }
    }

    private CueSet For(string section) => IsTitle(section) ? title
        : section.Equals("Option Info", StringComparison.OrdinalIgnoreCase) ? options
        : section.Equals(ScreenpackReplayMenu.Section, StringComparison.OrdinalIgnoreCase) ? replay
        : section.Equals("Pause Menu", StringComparison.OrdinalIgnoreCase) ? pause
        : section.Equals(ScreenpackTrainingPause.Section, StringComparison.OrdinalIgnoreCase) ? trainingPause
        : new(Disabled, Disabled, Disabled);

    private static bool IsTitle(string section) => section.Equals("Title Info", StringComparison.OrdinalIgnoreCase);

    private static string? ConfirmItem(string key)
    {
        var parts = key.ToLowerInvariant().Split('.');
        if (parts.Length == 3 && key.Equals(Done + ".snd", StringComparison.OrdinalIgnoreCase)) return "default";
        if (parts.Length != 4 || parts[0] != "cursor" || parts[1] != "done") return null;
        if (parts[2] == "snd" && parts[3].Length != 0) return parts[3];
        return parts[3] == "snd" && parts[2].Length != 0 ? parts[2] : null;
    }

    // Ikemen clears a blank array to zero and rebases partial arrays to their struct defaults.
    // Map entries are parsed in a fresh zeroed array and committed only on success.
    private static bool Assign(string text, ref ScreenpackSoundCue cue, ScreenpackSoundCue defaults)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            cue = default;
            return true;
        }
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts.Any(part => part.Length == 0)) cue = defaults;
        if (parts[0].Length != 0)
        {
            if (!long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long group)) return false;
            cue = cue with { Group = unchecked((int)group) };
        }
        if (parts.Length > 1 && parts[1].Length != 0)
        {
            if (!long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)) return false;
            cue = cue with { Number = unchecked((int)number) };
        }
        return true;
    }

    private readonly record struct CueSet(ScreenpackSoundCue Move, ScreenpackSoundCue Confirm, ScreenpackSoundCue Cancel);
}
