// Ikemen GO v1.0.0 external/script/main.lua main.f_replay and [Replay Info] in defaultMotif.ini.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ikemen.Core;

/// <summary>The Screenpack page displayed by Watch Mode's replay selector.</summary>
public sealed class ScreenpackReplayMenu
{
    public const string Section = "Replay Info";
    private const string Extension = ".replay";
    private static readonly IComparer<string> FileNameOrder = Comparer<string>.Create(CompareFileNames);
    private readonly string root;
    private readonly List<ScreenpackMenuItem> rows;

    public ScreenpackMenu Page { get; }
    public string DeleteKey { get; }
    public string RenameKey { get; }
    public ScreenpackReplayRename RenameDialog { get; }

    internal static readonly DesktopConfiguration Defaults = DesktopConfiguration.Parse("""
        [Replay Info]
        title.font = f-6x9.def, 0, 0, 255, 255, 255, 255, -1
        title.offset = 159, 19
        title.text = REPLAY SELECT
        menu.pos = 85, 33
        menu.item.font = f-6x9.def, 0, 0, 191, 191, 191, 255, -1
        menu.item.active.font = f-6x9.def, 0, 0, 255, 255, 255, 255, -1
        menu.item.spacing = 0, 14
        menu.tween.factor = 0.5
        menu.item.tween.factor = 0.5
        menu.window.visibleitems = 13
        menu.title.uppercase = 1
        menu.itemname.back = Back
        """, firstWins: true);

    public ScreenpackReplayMenu(DesktopStartupPlan startup)
    {
        root = startup.ContentRoot;
        var settings = new ScreenpackMenuStyle.Settings(Defaults, startup.Motif, Section, startup.Language);
        string title = settings.Value("title.text") ?? "";
        if (settings.Flag("menu.title.uppercase")) title = title.ToUpperInvariant();
        DeleteKey = settings.Value("menu.item.delete.keycode") ?? "DELETE";
        RenameKey = settings.Value("menu.item.rename.keycode") ?? "SPACE";
        RenameDialog = ScreenpackReplayRename.Load(startup);

        rows = [];
        ReadRecordings(new DirectoryInfo(Path.Combine(root, "save", "replays")));
        rows.Add(new("back", "back", settings.Value("menu.itemname.back") ?? "", null, false));
        Page = new(title, rows.AsReadOnly()) { IsDeclared = true };
    }

    public Stream OpenRecording(ScreenpackMenuItem item)
    {
        if (RecordingIndex(item) < 0)
            throw new FileNotFoundException("The selected replay is no longer listed.");
        return File.OpenRead(Path.Combine(root, item.Key));
    }

    public bool TryDelete(ScreenpackMenuItem item)
    {
        int index = RecordingIndex(item);
        if (index < 0) return false;

        string path = Path.Combine(root, item.Key);
        if (!File.Exists(path)) return false;
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        rows.RemoveAt(index);
        return true;
    }

    public bool TryRename(ScreenpackMenuItem item, string input)
    {
        int index = RecordingIndex(item);
        if (index < 0) return false;

        string name = input.Trim();
        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^Extension.Length];
        if (name.Length == 0 || name == item.Label || name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        string source = Path.Combine(root, item.Key);
        string destination = Path.Combine(Path.GetDirectoryName(source)!, name + Extension);
        if (File.Exists(destination)) return false;
        try { File.Move(source, destination); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        rows[index] = Row(destination, name);
        return true;
    }

    private int RecordingIndex(ScreenpackMenuItem item) =>
        item.Id == "back" ? -1 : rows.FindIndex(row => ReferenceEquals(row, item));

    // Go's filepath.Walk sorts each directory by UTF-8 bytes. For valid file names,
    // that is scalar order, not UTF-16 code-unit order across the BMP boundary.
    private static int CompareFileNames(string left, string right)
    {
        var a = left.EnumerateRunes();
        var b = right.EnumerateRunes();
        while (a.MoveNext())
        {
            if (!b.MoveNext()) return 1;
            int order = a.Current.Value.CompareTo(b.Current.Value);
            if (order != 0) return order;
        }
        // Distinguish different UTF-16 strings that yielded the same replacement runes.
        return b.MoveNext() ? -1 : string.CompareOrdinal(left, right);
    }

    private void ReadRecordings(DirectoryInfo directory)
    {
        FileSystemInfo[] entries;
        try { entries = directory.GetFileSystemInfos(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

        foreach (var entry in entries.OrderBy(file => file.Name, FileNameOrder))
        {
            if (entry is DirectoryInfo child)
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) ReadRecordings(child);
                continue;
            }
            if (!entry.Extension.Equals(Extension, StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(entry.Name);
            if (name.Length == 0) continue;
            rows.Add(Row(entry.FullName, name));
        }
    }

    private ScreenpackMenuItem Row(string fullPath, string name)
    {
        string path = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        return new(path, path, name, null, false);
    }
}

public sealed record ScreenpackReplayRename(ScreenpackFooterOverlay Overlay, ScreenpackFooterText Prompt,
    string ConfirmKey, string TrimKey, string TruncateKey, string PasteKey)
{
    internal static ScreenpackReplayRename Load(DesktopStartupPlan startup)
    {
        var input = new ScreenpackTextInput(startup);
        var prompt = input.Prompt("replay",
            "Rename replay. Use BACKSPACE to delete characters.\\nExisting entries can be removed with DELETE button.");
        return new(input.Overlay, prompt, input.ConfirmKey, input.TrimKey, input.TruncateKey, input.PasteKey);
    }
}
