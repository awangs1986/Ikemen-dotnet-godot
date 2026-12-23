// Ikemen GO v1.0.0 motif.go MotifMenu, menu.lua and the pause sections of defaultMotif.ini.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>The effective pause screen for a local match and its Screenpack game mode.</summary>
public sealed record ScreenpackPauseMenu(string Section, string Background, ScreenpackMenu Menu, ScreenpackMenuStyle Style,
    ScreenpackFooterOverlay Overlay, IReadOnlyDictionary<string, string> ValueNames, bool Enabled, bool HideBars,
    ScreenpackTitleFades Fades, ScreenpackSoundCue EnterSound, ScreenpackSoundCue ExitSound)
{
    public const string DefaultSection = "Pause Menu";

    public string ValueName(string option, string value, string fallback) =>
        ValueNames.TryGetValue($"menu.valuename.{option}_{value}", out var name) ? name : fallback;

    private const string Entries = """
        menu.itemname.menuinput = Button Config
        menu.itemname.menuinput.keyboard = Key Config
        menu.itemname.menuinput.gamepad = Joystick Config
        menu.itemname.menuinput.spacer = -
        menu.itemname.menuinput.inputdefault = Default
        menu.itemname.menuinput.back = Back
        menu.itemname.commandlist = Command List
        menu.itemname.characterchange = Character Change
        menu.itemname.exit = Exit
        """;

    private const string TrainingEntries = """
        menu.itemname.menutraining = Training Menu
        menu.itemname.menutraining.dummycontrol = Dummy Control
        menu.itemname.menutraining.ailevel = AI Level
        menu.itemname.menutraining.dummymode = Dummy Mode
        menu.itemname.menutraining.guardmode = Guard Mode
        menu.itemname.menutraining.fallrecovery = Fall Recovery
        menu.itemname.menutraining.distance = Distance
        menu.itemname.menutraining.buttonjam = Button Jam
        menu.itemname.menutraining.back = Back
        """;

    public static ScreenpackPauseMenu Load(DesktopStartupPlan startup, string? mode)
    {
        string modeName = mode?.Trim() ?? "";
        string candidate = $"{modeName} Pause Menu";
        bool training = modeName.Equals("training", StringComparison.OrdinalIgnoreCase);
        string section = training || (modeName.Length > 0 && Read(candidate).Any()) ? candidate : DefaultSection;
        string modeBackground = modeName.Replace(' ', '_') + "pausebg";
        string background = section != DefaultSection && Read(modeBackground + "def").Any() ? modeBackground : "pausebg";

        var settings = new StringBuilder();
        CopySection(settings, "Info", Read("Info"));
        CopySection(settings, "Files", Read("Files"));
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (section != DefaultSection)
            foreach (var (key, value) in Read(DefaultSection))
                if (!key.StartsWith("menu.itemname.", StringComparison.OrdinalIgnoreCase)) keys[key] = value;
        foreach (var (key, value) in Read(section)) keys[key] = value;
        CopySection(settings, section, keys);

        string defaults = $"[{section}]\ntitle.text = PAUSE\nmenu.itemname.back = Continue\n"
            + (training ? TrainingEntries + "\n" : "") + Entries;
        var motif = DesktopConfiguration.Parse(settings.ToString(), firstWins: true);
        var fields = new Fields(null, motif, section, startup.Language);
        var style = ScreenpackMenuStyle.Load(motif, section, startup.Language);
        var menu = ScreenpackMenus.BuildPause(section, startup.Language, motif, DesktopConfiguration.Parse(defaults, firstWins: true));
        var colors = fields.Parts("overlay.col");
        var alpha = fields.Parts("overlay.alpha");
        var overlay = new ScreenpackFooterOverlay(style.LocalSize, fields.Window("overlay.window"),
            Component(colors, 0, 0), Component(colors, 1, 0), Component(colors, 2, 0),
            Component(alpha, 0, 0), Component(alpha, 1, 128), -1);
        return new(section, background, menu, style, overlay, keys,
            !fields.Contains("enabled") || fields.Flag("enabled"), !fields.Contains("hidebars") || fields.Flag("hidebars"),
            ScreenpackTitleFades.Load(motif, startup.Language, section, defaultTime: 0),
            Cue("enter.snd", new(100, 1)), Cue("exit.snd", new(100, 2)));

        IEnumerable<KeyValuePair<string, string>> Read(string name) =>
            startup.Motif.SectionEntries(name).Concat(startup.Motif.SectionEntries(startup.Language + "." + name));

        ScreenpackSoundCue Cue(string field, ScreenpackSoundCue fallback)
        {
            Vector2 value = fields.IntegerVector(field, new(fallback.Group, fallback.Number));
            return new((int)value.X, (int)value.Y);
        }
    }

    private static void CopySection(StringBuilder output, string name, IEnumerable<KeyValuePair<string, string>> entries)
    {
        output.Append('[').Append(name).AppendLine("]");
        foreach (var (key, value) in entries) output.Append(key).Append(" = ").AppendLine(value);
    }

    private static byte Component(string[] values, int position, byte fallback) =>
        position < values.Length && byte.TryParse(values[position], out byte value) ? value : fallback;
}
