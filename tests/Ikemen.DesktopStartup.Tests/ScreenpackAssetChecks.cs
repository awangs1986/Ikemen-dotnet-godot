using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using Ikemen.Core;
using Ikemen.Core.Audio;

internal static class ScreenpackAssetChecks
{
    internal static void Run(FixtureDirectory root)
    {
        const string theme = """
            [Info]
            name = Synthetic asset test
            [Files]
            spr = "paint\tile.sff" ; local content
            snd = sounds/ui.snd
            glyphs = missing.sff
            """;
        root.Write("data/paint-test/system.def", theme);
        Write("data/paint-test/paint/Tile.SFF", Sprite(31));
        Write("paint/tile.sff", Sprite(47));
        Write("data/paint/tile.sff", Sprite(63));
        Write("data/sounds/ui.snd", Sound());

        var loose = ReadStartup("data/paint-test/system.def");
        Require(Pixel(loose) == 31, "Motif-local SFF takes priority over root and data");
        root.Write("data/fallback-theme/system.def", theme);
        Require(Pixel(ReadStartup("data/fallback-theme/system.def")) == 47,
            "Absent motif-local asset falls back to the root before data");
        var sound = loose.LoadSounds()?.Get(13, 2);
        Require(sound is { SampleRate: 8000, Samples: 128 }, "Configured SND uses data fallback and normal PCM decoder");
        Require(loose.LoadSprites("IntroBgDef") is null, "Empty optional sprite reference");
        Require(loose.Resolve("missing.bin") is null, "Missing raw asset must remain unresolved");

        try
        {
            loose.LoadSprites(key: "glyphs");
            throw new Exception("Missing configured asset was silently accepted");
        }
        catch (FileNotFoundException error)
        {
            Require(error.FileName == "missing.sff" && error.Message.Contains("paint-test/system.def", StringComparison.Ordinal),
                "Missing asset diagnosis identifies both the motif and the original reference");
        }

        using (var zip = ZipFile.Open(Path.Combine(root.Path, "data/AssetPack.ZIP"), ZipArchiveMode.Create))
        {
            Add(zip, "Screens/System.def", Encoding.UTF8.GetBytes(theme.Replace("paint\\tile.sff", "../ART/TILE.SFF")));
            Add(zip, "Art/Tile.sff", Sprite(79));
            Add(zip, "Screens/Sounds/UI.snd", Sound());
            Add(zip, "data.tip", "inside archive"u8);
        }
        root.Write("data.tip", "outside archive");
        var packed = ReadStartup("data/assetpack.zip/screens/system.def");
        Require(Pixel(packed) == 79, "Motif-relative sprite reference crosses an internal ZIP directory");
        Require(packed.Resolve("sounds\\ui.snd") == "data/assetpack.zip/screens/sounds/ui.snd"
            && packed.LoadSounds()?.Get(13, 2) is { Samples: 128 }, "Case-folded ZIP member and Windows-style separators");
        Require(packed.Read("../../data.tip").AsSpan().SequenceEqual("inside archive"u8),
            "Relative resource lookup stays within the ZIP root before external fallback");
        Require(loose.Read("data/assetpack.zip/art/tile.sff").AsSpan().SequenceEqual(Sprite(79)),
            "Explicit archive members resolve from the content root first");
        Console.WriteLine("PASS screenpack-relative SFF, SND and raw asset resolution for loose and ZIP themes");
        CheckDialogueCoordinates(root);
        CheckDeclaredFontPreload(root);
        CheckStartupFightDefinition(root);
        CheckOptionalMotifSoundPreload(root);

        ScreenpackAssets ReadStartup(string definition) =>
            new(DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-r", definition], persist: false));

        void Write(string relative, byte[] payload)
        {
            string path = Path.Combine(root.Path, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, payload);
        }
    }

    private static void CheckOptionalMotifSoundPreload(FixtureDirectory root)
    {
        const string theme = "data/menu-snd-preload/system.def";
        root.Write(theme, "[Files]\nsnd = base.snd\n[fr.Files]\nsnd = authored.snd");
        var argument = new[] { "-config", "font-preload.ini", "-r", theme };
        var startup = DesktopStartup.Load(root.Path, argument, persist: false);
        string path = Path.Combine(root.Path, "data/menu-snd-preload/authored.snd");
        File.WriteAllBytes(path, Sound());
        var warnings = new List<string>();
        var loaded = ScreenpackMenuSounds.PrepareBank(startup, warnings.Add);
        Require(loaded?.Get(13, 2) is { SampleRate: 8000, Samples: 128 } && warnings.Count == 0,
            "Menu startup prepares the authored localized bank and retains its first cue");
        File.Delete(path);
        Require(ReferenceEquals(loaded, ScreenpackMenuSounds.PrepareBank(startup, warnings.Add)),
            "The first played menu cue uses the same bank without rereading it");
        var missing = DesktopStartup.Load(root.Path, argument, persist: false);
        Require(ScreenpackMenuSounds.PrepareBank(missing, warnings.Add) is null &&
            warnings is [var missingWarning] && missingWarning.Contains("authored.snd", StringComparison.Ordinal),
            "Missing optional bank warns but leaves the menu usable");
        File.WriteAllText(path, "corrupt bank");
        var bad = DesktopStartup.Load(root.Path, argument, persist: false);
        Require(ScreenpackMenuSounds.PrepareBank(bad, warnings.Add) is null && warnings.Count == 2 &&
            warnings[1].Contains("invalid SND header", StringComparison.Ordinal), "Invalid bank warns at startup");
        Require(ScreenpackMenuSounds.PrepareBank(bad, warnings.Add) is null && warnings.Count == 2,
            "First navigation does not retry a known-bad bank");
        Console.WriteLine("PASS motif SND preloads once with localized cue, optional missing and invalid silent fallback");
    }

    private static void CheckStartupFightDefinition(FixtureDirectory root)
    {
        const string theme = "data/startup-fight/system.def";
        root.Write(theme, "[Files]\nfight = base-boot.def\n[fr.Files]\nfight = localized-boot.def");
        root.Write("data/startup-fight/localized-boot.def", "[Info]\nname = motif-local");
        root.Write("localized-boot.def", "[Info]\nname = root");
        root.Write("data/localized-boot.def", "[Info]\nname = data");
        root.Write("data/startup-fight/explicit.def", "[Info]\nname = override");
        var args = new[] { "-config", "font-preload.ini", "-r", theme };
        var startup = DesktopStartup.Load(root.Path, args, persist: false);
        var assets = new ScreenpackAssets(startup);
        Require(assets.ReadStartupFightDefinition() == "data/startup-fight/localized-boot.def",
            "Localized fight definition loads beside the motif before roster");
        foreach (var (removed, expected) in new[]
        {
            ("data/startup-fight/localized-boot.def", "localized-boot.def"),
            ("localized-boot.def", "data/localized-boot.def"),
        })
        {
            File.Delete(Path.Combine(root.Path, removed));
            Require(assets.ReadStartupFightDefinition() == expected, "Launch fight lookup preserves fallback priority");
        }
        var forced = DesktopStartup.Load(root.Path, [.. args, "-fight", "explicit.def"], persist: false);
        Require(new ScreenpackAssets(forced).ReadStartupFightDefinition() == "data/startup-fight/explicit.def",
            "Menu launch -fight override still resolves beside the selected motif");
        File.Delete(Path.Combine(root.Path, "data/localized-boot.def"));
        try
        {
            assets.ReadStartupFightDefinition();
            throw new Exception("Missing selected fight DEF was accepted at startup");
        }
        catch (FileNotFoundException error)
        {
            Require(error.FileName == "localized-boot.def", "Missing fight error names the authored definition");
        }
        Console.WriteLine("PASS required fight definition opens at startup with localized priority, fallback and explicit override");
        root.Write("data/startup-fight/localized-boot.def", "[Files]\ncommon.snd = absent-bank.snd\nsff = optional-art.sff");
        try
        {
            assets.ReadStartupFightDefinition();
            throw new Exception("Missing declared common bank was accepted");
        }
        catch (FileNotFoundException error)
        {
            Require(error.FileName == "absent-bank.snd" && error.Message.Contains("localized-boot.def:2", StringComparison.Ordinal),
                "Required common bank error names the original fight definition and source line");
        }
        string bank = Path.Combine(root.Path, "data/startup-fight/absent-bank.snd");
        File.WriteAllText(bank, "not an SND bank");
        try
        {
            assets.ReadStartupFightDefinition();
            throw new Exception("Invalid declared common bank was accepted");
        }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("invalid SND header", StringComparison.Ordinal),
                "Declared common bank is decoded before title");
        }
        File.WriteAllBytes(bank, Sound());
        Require(assets.ReadStartupFightDefinition() == "data/startup-fight/localized-boot.def",
            "Valid required bank starts even without the optional HUD sprite archive");
        Console.WriteLine("PASS missing and invalid declared fight common SND fail early, optional HUD art does not block");

