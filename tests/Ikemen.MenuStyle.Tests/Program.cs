using System.Numerics;
using Ikemen.Core;

const string defaults = """
    [Info]
    localcoord = 320,240
    [Title Info]
    menu.pos = 33,39
    menu.item.spacing = 0,16
    menu.item.active.font = 1,0,1,200,200,200,255,20
    [fr.Title Info]
    menu.tween.factor = 0.1,0.2
    [Option Info]
    menu.window.visibleitems = 3
    """;
const string motif = """
    [Info]
    name = Glasshouse
    localcoord = 640,360
    [Files]
    font2 = ui/writing.def
    font2.height = 27
    [fr.Files]
    font2.font = ui/fr-writing.def
    [Title Info]
    title.font = -1
    title.offset = 77,8
    menu.pos = 56.5,20
    menu.pos = 66,33
    menu.item.spacing = 2.5,14
    menu.item.font = 2,3,-1,10,20,30,124,-1
    menu.item.offset = 4,5
    menu.item.scale = 0.75,0.5
    menu.item.localcoord = 320,180
    menu.item.layerno = 1
    menu.item.window = 11,12,80,90
    menu.item.uppercase = true
    menu.window.margins.y = 24,8
    menu.window.visibleitems = 4
    menu.tween.factor = 0.75
    menu.tween.wrap.snap = true
    menu.item.tween.factor = 0.25,0.5
    menu.arrow.up.anim = 721
    menu.arrow.up.spr = 400,0
    menu.arrow.up.layerno = 1
    menu.arrow.up.window = 10,11,100,101
    menu.arrow.down.spr = 401,0
    menu.arrow.down.offset = 75,105
    [fr.Title Info]
    menu.arrow.up.offset = 68,-15
    menu.arrow.up.localcoord = 320,180
    menu.item.font = 2,4,-1,11,21,31,155
    menu.item.active.font = "ui\focused.def", 6, 0, , 75, 105, 190, 32
    [Option Info]
    menu.pos = 9,13
    menu.item.spacing = 0,12
    menu.item.value.font = 2,1,1
    menu.item.value.offset = 230,0
    menu.item.selected.active.font = -1
    """;

var style = ScreenpackMenuStyle.Parse(motif, "Title Info", "fr-CA", defaults);
Equal(true, style.IsDeclared, "Explicit layout");
Equal(new Vector2(640, 360), style.LocalSize, "Motif coordinates override supplied defaults");
Equal(new Vector2(56.5f, 20), style.Position, "First duplicate declaration wins");
Equal(new Vector2(2.5f, 14), style.ItemSpacing, "Menu spacing is two-dimensional");
Equal(new Vector2(.75f, 0), style.TweenFactor, "Partial array resets omitted members");
Equal(new Vector2(.25f, .5f), style.ItemTweenFactor, "Independent item interpolation factor");
Equal(new ScreenpackMenuMotion(4, 14, .75f, true), style.Motion, "Navigation uses parsed properties");
Equal(new ScreenpackMenuWindow(0, 0, 640, 70), style.GetWindow(), "Window top is clamped and bottom follows the visible rows");
Equal(new ScreenpackMenuWindow(0, 1, 640, 75), style.GetWindow(new(3, 5)), "Per-call vertical offset");
Equal(true, style.UppercaseItems, "Boolean configuration");
Equal(new ScreenpackMenuArrow(new(721, 400, 0, new(68, -15), Vector2.One), new(320, 180), 1,
    new ScreenpackMenuWindow(10, 11, 100, 101)), style.ArrowUp, "Localized AIR up arrow and per-element draw settings");
Equal(new ScreenpackMenuArrow(new(-1, 401, 0, new(75, 105), Vector2.One), new(640, 360), 0, null),
    style.ArrowDown, "Static down arrow uses the motif coordinate space without row clipping");
Console.WriteLine("PASS layout declaration, dimensions, scroll window, tween defaults and source precedence");

Equal(new ScreenpackMenuFont(true, 2, "ui/fr-writing.def", 4, -1, 11, 21, 31, 155, 27), style.Item.Font,
    "Localized numeric font resolves metadata and default slot height");
