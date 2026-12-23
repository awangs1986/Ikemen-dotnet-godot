using System;
using System.IO;
using System.Reflection;

namespace Ikemen.Samples;

/// <summary>Provides original match files to sample executables and editor runs alike.</summary>
internal sealed class ReferenceMatchContent : IDisposable
{
    public string Root { get; }

    public ReferenceMatchContent(Assembly consumer)
    {
        Root = Directory.CreateTempSubdirectory("ikemen-reference-match-").FullName;
        try
        {
            foreach (var name in consumer.GetManifestResourceNames())
            {
                string relative = name.Replace('\\', '/');
                if (!relative.StartsWith("fixture/", StringComparison.Ordinal)) continue;
                string target = Path.Combine(Root, relative["fixture/".Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var source = consumer.GetManifestResourceStream(name)!;
                using var output = File.Create(target);
                source.CopyTo(output);
            }

            // Extend only these temporary playable characters; an external game root is opened directly.
            foreach (string suffix in new[] { "air", "cns" })
            {
                using var source = consumer.GetManifestResourceStream($"movement/jump.{suffix}")
                    ?? throw new InvalidDataException($"Embedded jump.{suffix} is missing.");
                using var output = File.Open(Path.Combine(Root, $"chars/reference-walker/walker.{suffix}"), FileMode.Append);
                output.WriteByte((byte)'\n');
                source.CopyTo(output);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}
