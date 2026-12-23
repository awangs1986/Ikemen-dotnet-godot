using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ikemen.Core;

/// <summary>The character and stage lists shown by this game's local versus menu.</summary>
internal sealed record VersusRoster(List<string> Characters, List<string> Stages)
{
    public static VersusRoster Load(DesktopStartupPlan startup)
    {
        var selected = startup.Motif.GetValue("Files", "select").Trim();
        if (selected.Length == 0) selected = "select.def";
        var assets = new ScreenpackAssets(startup);
        using var roster = new StreamReader(new MemoryStream(assets.Read(selected)));
        var characters = new List<string>();
        var stages = new List<string>();
        string section = "";
        while (roster.ReadLine() is { } raw)
        {
            string line = raw.Split(';', 2)[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                section = line.Trim('[', ']').Trim().ToLowerInvariant();
                continue;
            }
            string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
            string entry = fields[0].Trim('"');
            if (section == "characters")
            {
                if (entry.Length == 0 || entry.Equals("randomselect", StringComparison.OrdinalIgnoreCase)) continue;
                characters.Add(entry);
                if (fields.Length > 1 && fields[1].Trim('"').EndsWith(".def", StringComparison.OrdinalIgnoreCase))
                    AddStage(fields[1].Trim('"'));
            }
            else if (section == "extrastages" && entry.Length != 0) AddStage(entry);
        }
        if (characters.Count == 0) throw new InvalidDataException($"No selectable characters in '{selected}'.");
        if (stages.Count == 0) AddStage(startup.Configuration.GetValue("Debug", "StartStage"));
        return new(characters, stages);

        void AddStage(string stage)
        {
            if (!stages.Contains(stage, StringComparer.OrdinalIgnoreCase)) stages.Add(stage);
        }
    }
}