Equal(new ScreenpackMenuFont(true, -1, "ui/focused.def", 6, 0, 255, 75, 105, 190, 32), style.ActiveItem.Font,
    "Inline font path, partial tint and explicit height");
Equal(new Vector2(4, 5), style.Item.Offset, "Relative item offset");
Equal(new Vector2(.75f, .5f), style.Item.Scale, "Item scale");
Equal(new Vector2(320, 180), style.Item.LocalSize, "Element coordinate override");
Equal(1, style.Item.Layer, "Declared item layer");
Equal(new ScreenpackMenuWindow(11, 12, 80, 90), style.Item.Window!.Value, "Declared text clip");
Equal(new Vector2(77, 8), style.Title.Offset, "Absolute title anchor uses its own offset");
Equal(true, style.Title.Font.IsDisabled, "Explicit negative index disables title");
Console.WriteLine("PASS indexed and inline fonts, locale fallback, text layers, clipping and explicit disable");

var options = ScreenpackMenuStyle.Parse(motif, "Option Info", "en", defaults);
Equal(new Vector2(9, 13), options.Position, "Independent options layout");
Equal(3, options.VisibleItems, "Defaults fill omitted values");
Equal(new ScreenpackMenuWindow(0, 0, 640, 360), options.GetWindow(), "Zero margins keep the full window");
Equal(new Vector2(230, 0), options.Value.Offset, "Value column offset");
Equal("ui/writing.def", options.Value.Font.File, "Base-locale font");
Equal(true, options.ActiveSelectedItem.Font.IsDisabled, "Selected-active can explicitly suppress its font");
var undecorated = ScreenpackMenuStyle.Parse("[Title Info]\nmenu.itemname.versus = Spar\nmenu.done.key = s\n", "Title Info");
Equal(false, undecorated.IsDeclared, "A label-only fixture leaves the host's layout fallback available");
Equal(false, undecorated.Item.Font.IsDeclared, "Omitted font can be distinguished from disabled");
Console.WriteLine("PASS options-specific styles, optional fallback layout and absent versus disabled font");

const string replayArt = """
    [Info]
    localcoord = 640,360
    [Replay Info]
    menu.pos = 85,33
    menu.item.spacing = 0,14
    menu.window.margins.y = 7,9
    menu.window.visibleitems = 3
    menu.item.bg.anim = -1
    menu.item.bg.spr = 180,0
    menu.item.bg.offset = 2,-3
    menu.item.bg.spacing = 0,31
    menu.item.bg.window = 10,20,30,40
    menu.item.active.bg.spr = 190,0
    menu.item.active.bg.spacing = 0,0
    menu.item.active.bg.layerno = 1
    menu.item.active.bg.localcoord = 320,180
    """;
var replayStyle = ScreenpackMenuStyle.Parse(replayArt, ScreenpackReplayMenu.Section);
var rowWindow = new ScreenpackMenuWindow(0, 26, 640, 70);
Equal(new ScreenpackMenuRowBackground(2, false, new(-1, 180, 0, new(2, -3), Vector2.One),
    new(85, 81), new(640, 360), 0, rowWindow), replayStyle.GetRowBackground(2, false, 14)!.Value,
    "Replay inactive rows use their own stride and the menu clip, before sprite offsets");
Equal(new ScreenpackMenuRowBackground(2, true, new(-1, 190, 0, Vector2.Zero, Vector2.One),
    new(85, 33), new(320, 180), 1, rowWindow), replayStyle.GetRowBackground(2, true, 14)!.Value,
    "Replay active art with zero spacing is pinned and has its own layer");
var oneRole = ScreenpackMenuStyle.Parse("""
    [Replay Info]
    menu.pos = 15,40
    menu.item.bg.spr = 180,0
    menu.item.bg.spacing = 5,0
    menu.item.active.bg.spr = -1,0
    """, ScreenpackReplayMenu.Section);
Equal(new Vector2(25, 26), oneRole.GetRowBackground(2, false, 14)!.Value.Anchor,
    "Even horizontal-only spacing moves with the list");
