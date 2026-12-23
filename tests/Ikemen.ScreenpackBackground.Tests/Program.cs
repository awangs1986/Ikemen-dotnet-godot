using System.IO.Compression;
using System.Numerics;
using Ikemen.Core;

const string motif = """
    [Info]
    name = Lighthouse
    localcoord = 640,480
    [Files]
    spr = "ui\general.sff"
    [fr.files]
    spr = "ui\general-fr.sff"

    [TITLEBGDEF]
    startlayer = 0
    spr = ui/beacon.sff
    bgclearcolor = 22,37,90
    bgclearalpha = 176,16
    bgclearlayerno = 1

    [TitleBG Light]
    type = normal
    layerno = 1
    spriteNo = 70,5
    spriteno = 0,0
    start = 13, -7.25
    delta = .25,2
    velocity = -0.5, 1.25
    sin.x = -6, 4, -90
    sin.y = 15, 264, 32
    scalestart = 1.25,0.5
    tile = -3,2
    tilespacing = 4 , -3
    mask = 1

    [TitleBG Roof]
    type = normal
    layerno = 0
    spriteno = 80,2

    [TitleBG Light]
    type = Normal
    layerno = 1
    spriteno = 70,6
    actionno = 53
    start = 14 , 9
    trans = Add1
    alpha = 300, -1

    [TitleBG Seagulls]
    type = anim
    actionno = 201

    [TitleBG Other]
    type = normal
    actionno = 202

    [TitleBG Rig]
    type = normal
    spriteno = 91,4
    window = 0, 0, 128, 100

    [TitleBG Mechanical]
    type = dummy

    [TitleBGCtrl Move]
    type = posadd

    [SelectBGDef]
    startlayer = 1
    [SelectBG Clouds]
    type = normal
    spriteno = 21,9
    trans = none

    [OptionBG	Pebbles]
    type = normal
    spriteno = 81,2

    [fr.TitleBGDef]
    spr = ui/beacon-fr.sff
    startlayer = 2
    bgclearcolor = 32,60,75
    """;

var title = ScreenpackBackground.Parse(motif, "TitleBGDef", "fr-CA", "layout.def");
Equal("titlebg", title.Name, "Background key normalization");
Equal(640, title.LocalWidth, "Info local width");
Equal(480, title.LocalHeight, "Info local height");
Equal("ui/beacon-fr.sff", title.SpriteReference, "Localized override archive");
Equal("ui/general-fr.sff", title.FallbackSpriteReference, "Localized common archive");
Equal(new ScreenpackBackgroundColor(32, 60, 75), title.ClearColor!.Value, "Localized clear color");
Equal((byte)176, title.ClearAlphaSource, "Clear source alpha");
Equal((byte)16, title.ClearAlphaDestination, "Clear destination alpha");
Equal(1, title.ClearLayer, "Clear pass");
CheckOrder(title, (80, 2, 0), (91, 4, 0), (70, 5, 1), (70, 6, 1));
Equal(true, title.Layers[2].SourceLine < title.Layers[3].SourceLine, "Tied layers preserve declaration order");
Console.WriteLine("PASS background definition and localized sprite archive, clear and draw passes");

var moving = title.Layers[2];
Equal(new Vector2(13, -7.25f), moving.Start, "Start");
Equal(new Vector2(-0.5f, 1.25f), moving.Velocity, "Per-tick velocity");
Equal(new ScreenpackBackgroundSine(-6, 4, 3), moving.HorizontalSine, "Negative phase wraps to the last tick");
Equal(6f, moving.HorizontalSine.OffsetAt(0), "First draw samples the declared phase");
Equal(moving.HorizontalSine.OffsetAt(0), moving.HorizontalSine.OffsetAt(4), "Sine repeats after its period");
Equal(new ScreenpackBackgroundSine(15, 264, 23), moving.VerticalSine, "Phase in degrees is truncated to a tick");
Equal(new Vector2(.25f, 2), moving.Delta, "Delta");
Equal(new Vector2(1.25f, .5f), moving.Scale, "Scale");
Equal(int.MaxValue, moving.TileX, "Negative X tile flag is normalized like upstream");
Equal(2, moving.TileY, "Finite Y tile count");
Equal(4, moving.TileSpacingX, "Horizontal tile gap");
Equal(-3, moving.TileSpacingY, "Vertical tile gap");
Equal(true, moving.Mask, "Nonzero sprite mask");
var glow = title.Layers[3];
Equal(new Vector2(14, 0), glow.Start, "Whitespace before a comma ends stage-style lists");
Equal(ScreenpackBackgroundBlend.Add, glow.Blend, "Additive mask state");
Equal(true, glow.Mask, "Additive renders with a mask");
Equal(255, glow.SourceAlpha, "Source alpha is clamped");
Equal(0, glow.DestinationAlpha, "Destination alpha is clamped");
Equal(3, title.Unsupported.Count, "Anim, action fallback and controller diagnostics");
Equal(true, title.Unsupported.All(message => message.StartsWith("layout.def:", StringComparison.Ordinal)),
    "Every omitted behavior has a source");
