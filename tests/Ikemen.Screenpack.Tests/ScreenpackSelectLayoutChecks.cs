using System.Numerics;
using Ikemen.Core;

internal static class ScreenpackSelectLayoutChecks
{
    public static void Run()
    {
        const string defaults = """
            [Info]
            localcoord = 480,270
            [Select Info]
            columns = 4
            showemptyboxes = true
            p1.cursor.startcell = 1,1
            [fr.Select Info]
            title.arcade.text = Tournoi
            """;
        const string motif = """
            [Info]
            localcoord = 640,360
            [Files]
            font4 = ui/default.def
            font4.height = 12
            [FR.Files]
            font4.font = ui/translated.def
            [Select Info]
            rows = 2
            pos = 31.5,20
            pos = 1,1
            cell.size = 20,15
            cell.spacing = 3.5
            cell.bg.spr = 19,2
            cell.bg.offset = 1,-2
            cell.bg.facing = -1
            cell.bg.scale = 1.5,0.5
            cell.random.anim = 45
            cell.random.spr = 20,6
            cell.slot.spr = 88,1
            cell.*-*.offset = 0,2
            cell.*-0.offset = -3,2
            cell.*-0.skip = 1
            cell.1-*.spacing = 7,0
            cell.1-0.offset = 2,3
            cell.1-0.facing = -1
            cell.1-0.scale = 2,3
            portrait.spr = 88,2
            portrait.offset = -2,3
            portrait.scale = 0.5,0.75
            p1.cursor.active.spr = 21,9
            p1.cursor.active.offset = 1,2
            p1.cursor.active.2-1.anim = 61
            p1.cursor.active.2-1.offset = 0,-4
            p1.cursor.done.spr = 21,10
            p1.cursor.tween.factor = 0.25,0.5
            p1.cursor.tween.wrap.snap = 1
            p1.cursor.reset = true
            p1.face.spr = 88,4
            p1.face.pos = 80,49
            p1.face.offset = 6,-2
            p1.face.scale = 1.5,1.25
            p1.face.applypal = 1
            p1.face.window = 150,95,72,10
            p1.face.random.anim = 100
            p1.face.num = 0
            p1.name.font = 4,1,0,210,110,10,245,-1
            p1.name.offset = 12,58
            p1.name.scale = 0.9,0.5
            p1.name.localcoord = 320,240
            p1.name.layerno = 1
            p1.name.num = 1
            p1.name.random.text = Unknown
            title.font = ui/title.def,0,0
            title.offset = 51,12
            title.arcade.text = Tournament
            title.versus.text = Local battle
            p2.cursor.startcell = 1,1
            p2.cursor.active.anim = 170
            p2.cursor.active.2-1.anim = 173
            p2.cursor.done.spr = 171,0
            p2.face.pos = 560,49
            p2.face.facing = -1
            p2.name.font = 4,1,0
            p2.palmenu.pos = 560,60
            p2.palmenu.bg.anim = 190
            [fr.Select Info]
            columns = 3
            p1.cursor.startcell = 1,2
            p1.name.random.text = Aléatoire
            title.arcade.text = Manche
            title.versus.text = Duel
            p2.name.random.text = Mystère
            """;
        var layout = ScreenpackSelectLayout.Parse(motif, "fr-CA", defaults);
        Equal(true, layout.IsDeclared, "Visual field is explicit");
        Equal(new Vector2(640, 360), layout.LocalSize, "Motif coordinate space");
        Equal(new Vector2(31.5f, 20), layout.Position, "First position declaration wins");
        Equal(2, layout.Grid.Rows, "Visible rows");
        Equal(3, layout.Grid.Columns, "Localized visible columns feed existing roster model");
        Equal(true, layout.Grid.ShowEmptyBoxes, "Existing grid settings apply supplied defaults");
        Equal(new RosterPosition(1, 2), layout.Grid.Player1Start, "Localized starting cell uses row, column order");
        Equal(new RosterPosition(1, 1), layout.Grid.Player2Start, "P2 has its own starting cell");
        Equal("Duel", layout.VersusTitleText, "Versus is independently localized");
        Equal(170, layout.Player2.CursorActive.Animation, "P2 has its own active cursor");
        Equal(173, layout.GetCursor(2, new(1, 2), done: false).Animation, "P2's cursor can use a cell override");
        Equal(171, layout.Player2.CursorDone.Group, "P2 has its own done cursor");
        Equal(new Vector2(560, 49), layout.Player2.PrimaryPortrait.Position, "P2 faces use their authored side");
        Equal(-1, layout.Player2.PrimaryPortrait.Idle.Sprite.Facing, "P2's portrait faces inward");
        Equal("Mystère", layout.Player2.RandomName, "P2 random label is localized independently");
        Equal(new Vector2(560, 60), layout.Player2.PaletteMenu.Position, "P2 has a separate palette panel");
        Equal(190, layout.Player2.PaletteMenu.Background.Sprite.Animation, "P2 uses its own palette art");
        Equal(new Vector2(20, 15), layout.CellSize, "Cell dimensions");
        Equal(new Vector2(3.5f), layout.CellSpacing, "A single base DEF spacing is symmetric");
        Equal(new Vector2(57, 23), layout.GetCellPosition(new(0, 1)), "Exact cell wins over column and row overrides");
        Equal(new Vector2(58.5f, 42), layout.GetCellPosition(new(1, 1)), "Column override duplicates a zero second spacing");
        Equal(new Vector2(75.5f, 22), layout.GetCellPosition(new(0, 2)), "Row override wins over global offset");
        Equal(new Vector2(78.5f, 40.5f), layout.GetCellPosition(new(1, 2)), "Global cell offset");
        Equal(true, layout.SkipsCell(new(0, 2)), "Skip applies to a row before navigation");
        Equal(false, layout.SkipsCell(new(0, 1)), "Exact cell does not inherit the wildcard skip");

        Equal(new ScreenpackSpriteStyle(-1, 19, 2, new(1, -2), new(1.5f, 0.5f), -1), layout.CellBackground, "Cell background style");
        Equal(new ScreenpackSpriteStyle(45, 20, 6, Vector2.Zero, Vector2.One), layout.CellRandom,
            "An action can coexist with the static sprite fallback");
        Equal(88, layout.CellSlot.Group, "Cell slot icon reference");
        Equal(new Vector2(-2, 3), layout.Portrait.Offset, "Small character portrait offset");
        Equal(new Vector2(0.5f, 0.75f), layout.Portrait.Scale, "Small character portrait scale");
        Equal(new Vector2(2, 3), layout.GetCellSprite(new(0, 1), layout.Portrait).Scale, "Cell override applies its scale to portraits");
        Equal(1, layout.GetCellSprite(new(1, 2), layout.CellBackground).Facing, "A matched override has default facing one");
        Equal(new ScreenpackSpriteStyle(61, 21, 9, new(0, -4), Vector2.One), layout.GetPlayer1Cursor(new(1, 2), done: false),
            "An exact cursor variant inherits remaining fields");
        Equal(10, layout.GetPlayer1Cursor(new(1, 2), done: true).Number, "Done and active cursors are independent");
        Equal(new Vector2(0.25f, 0.5f), layout.Player1CursorTweenFactor, "Two-axis cursor tween");
        Equal(true, layout.Player1CursorSnapOnWrap && layout.Player1CursorReset, "Cursor motion flags");

        Equal(new Vector2(80, 49), layout.Player1FacePosition, "P1 face origin");
        Equal(new Vector2(6, -2), layout.Player1Face.Offset, "Portrait offset is independent of face origin");
        Equal(new Vector2(1.5f, 1.25f), layout.Player1Face.Scale, "Face uses its own scale");
        Equal(true, layout.Player1FaceApplyPalette, "Configured portrait palette behavior");
        Equal(new ScreenpackMenuWindow(72, 10, 150, 95), layout.Player1FaceWindow!.Value, "Reversed P1 face clip is normalized");
        Equal(0, layout.Player1FaceCount, "Explicit zero face count is preserved");
        Equal(100, layout.Player1RandomFace.Animation, "P1 random face comes from the motif animation");
        Equal(new ScreenpackMenuFont(true, 4, "ui/translated.def", 1, 0, 210, 110, 10, 245, 12), layout.Player1Name.Font,
            "Localized file and height resolve through the shared font reader");
        Equal(new Vector2(12, 58), layout.Player1Name.Offset, "Name offset is absolute for the first member");
        Equal(new Vector2(320, 240), layout.Player1Name.LocalSize, "Explicit name coordinates override motif space");
        Equal(1, layout.Player1Name.Layer, "Name layer");
        Equal(1, layout.Player1NameCount, "Name count");
        Equal("Aléatoire", layout.Player1RandomName, "Localized random name");
        Equal("Manche", layout.ArcadeTitleText, "Arcade title uses the current mode text");
        Equal("ui/title.def", layout.Title.Font.File, "Selection title resolves inline font");
        Console.WriteLine("PASS Select Info cell layout, sprite and cursor overrides, portrait and name styles, and localization");

        var fallback = ScreenpackSelectLayout.Parse("""
            [Select Info]
            rows = 3
            portrait.spr = 71,2
            p1.face.spr = 0,0
            title.arcade.text = Field Trials
            p1.cursor.startcell = 1,2
            p1.cursor.done.snd = 1,2
            cell.random.switchtime = 12
            """);
        Equal(false, fallback.IsDeclared, "Navigation-only fixtures retain the host's fallback presentation");
        Equal(3, fallback.Grid.Rows, "Fallback presentation honors existing roster dimensions");
        Equal(new Vector2(27, 27), fallback.CellSize, "Default cell size");
        Equal(new Vector2(2, 2), fallback.CellSpacing, "Default spacing");
        Equal(71, fallback.Portrait.Group, "Visual metadata remains usable independently of layout");
        Console.WriteLine("PASS Select Info default dimensions and navigation fixture detection");

        var partial = ScreenpackSelectLayout.Parse("""
            [Select Info]
            pos = 19
            cell.size = 31
            p1.face.spr = 44
            p1.face.scale = 0.75
            p1.face.window = 0,0,0,0
            p1.cursor.tween.factor = 0.3
            title.offset = 25
            [fr.Select Info]
            cell.spacing = 6
            """, "fr");
        Equal(new Vector2(19, 0), partial.Position, "A partial declared position clears the omitted coordinate");
        Equal(new Vector2(31, 0), partial.CellSize, "A partial cell size uses its struct default");
        Equal(new Vector2(6, 0), partial.CellSpacing, "Legacy symmetric spacing repair only applies to the base section");
        Equal(0, partial.Player1Face.Number, "A partial face sprite declaration clears the old index");
        Equal(new Vector2(0.75f, 1), partial.Player1Face.Scale, "A partial sprite scale uses one for its other axis");
        Equal<ScreenpackMenuWindow?>(null, partial.Player1FaceWindow, "All-zero face window keeps the unclipped area");
        Equal(new Vector2(0.3f, 0), partial.Player1CursorTweenFactor, "A partial cursor tween disables the omitted axis");
        Equal(new Vector2(25, 0), partial.Title.Offset, "A partial title offset clears the omitted coordinate");
        Console.WriteLine("PASS Select Info partial and cleared arrays use their original defaults");
        CheckPaletteMenu();
        CheckPortraitPositions();
        CheckPortraitMotion();
        CheckPortraitSlots();
    }

