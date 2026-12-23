// Ikemen GO v1.0.0 external/script/main.lua joinadd, f_deleteIP and isValidIp.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ikemen.Core;

/// <summary>The authored Join Game page and its saved address entries.</summary>
public sealed class ScreenpackNetworkJoinMenu
{
    private const string Section = "Netplay";
    private const string AddressKey = "IP.";
    private const string RowPrefix = "ip_";
    private readonly List<ScreenpackMenuItem> rows = [];
    private readonly Dictionary<string, string> addresses = new(StringComparer.Ordinal);
    private readonly DesktopStartupPlan startup;
    private readonly ScreenpackTextInput input;

    public ScreenpackMenu Page { get; }
    public ScreenpackFooterOverlay Overlay => input.Overlay;
    public string ConfirmKey => input.ConfirmKey;
    public string TrimKey => input.TrimKey;
    public string TruncateKey => input.TruncateKey;
    public string PasteKey => input.PasteKey;
    public string DeleteKey => input.DeleteItemKey;
    public ScreenpackFooterText NamePrompt => input.Prompt("name",
        "Enter Host display name, e.g. John.\\nExisting entries can be removed with DELETE button.");
    public ScreenpackFooterText AddressPrompt => input.Prompt("address",
        "Enter Host IP address, e.g. 127.0.0.1\\nCopied text can be pasted with INSERT button.");

    public ScreenpackNetworkJoinMenu(DesktopStartupPlan startup, ScreenpackMenu menu)
    {
        this.startup = startup;
        input = new(startup);
        // loadConfig replaces spaces with underscores in query keys before assigning
        // the runtime map. Lua menu edits, in contrast, keep the name entered at runtime.
        foreach (var (key, value) in startup.Configuration.OriginalSectionAssignments(Section))
        {
            if (!key.StartsWith(AddressKey, StringComparison.OrdinalIgnoreCase)) continue;
            var name = key[AddressKey.Length..].Replace(' ', '_');
            if (IsName(name)) addresses[name] = value;
        }
        var storedNames = addresses.Keys.Order(StringComparer.Ordinal);
        foreach (var row in menu.Items)
        {
            if (row.Id == "back")
            {
                string prefix = row.Key.EndsWith("back", StringComparison.Ordinal) ? row.Key[..^"back".Length] : "";
                foreach (var name in storedNames)
                    rows.Add(AddressRow(name, prefix));
            }
            rows.Add(row);
        }
        Page = menu with { Items = rows.AsReadOnly() };
    }

    public bool TryAdd(string name, string address)
    {
        if (!IsName(name) || !IsAddress(address)) return false;
        Save(name, address);
        addresses[name] = address;
        rows.Insert(Math.Max(0, rows.Count - 1), AddressRow(name));
        return true;
    }

    public bool TryDelete(ScreenpackMenuItem selected)
    {
        if (!selected.Id.StartsWith(RowPrefix, StringComparison.Ordinal)) return false;
        int index = rows.FindIndex(row => row.Id == selected.Id);
        if (index < 0) return false;
        var name = selected.Id[RowPrefix.Length..];
        Save(name, null);
        addresses.Remove(name);
        rows.RemoveAt(index);
        return true;
    }

    public string? AddressFor(ScreenpackMenuItem item)
    {
        if (!item.Id.StartsWith(RowPrefix, StringComparison.Ordinal) || !rows.Contains(item)) return null;
        // gameOption resolves the case-sensitive live map, not the launch-time INI.
        var address = addresses.GetValueOrDefault(item.Id[RowPrefix.Length..]);
        return string.IsNullOrEmpty(address) ? null : address;
    }

    private void Save(string name, string? address) => startup.SaveConfigurationChanges(
        path => startup.Configuration.SaveMapEntry(Section, AddressKey + name, address, path));

    private static ScreenpackMenuItem AddressRow(string name, string keyPrefix = "")
    {
        var id = RowPrefix + name;
        return new(id, keyPrefix + id, name, null, false);
    }

    private static bool IsName(string name) => name.Length != 0 && !name.Contains('.') && !name.Any(char.IsControl);

    private static bool IsAddress(string address)
    {
        var octets = address.Split('.');
        if (octets.Length == 4)
            return octets.All(octet => octet.Length > 0 && octet.All(char.IsAsciiDigit) &&
                int.TryParse("0" + octet.TrimStart('0'), NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
                value <= 255);

        if (address.Length == 0 || address.Any(ch => ch != ':' && !char.IsAsciiHexDigit(ch)) ||
            address.Contains(":::", StringComparison.Ordinal))
            return false;
        int gap = address.IndexOf("::", StringComparison.Ordinal);
        if (gap != address.LastIndexOf("::", StringComparison.Ordinal)) return false;
        var groups = address.Split(':', StringSplitOptions.RemoveEmptyEntries);
        return groups.All(group => group.Length <= 4) && (gap < 0 ? groups.Length == 8 : groups.Length < 8);
    }
}
