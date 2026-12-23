// Ikemen GO v1.0.0 start.lua f_makeRoster, f_selectPal and f_aiRamp.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>The opponent order and palette rules shared by single-player campaigns.</summary>
internal static class CampaignLineup
{
    internal static bool ValidTeamSize(TeamMode format, int size) => format switch
    {
        TeamMode.Single => size == 1,
        TeamMode.Simul or TeamMode.Tag => size is >= 2 and <= 4,
        TeamMode.Turns => size is >= 1 and <= 8,
        _ => false,
    };

    internal static bool AppendLineups<T>(IReadOnlyList<int> limits, IReadOnlyDictionary<int, T[]> opponentOrders,
        CombatRandom random, int size, Func<T, bool> fightsAlone, Action<T[]> append)
    {
        for (int index = 0; index < limits.Count; index++)
        {
            if (!opponentOrders.TryGetValue(index + 1, out var candidates))
                continue;
            int limit = limits[index];
            bool infinite = limit == -1;
            int count = infinite ? candidates.Length : Math.Min(limit, candidates.Length);
            if (count <= 0)
                continue;
            var remaining = new List<T>(candidates);
            for (int match = 0; match < count && remaining.Count > 0; match++)
            {
                // f_makeRoster draws the team size even in Single, where it is always one.
                int unique = Math.Min(size, remaining.Count);
                int picks = random.Range(unique, unique);
                var available = new List<T>(remaining);
                var lineup = new List<T>(size);
                bool solo = false;
                for (int member = 0; member < picks; member++)
                {
                    int next = random.Range(0, available.Count - 1);
                    var fighter = available[next];
                    solo = fightsAlone(fighter);
                    if (solo) lineup.Clear();
                    lineup.Add(fighter);
                    if (solo) break;
                    available.RemoveAt(next);
                }
                foreach (var fighter in lineup) remaining.Remove(fighter);
                while (!solo && lineup.Count < size)
                    lineup.Add(candidates[random.Range(0, candidates.Length - 1)]);
                append(lineup.ToArray());
            }
            if (infinite)
                return true;
        }
        return false;
    }

    internal static void Shuffle<T>(T[] entries, CombatRandom random)
    {
        for (int index = entries.Length - 1; index > 0; index--)
        {
            int other = random.Range(0, index);
            (entries[index], entries[other]) = (entries[other], entries[index]);
        }
    }

    internal static int SelectPalette(SelectPortraits portraits, int assigned, bool randomize, CombatRandom random)
    {
        if (!randomize)
            foreach (int palette in portraits.DefaultPalettes)
                if (palette != assigned) return palette;

        var available = portraits.AvailablePalettes;
        // f_selectPal uses Lua's sparse array length, which is the assigned slot in a Single mirror match.
        if (assigned >= available.Count) return available[random.Range(0, available.Count - 1)];
        int[] shuffled = available.ToArray();
        Shuffle(shuffled, random);
        return shuffled.First(palette => palette != assigned);
    }

    internal static int SelectPalette(SelectPortraits portraits, IReadOnlySet<int> assigned,
        bool randomize, CombatRandom random)
    {
        if (assigned.Count < 2) return SelectPalette(portraits, assigned.FirstOrDefault(), randomize, random);
        if (!randomize)
            foreach (int palette in portraits.DefaultPalettes)
                if (!assigned.Contains(palette)) return palette;

        var available = portraits.AvailablePalettes;
        if (available.All(assigned.Contains)) return available[random.Range(0, available.Count - 1)];
        var shuffled = available.ToArray();
        Shuffle(shuffled, random);
        return shuffled.First(palette => !assigned.Contains(palette));
    }
}

// start.f_aiRamp builds this table when the opponent roster is generated or extended.
internal sealed class CampaignAiLevels(DesktopConfiguration configuration, bool survival = false, bool team = false)
{
    private readonly List<float> estimates = new();

    internal float At(int match) => configuration.GetFlag("Arcade", "AI.Ramping")
        ? estimates[match - 1] : configuration.GetInt("Options", "Difficulty");

    internal void Plan(int currentMatch, int rosterSize)
    {
        string profile = survival ? "survival" : team ? "team" : "arcade";
        var start = ReadPair(profile + ".AIramp.start", survival ? (0, -3) : (2, 0));
        var end = ReadPair(profile + ".AIramp.end", survival ? (16, 4) : (4, 2));
        int difficulty = configuration.GetInt("Options", "Difficulty");
        float first = Math.Clamp(difficulty + (long)start.Offset, 1, 8);
        float last = Math.Clamp(difficulty + (long)end.Offset, 1, 8);
        for (int index = Math.Min(estimates.Count, currentMatch); index <= Math.Max(rosterSize, currentMatch); index++)
        {
            // The upstream loop starts at zero for a new run, then appends one-based entries.
            int completed = index - 1;
            estimates.Add(completed <= start.Match ? first
                : completed > end.Match ? last
                : (float)(((double)completed - start.Match) * (last - first) / ((double)end.Match - start.Match) + first));
        }
    }

    private (int Match, int Offset) ReadPair(string key, (int Match, int Offset) fallback)
    {
        string[] values = configuration.GetValue("Arcade", key).Split(',', StringSplitOptions.TrimEntries);
        if (values.Length == 2
            && int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int match)
            && int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset))
            return (match, offset);
        return fallback;
    }
}
