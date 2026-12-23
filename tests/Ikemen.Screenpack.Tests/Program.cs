using System.Text.Json;
using Ikemen.Core;

if (args is ["--read", string path, string language])
{
    Console.WriteLine(JsonSerializer.Serialize(ScreenpackMenus.Parse(File.ReadAllText(path), language)));
    return;
}
if (args is ["--storyboard-sounds", string content])
{
    ScreenpackSpriteChecks.CheckStoryboardSoundTimeline(content);
    return;
}

if (args is ["--arcade-intro-refresh"])
{
    ArcadeIntroRefreshChecks.Run();
    return;
}

if (args is ["--roster-navigation"])
{
    RosterNavigationChecks.Run();
    return;
}

if (args is ["--cooperative-random-only"])
{
    CooperativeRandomChecks.Run();
    return;
}

if (args is ["--roster-slot-only"])
{
    RosterSlotChecks.Run();
    return;
}

RosterNavigationChecks.Run();
RosterSlotChecks.Run();
RosterPaletteChecks.Run();
CooperativeRandomChecks.Run();
ScreenpackSelectLayoutChecks.Run();
MenuMotionChecks.Run();
ScreenpackFontChecks.Run();
ScreenpackFadeChecks.Run();
ScreenpackChallengerChecks.Run();
ScreenpackMenuSoundChecks.Run();
ScreenpackSpriteChecks.Run();
ScreenpackDemoTimingChecks.Run();
ScreenpackCommandListChecks.Run();
StoryboardVideoChecks.Run();
ArcadeIntroRefreshChecks.Run();

const string definition = """
    [Title Info]
    title.text = Harbour
    menu.title.uppercase = 1
    menu.itemname.practice.single = "Solo drill"
    menu.itemname.practice.settings.tools = Document tools
    menu.itemname.practice.settings = Settings
    menu.itemname.disabled.child = Excluded descendant
    menu.itemname.practice = "Training hall"
    menu.itemname.training = Solo room
    menu.itemname.disabled =
    menu.itemname.unavailable = Guest view
    menu.itemname.unavailable.child = Guest tools
    menu.itemname.orphan.hidden = Never reached
    menu.itemname.spacer2 = " "
    menu.itemname.duplicate = First
    menu.itemname.duplicate = Ignored duplicate
    [Option Info]
    title.text = "Desk settings"
    menu.itemname.picture = Display
    menu.itemname.picture.gles32 = Embedded renderer
    menu.itemname.picture.back = Back to settings
    menu.itemname.back = Back to harbour
    [FR.Title Info]
    title.text = Abri
    menu.title.uppercase = malformed
    menu.itemname.practice_single = Répétition
    menu.itemname.training = ""
    menu.itemname.localonly = Balcon
    [fr.option info]
    menu.itemname.picture = Lumière
    """;
const string defaults = """
    [Title Info]
    title.text = Port
    menu.itemname.training = Default training
    menu.itemname.disabled = Default disabled
    menu.itemname.disabled.child = Default descendant
    menu.itemname.practice.back = Back to harbour
    menu.itemname.practice.alt.training = Default training alias
    menu.itemname.news = News
    [Option Info]
    menu.itemname.sound = Audio
    menu.itemname.sound.back = Back to settings
    """;

var menus = ScreenpackMenus.Parse(definition, "fr-CA", defaults, new HashSet<string> { "unavailable" });
Equal("ABRI", menus.Title.Title, "Localized title adopts base uppercase setting");
CheckOrder(menus.Title, "practice", "spacer2", "duplicate", "localonly", "news");
var practice = menus.Title.Items[0];
Equal("Training hall", practice.Label, "Labels retain their case");
var submenu = RequireSubmenu(practice);
Equal("TRAINING HALL", submenu.Title, "Submenu title derives from its label");
CheckOrder(submenu, "single", "settings", "back");
Equal("practice_single", submenu.Items[0].Key, "Dot and underscore spellings share a flattened key");
Equal("Répétition", submenu.Items[0].Label, "Language can replace the same logical key");
Equal("Document tools", RequireSubmenu(submenu.Items[1]).Items.Single().Label, "Nested declaration routes by full key");
Equal(" ", menus.Title.Items[1].Label, "Quoted spacer survives");
Equal(true, menus.Title.Items[1].IsSpacer, "Numbered spacer is marked separately");
Equal("First", menus.Title.Items[2].Label, "First declaration wins repeated assignments");
Console.WriteLine("PASS ordered title hierarchy, language, duplicate keys and disabled descendants");

