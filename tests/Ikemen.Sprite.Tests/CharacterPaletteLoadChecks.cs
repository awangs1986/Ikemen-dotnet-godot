using System.Buffers.Binary;
using System.IO.Compression;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

internal static class CharacterPaletteLoadChecks
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("ikemen-character-act-");
        try
        {
            Verify(temp.FullName);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
        Console.WriteLine("PASS localized ACT selection and SFF v1/v2 battle import, replay identity, fallback and raw archive isolation");
    }

    private static void Verify(string root)
    {
        const string definition = "chars/controlled/character.def", legacy = "chars/old/character.def";
        Write("boot.ini", """
            [Config]
            System = controlled
            Language = fr-CA
            PaletteMax = 4
            [Common]
            air =
            cmd =
            const =
            states =
            """);
        Write("system.def", "[Info]\nname = Input test");
        Write("stage.def", "[StageInfo]\nlocalcoord = 320,240");
        Write("fight.def", "[Round]\nstart.waittime = 1");
        Write(definition, """
            [Info]
            name = Controlled
            [Files]
            sprite = controlled.sff
            pal1 = wrong-language.act
            [fr.Files]
            sprite = controlled.sff
            pal2 = data/palettes.zip/blue.act
            pal3 = absent.act
            pal4 = colors/new.act
            pal5 = excluded.act
            pal02 = alternate-spelling.act
            """);
        Write(legacy, "[Files]\nsprite = old.sff\npal2 = old.act\n");
        File.WriteAllBytes(Path.Combine(root, "chars/controlled/controlled.sff"), ActPaletteChecks.Archive());
        File.WriteAllBytes(Path.Combine(root, "chars/old/old.sff"), LegacyArchive());
        File.WriteAllBytes(Path.Combine(root, "chars/old/old.act"), Act(25));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        using (var zip = ZipFile.Open(Path.Combine(root, "data/palettes.zip"), ZipArchiveMode.Create))
        {
            using var entry = zip.CreateEntry("Blue.ACT").Open();
            entry.Write(Act(32));
        }
        Directory.CreateDirectory(Path.Combine(root, "chars/controlled/colors"));
        string loose = Path.Combine(root, "chars/controlled/colors/new.act");
        File.WriteAllBytes(loose, Act(44));

        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("controlled", plan => plan);
        var startup = modes.Open(root, ["-config", "boot.ini", "-r", "system.def"], persist: false);
        var portrait = SelectPortraits.Load(startup, definition);
        Require(portrait.AvailablePalettes.SequenceEqual([1, 2, 3, 4]), "Selection retains the declared missing slot");
        Write("direct.ini", "[Config]\nSystem = controlled\nPaletteMax = 15\n");
        var directStartup = modes.Open(root, ["-config", "direct.ini", "-r", "system.def"], persist: false);
        string slots = string.Join("\n", Enumerable.Range(1, 15).Select(i => $"pal{i} = placeholder.act"));
        const string directDef = "chars/controlled/direct.def", extendedDef = "chars/controlled/extended.def";
        Write(directDef, "[Info]\npal.defaults = 1,2,3,4\n[Files]\n" + slots);
        Write(extendedDef, "[Info]\npal.defaults = 1,2,3,10\n[Files]\n" + slots);
        var direct = SelectPortraits.LoadDeclaredPalettes(directStartup, directDef);
        var extended = SelectPortraits.LoadDeclaredPalettes(directStartup, extendedDef);
        Require(direct.ResolveDirectTeamPalette(4, new HashSet<int> { 4, 5, 6 }) == 1,
            "Duplicate direct palettes wrap in the original primary bank before trying later slots");
        Require(direct.ResolveDirectTeamPalette(7, new HashSet<int> { 7 }) == 8,
            "An explicit second-bank request cycles through the second bank");
        Require(extended.ResolveDirectTeamPalette(4, new HashSet<int> { 4, 5, 6 }) == 10,
            "Authored extended defaults extend the direct selection cycle");
        var raw = portrait.Sprites ?? throw new Exception("Expected raw selection sprites");
        var preview = portrait.GetPreviewArchive(applyPalette: true) ?? throw new Exception("Expected palette-aware selection sprites");
        Require(ReferenceEquals(raw, portrait.GetPreviewArchive(applyPalette: false)) && !ReferenceEquals(raw, preview),
            "Preview preparation cannot mutate the raw archive");

        Color(raw, 4, 0, 0, 56);
        Color(preview, 4, 0, 2, 32);
        Color(preview, 4, 1, 2, 66);
        Color(preview, 4, 0, 3, 56);
        Color(preview, 4, 0, 4, 44);

        var package = new CharacterPackageImporter(root, definition, "boot.ini").Reload();
        var palettes = package.Dependencies.Where(dependency => dependency.Kind == CharacterResourceKind.Palette).ToArray();
        Require(palettes.Select(dependency => dependency.Key).SequenceEqual(["pal2", "pal4"]) &&
            palettes[0].Path == "data/palettes.zip/blue.act", "Localized palette files are recorded as content dependencies");
        Require(package.Warnings.Select(warning => warning.Key).SequenceEqual(["pal3"]),
            "Missing ACT reports a warning and slots outside the configured palette limit are skipped");
        var combat = IndexedSpriteArchive.LoadCharacter(root, package);
        Require(combat.SelectablePalettes.SequenceEqual([1, 2, 4]), "Only available palettes are valid in battle");
        Color(combat, 4, 0, 2, 32);
        Color(combat, 4, 1, 2, 66);
        Color(combat, 4, 2, 2, 32);
        Color(combat, 4, 0, 3, 56);
        Color(combat, 4, 0, 4, 44);
        Color(IndexedSpriteArchive.Load(root, package), 4, 0, 2, 76);

        var match = MatchDefinition.Load(root, definition, definition, "stage.def", "fight.def", "boot.ini");
        string replayPath = Path.Combine(root, "authored-act-replay.json");
        DiagnosticReplay.Write(replayPath, match, 1, [new(0, InputBits.None, InputBits.None)]);
        var replay = DiagnosticReplay.Read(replayPath).LoadDefinition(root);
        Require(replay.AssetHashes["data/palettes.zip/blue.act"] == palettes[0].Sha256,
            "The match replay can reload an ACT archive member and verify its content hash");

        var v1 = IndexedSpriteArchive.LoadCharacter(root, new CharacterPackageImporter(root, legacy, "boot.ini").Reload());
        Require(v1.SelectablePalettes.SequenceEqual([2]), "Legacy external slot does not fabricate a valid slot 1");
        Color(v1, 0, 0, 1, 25);
        Color(v1, 0, 1, 2, 91);
        var legacyMatch = MatchDefinition.Load(root, legacy, legacy, "stage.def", "fight.def", "boot.ini");
        var v1Remap = OpeningRemap(legacyMatch);
        var v2Remap = OpeningRemap(match);
        Color(v1, 0, 0, 2, 25, v1Remap);
        Color(v1, 0, 1, 2, 91, v1Remap);
        Color(combat, 4, 0, 2, 56, v2Remap);
        File.WriteAllBytes(loose, Act(71));
        try
        {
            IndexedSpriteArchive.LoadCharacter(root, package);
            throw new Exception("Unexpectedly accepted an ACT changed after import");
        }
        catch (InvalidDataException error) when (error.Message.Contains("colors/new.act changed after", StringComparison.Ordinal))
        {
        }

        // A mirror match defaults P2 to palette 2.
        static SpritePaletteMap OpeningRemap(MatchDefinition definition) =>
            definition.StartLive(1).StepIntro().Player2.PaletteRemap ?? throw new Exception("Missing opening battle palette");

        void Write(string path, string content)
        {
            string file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    private static byte[] Act(byte red)
    {
        var data = new byte[768];
        data[762] = red;
        return data;
    }

    private static byte[] LegacyArchive()
    {
        const int table = 512, spriteHeader = 32, pcxHeader = 128, length = pcxHeader + 2 + 768;
        var bytes = new byte[table + 2 * (spriteHeader + length)];
        "ElecbyteSpr\0"u8.CopyTo(bytes);
        bytes[15] = 1;
        WriteInt(20, 2);
        WriteInt(24, table);
        for (int i = 0; i < 2; i++)
        {
            int header = table + i * (spriteHeader + length);
            WriteInt(header, i == 0 ? header + spriteHeader + length : 0);
            WriteInt(header + 4, length);
            bytes[header + 14] = (byte)i;
            int pcx = header + spriteHeader;
            bytes[pcx + 2] = 1;
            bytes[pcx + 3] = 8;
            bytes[pcx + 66] = 1;
            bytes[pcx + pcxHeader] = 1;
            bytes[pcx + pcxHeader + 1] = 12;
            bytes[pcx + pcxHeader + 5] = (byte)(i == 0 ? 54 : 91);
        }
        return bytes;

        void WriteInt(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    }

    private static void Color(IndexedSpriteArchive archive, int group, int number, int slot, byte red, SpritePaletteMap? remap = null)
    {
        var sprite = archive.Find(group, number) ?? throw new Exception($"Missing controlled sprite {group},{number}");
        byte[] rgba = archive.Rgba(sprite, slot, remap);
        int pixel = sprite.Indices.Span.IndexOf((byte)1);
        Require(pixel >= 0 && rgba[pixel * 4] == red,
            $"Unexpected red channel in sprite {group},{number} for palette {slot}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
