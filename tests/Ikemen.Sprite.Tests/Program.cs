using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

if (args is ["--rle"])
{
    SyntheticSffV2Checks.RunRle();
    return;
}
if (args is ["--png"])
{
    SyntheticSffV2Checks.RunPng();
    SyntheticSffV1Checks.Run();
    return;
}
if (args is ["--truecolor"])
{
    TrueColorSpriteChecks.Run();
    return;
}
if (args is ["--act"])
{
    ActPaletteChecks.Run();
    CharacterPaletteLoadChecks.Run();
    return;
}
SyntheticSffV1Checks.Run();
SyntheticSffV2Checks.RunRle();
SyntheticSffV2Checks.RunPng();
TrueColorSpriteChecks.Run();
ActPaletteChecks.Run();
CharacterPaletteLoadChecks.Run();

var walker = new CharacterPackageImporter(args[0], "chars/reference-walker/reference-walker.def", "reference/config.ini").Reload();
var original = IndexedSpriteArchive.Load(args[0], walker);
var marker = original.Find(0, 0)!;
Check((marker.Width, marker.Height, marker.AxisX, marker.AxisY) == (4, 6, 2, 6), "SFF v1 PCX shape and axis");
Check(marker.Indices.Span.SequenceEqual(new byte[] {0,1,1,0,0,1,1,0,0,1,1,0,0,1,1,1,0,1,1,0,0,1,0,1}), "SFF v1 marker indices");
Check(original.Rgba(marker, 1).AsSpan(0, 8).SequenceEqual(new byte[] {0,0,0,0,52,184,209,255}), "SFF v1 palette");
Console.WriteLine("PASS original walker PCX pixels, axis and character palette");

var study = new CharacterPackageImporter(args[1], "chars/prism/prism.def", "preview.ini").Reload();
var archive = IndexedSpriteArchive.Load(args[1], study);
var first = archive.Find(0, 0)!;
var linked = archive.Find(0, 1)!;
Check((first.AxisX, first.AxisY, linked.AxisX, linked.AxisY) == (1, 3, 3, 1), "per-entry axes");
Check(first.Indices.Equals(linked.Indices) && linked.Height == 3 && linked.Width == 4, "link shares pixels, keeps its axis");
Check(archive.SelectablePalettes.SequenceEqual(new[]{1,2}), "embedded palette keys");
Check(archive.Rgba(linked, 2).AsSpan(0, 12).SequenceEqual(new byte[] {0,0,0,0,230,92,55,255,250,215,39,255}),
    "slot two recolors only the blue foreground ink");
Console.WriteLine("PASS linked indexed pixels, independent axes and selectable character palettes");

var observations = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(args[2])).RootElement;
void Compare(string key, IndexedSpriteArchive sprites)
{
    var rows = observations.GetProperty(key);
    Check(rows.GetArrayLength() == sprites.Sprites.Count, $"{key} sprite count");
    foreach (var row in rows.EnumerateArray())
    {
        var sprite = sprites.Find(row.GetProperty("Group").GetInt32(), row.GetProperty("Number").GetInt32())!;
        string id = $"{key} {sprite.Group},{sprite.Number}";
        Check(sprite.Width == row.GetProperty("Width").GetInt32() && sprite.Height == row.GetProperty("Height").GetInt32() &&
              sprite.AxisX == row.GetProperty("AxisX").GetInt32() && sprite.AxisY == row.GetProperty("AxisY").GetInt32(), id + " axes/size");
        Check(sprite.PaletteIndex == row.GetProperty("Palette").GetInt32(), id + " palette");
        Check(Hash(sprite.Indices.Span) == row.GetProperty("Indices").GetString(), id + " index bytes");
        Check(Hash(sprites.Rgba(sprite, 1)) == row.GetProperty("Rgba").GetString(), id + " RGBA bytes");
    }
    Console.WriteLine($"PASS {key}: {rows.GetArrayLength()} original Go sprites, axes, palette, index and RGBA hashes");
}
static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
Compare("walker", original);
Compare("prism", archive);
Compare("dummy", IndexedSpriteArchive.Decode(File.ReadAllBytes(args[3]), args[3]));
if (args.Length > 4)
{
    using var zip = System.IO.Compression.ZipFile.OpenRead(args[4]);
    using var stream = zip.GetEntry("chars/kfm/kfm.sff")!.Open();
    using var buffer = new MemoryStream();
    stream.CopyTo(buffer);
    Compare("kfm", IndexedSpriteArchive.Decode(buffer.ToArray(), "chars/kfm/kfm.sff"));
}
