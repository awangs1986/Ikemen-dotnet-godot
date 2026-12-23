using Ikemen.Core;

internal static class KeyboardOverlayChecks
{
    public static void Run()
    {
        using var game = new FixtureDirectory();
        const string config = "save/key-editor.ini";
        const string motif = "data/key-editor/system.def";
        game.Write("reference/main.lua", "-- logical entry");
        game.Write(config, $"""
            [Config]
            Motif = {motif}
            System = reference/main.lua
            Players = 2
            [Keys_P1]
            Joystick = -1
            a = F11
            b = F12
            [Keys_P2]
            Joystick = -1
            b = F11
            """);
        var path = Path.Combine(game.Path, config);
        DesktopStartupPlan Load() => DesktopStartup.Load(game.Path, ["-config", config], persist: false);
        foreach (var (custom, visible) in new[]
        {
            ("keymenu.itemname.group.a = Special", false),
            ("keymenu.itemname.group.a =", false),
            ("keymenu.itemname.A = Uppercase", false),
            ("keymenu.itemname.group_a = Different suffix", true),
            ("keymenu.itemname.group.a = Special\nkeymenu.itemname.group =", true),
            ("keymenu.itemname.group.a =\nkeymenu.itemname.a = Explicit", true),
            ("keymenu.itemname.a = Visible\n[en.Option Info]\nkeymenu.itemname.a =", false),
            ("keymenu.itemname.a =\n[en.Option Info]\nkeymenu.itemname.a = Restored", true)
        })
        {
            game.Write(motif, $"[Info]\nname = Keys\n[Option Info]\n{custom}\n");
            var plan = Load();
            var before = File.ReadAllBytes(path);
            var menu = new ScreenpackKeyboardMenu(plan, "Keys");
            var edit = new DesktopKeyboardConfiguration(plan, menu);
            string Read(string action) => plan.Configuration.GetValue("Keys_P1", action);
            if (menu.Menu.Items.Any(item => item.Id == "a") != visible ||
                edit.HasConflict(1, "F11") != visible || Read("a") != "F11" || edit.Read(1, "b") != "F12")
                throw new Exception($"Key row filtering and conflict count disagree for {custom}");
            edit.Assign(1, "b", "F11");
            if (Read("a") != (visible ? menu.NotUsed : "F11") || Read("b") != "F11")
                throw new Exception($"Only visible key rows can be unbound by a duplicate: {custom}");
            edit.Restore(1);
            if (Read("a") != "F11" || Read("b") != "F12" || !before.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("Key editor cancellation must not rewrite the previous bindings.");
            plan.Configuration.Save(path);
            var reopened = Load().Configuration;
            if (reopened.GetValue("Keys_P1", "a") != "F11" || reopened.GetValue("Keys_P1", "b") != "F12")
                throw new Exception("A cancelled edit must leave both saved bindings readable.");
        }
        Console.WriteLine("PASS key menu leaf ownership, conflict filtering and cancel/reopen");
    }
}