    private static void CheckPortraitSlots()
    {
        var layout = ScreenpackSelectLayout.Parse("""
            [Select Info]
            p1.face.pos = 100,200
            p1.face.num = 1
            p1.face.spacing = 30,8
            p1.face.offset = 10,2
            p1.face.spr = 9000,1
            p1.face.slot.spr = 10,1
            p1.face2.pos = 300,400
            p1.face2.spacing = 60,11
            p1.face2.slot.anim = 32
            p1.face2.slot.offset = 21,7
            p1.face2.slot.layerno = 2
            p3.face.slot.offset = 11,-3
            p3.face2.slot.spr = 22,3
            p2.face.pos = 1000,220
            p2.face.num = 4
            p2.face.spacing = -40,9
            p2.face.spr = 9000,2
            p4.face.slot.anim = 34
            p4.face.slot.offset = -7,5
            """);
        if (layout.GetPortraitSlot(1, 2).Sprite is not { Group: 10, Number: 1, Animation: -1 } ||
            layout.GetPortraitSlot(1, 2, true) is not { Layer: 2, Sprite: { Group: 22, Number: 3, Animation: 32 } } ||
            layout.GetPortraitSlot(2, 1).HasArt || layout.GetPortraitSlot(2, 2).Sprite.Animation != 34)
            throw new Exception("A slot needs its own art; subsequent seats may inherit the side slot and override one field.");
        Equal(new Vector2(110, 202), layout.GetPortraitPosition(1, 1, 3, false, ScreenpackPortraitKind.Slot), "Inherited face position");
        Equal(new Vector2(111, 205), layout.GetPortraitPosition(1, 2, 3, false, ScreenpackPortraitKind.Slot), "Explicit P3 slot offsets");
        Equal(new Vector2(151, 215), layout.GetPortraitPosition(1, 2, 3, true, ScreenpackPortraitKind.Slot), "Face2 slot uses the primary layout");
        Equal(new Vector2(993, 234), layout.GetPortraitPosition(2, 2, 3, false, ScreenpackPortraitKind.Slot), "P4 slot independent of P2 art");

        var playback = new ScreenpackPortraitSlotPlayback();
        playback.Advance(1, true);
        if (playback.Current is not null) throw new Exception("The first refresh initializes rather than drawing a character.");
        playback.Advance(1, true);
        playback.Confirm();
        if (playback.Current != (1, 0)) throw new Exception("Confirmation must not erase the frame already drawn.");
        playback.Advance(1, false);
        if (playback.Current is not null) throw new Exception("Confirmed members cannot draw a slot in the palette menu.");
        playback.Advance(1, true);
        playback.Advance(2, true);
        if (playback.Current != (1, 1)) throw new Exception("Cancellation resumes the member's unconsumed animation sample.");
        playback.Advance(2, false);
        if (playback.Current != (2, 0)) throw new Exception("The next member must own a separate slot animation.");
        playback.Advance(2, false);
        if (playback.Current is not null) throw new Exception("An ungrouped cell must not retain a previous indicator.");
        Console.WriteLine("PASS grouped portrait slot art, draw-before-confirm timing, cancellation and member clocks");
    }

