using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;

internal static class MenuMotionChecks
{
    public static void Run()
    {
        using var fixture = Read("menu-motion.json");
        using var original = Read("upstream-menu-motion.json");
        var cases = fixture.RootElement;
        var groups = original.RootElement.GetProperty("groups");
        var menus = cases.GetProperty("menus").EnumerateArray().Select(ParseMenu).ToArray();
        var visibility = cases.GetProperty("visible").EnumerateArray().Select(element => element.GetInt32()).ToArray();
        var spacing = cases.GetProperty("spacing").EnumerateArray().Select(element => element.GetSingle()).ToArray();
        var factors = cases.GetProperty("factors").EnumerateArray().Select(element => element.GetSingle()).ToArray();
        var frames = cases.GetProperty("frames").EnumerateArray().ToArray();

        int index = 0;
        foreach (var menu in menus)
        foreach (var visible in visibility)
        foreach (var rowSpacing in spacing)
        foreach (var factor in factors)
        foreach (var snap in new[] { false, true })
        {
            var cursor = new ScreenpackMenuNavigation(menu, new(visible, rowSpacing, factor, snap));
            using var evidence = new MemoryStream();
            using var writer = new BinaryWriter(evidence);
            foreach (var frame in frames)
            {
                int? forced = frame[2].ValueKind == JsonValueKind.Null ? null : frame[2].GetInt32();
                var step = cursor.Step(frame[0].GetInt32() != 0, frame[1].GetInt32() != 0, forced);
                writer.Write(cursor.SelectedIndex);
                writer.Write(cursor.CursorRow);
                writer.Write(cursor.FirstVisibleIndex);
                writer.Write(cursor.ScrollOffset);
                writer.Write(cursor.TargetScrollOffset);
                writer.Write(step.SelectionChanged);
                writer.Write(step.Wrapped);
                writer.Write(step.PlayMoveSound);
            }
            string actual = Convert.ToHexString(SHA256.HashData(evidence.ToArray())).ToLowerInvariant();
            if (index >= groups.GetArrayLength() || actual != groups[index++].GetString())
                throw new Exception($"Menu motion differs from original for window {visible}, spacing {rowSpacing}, tween {factor}, snap {snap}.");
        }
        if (index != groups.GetArrayLength()) throw new Exception("The original evidence contains unexpected extra cases.");

        var pointer = new ScreenpackMenuNavigation(menus[0], new(3, 13.5f, .5f));
        pointer.Step();
        if (pointer.SelectedItem?.Id != "entry-a" || pointer.TryFocus(2) || pointer.TryFocus(-1) || !pointer.TryFocus(7)
            || pointer.SelectedItem?.Id != "entry-e" || pointer.CursorRow != 2 || pointer.FirstVisibleIndex != 5
            || pointer.ScrollOffset != 67.5)
            throw new Exception("Pointer focus must be able to find a real row and bring it into view.");
        var empty = new ScreenpackMenuNavigation(new("", []), new(3, 13.5f));
        if (empty.Step(next: true) != default || empty.SelectedItem is not null || empty.TryFocus(0))
            throw new Exception("An empty page cannot create a selected item or a movement event.");

        CheckArrows();
        Console.WriteLine($"PASS Screenpack menu focus, window and scroll offset agree with fixed Go for {index * frames.Length:N0} menu ticks");
    }

    private static void CheckArrows()
    {
        var menu = new ScreenpackMenu("", Enumerable.Range(0, 7)
            .Select(index => new ScreenpackMenuItem($"row-{index}", $"row-{index}", $"Row {index}", null, false)).ToArray());
        var navigation = new ScreenpackMenuNavigation(menu, new(3, 14, .5f));
        navigation.Step();
        Check(false, true);
        for (int i = 0; i < 4; i++) navigation.Step(next: true);
        Check(true, true);
        for (int i = 0; i < 2; i++) navigation.Step(next: true);
        Check(true, false);
        navigation.Step(next: true);
        Check(false, true);
        var unrestricted = new ScreenpackMenuNavigation(menu, new(0, 14));
        unrestricted.Step();
        if (unrestricted.HasItemsAbove || unrestricted.HasItemsBelow)
            throw new Exception("All rows fit in an unrestricted menu.");

        void Check(bool above, bool below)
        {
            if (navigation.HasItemsAbove != above || navigation.HasItemsBelow != below)
                throw new Exception($"Original scroll arrow visibility differs at row {navigation.SelectedIndex}.");
        }
    }

    private static JsonDocument Read(string file) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, file)));

    private static ScreenpackMenu ParseMenu(JsonElement items)
    {
        var rows = items.EnumerateArray().Select(element =>
        {
            string id = element.GetString()!;
            return new ScreenpackMenuItem(id, id, id, null, id.StartsWith("spacer", StringComparison.Ordinal));
        }).ToArray();
        return new("Authored menu", rows);
    }
}
