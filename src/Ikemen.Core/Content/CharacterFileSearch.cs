using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Ikemen.Core.Content;

// common.go FileExist, SearchFile and OpenFile for character content.
internal sealed class CharacterFileSearch(string root)
{
    internal string Root { get; } = Path.GetFullPath(root);
    internal string Relative(string path) => DesktopStartup.Slash(Path.GetRelativePath(Root, path));

    internal byte[] ReadBytes(string path) => ReadContent(Root, path);

    internal static byte[] ReadContent(string root, string path) =>
        DesktopMotifFile.Read(Path.GetFullPath(root), DesktopStartup.Slash(path));

    internal static byte[] ReadVerified(string root, string path, string expectedSha256)
    {
        byte[] bytes = ReadContent(root, path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{path} changed after the character package was imported.");
        return bytes;
    }

    internal (string? Path, string? Digest, string? Error) Read(string reference, string[] roots)
    {
        try
        {
            string? path = Find(reference, roots, out string? error);
            if (path is null) return (null, null, error ?? "Referenced file not found.");
            if (DesktopMotifFile.ArchiveSeparator(DesktopStartup.Slash(path)) >= 0)
                return (Relative(path), Convert.ToHexString(SHA256.HashData(ReadBytes(path))).ToLowerInvariant(), null);

            using var stream = File.OpenRead(path);
            return (Relative(path), Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), null);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null, error.Message);
        }
    }

    internal string? Find(string reference, IEnumerable<string> roots) =>
        Find(reference, roots, out _);

    internal string? Find(string reference, IEnumerable<string> roots, out string? error)
    {
        error = null;
        string name = CharacterIni.Unquote(reference.Trim(), files: true).Replace('\\', '/');
        int comment = name.IndexOf(';');
        if (comment >= 0) name = name[..comment].Trim();
        if (name.Length == 0) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? Try(string candidate, out string? archiveError)
        {
            archiveError = null;
            var logical = DesktopStartup.Slash(candidate);
            int separator = DesktopMotifFile.ArchiveSeparator(logical);
            if (separator < 0)
            {
                string full = Path.GetFullPath(logical, Root);
                return seen.Add(full) ? ExistingFile(full) : null;
            }

            // Only normalize the archive's real path as an OS path. The remainder is a
            // member name, and the logical spelling is kept for diagnostics and manifests.
            string archive = DesktopStartup.Slash(Path.GetFullPath(logical[..separator], Root));
            string fullMember = archive + logical[separator..];
            return seen.Add(fullMember) ? DesktopMotifFile.Find(Root, fullMember, out archiveError) : null;
        }

        if (Path.IsPathRooted(name) || DesktopMotifFile.ArchiveSeparator(name) >= 0)
        {
            if (Try(name, out string? directError) is string direct) return direct;
            error ??= directError;
        }
        foreach (string lookupRoot in roots)
        {
            string logicalRoot = DesktopStartup.Slash(lookupRoot);
            string directoryContext = logicalRoot.TrimEnd('/') + "/_";
            string candidate = DesktopMotifFile.ArchiveSeparator(directoryContext) >= 0
                ? ScreenpackAssets.BesideDefinition(directoryContext, name)
                : ScreenpackAssets.JoinLooseSearchPath(lookupRoot, name);
            string? path = Try(candidate, out string? rootError);
            if (path is not null) return path;
            error ??= rootError;
        }
        string? fallback = Try(name, out string? fallbackError);
        if (fallback is null) error ??= fallbackError;
        return fallback;
    }

    internal string? ExistingFile(string full)
    {
        if (File.Exists(full)) return full;
        if (Directory.Exists(full)) return null;
        // Go's direct stat precedes a glob over all ASCII case variants of the full path.
        // Multiple matches are sorted and only the first is tested for being a regular file.
        string relative = Path.GetRelativePath(Root, full);
        string basePath = Root;
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative))
        {
            basePath = Path.GetPathRoot(full)!;
            relative = full[basePath.Length..];
        }
        string[] parts = relative.Split(Path.DirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> candidates = new[] { basePath };
        foreach (string part in parts)
        {
            candidates = candidates.Where(Directory.Exists)
                .SelectMany(dir => Directory.EnumerateFileSystemEntries(dir, "*",
                    new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                .Where(entry => AsciiFoldEquals(Path.GetFileName(entry), part)).ToArray();
            if (!candidates.Any()) return null;
        }
        string? first = candidates.Order(StringComparer.Ordinal).FirstOrDefault();
        return first is not null && File.Exists(first) ? first : null;
    }

    private static bool AsciiFoldEquals(string left, string right)
    {
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++)
        {
            if (left[i] == right[i]) continue;
            if (!char.IsAsciiLetter(left[i]) || !char.IsAsciiLetter(right[i]) ||
                char.ToLowerInvariant(left[i]) != char.ToLowerInvariant(right[i])) return false;
        }
        return true;
    }
}
