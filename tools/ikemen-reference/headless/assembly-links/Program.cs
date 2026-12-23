// Read assembly metadata without loading or running the inspected application.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

var result = new SortedDictionary<string,object>(StringComparer.Ordinal);
foreach (string arg in args)
{
    string[] entry = arg.Split('=', 2);
    using var file = File.OpenRead(entry[1]);
    string digest = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    file.Position = 0;
    using var pe = new PEReader(file);
    MetadataReader meta = pe.GetMetadataReader();
    var references = meta.AssemblyReferences.Select(id => meta.GetString(meta.GetAssemblyReference(id).Name))
        .Order(StringComparer.Ordinal).ToArray();
    result.Add(entry[0], new
    {
        name = meta.GetString(meta.GetAssemblyDefinition().Name),
        sha256 = digest,
        references
    });
}
Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
