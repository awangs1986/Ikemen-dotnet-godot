using Ikemen.Core;

internal static class NetworkAddressBookChecks
{
    internal static void Run()
    {
        using var game = new FixtureDirectory();
        const string config = "[Config]\nMotif = data/system.def\nSystem = data/read.lua\n[Netplay]\nIP.Lab Desk = 127.0.0.2\nIP.lab desk = 127.0.0.9\n";
        game.Write("data/system.def", "[Info]\nname = Network address fixture\n");
        game.Write("data/read.lua", "-- fixture entry point");
        game.Write("save/config.ini", config);
        game.Write("settings/desk.ini", config);

        var book = Load();
        Require(book.AddressFor(Row(book, "Lab_Desk")) == "127.0.0.2", "normalize only the launch-time name, preserving case");
        Require(book.AddressFor(Row(book, "lab_desk")) == "127.0.0.9", "separate case-distinct addresses");
        Require(book.TryAdd("New Desk", "127.0.0.3"), "create address");
        Require(book.AddressFor(Row(book, "New Desk")) == "127.0.0.3", "resolve new address without restart");
        Require(book.TryAdd("Lab_Desk", "127.0.0.4"), "change saved address");
        Require(book.AddressFor(Row(book, "Lab_Desk")) == "127.0.0.4", "resolve overwritten address without restart");
        Require(book.AddressFor(Row(book, "lab_desk")) == "127.0.0.9", "leave case-distinct address unchanged");
        book = Load();
        Require(book.AddressFor(Row(book, "Lab_Desk")) == "127.0.0.4", "restart persisted exact name and address");
        Require(book.AddressFor(Row(book, "New_Desk")) == "127.0.0.3", "a saved space is normalized only at restart");
        Require(book.TryDelete(Row(book, "Lab_Desk")), "delete exact saved key");
        book = Load();
        Require(book.AddressFor(Row(book, "Lab_Desk")) == "127.0.0.2",
            "fixed Go leaves the original spaced INI key after deleting the separate underscore key");
        Require(book.AddressFor(Row(book, "lab_desk")) == "127.0.0.9", "delete preserves other spelling");

        if (OperatingSystem.IsLinux() && !Directory.Exists(Path.Combine(game.Path, "SETTINGS")))
        {
            book = Load("-config", "SETTINGS/desk.ini");
            var existing = Row(book, "Lab_Desk");
            ExpectSaveException(() => book.TryAdd("Lab_Desk", "127.0.0.8"));
            Require(book.AddressFor(existing) == "127.0.0.2", "failed overwrite preserves live entry");
            ExpectSaveException(() => book.TryDelete(existing));
            Require(book.AddressFor(existing) == "127.0.0.2", "failed delete preserves live entry");
            Require(File.ReadAllText(Path.Combine(game.Path, "settings/desk.ini")) == config &&
                !Directory.Exists(Path.Combine(game.Path, "SETTINGS")), "failed write leaves fallback file untouched");

            book = Load("-config", "settings/DESK.ini");
            Require(book.TryAdd("Exact", "127.0.0.5"), "save exact requested file spelling");
            Require(File.Exists(Path.Combine(game.Path, "settings/DESK.ini")) &&
                File.ReadAllText(Path.Combine(game.Path, "settings/desk.ini")) == config, "write a new exact file only");
        }
        Console.WriteLine("PASS Network address book preserves exact names, fresh values and strict save destination");

        ScreenpackNetworkJoinMenu Load(params string[] args) => new(DesktopStartup.Load(game.Path, args, persist: false),
            new ScreenpackMenu("Join", [new("joinadd", "joinadd", "Add", null, false), new("back", "back", "Back", null, false)]));
    }

    private static ScreenpackMenuItem Row(ScreenpackNetworkJoinMenu book, string name) =>
        book.Page.Items.First(row => row.Id == "ip_" + name);

    private static void ExpectSaveException(Func<bool> write)
    {
        try { write(); }
        catch (StartupConfigurationSaveException) { return; }
        throw new InvalidOperationException("Expected the original explicit config-save failure.");
    }

    private static void Require(bool condition, string evidence)
    {
        if (!condition) throw new InvalidOperationException("Network address book: " + evidence);
    }
}
