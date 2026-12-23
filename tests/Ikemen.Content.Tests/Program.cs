using Ikemen.Core.Content;

string fixture = Path.GetFullPath(args.Single());
var temp = Directory.CreateTempSubdirectory("ikemen-import-");
try
{
    foreach (string source in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
    {
        string path = Path.Combine(temp.FullName, Path.GetRelativePath(fixture, source));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(source, path);
    }

    const string definition = "chars/reference-walker/reference-walker.def";
    var importer = new CharacterPackageImporter(temp.FullName, definition, "reference/config.ini");
    var good = importer.Reload();
    string pathToDef = Path.Combine(temp.FullName, definition);
    string before = File.ReadAllText(pathToDef);
    File.WriteAllText(pathToDef, before.Replace("anim = walker.air", "anim = missing.air"));
    try
    {
        importer.Reload();
        throw new InvalidOperationException("Missing AIR was accepted");
    }
    catch (CharacterImportException error) when (error.Diagnostic.SourceLine == 14 && error.Diagnostic.Reference == "missing.air")
    {
        if (!ReferenceEquals(importer.Current, good))
            throw new InvalidOperationException("Failed reload discarded previous package");
    }
    File.WriteAllText(pathToDef, before.Replace("Reference Walker", "Updated Walker"));
    if (importer.Reload().Name != "Updated Walker" || importer.Current.Name != "Updated Walker")
        throw new InvalidOperationException("Successful retry did not publish revised metadata");
    Console.WriteLine("PASS: missing AIR leaves the previous package available and a repaired reload publishes");

    // FC-08: corrupt ZIP referenced via <archive>.zip/<member> must preserve ZIP error, while valid missing member reports not found.
    string brokenZip = Path.Combine(temp.FullName, "chars/broken.zip");
    Directory.CreateDirectory(Path.GetDirectoryName(brokenZip)!);
    File.WriteAllText(brokenZip, "not a zip archive");
    try
    {
        new CharacterPackageImporter(temp.FullName, "chars/broken.zip/broken.def", "reference/config.ini").Reload();
        throw new InvalidOperationException("Corrupt ZIP member was accepted");
    }
    catch (CharacterImportException error) when (error.Diagnostic.Message.Contains("Could not read ZIP", StringComparison.Ordinal))
    { }

    string validZip = Path.Combine(temp.FullName, "chars/valid.zip");
    using (var archive = System.IO.Compression.ZipFile.Open(validZip, System.IO.Compression.ZipArchiveMode.Create))
    using (var entry = archive.CreateEntry("other.def").Open())
        entry.Write(System.Text.Encoding.UTF8.GetBytes("[Info]\nname = Other\n"));
    try
    {
        new CharacterPackageImporter(temp.FullName, "chars/valid.zip/missing.def", "reference/config.ini").Reload();
        throw new InvalidOperationException("Missing member inside valid ZIP was accepted");
    }
    catch (CharacterImportException error) when (error.Diagnostic.Message == "Character definition not found.")
    { }
    Console.WriteLine("PASS FC-08: corrupt ZIP member preserves ZIP read error while missing member reports not found");
}
finally
{
    temp.Delete(recursive: true);
}