Console.WriteLine("PASS static sprite transforms, tiling, masks, weights and unsupported diagnostics");

Equal(new ScreenpackBackgroundWindow(0, 0, 128, 100), title.Layers[1].Window!.Value,
    "Ordinary window is retained");
CheckClip(new(42, 42, 42, 42), 320, 240, 240, new(42, 42, 1, 1), "Same inclusive endpoints retain one pixel");
CheckClip(new(9, 7, -4, -2), 320, 240, 240, new(0, 0, 10, 8), "Reversed and negative corners");
CheckClip(new(3, 4, 4, 5), 480, 240, 240, new(83, 4, 2, 2), "Wider aspect centers the 320 canvas");
CheckClip(new(3, 4, 4, 5), 480, 240, 480, new(1, 2, 1, 1), "High local coordinates suppress the centering correction");
CheckClip(new(3, 4, 4, 5), 320, 400, 240, new(3, 4, 2, 2), "Tall aspect scales from the 320-wide canvas");
CheckClip(new(269, 121, 271, 124), 480, 360, 240, new(403, 181, 5, 6), "Fractional output rounds both edges down");
CheckClip(new(400, 9, 410, 10), 320, 240, 240, new(320, 9, 0, 2), "Wholly offscreen");
var masked = ScreenpackBackground.Parse("""
    [TitleBG Mask]
    type = normal
    spriteno = 1,0
    window = 1,1,100,100
    maskwindow = -3,0,8,42
    [TitleBG Short]
    type = normal
    spriteno = 2,0
    window = 1,2,3
    [TitleBG ShortMask]
    type = normal
    spriteno = 3,0
    window = 4,5,6,7
    maskwindow = 1,2,3
    [TitleBG PartialMask]
    type = normal
    spriteno = 4,0
    window = 1,2,3,4
    maskwindow = -10 ,0,5,10
    """, "titlebg");
Equal<ScreenpackBackgroundWindow?>(null, masked.Layers[0].Window, "Maskwindow takes precedence");
Equal<ScreenpackBackgroundWindow?>(null, masked.Layers[1].Window, "Fewer than four coordinates preserve the default");
Console.WriteLine("PASS ordinary window normalization and physical pixel clipping");
var maskWindow = masked.Layers[0].ClipWindow!.Value;
Equal(0, masked.Unsupported.Count, "Known background scissor keys do not produce unsupported notices");
CheckClip(maskWindow, 320, 240, 240, new(157, 0, 11, 42), "Top center and exclusive mask edges");
CheckClip(maskWindow, 480, 240, 240, new(317, 0, 11, 42), "Wide low-localcoord motif correction");
CheckClip(maskWindow, 480, 240, 480, new(238, 0, 6, 21), "Scaled motif keeps local center");
CheckClip(maskWindow, 480, 360, 240, new(235, 0, 17, 63), "Each physical endpoint floors independently");
CheckClip(maskWindow with { X1 = 8, X2 = -3, Y1 = 42, Y2 = 0 }, 320, 240, 240, new(157, 0, 11, 42),
    "Reversed exclusive mask");
CheckClip(maskWindow with { X2 = -3 }, 320, 240, 240, new(157, 0, 0, 42), "Zero width masks draw nothing");
CheckClip(masked.Layers[2].ClipWindow!.Value, 320, 240, 240, new(4, 5, 3, 3), "Short mask retains inclusive window");
CheckClip(masked.Layers[3].ClipWindow!.Value, 320, 240, 240, new(150, 2, 13, 2),
    "A space stops the valid mask overwrite but retains the earlier window coordinates");
Console.WriteLine("PASS maskwindow precedence, exclusive edges, center and native component parsing");

