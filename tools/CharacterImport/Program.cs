using System.Text.Json;
using System.Text.Json.Serialization;
using Ikemen.Core.Content;

var options = new Dictionary<string, string>();
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length || args[i] is not ("--root" or "--def" or "--config" or "--output")
        || !options.TryAdd(args[i], args[i + 1])) return Usage();
}
if (!options.TryGetValue("--root", out var root) || !options.TryGetValue("--def", out var definition))
    return Usage();

var json = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
try
{
    var importer = new CharacterPackageImporter(root, definition, options.GetValueOrDefault("--config"));
    string manifest = JsonSerializer.Serialize(importer.Reload(), json) + "\n";
    if (options.TryGetValue("--output", out string? output))
    {
        string path = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, manifest);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
    else Console.Write(manifest);
    return 0;
}
catch (CharacterImportException failure)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(failure.Diagnostic, json));
    return 1;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("CharacterImport --root GAME_ROOT --def CHARACTER.def [--config GAME.ini] [--output MANIFEST.json]");
    return 2;
}
