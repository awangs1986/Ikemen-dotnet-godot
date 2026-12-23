// Ikemen GO v1.0.0 util_desktop.go delegates to go-findfont v0.1.0.
// The selection rules below are a C# implementation of that observable behavior.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ikemen.Core;

internal static class InstalledScreenpackFont
{
    public static string? Find(string reference)
    {
        string file = Path.GetFileName(reference).ToLowerInvariant();
        if (file.Length == 0 || file is "." or "..") return null;

        string name = Path.GetFileNameWithoutExtension(file);
        if (name.Length == 0) return null;
        string? partial = null;
        int partialScore = -1;
        foreach (string directory in FontDirectories())
        {
            foreach (string path in Walk(directory))
            {
                string current = Path.GetFileName(path).ToLowerInvariant();
                if (Path.GetExtension(current) is not (".ttf" or ".ttc" or ".otf")) continue;
                if (current == file) return path;
                string stem = Path.GetFileNameWithoutExtension(current);
                if (!stem.Contains(name, StringComparison.Ordinal)) continue;
                // Upstream scores against the full requested filename (including its suffix).
                int score = Encoding.UTF8.GetByteCount(stem) - Encoding.UTF8.GetByteCount(file);
                if (partialScore < 0 || score < partialScore)
                {
                    partial = path;
                    partialScore = score;
                }
            }
        }
        return partial;
    }

    private static IEnumerable<string> FontDirectories()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            if (Environment.GetEnvironmentVariable("windir") is { Length: > 0 } windows)
                yield return Path.Combine(windows, "Fonts");
            if (Environment.GetEnvironmentVariable("localappdata") is { Length: > 0 } local)
                yield return Path.Combine(local, "Microsoft", "Windows", "Fonts");
            yield break;
        }
        if (OperatingSystem.IsMacOS())
        {
            if (home.Length > 0) yield return Path.Combine(home, "Library", "Fonts");
            yield return "/Library/Fonts";
            yield return "/System/Library/Fonts";
            yield break;
        }

        if (home.Length > 0) yield return Path.Combine(home, ".fonts");
        if (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dataHome)
            yield return Path.Combine(ExpandHome(dataHome, home), "fonts");
        else if (home.Length > 0)
            yield return Path.Combine(home, ".local", "share", "fonts");

        if (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dataDirs)
        {
            foreach (string path in dataDirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                yield return Path.Combine(ExpandHome(path, home), "fonts");
        }
        else
        {
            yield return "/usr/local/share/fonts";
            yield return "/usr/share/fonts";
        }
    }

    private static string ExpandHome(string path, string home) =>
        home.Length > 0 && path.StartsWith('~') ? home + path[1..] : path;

    private static IEnumerable<string> Walk(string directory)
    {
        // Only scan known OS locations. Missing/inaccessible entries do not
        // prevent fallback to a later root; don't follow directory symlinks.
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)) yield break;
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out string? path))
        {
            string[] children = [];
            bool isFile = false;
            try
            {
                FileAttributes attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if ((attrs & FileAttributes.ReparsePoint) == 0)
                    {
                        children = Directory.GetFileSystemEntries(path);
                        Array.Sort(children, StringComparer.Ordinal);
                    }
                }
                else
                    isFile = File.Exists(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

            if (isFile) yield return path;
            for (int i = children.Length - 1; i >= 0; i--)
                pending.Push(children[i]);
        }
    }
}
