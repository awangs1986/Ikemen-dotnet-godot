// Language choices follow Ikemen GO v1.0.0 options.lua and its sorted Lua map conversion.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core;

/// <summary>Edits the Screenpack language for the next launch while this launch keeps its loaded theme.</summary>
public sealed class ScreenpackLanguageOption
{
    private readonly DesktopStartupPlan startup;
    private readonly SortedDictionary<string, string> names = new(StringComparer.Ordinal) { ["en"] = "English" };
    private readonly string[] codes;

    public ScreenpackLanguageOption(DesktopStartupPlan startup)
    {
        this.startup = startup;
        foreach (var (key, value) in startup.Motif.SectionEntries("Languages")
                     .Concat(startup.Motif.SectionEntries($"{startup.Language}.Languages")))
            names[key.Replace(' ', '_')] = value;
        codes = names.Keys.ToArray();
    }

    private string Configured => startup.Configuration.GetValue("Config", "Language");
    public string Display
    {
        get
        {
            string code = Configured;
            return names.GetValueOrDefault(code, code);
        }
    }

    /// <summary>Moves one position in the language list. Returns whether the saved language needs updating.</summary>
    public bool Adjust(int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        string current = Configured;
        int index = Math.Max(0, Array.IndexOf(codes, current));
        string next = codes[(index + direction + codes.Length) % codes.Length];
        if (next == current) return false;
        startup.Configuration.SetOption("Config", "Language", next);
        return true;
    }
}