var select = ScreenpackBackground.Parse(motif, "selectbg");
CheckOrder(select, (21, 9, 1));
Equal("ui/general.sff", select.SpriteReference, "Select uses common archive");
Equal(Vector2.One, select.Layers[0].Scale, "Default scale");
Equal(false, select.Layers[0].Mask, "No mask default");
Equal(0, select.Unsupported.Count, "Title notices do not leak into other backgrounds");
CheckOrder(ScreenpackBackground.Parse(motif, "optionbg"), (81, 2, 0));
Equal(0, ScreenpackBackground.Parse(motif, "continuebg").Layers.Count, "Absent background");
Equal(320, ScreenpackBackground.Parse("", "titlebg").LocalWidth, "Default width");
Equal(240, ScreenpackBackground.Parse("", "titlebg").LocalHeight, "Default height");
Console.WriteLine("PASS select/option isolation, same-file texture fallback and empty backgrounds");

var air = ScreenpackBackground.Parse("""
    [TitleBG Motion]
    type = anim
    actionno = 15
    spriteno = 90,90
    mask = 0
    tile = 2,1
    tilespacing = 20,0
    [TitleBG Static]
    type = normal
    spriteno = 8,7
    actionno = 333
    [TitleBG Fallback]
    type = normal
    actionno = 18
    trans = sub
    alpha = 128,128
    [TitleBG Sprite Fallback]
    type = anim
    spriteno = 5,4
    [TitleBG Bad]
    type = anim
    actionno = 999
    spriteno = 3,4
    [Begin Action 15]
    31,2,2,4,4,,AS0D256,2,0.5
    Loopstart
    Interpolate Offset
    Interpolate Scale
    Interpolate Blend
    31,3,10,8,2,,AS256D0
    -1,0,0,0,1
    [Begin Action 18]
    5,2,3,-7,-1,HV,A1,2,0.5
    """, "titlebg", source: "motion.def");
CheckOrder(air, (-1, -1, 0), (8, 7, 0), (-1, -1, 0), (5, 4, 0));
Equal(15, air.Layers[0].ActionNumber!.Value, "Anim uses its action over an authored sprite");
Equal(null, air.Layers[1].ActionNumber, "Normal with a sprite bypasses action lookup");
Equal(18, air.Layers[2].ActionNumber!.Value, "Normal without a sprite uses its action");
Equal(true, air.Layers[0].Mask, "AIR actions default to palette masking");
Equal(20, air.Layers[0].TileSpacingX, "Animated layers use authored pitch");
Equal(0, air.Layers[0].TileY, "An animated tile axis with zero pitch is disabled");
Equal(1, air.Unsupported.Count, "Missing action diagnostic only");
Equal(true, air.Unsupported[0].Contains("background action 999 was not found"), "Missing action is reported at the source");

var animated = air.CreateAnimation(air.Layers[0])!;
Equal(new ScreenpackBackgroundFrame(31, 2, new(2, 4), new(2, 0.5f), ScreenpackBackgroundBlend.Add, 0, 255),
    animated.Current!.Value, "The first draw presents the first AIR frame");
animated.Advance();
Equal(new ScreenpackBackgroundFrame(31, 2, new(4, 5), new(1.75f, 0.625f), ScreenpackBackgroundBlend.Add, 63, 191),
    animated.Current!.Value, "Interpolation goes into the next authored AIR frame");
animated.Advance();
animated.Advance();
animated.Advance();
Equal(3, animated.Current!.Value.Number, "An element lasts its exact number of ticks");
animated.Advance();
Equal(3, animated.Current!.Value.Number, "Second element held for its second tick");
animated.Advance();
Equal<ScreenpackBackgroundFrame?>(null, animated.Current, "A blank AIR frame remains blank for one tick");
animated.Advance();
Equal(3, animated.Current!.Value.Number, "Loopstart skips the introductory element");
var fresh = air.CreateAnimation(air.Layers[0])!;
Equal(2, fresh.Current!.Value.Number, "A second playback starts at the introduction independently");
var held = air.CreateAnimation(air.Layers[2])!;
for (int i = 0; i < 10; i++) held.Advance();
Equal(new ScreenpackBackgroundFrame(5, 2, new(3, -7), new(-2, -0.5f), ScreenpackBackgroundBlend.Subtract, 128, 127),
    held.Current!.Value, "Infinite frame keeps its flipped scale and explicit DEF blend");