Equal("Desk settings", menus.Options.Title, "Option title is independent");
CheckOrder(menus.Options, "picture", "back", "sound");
Equal("Lumière", menus.Options.Items[0].Label, "Option section and language are case-insensitive");
CheckOrder(RequireSubmenu(menus.Options.Items[0]), "back");
CheckOrder(RequireSubmenu(menus.Options.Items[2]), "back");
Equal("sound_back", RequireSubmenu(menus.Options.Items[2]).Items[0].Key, "Default back rows stay under each parent");
Console.WriteLine("PASS independent options tree, consumer defaults and desktop filtering");

var fallback = ScreenpackMenus.Parse(definition, "de");
Equal("HARBOUR", fallback.Title.Title, "Unknown language uses the base title");
Equal("Solo drill", RequireSubmenu(fallback.Title.Items[0]).Items[0].Label, "Unknown language uses the base item");
var missing = ScreenpackMenus.Parse("[Info]\nname = No menu\n", "").Title;
Equal(0, missing.Items.Count, "A theme can omit the title menu");
Equal(false, missing.IsDeclared, "No declarations means the game can supply its default");
var intentionallyEmpty = ScreenpackMenus.Parse("[Title Info]\nmenu.itemname.versus =\n", "").Title;
Equal(0, intentionallyEmpty.Items.Count, "An explicit empty menu hides all of its entries");
Equal(true, intentionallyEmpty.IsDeclared, "An explicit empty menu suppresses the game's default");
Console.WriteLine("PASS missing locale falls back to base, and a missing section stays empty");

CheckUpstreamRows();