    private static void CheckPortraitPositions()
    {
        const string select = """
            [Select Info]
            p1.face.pos = 100,200
            p1.face.num = 4
            p1.face.spacing = 30,8
            p1.face.offset = 10,2
            p3.face.offset = 10,2
            p1.face.random.offset = 25,4
            p3.face.random.offset = 25,4
            p1.face2.pos = 300,400
            p1.face2.offset = 20,3
            p1.face2.num = 4
            p1.face2.spacing = 60,11
            p1.face2.random.offset = 27,9
            p2.face.pos = 1000,220
            p2.face.num = 4
            p2.face.spacing = -40,9
            p2.face.offset = -6,5
            p2.face.random.offset = -15,5
            p2.face2.pos = 800,450
            p2.face2.offset = -9,6
            p2.face2.num = 4
            p2.face2.spacing = -72,13
            p4.face2.random.offset = -19,2
            """;
        var layout = ScreenpackSelectLayout.Parse(select);
        Equal(new Vector2(110, 210), layout.GetPortraitPosition(1, 2, 3), "An explicit P3 offset equal to P1 still suppresses X spacing");
        Equal(new Vector2(320, 414), layout.GetPortraitPosition(1, 2, 3, true), "Secondary X spacing tests the primary key");
        Equal(new Vector2(954, 234), layout.GetPortraitPosition(2, 2, 3), "P4 inherits P2 spacing");
        Equal(new Vector2(719, 469), layout.GetPortraitPosition(2, 2, 3, true), "P4 secondary uses its own signed spacing");
        Equal(new Vector2(170, 218), layout.GetPortraitPosition(1, 3, 3), "P5 inherits the side instead of P3");
        Equal(new Vector2(125, 212), layout.GetPortraitPosition(1, 2, 3, false, ScreenpackPortraitKind.Random), "Explicit P3 random X");
        Equal(new Vector2(157, 217), layout.GetPortraitPosition(1, 2, 3, true, ScreenpackPortraitKind.Random), "Secondary random uses primary layout");
        Equal(new Vector2(945, 234), layout.GetPortraitPosition(2, 2, 3, false, ScreenpackPortraitKind.Random), "P4 primary random inherits spacing");
        Equal(new Vector2(981, 231), layout.GetPortraitPosition(2, 2, 3, true, ScreenpackPortraitKind.Random), "P4 secondary random has a separate key");

        var padded = ScreenpackSelectLayout.Parse(select + "\np1.face.padding = 1\np2.face.padding = 1\n");
        Equal(new Vector2(130, 202), padded.GetPortraitPosition(1, 1, 3), "Padding centers seat one inside the allocated area");
        Equal(new Vector2(170, 210), padded.GetPortraitPosition(1, 2, 3), "Padding takes precedence over an explicit offset");
        Equal(new Vector2(914, 234), padded.GetPortraitPosition(2, 2, 3), "Padding retains signed spacing on the other side");
        Equal(new Vector2(155, 210), padded.GetPortraitPosition(1, 2, 7), "The visible face limit caps the padding denominator");
        var single = ScreenpackSelectLayout.Parse(select.Replace("p1.face.num = 4", "p1.face.num = 1")
            .Replace("p3.face.offset = 10,2", "p3.face.offset = 27,3"));
        Equal(new Vector2(127, 203), single.GetPortraitPosition(1, 2, 3), "Replacement art uses P3's offset at P1's seat");
        Console.WriteLine("PASS Select Info member offset provenance, random layers, team padding and single portrait replacement");
    }

