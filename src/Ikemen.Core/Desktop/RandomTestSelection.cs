// Ikemen GO v1.0.0 external/script/main.lua f_randomtest and f_getUniquePalette.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public sealed record RandomTestFighter(string Definition, int Palette);

public sealed record RandomTestMatch(TeamMode TeamMode, IReadOnlyList<RandomTestFighter> First,
    IReadOnlyList<RandomTestFighter> Second, string Stage, int BattleSeed);

/// <summary>Chooses CPU lineups for successive RandomTest matches from the active Screenpack roster.</summary>
public sealed class RandomTestSelection
{
    private readonly DesktopStartupPlan startup;
    private readonly SelectRosterCharacter[] characters;
    private readonly string[] includedStages;
    private readonly StageShuffleBags<int> stageBags = new();
    private readonly Dictionary<string, IReadOnlyList<int>> palettes = new(StringComparer.OrdinalIgnoreCase);

    public RandomTestSelection(DesktopStartupPlan startup)
    {
        this.startup = startup;
        var roster = SelectRoster.LoadIfAvailable(startup);
        characters = roster?.RandomCandidates.ToArray() ?? [];
        includedStages = roster?.Stages.Where(stage => stage.IncludeStage == 1)
            .Select(stage => stage.DefinitionPath).ToArray() ?? [];
    }

    public bool CanStart => characters.Length > 0 && (includedStages.Length > 0
        || characters.All(character => character.AssignedStages.Count > 0));

    public RandomTestMatch Next(int seed)
    {
        if (!CanStart) throw new InvalidOperationException("RandomTest requires a playable fighter and a stage.");
        if (seed <= 0 || seed >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(seed));
        var random = new CombatRandom(seed);
        var mode = (TeamMode)random.Range((int)TeamMode.Single, (int)TeamMode.Tag);
        var config = startup.Configuration;
        int count = 1;
        if (mode != TeamMode.Single)
        {
            int minimum = config.GetInt("Options", $"{mode}.Min");
            int maximum = config.GetInt("Options", $"{mode}.Max");
            if (maximum < minimum) throw new InvalidOperationException($"Invalid {mode} team size interval.");
            count = random.Range(minimum, maximum);
            if (count < 1 || mode != TeamMode.Turns && count > 4)
                throw new InvalidOperationException($"Invalid {mode} team size {count}.");
        }

        var used = new Dictionary<SelectRosterCharacter, HashSet<int>>();
        var first = DrawTeam(count, used, random, out _);
        var second = DrawTeam(count, used, random, out var opponent);
        var stage = opponent.AssignedStages.Count > 0
            ? stageBags.Next(opponent.SourceLine, opponent.AssignedStages, random)
            : stageBags.Next(0, includedStages, random);
        return new(mode, first, second, stage, random.State);
    }

    private IReadOnlyList<RandomTestFighter> DrawTeam(int count,
        Dictionary<SelectRosterCharacter, HashSet<int>> used, CombatRandom random, out SelectRosterCharacter leader)
    {
        var fighters = new RandomTestFighter[count];
        leader = characters[random.Range(0, characters.Length - 1)];
        fighters[0] = DrawFighter(leader, used, random);
        for (int index = 1; index < count; index++)
        {
            var character = characters[random.Range(0, characters.Length - 1)];
            fighters[index] = DrawFighter(character, used, random);
        }
        return Array.AsReadOnly(fighters);
    }

    private RandomTestFighter DrawFighter(SelectRosterCharacter character,
        Dictionary<SelectRosterCharacter, HashSet<int>> used, CombatRandom random)
    {
        string definition = character.DefinitionPath!;
        if (!palettes.TryGetValue(definition, out var available))
            palettes[definition] = available = SelectPortraits.Load(startup, definition).AvailablePalettes;
        if (!used.TryGetValue(character, out var taken))
            used.Add(character, taken = []);
        if (taken.Count == available.Count)
            taken.Clear();
        var choices = available.Where(palette => !taken.Contains(palette)).ToArray();
        int palette = choices[random.Range(0, choices.Length - 1)];
        taken.Add(palette);
        return new(definition, palette);
    }
}
