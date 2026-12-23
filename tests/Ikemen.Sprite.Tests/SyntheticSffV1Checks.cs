using System.Buffers.Binary;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

internal static class SyntheticSffV1Checks
{
    internal static void Run()
    {
        const int header = 512, pcx = header + 32, pixels = pcx + 128;
        byte[] data = new byte[pixels + 3 + 768 + 2];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[15] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), header);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(header + 4), data.Length - pcx);
        data[pcx] = 10;
        data[pcx + 1] = 5;
        data[pcx + 3] = 8;
        data[pcx + 8] = 1;
        data[pcx + 65] = 1;
        data[pcx + 66] = 2;
        data[pixels] = 1;
        data[pixels + 1] = 2;
        data[pixels + 2] = 12;
        data[pixels + 6] = 117;
        data[^2] = 170;
        data[^1] = 187;
        var regular = IndexedSpriteArchive.Decode(data, "regular-pcx.sff");
        var sprite = regular.Find(0, 0)!;
        if (!sprite.Indices.Span.SequenceEqual(new byte[] { 1, 2 }) ||
            !regular.Rgba(sprite, 0).AsSpan(0, 4).SequenceEqual(new byte[] { 117, 0, 0, 255 }))
            throw new Exception("Regular V1 PCX reads the palette after its marker, not padding at the end.");

        // A complete palette with no bytes for this RLE strip is not a
        // truncated header. The reference retains an empty named sprite.
        var noImage = data[..pixels].Concat(data.Skip(pixels + 2)).ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(noImage.AsSpan(header + 4), noImage.Length - pcx);
        noImage[pcx + 2] = 1;
        var empty = IndexedSpriteArchive.Decode(noImage, "empty-rle-pcx.sff").Find(0, 0)!;
        if ((empty.Width, empty.Height) != (2, 1) || !empty.Indices.IsEmpty)
            throw new Exception("Empty V1 RLE data must keep the named sprite without a texture.");

        var temp = Directory.CreateTempSubdirectory("character-pcx-");
        try
        {
            string root = temp.FullName;
            File.WriteAllBytes(Path.Combine(root, "walker.sff"), data);
            File.WriteAllText(Path.Combine(root, "walker.def"), "[Info]\nname=Walker\n[Files]\nsprite=walker.sff\n");
            File.WriteAllText(Path.Combine(root, "preview.ini"), "[Common]\nAir=\nCmd=\nConst=\nStates=\nFX=\n");
            var package = new CharacterPackageImporter(root, "walker.def", "preview.ini").Reload();
            var character = IndexedSpriteArchive.Load(root, package).Find(0, 0)!;
            if ((character.Width, character.Height) != (2, 1) || !character.Indices.IsEmpty)
                throw new Exception("A first character V1 PCX retains the legacy uncompressed length rule.");
        }
        finally { temp.Delete(recursive: true); }

        Console.WriteLine("PASS regular V1 marker and legacy character PCX layout are distinct.");
    }
}
