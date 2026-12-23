// Ikemen GO v1.0.0 external/script/options.lua f_start and the Shaders actions.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ikemen.Core;

/// <summary>Discovers the shader rows and tracks selection order for the current Options session.</summary>
internal sealed class DesktopShaderMenu(DesktopStartupPlan startup, DesktopGameplayOptions options)
{
    private const string ShaderDirectory = "external/shaders";
    private static readonly IComparer<byte[]> ByteOrder =
        Comparer<byte[]>.Create((left, right) => left.AsSpan().SequenceCompareTo(right));

    private readonly List<Choice> choices = LoadChoices(startup.ContentRoot, options.ExternalShaders);

    public bool HasChoices => choices.Count > 0;

    public ScreenpackMenu Build(ScreenpackMenu authored)
    {
        var back = authored.Items.FirstOrDefault(item => item.Id == "back");
        if (back is null) return authored;
        string prefix = back.Key[..^"back".Length];
        var shaderRows = choices.Select(choice =>
            new ScreenpackMenuItem(choice.Path, prefix + choice.Path, Path.GetFileName(choice.Path), null, false));
        return authored with { Items = shaderRows.Concat(authored.Items).ToArray() };
    }

    public string? Display(ScreenpackMenuItem item) =>
        Find(item.Id)?.Priority?.ToString(CultureInfo.InvariantCulture);

    public bool IsSelected(ScreenpackMenuItem item) => Find(item.Id)?.Selected == true;

    public bool Toggle(ScreenpackMenuItem item)
    {
        if (Find(item.Id) is not { } choice) return false;
        var active = options.ExternalShaders.ToList();
        choice.Selected = !choice.Selected;
        if (choice.Selected) active.Add(choice.Path);
        else if (active.Remove(choice.Path)) choice.Priority = null;
        for (int i = 0; i < active.Count; i++)
            if (Find(active[i]) is { } selected)
                selected.Priority = selected.Selected ? i + 1 : null;
        options.SetExternalShaders(active);
        return true;
    }

    public void Disable()
    {
        // The original Disable action clears the config but retains the cached
        // menu rows until the game restarts.
        options.SetExternalShaders([]);
    }

    private Choice? Find(string path) => choices.Find(choice => choice.Path == path);

    private static List<Choice> LoadChoices(string contentRoot, IReadOnlyList<string> active)
    {
        var directory = new DirectoryInfo(Path.Combine(contentRoot, ShaderDirectory));
        if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0) return [];
        var ordered = active.ToList();
        return Walk(directory, ShaderDirectory).Select(path => new Choice(path, ordered.IndexOf(path) + 1)).ToList();
    }

    // filepath.Walk in getDirectoryFiles visits a directory's entries lexically,
    // descending into each directory before its next sibling.
    private static IEnumerable<string> Walk(DirectoryInfo directory, string prefix)
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        // Go orders names by UTF-8 bytes. Generate each local key once, without
        // folding case or normalization. Keep an ordinal tie-break for invalid UTF-16.
        foreach (var entry in directory.EnumerateFileSystemInfos("*", options)
            .OrderBy(entry => Encoding.UTF8.GetBytes(entry.Name), ByteOrder)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal))
        {
            string path = prefix + "/" + entry.Name;
            if (entry.Name.Length > 5 && entry.Name.EndsWith(".frag", StringComparison.OrdinalIgnoreCase))
                yield return path[..^5];
            if (entry is DirectoryInfo child && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                foreach (var shader in Walk(child, path))
                    yield return shader;
        }
    }

    private sealed class Choice(string path, int initialPriority)
    {
        public string Path { get; } = path;
        public bool Selected { get; set; } = initialPriority > 0;
        public int? Priority { get; set; } = initialPriority > 0 ? initialPriority : null;
    }
}