Equal<ScreenpackMenuRowBackground?>(null, oneRole.GetRowBackground(2, true, 14),
    "A missing active sprite never borrows the inactive role");
Equal(false, ScreenpackMenuStyle.Parse("[Replay Info]", ScreenpackReplayMenu.Section).HasRowBackgrounds,
    "No implicit SFF 0,0 when both roles are absent");
Equal(false, ScreenpackMenuStyle.Parse("[Title Info]\nmenu.item.bg.spr = 180,0", "Title Info").HasRowBackgrounds,
    "No replay fallback in unrelated menu sections");
Console.WriteLine("PASS Replay static row backgrounds: independent spacing, clipping, focus and disabled roles");

var footerDefaults = undecorated.Footer!;
Equal(new ScreenpackFooterOverlay(new(320, 240), null, 0, 0, 64, 255, 100, 0), footerDefaults.Overlay,
    "The embedded title overlay keeps the full viewport when Select Info omits cell spacing");
Equal(new ScreenpackMenuFont(true, -1, "default-3x5.def", 0, 1, 191, 191, 191, 255, -1), footerDefaults.Title.Style.Font,
    "The left footer title uses the embedded font settings");
Equal("I.K.E.M.E.N. GO", footerDefaults.Title.Text, "Embedded title text");
Equal("Press F1 or hold Menu for info", footerDefaults.Info.Text, "Embedded help text");
Equal("", footerDefaults.Version.Text, "Version text defaults to blank before custom defaults run");
Equal<ScreenpackMenuFooter?>(null, options.Footer, "Options has no Title Info footer");

const string footerMotif = """
    [Info]
    localcoord = 1281,721
    [Select Info]
    cell.spacing =
    [Title Info]
    footer.overlay.alpha = 127
    footer.overlay.col = 34,500
    footer.overlay.localcoord = 640,360
    footer.overlay.layerno = -1
    footer.info.offset = 617
    footer.info.window = 10,698,1000,720
    footer.info.scale =
    footer.version.font = -1
    [fr.Title Info]
    footer.title.text = Titre
    footer.title.offset = 15,20
    footer.version.text = affiche
    """;
var footerStyle = ScreenpackMenuStyle.Parse(footerMotif, "Title Info", "fr-CA");
var footer = footerStyle.Footer!;
Equal(false, footerStyle.IsDeclared, "Footer-only motifs preserve the host's menu row layout");
Equal(new ScreenpackFooterOverlay(new(640, 360), new(0, 714, 1281, 721), 34, 244, 0, 127, 255, -1),
    footer.Overlay, "Computed overlay rectangle, partial components, localcoord and negative layer");
Equal(new Vector2(8, 721), footer.Title.Style.Offset, "Computed title offset replaces a localized-only offset");
Equal("Titre", footer.Title.Text, "Localized title text overrides the embedded text");
Equal(new Vector2(617, 0), footer.Info.Style.Offset, "A base title offset keeps its authored components");
Equal(new Vector2(0, 0), footer.Info.Style.Scale, "Explicitly empty scale resets both components");
Equal<ScreenpackMenuWindow?>(new ScreenpackMenuWindow(10, 698, 1000, 720), footer.Info.Style.Window, "Footer text clip");
Equal(new Vector2(1272, 721), footer.Version.Style.Offset, "The computed version inset uses whole pixels");
Equal("v1.0.0 - 2026.09.12", footer.Version.Text, "Computed version reflects the pinned release");
Equal(true, footer.Version.Style.Font.IsDisabled, "Explicit negative font disables the version text");

var blank = ScreenpackMenuStyle.Parse(footerMotif + "\n" + """
    [Title Info]
    footer.overlay.window = 0,0,0,0
    footer.title.offset =
    footer.version.text =
    """, "Title Info").Footer!;
Equal<ScreenpackMenuWindow?>(null, blank.Overlay.Window, "Explicit zero rectangle keeps the full viewport");
Equal(Vector2.Zero, blank.Title.Style.Offset, "Base blank offset blocks a computed offset");
Equal("", blank.Version.Text, "A base blank version blocks the computed version");
Console.WriteLine("PASS title footer defaults, localization, overlay, explicit values and Options isolation");