        byte[] first = Sound(), mixed = new byte[first.Length + 16 + 160];
        first.CopyTo(mixed, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(mixed.AsSpan(16), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(mixed.AsSpan(24), (uint)first.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(mixed.AsSpan(first.Length + 4), 160);
        BinaryPrimitives.WriteInt32LittleEndian(mixed.AsSpan(first.Length + 8), 13);
        BinaryPrimitives.WriteInt32LittleEndian(mixed.AsSpan(first.Length + 12), 3);
        File.WriteAllBytes(bank, mixed);
        var decoded = SoundBank.Load(bank);
        Require(decoded.Get(13, 2) is not null && decoded.Get(13, 3) is null && decoded.Warnings.Count == 1,
            "A bad embedded WAVE is distinct from an invalid SND container");
        Require(assets.ReadStartupFightDefinition() == "data/startup-fight/localized-boot.def",
            "An optional bad cue does not make the loadable common bank fatal");
        Console.WriteLine("PASS fight common bank retains a valid cue when another embedded WAVE is invalid");

        const string chosen = "data/startup-fight/localized-boot.def";
        const string pack = "data/startup-fight/boot.fx.def";
        root.Write(chosen, "[Files]\nfx1 =");
        Require(assets.ReadStartupFightDefinition() == chosen, "An empty numbered FightFX slot is optional");
        root.Write(chosen, "[Files]\nfx1 = boot.fx.def");
        ExpectMissing("boot.fx.def");
        root.Write(pack, "[Info]\nprefix = f");
        try
        {
            assets.ReadStartupFightDefinition();
            throw new Exception("A reserved FightFX prefix was accepted at startup");
        }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("FightFX prefix", StringComparison.Ordinal), "A reserved prefix gets its own startup error");
        }
        root.Write(pack, "[Info]\nprefix = LiFe");
        try
        {
            assets.ReadStartupFightDefinition();
            throw new Exception("A trigger name was accepted as a FightFX prefix");
        }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("conflicts with an existing trigger", StringComparison.Ordinal),
                "Original case-insensitive FightFX trigger collisions get their own error");
        }
        root.Write(pack, "[Info]\nprefix = audita\n[Files]\nsff = preview.sff\nair = preview.air");
        Require(assets.ReadStartupFightDefinition() == chosen, "Missing optional numbered-pack art follows Go's nonfatal path");
        root.Write(pack, "[Info]\nprefix = audita\n[Files]\nsff = preview.sff\nsnd = preview.snd");
        ExpectMissing("preview.snd");
        File.WriteAllBytes(Path.Combine(root.Path, "data/startup-fight/preview.sff"), Sprite(27));
        File.WriteAllBytes(Path.Combine(root.Path, "data/startup-fight/preview.snd"), Sound());
        Require(assets.ReadStartupFightDefinition() == chosen, "A valid numbered FightFX pack loads at startup");
        Console.WriteLine("PASS numbered FightFX checks the definition, prefix and required sound while tolerating optional art");

        root.Write(chosen, "[Files]\nfont1 = local-font.def\nfont1.height = 19");
        root.Write("data/startup-fight/local-font.def", "[Def]\ntype = truetype\nfile = glyph.ttf");
        root.Write("data/startup-fight/glyph.ttf", "startup font");
        assets.ReadStartupFightDefinition();
        var fontPath = Path.Combine(root.Path, "data/startup-fight/local-font.def");
        var font = ScreenpackFont.LoadResolved(startup, fontPath, 19);
        Require(font.Size.Y == 19 &&
            ReferenceEquals(font, ScreenpackFont.LoadResolved(startup.SnapshotForMatchLoad(), fontPath, 19)),
            "Fight font boot decode is reused at its actual height");
        Require(!ReferenceEquals(font, ScreenpackFont.LoadResolved(startup, fontPath, 21)),
            "A different height must not reuse the boot font");
        root.Write("data/startup-fight/glyph.ttf", "changed glyphs");
        var editedFont = ScreenpackFont.LoadResolved(startup, fontPath, 19);
        Require(!ReferenceEquals(font, editedFont) && editedFont.TrueTypeData.Span.SequenceEqual("changed glyphs"u8),
            "Changed font payload invalidates the boot decode even if the font DEF is unchanged");
        Console.WriteLine("PASS fight font preload reuses decoded content by both payload and authored height");

        void ExpectMissing(string expected)
        {
            try
            {
                assets.ReadStartupFightDefinition();
                throw new Exception("A missing declared FightFX file was accepted: " + expected);
            }
            catch (FileNotFoundException error)
            {
                Require(error.FileName == expected, $"Startup identifies missing FightFX file {expected}");
            }
        }

    }

    private static void CheckDeclaredFontPreload(FixtureDirectory root)
    {
        const string theme = "data/font-preload/system.def";
        root.Write("font-preload.ini", "[Config]\nLanguage = fr\nSystem = probe37/read.lua");
        root.Write(theme, """
            [Files]
            font1 = western.def
            font2 = missing.def
            font3 =
            [fr.Files]
            font1 = french.def
            font1.height = 17
            font8 = western.def
            """);
        root.Write("data/font-preload/french.def", "[Def]\ntype = truetype\nfile = french.ttf");
        root.Write("data/font-preload/western.def", "[Def]\ntype = truetype\nfile = western.ttf");
        root.Write("data/font-preload/french.ttf", "french-payload");
        root.Write("data/font-preload/western.ttf", "western-payload");
        var startup = DesktopStartup.Load(root.Path, ["-config", "font-preload.ini", "-r", theme], persist: false);
        var messages = new List<string>();
        ScreenpackFont.PreloadDeclared(startup, messages.Add);
        ScreenpackFont.PreloadDeclared(startup, messages.Add);
        var f = ScreenpackFont.Load(startup, 1);
        Require(f?.DefinitionPath == "data/font-preload/french.def" && f.Size.Y == 17 &&
            f.TrueTypeData.Span.SequenceEqual("french-payload"u8), "Preload follows localized font paths and heights");
        Require(ScreenpackFont.Load(startup, 8)?.DefinitionPath == "data/font-preload/western.def",
            "A missing earlier slot must not prevent later declared slots from loading");
        Require(ScreenpackFont.Load(startup, 3) is null &&
            messages is [var missing] && missing.Contains("missing.def", StringComparison.Ordinal),
            "Only the missing nonblank declaration warns, once per startup plan");
        string payload = Path.Combine(root.Path, "data/font-preload/french.ttf");
        File.Move(payload, payload + ".later");
        Require(ReferenceEquals(f, ScreenpackFont.Load(startup, 1)), "Rendering reuses the prepared slot instead of reopening it");
        var fresh = DesktopStartup.Load(root.Path, ["-config", "font-preload.ini", "-r", theme], persist: false);
        try
        {
            ScreenpackFont.Load(fresh, 1);
            throw new Exception("A different startup plan leaked a prepared font");
        }
        catch (FileNotFoundException error)
        {
            Require(error.FileName == "french.ttf", "The fresh plan independently resolves missing font payloads");
        }
        Console.WriteLine("PASS declared motif font preload caches decoded data per plan, respects language and isolates missing assets");
    }

    private static void CheckDialogueCoordinates(FixtureDirectory root)
    {
        const string definition = "data/dialogue-coordinates/system.def";
        root.Write(definition, """
            [Info]
            localcoord = 1280,720
            [Dialogue Info]
            enabled = 1
            p1.bg.anim = 700
            p1.face.offset = 2,1
            p1.face.active.localcoord = 640,480
            p1.name.offset = 270,85
            p1.text.offset = 270,147
            p1.text.window = 270,96,1200,288
            p2.bg.anim = 701
            p2.face.offset = 1280,337
            p2.text.offset = 30,483
            p2.text.localcoord = 800,450
            """);
        var startup = DesktopStartup.Load(root.Path, ["-config", "probe37/config.ini", "-r", definition], persist: false);
        var dialogue = ScreenpackDialogueStyle.Load(startup) ?? throw new Exception("Missing authored dialogue");
        var motifSize = new Vector2(1280, 720);
        Require(dialogue.LocalSize == motifSize && dialogue.Player1.Background.LocalSize == motifSize
            && dialogue.Player2.Background.LocalSize == motifSize && dialogue.Player1.Face.LocalSize == motifSize
            && dialogue.Player2.Face.LocalSize == motifSize && dialogue.Player1.Name.LocalSize == motifSize
            && dialogue.Player1.Text.LocalSize == motifSize
            && dialogue.Player1.Text.Window == new ScreenpackMenuWindow(270, 96, 1200, 288),
            "Authored dialogue graphics, text and clipping must follow the motif coordinates");
        Require(dialogue.Player1.ActiveFace.LocalSize == new Vector2(640, 480)
            && dialogue.Player2.Text.LocalSize == new Vector2(800, 450),
            "An element's explicit coordinate space overrides the motif");
        Require(dialogue.Player2.Name.LocalSize == new Vector2(320, 240)
            && dialogue.Player2.ActiveFace.LocalSize == new Vector2(320, 240),
            "Untouched dialogue elements keep their original default coordinate space");
        Console.WriteLine("PASS authored dialogue inherits motif coordinates while explicit and untouched defaults retain their own");
    }

    private static void Require(bool pass, string message)
    {
        if (!pass) throw new Exception(message);
    }

    private static byte Pixel(ScreenpackAssets assets)
    {
        var archive = assets.LoadSprites() ?? throw new Exception("Missing synthetic SFF");
        var sprite = archive.Find(10, 3) ?? throw new Exception("Missing synthetic sprite 10,3");
        return archive.Rgba(sprite, 1)[0];
    }

    private static void Add(ZipArchive zip, string name, ReadOnlySpan<byte> bytes)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(bytes);
    }

    private static byte[] Sprite(byte red)
    {
        const int spriteTable = 512, paletteTable = spriteTable + 28, localData = paletteTable + 16;
        var data = new byte[localData + 9];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[13] = 1;
        data[15] = 2;
        Int32(data, 36, spriteTable);
        Int32(data, 40, 1);
        Int32(data, 44, paletteTable);
        Int32(data, 48, 1);
        Int32(data, 52, localData);
        Int32(data, 56, 9);
        data[spriteTable] = 10;
        data[spriteTable + 2] = 3;
        data[spriteTable + 4] = 1;
        data[spriteTable + 6] = 1;
        data[spriteTable + 15] = 8;
        Int32(data, spriteTable + 16, 8);
        Int32(data, spriteTable + 20, 1);
        data[paletteTable] = data[paletteTable + 2] = 1;
        data[paletteTable + 4] = 2;
        Int32(data, paletteTable + 12, 8);
        data[localData + 4] = red;
        data[localData + 7] = 255;
        data[localData + 8] = 1;
        return data;
    }

    private static byte[] Sound()
    {
        const int waveStart = 40, samples = 128, waveSize = 44 + samples;
        var data = new byte[waveStart + waveSize];
        "ElecbyteSnd\0"u8.CopyTo(data);
        Int32(data, 16, 1);
        Int32(data, 20, 24);
        Int32(data, 28, waveSize);
        Int32(data, 32, 13);
        Int32(data, 36, 2);
        var wave = data.AsSpan(waveStart);
        "RIFF"u8.CopyTo(wave);
        Int32(wave, 4, waveSize - 8);
        "WAVEfmt "u8.CopyTo(wave[8..]);
        Int32(wave, 16, 16);
        wave[20] = wave[22] = wave[32] = 1;
        Int32(wave, 24, 8000);
        Int32(wave, 28, 8000);
        wave[34] = 8;
        "data"u8.CopyTo(wave[36..]);
        Int32(wave, 40, samples);
        wave[44..].Fill(128);
        return data;
    }

    private static void Int32(Span<byte> data, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(data[offset..], value);
}
