using Ikemen.Core;

internal static class ReplayMenuPlaybackChecks
{
    public static void ReadDetachedServerMenu()
    {
        using var game = new FixtureDirectory();
        game.Write("external/script/main.lua", "-- fixture");
        game.Write("data/ikemen1/system.def", """
            [Title Info]
            menu.itemname.arcade = Arcade
            menu.itemname.server =
            menu.itemname.server.netplayversus = Versus 2P
            menu.itemname.server.netplayteamcoop = Arcade Co-op
            menu.itemname.server.netplaysurvivalcoop = Survival Co-op
            menu.itemname.server.back = Exit
            [fr.Title Info]
            menu.itemname.server.netplayversus = Deux joueurs
            menu.itemname.server.netplayteamcoop =
            """);
        var startup = DesktopStartup.Load(game.Path, [], persist: false) with { Language = "fr" };
        if (ScreenpackMenus.Load(startup).Title.Items.Any(item => item.Id == "server"))
            throw new Exception("The synchronized server submenu appeared on the unsynchronized title page.");
        var server = ScreenpackMenus.LoadSyncedServer(startup);
        if (!server.Items.Select(item => (item.Id, item.Key, item.Label)).SequenceEqual(
            new[] { ("netplayversus", "server_netplayversus", "Deux joueurs"),
                ("netplaysurvivalcoop", "server_netplaysurvivalcoop", "Survival Co-op"),
                ("back", "server_back", "Exit") }))
            throw new Exception("The synchronized menu lost an authored row, locale, or animation key.");
        Console.WriteLine("PASS replay opens the hidden authored server menu with localized rows and original bindings");
    }
}