var shortFade = new ScreenpackFadeStyle(3, 0, 0, 0, -1, new(-1, 0));
CheckFade(new(shortFade, entering: true), [255, 255, 170, 85]);
CheckFade(new(shortFade, entering: false), [0, 85, 170, 255]);
CheckFade(new(shortFade with { Time = 0 }, entering: true), []);
CheckFade(new(shortFade with { Time = -1 }, entering: false), []);
Console.WriteLine("PASS color title fade sampling before tick, one terminal draw and input gate");

var root = Directory.CreateTempSubdirectory("ikemen-menu-style-");
try
{
    File.WriteAllText(Path.Combine(root.FullName, "boot.ini"), """
        [Config]
        Motif = greenhouse.def
        System = native-greenhouse
        Language = fr
        """);
    File.WriteAllText(Path.Combine(root.FullName, "greenhouse.def"), motif);
    var modes = new DesktopGameModes<ScreenpackMenuStyle>();
    modes.Register("native-greenhouse", plan => ScreenpackMenuStyle.Load(plan, "Title Info"));
    var startup = modes.Open(root.FullName, ["-config", "boot.ini"], persist: false);
    Equal(style.Item, startup.Item, "The normal C# game entry consumes the same localized text style");
    CheckStageCaptions(root.FullName, motif);
    Console.WriteLine("PASS normal native startup loads theme styles without executing scripts");

    var teamModes = new DesktopGameModes<(ScreenpackTeamMenu P1, ScreenpackTeamMenu P2)>();
    teamModes.Register("native-greenhouse", plan =>
        (ScreenpackTeamMenu.Load(plan, "versus", 1), ScreenpackTeamMenu.Load(plan, "versus", 2)));
    (ScreenpackTeamMenu P1, ScreenpackTeamMenu P2) Teams(string settings)
    {
        File.WriteAllText(Path.Combine(root.FullName, "greenhouse.def"), motif + "\n[Select Info]\n" + settings);
        return teamModes.Open(root.FullName, ["-config", "boot.ini"], persist: false);
    }

    static string ActiveSequence(ScreenpackTeamMenu menu, int length) =>
        string.Concat(Enumerable.Range(0, length).Select(t =>
            ReferenceEquals(menu.ActiveAt(t), menu.ActiveAlternate) ? '1' :
            ReferenceEquals(menu.ActiveAt(t), menu.Active) ? '0' : throw new Exception("Not a focused team style")));

    var pair = Teams("""
        p1.teammenu.item.active.switchtime = 1
        p2.teammenu.item.active.switchtime = 5
        """);
    Equal("0110011001100110", ActiveSequence(pair.P1, 16), "Fast team side starts with one regular active label");
    Equal("0000011111100000", ActiveSequence(pair.P2, 16), "Slow team side uses its own switchtime");
    Equal("0110011001100110", ActiveSequence(pair.P1, 16), "Repainting the same ticks never advances the phase");
    var swapped = Teams("""
        p1.teammenu.item.active.switchtime = 5
        p2.teammenu.item.active.switchtime = 1
        """);
    Equal(ActiveSequence(pair.P1, 16), ActiveSequence(swapped.P2, 16), "Fast phase follows P2 configuration");
    Equal(ActiveSequence(pair.P2, 16), ActiveSequence(swapped.P1, 16), "Slow phase follows P1 configuration");
    Equal("001110001110", ActiveSequence(Teams("").P1, 12), "Template switchtime two tests before drawing");
    var immediate = Teams("""
        p1.teammenu.item.active.switchtime = 0
        p2.teammenu.item.active.switchtime = -3
        """);
    Equal("101010", ActiveSequence(immediate.P1, 6), "Zero switches on the first draw");
    Equal("101010", ActiveSequence(immediate.P2, 6), "A negative switchtime never delays the flip");
    var boundary = Teams("""
        p1.teammenu.item.active.switchtime = 2147483647
        p2.teammenu.item.active.switchtime = 4294967297
        """);
    Equal(true, ReferenceEquals(boundary.P1.ActiveAt(int.MaxValue - 1L), boundary.P1.Active), "Last regular draw");
    Equal(true, ReferenceEquals(boundary.P1.ActiveAt(int.MaxValue), boundary.P1.ActiveAlternate), "No interval overflow");
    Equal(true, ReferenceEquals(boundary.P1.ActiveAt(uint.MaxValue), boundary.P1.Active), "Full wide cycle");
    Equal("011001", ActiveSequence(boundary.P2, 6), "Signed 64-bit source value narrows to one");
    Console.WriteLine("PASS per-side team menu active object phase, repeat draws and switchtime boundaries");
}
finally
{
    root.Delete(recursive: true);
}