Console.WriteLine("PASS animated background action precedence, timing, loops, blank frames, signed geometry and interpolation");

var root = Directory.CreateTempSubdirectory("ikemen-background-");
try
{
    using (var pack = ZipFile.Open(Path.Combine(root.FullName, "skin.zip"), ZipArchiveMode.Create))
    using (var writer = new StreamWriter(pack.CreateEntry("layout/system.def").Open()))
        writer.Write(motif);
    File.WriteAllText(Path.Combine(root.FullName, "boot.ini"), """
        [Config]
        Motif = skin.zip/layout/system.def
        Language = fr
        System = native-lights
        """);
    var modes = new DesktopGameModes<ScreenpackBackground>();
    modes.Register("native-lights", plan => ScreenpackBackground.Load(plan, "titlebg"));
    var loaded = modes.Open(root.FullName, ["-config", "boot.ini"], persist: false);
    Equal(title.SpriteReference, loaded.SpriteReference, "Native registered opening preserves localized skin");
    if (!title.Layers.SequenceEqual(loaded.Layers))
        throw new Exception("The archived Screenpack lost or reordered static background layers.");
    Console.WriteLine("PASS archived DEF through the normal native DesktopStartup path");

    string stagePath = Path.Combine(root.FullName, "stage.def");
    foreach (var (settings, language, dimensions, expected) in new (string, string, (int, int), ScreenpackBackgroundColor)[]
    {
        ("", "en", (320, 240), new(0, 0, 0)),
        ("bgclearcolor = -1,256,257", "en", (320, 240), new(255, 0, 1)),
        ("bgclearcolor = 240 ,21,35", "en", (320, 240), new(240, 0, 0)),
        ("bgclearcolor = ,42,43", "en", (320, 240), new(0, 42, 43)),
        ("debugbg = 1\nbgclearcolor = 4,5,6", "en", (320, 240), new(255, 0, 255)),
        ("debugbg = 1\nbgclearcolor = 4,5,6\n[fr.bgdef]\nbgclearcolor = 7,8,9\n[fr.stageinfo]\nlocalcoord = 640,480",
         "fr", (640, 480), new(7, 8, 9)),
    })
    {
        File.WriteAllText(stagePath, $"[StageInfo]\nlocalcoord = 320,240\n[BGdef]\nbgclearalpha = 4,200\nbgclearlayerno = 2\n{settings}\n");
        var stage = ScreenpackBackground.LoadStage(root.FullName, "stage.def", language);
        Equal(expected, stage.ClearColor!.Value, $"Original stage fill for {settings}");
        Equal(dimensions, (stage.LocalWidth, stage.LocalHeight), "Stage presentation dimensions");
        Equal(((byte)255, (byte)0, 0), (stage.ClearAlphaSource, stage.ClearAlphaDestination, stage.ClearLayer), "Stage fill remains opaque and behind layers");
    }
    Console.WriteLine("PASS stage clear uses low bytes, opaque black defaults, and whole localized stage groups");
    foreach (var (setting, widths, raster) in new (string, Vector2, Vector2)[]
    {
        ("width = 43,63.15", new(43, 63), Vector2.One),
        ("width = -43.6,+60.8", new(-43, 60), Vector2.One),
        ("width = 13.5 , 14", new(13, 0), Vector2.One),
        ("width = ,63.15", new(0, 63), Vector2.One),
        ("width = 0,0", Vector2.Zero, Vector2.One),
        ("width = 1e2,2e2", new(1, 2), Vector2.One),
        ("width = ", Vector2.Zero, new(.5f, 1.2f)),
        ("", Vector2.Zero, new(.5f, 1.2f)),
    })
    {
        File.WriteAllText(stagePath, $"""
            [BGdef]
            [BG plane]
            type = parallax
            spriteno = 0,0
            xscale = .5,1.2
            yscalestart = 125
            {setting}
            """);
        var plane = ScreenpackBackground.LoadStage(root.FullName, "stage.def", "en").Layers.Single().Parallax;
        Equal(new StageParallax(raster, widths, 125), plane, $"Stage parallax integer width and fallback for {setting}");
    }
    Console.WriteLine("PASS stage parallax width integer prefix, whitespace and xscale precedence");
    foreach (var (setting, expected) in new (string, float)[]
    {
        ("", 100), ("yscaledelta = 0", 100), ("yscaledelta = unknown", 100), ("yscaledelta = ,3", 100),
        ("yscaledelta = 1.5,9", 96.25f), ("yscaledelta = -.25", 100.625f),
        ("roundpos = 1\nyscaledelta = 1.5", 95.5f), ("yscalestart = 2\nyscaledelta = 1", .5f),
        ("yscalestart = -2\nyscaledelta = -1", -.5f),
    })
    {
        File.WriteAllText(stagePath, $"""
            [Info]
            mugenversion = 1.1
            [BGdef]
            [BG plane]
            type = parallax
            spriteno = 0,0
            {setting}
            """);
        var layer = ScreenpackBackground.LoadStage(root.FullName, "stage.def", "en").Layers.Single();
        Equal(expected, layer.ParallaxVerticalScale(null, -2.5f, 1, .5f), $"Vertical projection for {setting}");
    }
    Console.WriteLine("PASS stage parallax uses camera Y, legacy flooring and the authored scale sign");

    File.WriteAllText(stagePath, """
        [Info]
        mugenversion = 1.1
        [StageInfo]
        localcoord = 320,240
        [BGdef]
        [BG window test]
        type = normal
        spriteno = 3,0
        maskwindow = -20,10,20,30
        windowdelta = .5,-.25
        delta = 0,0
        zoomdelta = 1,1
        """);
    var scene = ScreenpackBackground.LoadStage(root.FullName, "stage.def", "en");
    var scrollLayer = scene.Layers.Single();
    var scissor = scrollLayer.ClipWindow!.Value;
    Equal(0, scene.Unsupported.Count, "Camera windowdelta is supported independently of layer delta");
    var view = new StageWindowView(scene.LocalWidth, new(12, 8), 1, 200);
    Equal(new ScreenpackBackgroundClip(134, 12, 40, 20),
        scissor.ProjectStage(320, 240, view, scrollLayer, scrollLayer.Delta), "Window scroll despite fixed sprite");
    var zoomed = view with { Zoom = .5f };
    Equal(new ScreenpackBackgroundClip(147, 107, 20, 10),
        scissor.ProjectStage(320, 240, zoomed, scrollLayer, scrollLayer.Delta), "Explicit zoom and ground anchor");
    var automatic = zoomed with { AutoZoom = true, Top = -10 };
    Equal(new ScreenpackBackgroundClip(100, 12, 30, 10),
        scissor.ProjectStage(320, 240, automatic, scrollLayer with { ZoomDelta = null }, scrollLayer.Delta),
        "Autozoom uses windowdelta on X but keeps the inherited unit weight on Y");
    Equal(new ScreenpackBackgroundClip(140, 24, 30, 20),
        scissor.ProjectStage(320, 240, automatic, scrollLayer with { ZoomDelta = new Vector2(.5f, 0) }, scrollLayer.Delta),
        "An explicit zero Y zoom weight keeps the original height");
    Equal(new ScreenpackBackgroundClip(147, 117, 20, 10),
        scissor.ProjectStage(320, 240, automatic with { AutoZoom = false },
            scrollLayer with { ZoomDelta = null }, scrollLayer.Delta), "Manual zoom inherits both unit weights");
    Equal(new ScreenpackBackgroundClip(134, 12, 40, 20),
        scissor.ProjectStage(320, 240, view with { Position = new(12.8f, 8.1f) },
            scrollLayer with { RoundPosition = true }, scrollLayer.Delta), "Round legacy camera before applying windowdelta");
    Console.WriteLine("PASS stage scissor camera, independent scroll, zoom and legacy flooring");
}
finally
{
    root.Delete(recursive: true);
}

static void CheckOrder(ScreenpackBackground definition, params (int Group, int Number, int Layer)[] expected)
{
    var actual = definition.Layers.Select(layer => (layer.Group, layer.Number, layer.Layer)).ToArray();
    if (!actual.SequenceEqual(expected))
        throw new Exception($"Expected order {string.Join(", ", expected)}, got {string.Join(", ", actual)}");
}

static void Equal<T>(T expected, T actual, string description)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{description}: expected {expected}, got {actual}");
}

static void CheckClip(ScreenpackBackgroundWindow window, int width, int height, int localHeight,
    ScreenpackBackgroundClip expected, string description) =>
    Equal(expected, window.Project(width, height, localHeight), description);
