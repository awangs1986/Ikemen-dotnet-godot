// Ikemen GO v1.0.0 motif.go: MotifVictory.getVictoryQuote and buildSideOrder.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>A selected team member as seen by the finished match's victory presentation.</summary>
public sealed record VictoryFighter(string Definition, string DisplayName, int Palette, int MemberIndex,
    bool Active, IndexedSpriteArchive? Sprites);

public sealed partial class FightingMatch
{
    public IReadOnlyList<VictoryFighter> VictoryFighters(int side, int limit, bool includeKnockedOut)
    {
        RequireSettlement();
        if (side is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(side));
        if (limit <= 0) return [];

        var team = side == 1 ? definition.FirstSide : definition.SecondSide;
        var lead = VictoryLead(side);
        bool winning = WinnerTeam == side;
        var used = new HashSet<int>();
        var result = new List<VictoryFighter>(Math.Min(team.Team.Size, limit));
        if (lead is not null) AppendLoaded(lead);
        foreach (var actor in roots)
            if (actor.State.TeamSide == side && (!winning || actor.State.Alive || includeKnockedOut))
                AppendLoaded(actor);

        int leadOrder = lead is null ? -1 : VictoryMemberOrder(lead);
        for (int index = team.TurnsOffset; index < team.MemberCount && result.Count < limit; index++)
        {
            if ((!includeKnockedOut && index <= leadOrder) || !used.Add(index)) continue;
            var member = team[index];
            result.Add(new(member.Source.DefinitionPath, member.Hud.Name, member.Palette ?? 1, index, false, null));
        }
        return result.AsReadOnly();

        void AppendLoaded(Actor actor)
        {
            int order = VictoryMemberOrder(actor);
            if (result.Count >= limit || !used.Add(order)) return;
            var member = ContentMember(actor.State);
            result.Add(new(member.Source.DefinitionPath, actor.State.LiveDisplayName ?? member.Fighter.DisplayName,
                actor.State.PaletteNumber,
                order, true, member.Hud.Sprites));
        }
    }

    private Actor? VictoryLead(int side) => WinnerTeam == side
        ? FindRoot(roster.LastHitter(side)) ?? FindRoot(roster.Team(side).Leader)
        : roots.FirstOrDefault(actor => actor.State.TeamSide == side);

    private static int VictoryMemberOrder(Actor actor) => actor.State.TeamMode == TeamMode.Tag
        ? actor.State.TagOrder : actor.State.MemberIndex;

    public BackgroundMusicTrack? SelectVictoryMusic()
    {
        RequireSettlement();
        return victoryStageMusic;
    }

    /// <summary>Uses the already selected match track, or draws motif music after the victory quote.</summary>
    public BackgroundMusicTrack? SelectVictoryMusic(BackgroundMusic motif)
    {
        RequireSettlement();
        return VictoryLead(WinnerTeam == 2 ? 2 : 1) is { } lead && MusicFor(lead)?.HasCandidates("victory") == true
            ? victoryStageMusic : motif.Select("victory", random);
    }

    /// <summary>Chooses a post-match screen's music on the same random stream as the actors.</summary>
    public BackgroundMusicTrack? SelectPostMatchMusic(BackgroundMusic motif, string key)
    {
        RequireSettlement();
        return motif.Select(key, random);
    }

    public string SelectVictoryQuote(string fallback)
    {
        RequireSettlement();
        if (WinnerTeam is not (1 or 2) || VictoryLead(WinnerTeam.Value) is not { } actor) return fallback;
        int index = actor.State.VictoryQuoteIndex;
        var quotes = actor.Fighter.Program.VictoryQuotes;
        if (index >= 0 && index < FighterStateProgram.VictoryQuoteCount) return quotes.GetValueOrDefault(index, "");
        if (quotes.Count == 0) return fallback;
        return quotes.Values.ElementAt(random.Range(0, quotes.Count - 1));
    }
}