static void CheckStageCaptions(string folder, string original)
{
    var modes = new DesktopGameModes<ScreenpackStagePreviewLayout>();
    modes.Register("native-greenhouse", plan => ScreenpackStagePreviewLayout.Load(plan, "Select Info"));
    string path = Path.Combine(folder, "greenhouse.def");
    ScreenpackStagePreviewLayout Load(string setting)
    {
        File.WriteAllText(path, original + "\n[Select Info]\nstage.active.offset = 4,5\n" +
            "stage.active2.offset = 7,9\nstage.done.offset = 13,15\n" + setting);
        return modes.Open(folder, ["-config", "boot.ini"], persist: false);
    }

    static string Sequence(ScreenpackStagePreviewLayout layout, int length) =>
        string.Concat(Enumerable.Range(1, length).Select(t =>
            ReferenceEquals(layout.CaptionStyleAt(t, false), layout.Active) ? '0' :
            ReferenceEquals(layout.CaptionStyleAt(t, false), layout.Active2) ? '1' :
            throw new Exception("Expected an active stage caption")));

    try
    {
        var fast = Load("stage.active.switchtime = 1");
        var slow = Load("stage.active.switchtime = 5");
        Equal("0001100110011001", Sequence(fast, 16), "First active2 on stage draw 4, two-draw dwell");
        Equal("000000000001111110000001", Sequence(slow, 24), "First active2 on stage draw 12, six-draw dwell");
        Equal("0001100110011001", Sequence(fast, 16), "Redrawing a stage tick cannot switch the object");
        Equal("01010101", Sequence(Load("stage.active.switchtime = 0"), 8), "First expiration repeats active");
        Equal("01010101", Sequence(Load("stage.active.switchtime = -1"), 8), "Negative delay never waits");
        Equal("000001110001", Sequence(Load(""), 12), "Default stage switchtime is two");
        Equal(true, ReferenceEquals(fast.CaptionStyleAt(4, true), fast.Done), "Confirmation beats active2");
        Equal(true, ReferenceEquals(slow.CaptionStyleAt(1, true), slow.Done), "VS never blinks");
        var wide = Load("stage.active.switchtime = 2147483647");
        Equal(true, ReferenceEquals(wide.CaptionStyleAt(uint.MaxValue, false), wide.Active), "No interval overflow");
        Equal(true, ReferenceEquals(wide.CaptionStyleAt(uint.MaxValue + 1L, false), wide.Active2), "Second wide switch");
        Console.WriteLine("PASS stage caption initial phase, active/active2 dwell, redraw and confirmed style");
    }
    finally { File.WriteAllText(path, original); }
}

static void Equal<T>(T expected, T actual, string description)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{description}: expected '{expected}', got '{actual}'");
}

static void CheckFade(ScreenpackColorFade fade, byte[] expected)
{
    for (int sample = 0; sample < expected.Length; sample++)
    {
        Equal(true, fade.IsActive, "Current sample still draws");
        Equal(sample < expected.Length - 1, fade.IsFading, "Remaining ticks gate input");
        Equal(sample == expected.Length - 2, fade.IsLastFadingFrame,
            "The last fading refresh exposes the input boundary before the terminal draw");
        Equal(expected[sample], fade.Alpha, "Opacity matches the original color fade");
        fade.Advance();
    }
    Equal(false, fade.IsActive, "Fade expires after its final draw");
    Equal(false, fade.IsLastFadingFrame, "An expired fade cannot latch confirmation");
}
