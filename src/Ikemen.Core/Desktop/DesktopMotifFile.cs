// Motif selection from Ikemen GO src/{motif,common}.go at 81c6da71d689625e20db79586815b695da00dd6d.
// See THIRD-PARTY-NOTICES.txt.

using System;
using System.IO;
using System.IO.Compression;

namespace Ikemen.Core;

internal static class DesktopMotifFile
{
    public static string Resolve(string root, string value)
    {
        // Preserve the initial folder/loose fallback selection before applying LoadFile's path rules.
        string selected = Select(root, DesktopStartup.Slash(value));
        string context = selected.Trim();
        string name = context;
        if (name.Length >= 2 && (name[0] is '"' or '\'') && name[^1] == name[0])
            name = name[1..^1];
        int comment = name.IndexOf(';');
        name = (comment < 0 ? name : name[..comment]).Trim();
        if (name.Length == 0) return name;

        return ScreenpackAssets.Search(root, name, "", context, "", "data/") ?? name;
    }

    private static string Select(string root, string value)
    {
        if (value.StartsWith("data/", StringComparison.OrdinalIgnoreCase) && Find(root, value) is { } dataPath)
            return dataPath;

        if (value.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
        {
            var delimiter = value.IndexOf(';');
            var lookup = (delimiter >= 0 ? value[..delimiter] : value).Trim().Replace('\\', '/');
            // SearchFile tries an explicit ZIP path before paths relative to data/.
            if ((Path.IsPathFullyQualified(lookup) || ArchiveSeparator(lookup) >= 0)
                && Find(root, lookup) is { } explicitPath)
                return explicitPath;
            if (Find(root, Path.Combine("data", lookup)) is { } underData)
                return underData;
            if (Find(root, lookup) is { } direct)
                return direct;
        }

        return Find(root, Path.Combine("data", value, "system.def"))
            ?? Find(root, "system.def")
            ?? value;
    }

    // Select.AddChar and Select.AddStage choose the first archive on disk before
    // checking members. A ZIP with no matching DEF must not fall through to a later ZIP.
    internal static string? ResolveSelectionArchive(string root, string reference, string contentDirectory, out string? error)
    {
        string? archive = null;
        if (Path.IsPathFullyQualified(reference))
            archive = Find(root, reference);
        else
            foreach (string directory in new[] { contentDirectory, "data", "" })
                if ((archive = Find(root, Path.Combine(directory, reference))) is not null) break;

        if (archive is not null)
            return FindArchiveDefinition(root, archive, out error);
        error = $"ZIP '{reference}' not found.";
        return null;
    }

    internal static string? ResolveStageDefinition(string root, string reference, out string? error)
    {
        error = null;
        reference = reference.Trim().Replace('\\', '/');
        if (reference.Length == 0) return null;
        if (reference.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return ResolveSelectionArchive(root, reference, "stages", out error);

        string file = reference.EndsWith(".def", StringComparison.OrdinalIgnoreCase) ? reference : reference + ".def";
        var path = ScreenpackAssets.Search(root, file, "stages/", "", "data/");
        if (path is null) error = $"Stage DEF '{file}' not found.";
        return path;
    }

    internal static string? FindArchiveDefinition(string root, string archive, out string? error)
    {
        archive = DesktopStartup.Slash(archive);
        string name = Path.GetFileNameWithoutExtension(archive).ToLowerInvariant();
        string primary = name + ".def";
        string secondary = name + "/" + primary;
        try
        {
            using var zip = ZipFile.OpenRead(DesktopStartup.PhysicalPath(root, archive));
            error = null;
            if (ResolveEntry(zip, primary) is not null) return archive + "/" + primary;
            if (ResolveEntry(zip, secondary) is not null) return archive + "/" + secondary;
            error = $"ZIP '{archive}' has neither '{primary}' nor '{secondary}'.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = $"Could not read ZIP '{archive}': {exception.Message}";
        }
        return null;
    }

    public static byte[] Read(string root, string path) => Read(root, path, null);

    // Reading the SFF signature for the stage version must not decode or allocate its entire atlas.
    internal static byte[] Read(string root, string path, int? prefixLength)
    {
        path = DesktopStartup.Slash(path);
        var separator = ArchiveSeparator(path);
        if (separator < 0) return Observed(ReadLoose(), false);
        var archiveName = path[..separator];
        var archivePath = DesktopStartup.PhysicalPath(root, DesktopStartup.ExistingFile(root, archiveName) ?? archiveName);
        if (Directory.Exists(archivePath)) return Observed(ReadLoose(), false);

        using var archive = ZipFile.OpenRead(archivePath);
        var entry = ResolveEntry(archive, path[(separator + 1)..])
            ?? throw new FileNotFoundException($"Asset '{path}' was not found in the archive.", path);
        using var source = entry.Open();
        if (prefixLength.HasValue) return Observed(Prefix(source, prefixLength.Value), true);
        using var contents = new MemoryStream();
        source.CopyTo(contents);
        return Observed(contents.ToArray(), true);

        byte[] Observed(byte[] bytes, bool fromArchive)
        {
            DesktopContentReads.Observe(root, path, bytes, prefixLength, fromArchive);
            return bytes;
        }

        byte[] ReadLoose()
        {
            var absolute = DesktopStartup.PhysicalPath(root, path);
            if (!prefixLength.HasValue) return File.ReadAllBytes(absolute);
            using var file = File.OpenRead(absolute);
            return Prefix(file, prefixLength.Value);
        }

        static byte[] Prefix(Stream stream, int count)
        {
            var buffer = new byte[count];
            int read = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
            return read == count ? buffer : buffer[..read];
        }
    }

    internal static string? Find(string root, string path) => Find(root, path, out _);

    internal static string? Find(string root, string path, out string? error)
    {
        error = null;
        path = DesktopStartup.Slash(path);
        var separator = ArchiveSeparator(path);
        if (separator < 0)
            return DesktopStartup.ExistingFile(root, path);
        if (DesktopStartup.ExistingFile(root, path[..separator]) is not { } archivePath)
            return Directory.Exists(DesktopStartup.PhysicalPath(root, path[..separator]))
                ? DesktopStartup.ExistingFile(root, path)
                : null;

        try
        {
            using var archive = ZipFile.OpenRead(DesktopStartup.PhysicalPath(root, archivePath));
            // Preserve the logical spelling of an archive member, as the upstream FileExist does.
            return ResolveEntry(archive, path[(separator + 1)..]) is null ? null : path;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = $"Could not read ZIP '{DesktopStartup.Slash(archivePath)}': {exception.Message}";
            return null;
        }
    }

    internal static int ArchiveSeparator(string path)
    {
        var extension = DesktopStartup.Slash(path).IndexOf(".zip/", StringComparison.OrdinalIgnoreCase);
        return extension < 0 ? -1 : extension + ".zip".Length;
    }

    private static ZipArchiveEntry? ResolveEntry(ZipArchive archive, string member)
    {
        foreach (var entry in archive.Entries)
            if (string.Equals(DesktopStartup.Slash(entry.FullName), member, StringComparison.OrdinalIgnoreCase))
                return entry;
        return null;
    }
}