    private static void CheckPortraitMotion()
    {
        var layout = ScreenpackSelectLayout.Parse("""
            [Select Info]
            p1.face.velocity = 2,-3
            p1.face.accel = -0.5,0.25
            p1.face.friction = 0.75,1
            p3.face.maxdist = 14,-8
            p2.face2.velocity = -2,4
            """, defaultDefinition: "[Select Info]\np3.face.velocity=99,99");
        var first = layout.GetPortraitMotion(1, 1);
        Equal(new Vector2(2, -3), first.Velocity, "primary speed");
        Equal(new Vector2(-.5f, .25f), first.Acceleration, "primary acceleration");
        Equal(new Vector2(.75f, 1), first.Friction, "primary friction");
        Equal(Vector2.Zero, first.MaxDistance, "member limit must not leak to side");
        Equal(first.Velocity, layout.GetPortraitMotion(1, 2).Velocity, "user side overrides default member");
        Equal(new Vector2(14, -8), layout.GetPortraitMotion(1, 2).MaxDistance, "member limit");
        Equal(new Vector2(-2, 4), layout.GetPortraitMotion(2, 4, true).Velocity, "secondary motion");
        Equal(Vector2.Zero, layout.GetPortraitMotion(2, 1).Velocity, "separate sides");
        Equal(Vector2.One, layout.GetPortraitMotion(1, 1, true).Friction, "secondary defaults");
        Equal(first, layout.GetPortraitMotion(1, 5), "beyond p8 uses side");
    }

