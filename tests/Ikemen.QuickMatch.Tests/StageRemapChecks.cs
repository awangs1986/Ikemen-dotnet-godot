using System.Buffers.Binary;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Sprites;

internal static class StageRemapChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string stage = "stages/bg-remap.def";
        const string actor = "chars/hit-confirm/bg-remap.def";
        byte[] bytes = Archive();
        File.WriteAllBytes(Path.Combine(game, "stages/bg-remap.sff"), bytes);
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Stage remaps
            attachedchar = chars/hit-confirm/bg-remap.def
            [BGDef]
            spr = bg-remap.sff
            [BG Layer]
            type = normal
            id = 66
            spriteno = 0,0
            [BGCtrlDef Global]
            ctrlid = 999
            [BGCtrl First]
            type = RemapPal
            time = 1
            source = 1,1
            dest = 1,2
            [BGCtrl Second]
            type = RemapPal
            time = 2
            source = 1,2
            dest = 1,3
            [BGCtrl Invalid destination]
            type = RemapPal
            time = 3
            source = 1,1
            dest = 1,99
            [BGCtrl Invalid reset]
            type = RemapPal
            time = 4
            source = 1,1
            dest = -1,-1
            [BGCtrl Retarget]
            type = RemapPal
            time = 5
            source = 99,1
            dest = 1,2
            sctrlid = 70
            [BGCtrl Reset]
            type = RemapPal
            time = 6
            source = 1,2
            dest = -1,0
            """);
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-remap.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-remap.zss"), """
            [StateDef -4]
            if StageTime = 4 && (Player(1), Life) != 42 {
                ModifyBGCtrl { id: 70; source: 1; dest: -1; }
            }
            """);
        var backdrop = ScreenpackBackground.LoadStage(game, stage, "en");
        if (backdrop.Unsupported.Count != 0) throw new Exception("RemapPal must be supported on combat stages.");
        var archive = IndexedSpriteArchive.Decode(bytes, backdrop.SpriteReference);
        var sprite = archive.Find(0, 0) ?? throw new Exception("Missing indexed stage sprite.");
        var setup = (original with { Stage = stage }).Load(game);
        var match = new RollbackMatch(setup.StartRollback(783, 0, 0), 60);
        Check(match, 0, 0, 1);
        Check(match, 1, 1, 1);
        var saved = Check(match, 2, 1, 2);
        Check(match, 3, 1, 2);
        var fork = match.Fork();
        fork.Match.SetDebugLife(42, 1);
        Check(match, 4, 1, 2);
        Check(match, 5, 0, 2);
        Check(match, 6, 0, 1);
        Check(fork, 4, 1, 2);
        Check(fork, 5, 1, 2);
        Check(fork, 6, 1, 1);
        if (saved?.Indices is not [1, 2, 2])
            throw new Exception("Late remaps must leave previously published stage frames unchanged.");
        Console.WriteLine("PASS stage-global palette routing, non-chaining, invalid edits, masks, reset and rollback");

        SpritePaletteMap? Check(RollbackMatch simulation, int tick, int first, int second)
        {
            var frame = simulation.Advance(new(tick, InputBits.None, InputBits.None)).Combat ??
                throw new Exception("Missing stage frame.");
            var remap = frame.StagePaletteMap;
            var masked = archive.Rgba(sprite, 0, true, remap);
            var opaque = archive.Rgba(sprite, 0, false, remap);
            if ((tick == 0 ? remap is not null : remap?.Indices is not [var a, var b, 2] || a != first || b != second) ||
                archive.PaletteFor(sprite, 0, remap) != first ||
                masked[3] != 0 || masked[4] != 11 * (first + 1) || masked[7] != 128 ||
                opaque[3] != 255 || opaque[4] != masked[4] || opaque[7] != 255)
                throw new Exception($"Stage remap tick {tick}: expected indices {first},{second},2; saw red={masked[4]}.");
            return remap;
        }
    }

    // One raw 2x1 sprite uses indices 0 and 1. Each v2.1 palette has
    // different red at index 1 and non-opaque alpha to distinguish both masks.
    private static byte[] Archive()
    {
        const int sprite = 512, table = sprite + 28, bank = table + 3 * 16;
        byte[] bytes = new byte[bank + 26];
        "ElecbyteSpr\0"u8.CopyTo(bytes);
        bytes[13] = 1;
        bytes[15] = 2;
        Write(36, sprite); Write(40, 1); Write(44, table); Write(48, 3); Write(52, bank); Write(56, 26);
        bytes[sprite + 4] = 2; bytes[sprite + 6] = 1; bytes[sprite + 15] = 8;
        Write(sprite + 16, 24); Write(sprite + 20, 2);
        for (int i = 0; i < 3; i++)
        {
            int header = table + 16 * i;
            bytes[header] = 1; bytes[header + 2] = (byte)(i + 1); bytes[header + 4] = 2;
            Write(header + 8, i * 8); Write(header + 12, 8);
            bytes[bank + 8 * i + 4] = (byte)((i + 1) * 11);
            bytes[bank + 8 * i + 7] = 128;
        }
        bytes[bank + 25] = 1;
        return bytes;

        void Write(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    }
}
