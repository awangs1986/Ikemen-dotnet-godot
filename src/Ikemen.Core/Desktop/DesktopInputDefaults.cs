// Ikemen GO v1.0.0 system.go: uiDefaultTokens and uiSetConfigDefaults.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ikemen.Core;

/// <summary>Applies the original input profile defaults at startup and in Input Settings.</summary>
public static class DesktopInputDefaults
{
    /// <summary>Initializes the profiles for the built-in system before the game reads input.</summary>
    public static void Initialize(DesktopStartupPlan startup)
    {
        // Quick VS without -loadmotif exits before main.lua loads the options module.
        if (startup.LaunchMode == DesktopLaunchMode.QuickVersus &&
            !startup.CommandLine.ContainsKey("-loadmotif"))
            return;

        int players = startup.Configuration.GetInt("Config", "Players");
        Resize(startup, players, players);
        // options.lua resets the bindings when it loads. The title InfoBox saves them later.
        if (startup.IsFirstRun)
            Apply(startup);
    }

    public static void Apply(DesktopStartupPlan startup)
    {
        var menu = new ScreenpackKeyboardMenu(startup, "");
        var enabled = menu.Menu.Items.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var configuration = startup.Configuration;
        int players = Math.Clamp(configuration.GetInt("Config", "Players"), 1, 8);
        for (int player = 1; player <= players; player++)
        {
            RestoreProfile(configuration, menu.NotUsed, player, joystick: false, enabled);
            RestoreProfile(configuration, menu.NotUsed, player, joystick: true, enabled);
        }
    }

    internal static void Resize(DesktopStartupPlan startup, int previousPlayers, int players)
    {
        var configuration = startup.Configuration;
        foreach (string section in configuration.SectionNames.Where(IsExcessProfile).ToArray())
            configuration.RemoveSection(section);
        string notUsed = new ScreenpackKeyboardMenu(startup, "").NotUsed;
        for (int player = 1; player <= players; player++)
        {
            // setPlayers drops the live records above the previous count. Spaced INI sections from
            // an earlier expansion can remain on disk and must not supply stale active bindings.
            if (player > previousPlayers || !configuration.HasSection($"Keys_P{player}"))
                RestoreProfile(configuration, notUsed, player, joystick: false);
            if (startup.JoystickEnabled && (player > previousPlayers || !configuration.HasSection($"Joystick_P{player}")))
                RestoreProfile(configuration, notUsed, player, joystick: true);
        }

        bool IsExcessProfile(string section)
        {
            const string keys = "Keys_P", joystick = "Joystick_P";
            int prefix = section.StartsWith(keys, StringComparison.OrdinalIgnoreCase) ? keys.Length
                : section.StartsWith(joystick, StringComparison.OrdinalIgnoreCase) ? joystick.Length : 0;
            return prefix > 0 && int.TryParse(section.AsSpan(prefix), NumberStyles.None, CultureInfo.InvariantCulture,
                out int player) && player > players;
        }
    }

    private static void RestoreProfile(DesktopConfiguration configuration, string notUsed, int player, bool joystick,
        IReadOnlySet<string>? enabled = null)
    {
        string section = joystick ? $"Joystick_P{player}" : $"Keys_P{player}";
        string source = joystick ? "Joystick_P1" : $"Keys_P{Math.Min(player, 3)}";
        string defaultDisabled = configuration.GetDefault("Keys_P3", "menu");
        foreach (string field in ScreenpackKeyboardMenu.Actions)
        {
            string token = configuration.GetDefault(source, field);
            if (enabled?.Contains(field) == false || token == defaultDisabled) token = notUsed;
            configuration.SetOption(section, field, token);
        }
        configuration.SetOption(section, "Joystick", (joystick ? player - 1 : -1).ToString(CultureInfo.InvariantCulture));
        configuration.SetOption(section, "GUID", "");
        if (joystick) configuration.SetOption(section, "RumbleOn", "0");
    }
}