    private static void CheckPaletteMenu()
    {
        var layout = ScreenpackSelectLayout.Parse("""
            [Info]
            localcoord = 640,360
            [Select Info]
            paletteselect = 3
            palmenu.random.switchtime = 7
            palmenu.random.applypal = false
            p1.palmenu.pos = 32.5,19
            p1.palmenu.bg.anim = 401
            p1.palmenu.bg.spr = 12,24
            p1.palmenu.bg.offset = 3,5
            p1.palmenu.bg.localcoord = 320,240
            p1.palmenu.bg.window = 70,50,10,15
            p1.palmenu.bg.layerno = 1
            p1.palmenu.number.font = one.def,1,0
            p1.palmenu.number.offset = 7,8
            p1.palmenu.number.scale = 0.75,1.25
            p1.palmenu.number.layerno = 2
            p1.palmenu.text.font = two.def,2,1
            p1.palmenu.text.offset = 12,9
            p1.palmenu.text.text = Choose
            p1.palmenu.random.text = Any
            p1.palmenu.preview.anim = 84
            p1.palmenu.preview.spr = 77,3
            p1.palmenu.preview.scale = 2,3
            p1.palmenu.preview.facing = -1
            p1.palmenu.preview.window = 0,0,24,48
            p1.palmenu.preview.localcoord = 100,100
            p1.face.done.spr = 77,5
            p1.cursor.preview.spr = 13,1
            p1.cursor.preview.1-0.spr = 13,2
            p1.cursor.preview.1-0.offset = 1,2
            p1.cursor.preview.localcoord = 250,180
            cell.1-0.scale = 0.5,0.75
            [fr.Select Info]
            p1.palmenu.text.text = Choisir
            p1.palmenu.random.text = Au hasard
            """, "fr-CA");
        var menu = layout.PaletteMenu;
        Equal(3, menu.Mode, "Palette mode");
        Equal(true, layout.IsDeclared, "Palette art can declare the authored selection view");
        Equal(7, menu.RandomSwitchTime, "Global random cadence");
        Equal(false, menu.RandomApplyPalette, "Global random palette visibility");
        Equal(new Vector2(32.5f, 19), menu.Position, "Palette region has its own origin");
        Equal(new Vector2(320, 240), menu.Background.LocalSize, "Background can use a different local coordinate space");
        Equal(new Vector2(3, 5), menu.Background.Sprite.Offset, "Background offset is relative to palette origin");
        Equal(new ScreenpackMenuWindow(10, 15, 70, 50), menu.Background.Window!.Value, "Background normalized clip");
        Equal(1, menu.Background.Layer, "Background layer");
        Equal(401, menu.Background.Sprite.Animation, "Background action");
        Equal(24, menu.Background.Sprite.Number, "Background sprite fallback");
        Equal("one.def", menu.Number.Font.File, "Palette number uses its own font");
        Equal(new Vector2(7, 8), menu.Number.Offset, "Number offset is relative to palette origin");
        Equal(new Vector2(0.75f, 1.25f), menu.Number.Scale, "Palette number scale");
        Equal(2, menu.Number.Layer, "Number layer");
        Equal("Choisir", menu.CaptionText, "Localized caption");
        Equal("Au hasard", menu.RandomText, "Localized random slot text");
        Equal(84, menu.PreviewFace.Sprite.Animation, "Preview action from the candidate character");
        Equal(new Vector2(2, 3), menu.PreviewFace.Sprite.Scale, "Preview action scale");
        Equal(-1, menu.PreviewFace.Sprite.Facing, "Preview action facing");
        Equal(layout.LocalSize, menu.PreviewFace.LocalSize, "Character animations use motif coords");
        Equal(new ScreenpackMenuWindow(0, 0, 24, 48), menu.PreviewFace.Window!.Value, "Preview face window");
        Equal(5, menu.DoneFace.Sprite.Number, "Done face has its own character sprite reference");
        Equal(new Vector2(250, 180), menu.PreviewCursor.LocalSize, "Preview cursor coords");
        Equal(new ScreenpackSpriteStyle(-1, 13, 2, new(1, 2), new(0.5f, 0.75f)),
            layout.GetPlayer1PaletteCursor(new(0, 1)), "Preview cursor variant and cell override");

        var fallback = ScreenpackSelectLayout.Parse("""
            [Select Info]
            paletteselect = 2
            p1.cursor.done.spr = 13,5
            p1.cursor.preview.0-0.spr = 13,8
            """);
        Equal(5, fallback.GetPlayer1PaletteCursor(new(0, 0)).Number,
            "A cell preview needs an enabled base preview or selection falls back to done");
        Equal(4, fallback.PaletteMenu.RandomSwitchTime, "Default random cadence");
        Equal(true, fallback.PaletteMenu.RandomApplyPalette, "Default random palette application");
        Equal("Color", fallback.PaletteMenu.CaptionText, "Default caption");
        Equal("?", fallback.PaletteMenu.RandomText, "Default random label");
        Console.WriteLine("PASS authored palette layout, local coordinates, localized labels, hosted portraits and preview cursor");
    }

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{label}: expected '{expected}', got '{actual}'");
    }
}
