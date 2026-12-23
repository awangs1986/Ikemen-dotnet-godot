// Ikemen GO v1.0.0 external/script/options.lua f_keyCfg and f_restoreKeyConfigPlayer.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core;

/// <summary>Input bindings and their values at editor entry, for restoring a cancelled edit.</summary>
public sealed class DesktopKeyboardConfiguration
{
    private readonly DesktopConfiguration configuration;
    private readonly string[] enabledActions;
    private readonly Dictionary<string, string>[] original;
    private readonly Dictionary<string, string>[] current;
    private readonly double[] devices;
    private readonly string[] originalGuids;
    private readonly Dictionary<(double Device, string Binding), int> bindingCounts = new();
    private readonly string disabled;
    private readonly bool joystick;

    public int Players => original.Length;

    public DesktopKeyboardConfiguration(DesktopStartupPlan startup, ScreenpackKeyboardMenu menu)
    {
        configuration = startup.Configuration;
        disabled = menu.NotUsed;
        joystick = menu.IsJoystick;
        enabledActions = menu.Menu.Items.Select(row => row.Id).Where(ScreenpackKeyboardMenu.Actions.Contains).ToArray();
        int players = Math.Clamp(configuration.GetInt("Config", "Players"), 1, 8);
        original = new Dictionary<string, string>[players];
        current = new Dictionary<string, string>[players];
        devices = new double[players];
        originalGuids = new string[players];
        for (int player = 1; player <= players; player++)
        {
            string section = Section(player);
            original[player - 1] = enabledActions.ToDictionary(action => action, action => configuration.GetValue(section, action));
            current[player - 1] = new(original[player - 1]);
            // options.lua groups by the numeric Lua table key: parse the signed 64-bit INI
            // integer first, then convert to LNumber (double). Never use this key for device IO.
            devices[player - 1] = configuration.GetLong(section, "Joystick");
            originalGuids[player - 1] = configuration.GetValue(section, "GUID");
        }
        CountBindings();
    }

    public string Read(int player, string action) => player > 0 && player <= Players
        ? current[player - 1].GetValueOrDefault(action, "") : "";

    public bool HasConflict(int player, string binding) => player > 0 && player <= Players
        && bindingCounts.GetValueOrDefault((devices[player - 1], binding)) > 1;

    public bool HasConflicts(int player) => enabledActions.Any(action => HasConflict(player, Read(player, action)));

    public int Device(int player) => configuration.JoypadRumbleProfile(player)?.Device ?? -1;

    public bool UpdateGuid(int player, string guid)
    {
        string section = Section(player);
        if (configuration.GetValue(section, "GUID") == guid || guid.Length == 0) return false;
        configuration.SetOption(section, "GUID", guid);
        return true;
    }

    public bool Rumble(int player) => configuration.GetFlag(Section(player), "RumbleOn");

    public void ToggleRumble(int player) =>
        configuration.SetOption(Section(player), "RumbleOn", Rumble(player) ? "0" : "1");

    public void Assign(int player, string action, string? binding)
    {
        if (binding is not null)
            foreach (string candidate in enabledActions)
                if (candidate != action && Read(player, candidate) == binding) Set(player, candidate, disabled);
        Set(player, action, binding ?? disabled);
        CountBindings();
    }

    public void Restore(int player)
    {
        RestoreProfile(player);
        CountBindings();
    }

    public void RestoreAll()
    {
        for (int player = 1; player <= Players; player++) RestoreProfile(player);
        CountBindings();
    }

    private void RestoreProfile(int player)
    {
        foreach (var (action, value) in original[player - 1]) Set(player, action, value);
        if (joystick && configuration.GetValue(Section(player), "GUID") != originalGuids[player - 1])
            configuration.SetOption(Section(player), "GUID", originalGuids[player - 1]);
    }

    private void Set(int player, string action, string value)
    {
        if (Read(player, action) == value) return;
        current[player - 1][action] = value;
        configuration.SetOption(Section(player), action, value);
    }

    private void CountBindings()
    {
        bindingCounts.Clear();
        for (int index = 0; index < current.Length; index++)
        {
            foreach (string value in current[index].Values)
            {
                if (value.Length == 0 || value == disabled) continue;
                var key = (devices[index], value);
                bindingCounts[key] = bindingCounts.GetValueOrDefault(key) + 1;
            }
        }
    }

    private string Section(int player) => $"{(joystick ? "Joystick" : "Keys")}_P{player}";
}