var directory = Directory.CreateTempSubdirectory("ikemen-screenpack-");
try
{
    File.WriteAllText(Path.Combine(directory.FullName, "boot.ini"), """
        [Config]
        Motif = harbour.def
        Language = fr-CA
        System = native-harbour
        """);
    File.WriteAllText(Path.Combine(directory.FullName, "harbour.def"), definition);
    var modes = new DesktopGameModes<ScreenpackMenus>();
    modes.Register("native-harbour", ScreenpackMenus.Load);
    var loaded = modes.Open(directory.FullName, ["-config", "boot.ini"], persist: false);
    Equal("ABRI", loaded.Title.Title, "Normal C# game-mode registration consumes a startup theme");
    Equal("Répétition", RequireSubmenu(loaded.Title.Items[0]).Items[0].Label, "Native mode loads the localized layout");
    Console.WriteLine("PASS registered desktop startup reads the same screenpack model");

    var motif = Path.Combine(directory.FullName, "harbour.def");
    const string appearanceOnly = """
        [Title Info]
        menu.itemname.options = Workshop
        menu.itemname.exit = Exit
        [Option Info]
        menu.pos = 80,36
        menu.item.spacing = 0,11
        """;
    File.WriteAllText(motif, appearanceOnly);
    var inheritedOptions = modes.Open(directory.FullName, ["-config", "boot.ini"], persist: false).Options;
    Equal("OPTIONS", inheritedOptions.Title, "A motif with only Options visuals inherits its title");
    CheckOrder(inheritedOptions, "menugame", "menuvideo", "menuaudio", "menuinput", "menuengine", "menunetplay",
        "spacer1", "default", "spacer2", "savereturn", "return");
    var game = RequireSubmenu(inheritedOptions.Items[0]);
    Equal("Time Limit", game.Items.Single(item => item.Id == "roundtime").Label, "Default game option inherits a stable action ID");
    var video = RequireSubmenu(inheritedOptions.Items[1]);
    CheckOrder(RequireSubmenu(video.Items[0]), "gl33", "vk13", "spacer1", "back");
    CheckOrder(RequireSubmenu(video.Items.Single(item => item.Id == "model")), "enablemodel", "enablemodelshadow", "spacer1", "back");

    File.WriteAllText(motif, appearanceOnly + """

        menu.itemname.shortcuts = Shortcuts
        menu.itemname.shortcuts.roundtime = Clock
        menu.itemname.shortcuts.spacer1 = " "
        menu.itemname.menuaudio = ""
        [fr.Option Info]
        menu.itemname.shortcuts.roundtime = Horloge
        menu.itemname.menuvideo.renderer =
        """);
    var customOptions = modes.Open(directory.FullName, ["-config", "boot.ini"], persist: false).Options;
    CheckOrder(customOptions, "shortcuts", "menugame", "menuvideo", "menuinput", "menuengine", "menunetplay",
        "spacer1", "default", "spacer2", "savereturn", "return");
    var shortcuts = RequireSubmenu(customOptions.Items[0]);
    CheckOrder(shortcuts, "roundtime", "spacer1");
    Equal("Horloge", shortcuts.Items[0].Label, "Localized custom declaration precedes its inherited leaf");
    Equal(" ", shortcuts.Items[1].Label, "Quoted space remains a visible spacer value");
    Equal(false, RequireSubmenu(customOptions.Items[1]).Items.Any(item => item.Id == "roundtime"),
        "The default copy of a relocated option is suppressed");
    Equal(false, RequireSubmenu(customOptions.Items[2]).Items.Any(item => item.Id == "renderer"),
        "Empty localized submenu suppresses its inherited descendants");
    Console.WriteLine("PASS packaged Options fallback, original hierarchy, desktop filtering, authored overlays and empty values");
}
finally
{
    directory.Delete(recursive: true);
}

static void CheckOrder(ScreenpackMenu menu, params string[] ids)
{
    var actual = menu.Items.Select(item => item.Id).ToArray();
    if (!actual.SequenceEqual(ids))
        throw new Exception($"Expected [{string.Join(", ", ids)}], got [{string.Join(", ", actual)}]");
}

static ScreenpackMenu RequireSubmenu(ScreenpackMenuItem item) =>
    item.Submenu ?? throw new Exception($"No submenu for {item.Key}");

static void CheckUpstreamRows()
{
    var definition = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "neutral-motif.def"));
    using var receipt = JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "upstream-menu-rows.json")));
    foreach (var sample in receipt.RootElement.GetProperty("cases").EnumerateArray())
    {
        var language = sample.GetProperty("language").GetString()!;
        var menus = ScreenpackMenus.Parse(definition, language);
        var actual = Rows("title", "root", menus.Title).Concat(Rows("options", "root", menus.Options)).ToArray();
        var expected = sample.GetProperty("rows").EnumerateArray().Select(row => row.GetString()).ToArray();
        if (!actual.SequenceEqual(expected))
            throw new Exception($"Screenpack rows for {language} differ from fixed upstream\n" + string.Join('\n', actual));
        Console.WriteLine($"PASS {actual.Length} ordered {language} menu rows match upstream");
    }

    static IEnumerable<string> Rows(string section, string parent, ScreenpackMenu menu)
    {
        yield return $"{section}\t{parent}\t\t{menu.Title}";
        foreach (var item in menu.Items)
        {
            yield return $"{section}\t{parent}\t{item.Key}\t{item.Label}";
            if (item.Submenu is not null)
                foreach (var row in Rows(section, item.Key, item.Submenu))
                    yield return row;
        }
    }
}

static void Equal<T>(T expected, T actual, string description)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{description}: expected '{expected}', got '{actual}'");
}
