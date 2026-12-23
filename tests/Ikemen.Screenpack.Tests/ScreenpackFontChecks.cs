using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Ikemen.Core;

internal static class ScreenpackFontChecks
{
    private const string BitmapDef = """
        ; authored bitmap font metrics
        [Def]
        type = bitmap
        size = 4,13
        spacing = 1,-2
        offset = -3,5
        colors = 254
        file = tiles\design.sff
        """;

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("screenpack-font-");
        try
        {
            string root = directory.FullName;
            Write("settings.ini", """
                [Config]
                System = native-font
                Language = fr-CA
                """);
            Write("data/typography/system.def", """
                [Files]
                font0 = typography.def
                font0.height = 500
                font1 = wrong-language.def
                font2 = open-face.def
                font2.height = 23
                [fr.Files]
                font1 = sprite-bank.def
                """);
            Write("data/typography/TypoGraphy.Def", BitmapDef);
            Write("data/typography/sprite-bank.def", BitmapDef.Replace("type = bitmap", "type = bitmap\nbanktype = sprite"));
            Write("font/typography.def", BitmapDef.Replace("4,13", "99,99"));
            WriteBytes("data/typography/tiles/Design.sff", Archive());
            Write("font/open-face.def", """
                [Def]
                type = TrueType
                size = -1,19
                file = authored-sfnt.ttf
                """);
            byte[] typeBytes = [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            WriteBytes("font/authored-sfnt.ttf", typeBytes);

            var theme = Open("data/typography/system.def");
            var font = ScreenpackFont.Load(theme, 0) ?? throw new Exception("Bitmap slot not loaded");
            Require(font is { Kind: ScreenpackFontKind.Bitmap, BankType: ScreenpackFontBank.Palette,
                Size: (4, 13), Spacing: (1, -2), Offset: (-3, 5), Colors: 254 },
                "Slot lookup uses theme-local font before font/ fallback, including bitmap DEF metrics");
            const string definitionReference = "data/typography/typography.def";
            const string spriteReference = "data/typography/tiles/design.sff";
            // FileExist preserves the reference on a successful stat. Its ASCII case
            // fallback returns the directory entry's spelling when stat misses.
            string expectedDefinition = File.Exists(Path.Combine(root, definitionReference))
                ? definitionReference : "data/typography/TypoGraphy.Def";
            string expectedSprites = File.Exists(Path.Combine(root, spriteReference))
                ? spriteReference : "data/typography/tiles/Design.sff";
            Require(font.DefinitionPath == expectedDefinition && font.FilePath == expectedSprites,
                "Theme-local font paths use the spelling returned by the upstream lookup rule");
            var a = font.FindGlyph(new Rune('A')) ?? throw new Exception("Missing bitmap glyph A");
            Require((a.Width, a.Height, a.AxisX, a.AxisY) == (2, 3, -2, 4), "Glyph geometry and signed axes");
            Require(font.MeasureBitmap("A Ω", bank: 1) == 9 && font.MeasureBitmap("A Ω", extraSpacing: 2) == 13,
                "Widths include space, bitmap glyph advances and only inter-rune spacing");
            Require(font.MeasureBitmap("A", extraSpacing: -3) == 0 && font.MeasureBitmap("A😀A") == 6,
                "Width uses the upstream negative-spacing rule and Unicode rune boundaries");
            Require(font.FindGlyph(new Rune(' ')) is null && font.GlyphAdvance(new Rune(' ')) == 4,
                "Space advances by configured width without drawing a glyph");
            Require(font.DecodeGlyph(a, 0).AsSpan(0, 8).SequenceEqual(new byte[] { 10, 20, 30, 80, 40, 50, 60, 255 }),
                "Font palette number 0 preserves explicit alpha even for index 0");
            Require(font.DecodeGlyph(a, 1).AsSpan(0, 8).SequenceEqual(new byte[] { 11, 21, 31, 81, 90, 80, 70, 255 }),
                "Font palette number 1 changes colors without switching glyph sprite groups");
            Require(font.DecodeGlyph(a, 2).SequenceEqual(font.DecodeGlyph(a, 0)),
                "32-color bank falls back to the glyph's own palette for an 8-bit glyph");
            var link = font.FindGlyph(new Rune('B')) ?? throw new Exception("Missing linked glyph");
            Require(link.PixelData.Equals(a.PixelData)
                && font.DecodeGlyph(link, 2).SequenceEqual(font.DecodeGlyph(a, 1)),
                "Linked glyph inherits color depth and pixels but retains its own fallback palette");

            var spriteBank = ScreenpackFont.Load(theme, 1) ?? throw new Exception("Missing localized sprite bank");
            Require(spriteBank is { BankType: ScreenpackFontBank.Sprite, DefinitionPath: "data/typography/sprite-bank.def" }
                && spriteBank.FindGlyph(new Rune('A'), 1) is { Group: 1, Width: 3 }
                && spriteBank.FindGlyph(new Rune('Ω'), 1) is null,
                "Localized slot replaces base, and sprite banking uses SFF group without borrowing missing glyphs");
            Require(spriteBank.MeasureBitmap("A", bank: 1) == 3, "Sprite bank selection affects the advance");

            var type = ScreenpackFont.Load(theme, 2) ?? throw new Exception("Missing TrueType slot");
            Require(type is { Kind: ScreenpackFontKind.TrueType, Size: (0, 23), Colors: 1 }
                && type.TrueTypeData.Span.SequenceEqual(typeBytes),
                "Local TrueType payload and configured raster height are available to the renderer");
            Require(ScreenpackFont.Load(theme, "open-face.def").Size == (0, 19)
                && ScreenpackFont.Load(theme, 3) is null, "Default TrueType height and unconfigured font slot");

            WriteBytes("font/Legacy.fnt", LegacyFont());
            var legacy = ScreenpackFont.Load(theme, "legacy.fnt", height: 500);
            Require(legacy is { Kind: ScreenpackFontKind.Bitmap, Size: (2, 2), Spacing: (1, -1), Offset: (3, 4) },
                "FNT reads its own metrics and ignores the TrueType height override");
            var legacyA = legacy.FindGlyph(new Rune('A')) ?? throw new Exception("Missing FNT glyph A");
            Require(legacyA.Indices.Span.SequenceEqual(new byte[] { 240, 0, 0, 240 })
                && legacy.FindGlyph(new Rune('B'))?.Indices.Span.SequenceEqual(new byte[] { 241, 1, 1, 241 }) == true
                && legacy.FindGlyph(new Rune('Ω'))?.Indices.Span.SequenceEqual(new byte[] { 0, 0, 240, 0 }) == true,
                "FNT crops PCX glyphs by explicit and implicit offsets, ignores row padding and reads hex map entries");
            Require(legacy.MeasureBitmap("A BΩ") == 11 && legacy.GlyphAdvance(new Rune(' ')) == 2,
                "FNT measure uses mapped glyph widths, spaces and authored spacing");
            var bank0 = legacy.DecodeGlyph(legacyA, 0);
            var bank1 = legacy.DecodeGlyph(legacyA, 1);
            Require(bank0.AsSpan(0, 4).SequenceEqual(new byte[] { 11, 22, 33, 255 }) && bank0[7] == 0
                && bank1.AsSpan(0, 4).SequenceEqual(new byte[] { 44, 55, 66, 255 })
                && legacy.DecodeGlyph(legacyA, 99).SequenceEqual(bank0),
                "FNT banks replace the palette tail, use transparent index zero and fall back to bank zero");

            WriteBytes("font/MapBeforeDef.fnt", LegacyFont(
                "[Map]\nA 0\nB\nC 1 1\nD\n[Def]\nSize=2,2\nColors=16\n"u8));
            var mapBeforeDef = ScreenpackFont.Load(theme, "MapBeforeDef.fnt");
            Require(mapBeforeDef.Size == (2, 2)
                && mapBeforeDef.FindGlyph(new Rune('A'))?.Width == 0
                && mapBeforeDef.FindGlyph(new Rune('B'))?.Width == 0
                && mapBeforeDef.FindGlyph(new Rune('C')) is { Width: 1 }
                && mapBeforeDef.FindGlyph(new Rune('D'))?.Width == 0
                && mapBeforeDef.GlyphAdvance(new Rune(' ')) == 2,
                "Legacy FNT maps use the width set at that point, not the metrics of a later DEF");

            WriteBytes("font/MapPrefixes.fnt", LegacyFont(
                "[Def]\nSize=2,2\nColors=16\n[Map] ; comment\né 1 1\n0x41suffix 2 1\n0x 0 1\n0x1F600 4 2\n[Map]\nQ 0 2\n"u8));
            var labels = ScreenpackFont.Load(theme, "MapPrefixes.fnt");
            Require(labels.FindGlyph(new Rune(0xc3))?.Indices.Span.SequenceEqual(new byte[] { 0, 240 }) == true
                && labels.FindGlyph(new Rune('é')) is null
                && labels.FindGlyph(new Rune('A'))?.Indices.Span.SequenceEqual(new byte[] { 241, 1 }) == true
                && labels.FindGlyph(new Rune(0))?.Width == 1
                && labels.FindGlyph(new Rune(0x1f600))?.Width == 2
                && labels.FindGlyph(new Rune('Q')) is null,
                "Legacy FNT scans the first map in byte order, reads literal bytes and accepts a partial hex prefix");

            using (var zip = ZipFile.Open(Path.Combine(root, "data/typography.zip"), ZipArchiveMode.Create))
            {
                Put(zip, "Pages/System.def", "[Files]\nfont0 = ../Faces/Type.def\n"u8);
                Put(zip, "faces/type.def", Encoding.UTF8.GetBytes(BitmapDef.Replace(@"tiles\design.sff", "../Pixels/Design.sff")));
                Put(zip, "pixels/design.sff", Archive());
            }
            var packed = ScreenpackFont.Load(Open("data/typography.zip/pages/system.def"), 0);
            Require(packed is { FilePath: "data/typography.zip/Pixels/Design.sff" }
                && packed.MeasureBitmap("A Ω") == 9, "ZIP-owned font DEF and payload resolve across member directories");

            // The original SearchFile checks direct lookup then font/ below each root, before the next root.
            string searchDef = BitmapDef.Replace(@"tiles\design.sff", "font/shared-sprite.sff");
            WriteBytes("font/shared-sprite.sff", Archive());
            Write("data/typography/font/nested.def", searchDef);
            Write("nested.def", searchDef);
            Write("font/nested.def", searchDef);
            Write("bare.def", searchDef);
            Write("font/bare.def", searchDef);
            Write("data/typography/font/font/written.def", searchDef);
            Write("font/written.def", searchDef);
            Write("data/font/data-only.def", searchDef);
            Require(ScreenpackFont.Load(theme, "nested.def").DefinitionPath == "data/typography/font/nested.def",
                "Font DEF must try motif-local font/ before moving to the game root");
            Require(ScreenpackFont.Load(theme, "bare.def").DefinitionPath == "bare.def",
                "Font DEF must try a direct root file before the root font/ fallback");
            Require(ScreenpackFont.Load(theme, "font/written.def").DefinitionPath == "font/written.def",
                "An authored font/ prefix must not be added twice");
            Require(ScreenpackFont.Load(theme, "data-only.def").DefinitionPath == "data/font/data-only.def",
                "The data/ root must also include its font/ fallback");

            // Select the real storyboard caption, then decode the chosen font as the renderer does.
            Write("data/stories/intro.def", """
                [Scene 0]
                end.time = 4
                layer0.text = BASE
                layer0.font = caption.fnt,0,0
                [fr.Scene 0]
                layer0.text = LOCALISE
                """);
            WriteBytes("caption.fnt", LegacyFont("[Def]\nSize=3,6\nColors=16\n[Map]\nA 0 1\n"u8));
            WriteBytes("data/stories/font/caption.fnt", LegacyFont("[Def]\nSize=5,8\nColors=16\n[Map]\nA 0 1\n"u8));
            WriteBytes("data/font/caption.fnt", LegacyFont("[Def]\nSize=7,9\nColors=16\n[Map]\nA 0 1\n"u8));
            CheckCaption(theme with { Language = "fr" }, "LOCALISE", "data/stories/font/caption.fnt", (5, 8));
            File.Delete(Path.Combine(root, "data/stories/font/caption.fnt"));
            CheckCaption(theme with { Language = "en" }, "BASE", "caption.fnt", (3, 6));
            File.Delete(Path.Combine(root, "caption.fnt"));
            CheckCaption(theme with { Language = "fr" }, "LOCALISE", "data/font/caption.fnt", (7, 9));

            const string slotStory = "data/stories/slot.def";
            WriteBytes("data/stories/font/base.fnt", LegacyFont("[Def]\nSize=3,6\nColors=16\n[Map]\nA 0 1\n"u8));
            CheckSlot("base.fnt,2,1", "caption.fnt,1,-1", "data/stories/font/base.fnt", 2, 1);
            CheckSlot("base.fnt,2,1", "", "data/stories/font/base.fnt", 2, 1);
            CheckSlot("base.fnt,2,1", "1,1,-1", "data/stories/font/base.fnt", 2, 1);
            CheckSlot("missing.fnt,2,1", "caption.fnt,1,-1", null, 2, 1);
            CheckSlot(null, "caption.fnt,1,-1", null, 0, 0);
            CheckSlot("0,2,1", "caption.fnt,1,-1", null, 0, 0);
            CheckSlot("0,2,1", "1,1,-1", "data/font/caption.fnt", 1, -1);

            void CheckSlot(string? baseFont, string localized, string? path, int bank, int alignment)
            {
                Write(slotStory, "[SceneDef]\nfont0=font/base.fnt\nfont1=caption.fnt\n"
                    + "[Scene 0]\nend.time=4\nlayer0.text=BASE\n"
                    + (baseFont is null ? "" : $"layer0.font={baseFont}\n")
                    + $"[fr.Scene 0]\nlayer0.text=LOCALISE\nlayer0.font={localized}\n");
                var caption = ScreenpackStoryboard.Load(theme with { Language = "fr" }, slotStory)!
                    .Scenes.Single().Layers.Single().Text!;
                Require(caption.Content == "LOCALISE" && caption.Style.Font.File == path
                    && caption.Style.Font.Bank == bank && caption.Style.Font.Alignment == alignment,
                    "Storyboard inline and numbered selectors retain the original active font packet and localized text");
            }

            static void CheckCaption(DesktopStartupPlan startup, string content, string path, (int, int) size)
            {
                var caption = ScreenpackStoryboard.Load(startup, "data/stories/intro.def")!
                    .Scenes.Single().Layers.Single().Text!;
                var font = caption.Style.Font;
                Require(caption.Content == content && font is { FileIsResolved: true } && font.File == path,
                    "Storyboard inline font stays resolved in its own search order without changing localized text");
                var decoded = ScreenpackFont.LoadResolved(startup, font.File!, font.Height);
                Require(decoded.DefinitionPath == path && decoded.Size == size && decoded.FindGlyph(new Rune('A')) is not null,
                    "Storyboard caption opens the chosen font archive and glyphs, not a lower-priority font");
            }

            using (var zip = ZipFile.Open(Path.Combine(root, "data/typography.zip"), ZipArchiveMode.Update))
                Put(zip, "Pages/font/member.def", Encoding.UTF8.GetBytes(BitmapDef.Replace(@"tiles\design.sff", "../../Pixels/Design.sff")));
            Write("font/member.def", searchDef);
            var member = ScreenpackFont.Load(Open("data/typography.zip/pages/system.def"), "member.def");
            Require(member.DefinitionPath == "data/typography.zip/pages/font/member.def"
                && member.MeasureBitmap("A Ω") == 9, "ZIP layout uses the motif member folder before loose global fallbacks");

            if (OperatingSystem.IsLinux())
            {
                // These entries stand in for different installed font files; no host
                // installation is changed and each candidate only reads local bytes.
                string? oldHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                string? oldDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
                try
                {
                    Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(root, "xdg-user"));
                    Environment.SetEnvironmentVariable("XDG_DATA_DIRS", Path.Combine(root, "xdg-system"));
                    WriteBytes("xdg-user/fonts/ZX99-Ikemen-Exact.TTF", [11]);
                    WriteBytes("xdg-user/fonts/zx99-ikemen-score-long.ttf", [12]);
                    WriteBytes("xdg-system/fonts/zx99-ikemen-score-a.otf", [13]);
                    WriteBytes("xdg-user/fonts/zx99-ikemen-local.ttf", [14]);
                    WriteBytes("font/zx99-ikemen-local.ttf", [15]);

                    CheckInstalled("exact-font", "not-a-directory/zx99-ikemen-exact.ttf", 11);
                    CheckInstalled("scored-font", "zx99-ikemen-score", 13);
                    CheckInstalled("local-font", "zx99-ikemen-local.ttf", 15);

                    Write("font/no-font.def", "[Def]\ntype=truetype\nfile=zx99-no-installed-typeface.ttf");
                    Write("font/not-ttf.def", "[Def]\ntype=bitmap\nfile=zx99-ikemen-exact.ttf");
                    foreach (string missing in new[] { "no-font.def", "not-ttf.def" })
                    {
                        try
                        {
                            ScreenpackFont.Load(theme, missing);
                            throw new Exception($"Unexpected system font resolution for {missing}");
                        }
                        catch (FileNotFoundException) { }
                    }

                    void CheckInstalled(string def, string reference, byte expected)
                    {
                        Write($"font/{def}.def", $"[Def]\ntype=truetype\nsize=0,21\nfile={reference}");
                        var chosen = ScreenpackFont.Load(theme, def + ".def");
                        Require(chosen.Size == (0, 21) && chosen.TrueTypeData.Span.SequenceEqual(new byte[] { expected }),
                            $"TrueType font resolver selected the wrong bytes for {reference}.");
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable("XDG_DATA_HOME", oldHome);
                    Environment.SetEnvironmentVariable("XDG_DATA_DIRS", oldDirs);
                }
                Console.WriteLine("PASS installed TrueType fallback chooses exact, nearest, and local payloads");
            }

            Write("font/blank-no-def.def", "[Info]\nname=Empty");
            Write("font/blank-metrics.def", "[Def]\nsize=10,13\nspacing=1,2\noffset=3,-4\ncolors=9\nfile=\"\"");
            Write("font/blank-ttf.def", "[Def]\ntype=truetype\nsize=7,17\nspacing=2,1");
            var noDef = ScreenpackFont.Load(theme, "blank-no-def.def");
            Require(!noDef.HasGlyphPayload && noDef.Colors == 0 && noDef.MeasureBitmap("A A") == 0,
                "Font definition without a Def section can be loaded without glyphs");
            var metadata = ScreenpackFont.Load(theme, "blank-metrics.def");
            Require(metadata is { HasGlyphPayload: false, Size: (10, 13), Spacing: (1, 2),
                Offset: (3, -4), Colors: 9 } && metadata.MeasureBitmap("A A") == 12
                && metadata.FindGlyph(new Rune('A')) is null,
                "A metadata-only bitmap retains authored spaces and spacing, not a fallback glyph");
            var blankTrueType = ScreenpackFont.Load(theme, "blank-ttf.def", height: 23);
            Require(blankTrueType is { HasGlyphPayload: false, Kind: ScreenpackFontKind.TrueType, Size: (7, 17) },
                "A metadata-only TrueType definition does not override height without a face");
            Console.WriteLine("PASS metadata-only font definitions retain authored data without inventing glyphs");

            Write("data/typography/broken-font.def", "[Def]\ntype = bitmap\nfile = absent.sff");
            try
            {
                ScreenpackFont.Load(theme, "broken-font.def");
                throw new Exception("Missing glyph archive was silently accepted");
            }
            catch (FileNotFoundException error)
            {
                Require(error.FileName == "absent.sff" &&
                    error.Message.Contains("broken-font.def:3", StringComparison.Ordinal), "Missing payload identifies the font field");
            }
            Console.WriteLine("PASS Screenpack font slots, FNT and SFF bitmap metrics and banks, ZIP lookup and TrueType hand-off");

            DesktopStartupPlan Open(string motif)
            {
                var modes = new DesktopGameModes<DesktopStartupPlan>();
                modes.Register("native-font", startup => startup);
                return modes.Open(root, ["-config", "settings.ini", "-r", motif], persist: false);
            }

            void Write(string path, string value) => WriteBytes(path, Encoding.UTF8.GetBytes(value));
            void WriteBytes(string path, byte[] value)
            {
                string file = Path.Combine(root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, value);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static byte[] LegacyFont() => LegacyFont( "[Def]\nSize=2,2\nSpacing=1,-1\nOffset=3,4\nColors=16\nType=Variable\n[Map]\nA 0 2\nB\n0x03A9 4 2\n"u8);

    private static byte[] LegacyFont(ReadOnlySpan<byte> map)
    {
        byte[] pcx = new byte[128];
        pcx[0] = 10;
        pcx[2] = 1;
        pcx[3] = 8;
        pcx[8] = 4;
        pcx[10] = 1;
        pcx[65] = 1;
        pcx[66] = 6;
        byte[] runs = [0xc1, 240, 0, 0xc1, 241, 1, 0, 0xc1, 244, 0, 0xc1, 240, 1, 0xc1, 241, 0xc1, 240, 0xc1, 245];
        byte[] rgb = new byte[768];
        new byte[] { 11, 22, 33 }.CopyTo(rgb, 240 * 3);
        new byte[] { 44, 55, 66 }.CopyTo(rgb, 224 * 3);
        int pcxLength = pcx.Length + runs.Length + 1 + rgb.Length;
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("ElecbyteFnt\0"u8);
        writer.Write((ushort)1);
        writer.Write((ushort)0);
        writer.Write(32);
        writer.Write(pcxLength);
        writer.Write(32 + pcxLength);
        writer.Write(map.Length);
        writer.Write(pcx);
        writer.Write(runs);
        writer.Write((byte)12);
        writer.Write(rgb);
        writer.Write(map);
        return file.ToArray();
    }

    private static void Put(ZipArchive zip, string name, ReadOnlySpan<byte> bytes)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(bytes);
    }

    private static byte[] Archive()
    {
        const int spriteTable = 512, spriteCount = 4, paletteTable = spriteTable + spriteCount * 28;
        const int local = paletteTable + 3 * 16, paletteBytes = (256 + 256 + 32) * 4;
        var data = new byte[local + paletteBytes + 11];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[13] = 1;
        data[15] = 2;
        Int32(data, 36, spriteTable);
        Int32(data, 40, spriteCount);
        Int32(data, 44, paletteTable);
        Int32(data, 48, 3);
        Int32(data, 52, local);
        Int32(data, 56, paletteBytes + 11);
        Sprite(0, 0, 'A', 2, 3, paletteBytes, 6, 0);
        Sprite(1, 0, 'Ω', 1, 2, paletteBytes + 6, 2, 0);
        Sprite(2, 1, 'A', 3, 1, paletteBytes + 8, 3, 0);
        Sprite(3, 0, 'B', 0, 0, 0, 0, 1);
        Palette(0, 256, 0, [10, 20, 30, 80, 40, 50, 60, 255]);
        Palette(1, 256, 256 * 4, [11, 21, 31, 81, 90, 80, 70, 255]);
        Palette(2, 32, 512 * 4, [210, 120, 130, 201, 255, 11, 99, 255]);
        new byte[] { 0, 1, 1, 0, 1, 1, 0, 1, 1, 1, 1 }.CopyTo(data, local + paletteBytes);
        return data;

        void Sprite(int index, int group, char glyph, ushort width, ushort height, int offset, int bytes, int palette)
        {
            int start = spriteTable + index * 28;
            UInt16(start, (ushort)group);
            UInt16(start + 2, glyph);
            UInt16(start + 4, width);
            UInt16(start + 6, height);
            UInt16(start + 8, unchecked((ushort)-2));
            UInt16(start + 10, 4);
            data[start + 15] = bytes == 0 ? (byte)0 : (byte)8;
            Int32(data, start + 16, offset);
            Int32(data, start + 20, bytes);
            UInt16(start + 24, (ushort)palette);
        }

        void Palette(int number, ushort colors, int offset, byte[] rgba)
        {
            int start = paletteTable + number * 16;
            UInt16(start + 2, (ushort)number);
            UInt16(start + 4, colors);
            Int32(data, start + 8, offset);
            Int32(data, start + 12, colors * 4);
            rgba.CopyTo(data, local + offset);
        }

        void UInt16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
    }

    private static void Int32(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);

    private static void Require(bool passed, string message)
    {
        if (!passed) throw new Exception(message);
    }
}
