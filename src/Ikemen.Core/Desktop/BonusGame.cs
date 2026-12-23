// Ikemen GO v1.0.0 main.lua bonus and start.lua f_setStage, f_selectPal and f_difficulty.
using System;
using System.IO;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>The fixed opponent and stage draws for one Bonus Games selection loop.</summary>
public sealed class BonusGame
{
    private readonly DesktopStartupPlan startup;
    private readonly CombatRandom random;
    private readonly StageShuffleBags<string> stageBags = new();

    public BonusGame(DesktopStartupPlan startup, SelectRosterCharacter opponent, int seed)
        : this(startup, opponent, new CombatRandom(seed)) { }

    /// <summary>Uses the title session's stream for the fixed opponent, stage and subsequent battle.</summary>
    public BonusGame(DesktopStartupPlan startup, SelectRosterCharacter opponent, SynchronizedVersusSelection selection)
        : this(startup, opponent, selection.SharedRandom) { }

    private BonusGame(DesktopStartupPlan startup, SelectRosterCharacter opponent, CombatRandom random)
    {
        this.startup = startup;
        this.random = random;
        Opponent = opponent;
    }

    public SelectRosterCharacter Opponent { get; }

    public int OpponentPalette(SelectPortraits portraits) =>
        CampaignLineup.SelectPalette(portraits, 0, startup.Configuration.GetFlag("Arcade", "AI.RandomColor"), random);

    public ScreenpackStagePortrait SelectStage(SelectRoster roster)
    {
        var assigned = Opponent.AssignedStages;
        if (assigned.Count > 0)
            return ScreenpackStagePortrait.Load(startup, assigned[stageBags.NextIndex("opponent", assigned.Count, random)]);

        var included = roster.Stages.Where(stage => stage.IncludeStage == 1 && !stage.Hidden).ToArray();
        if (included.Length == 0)
            throw new InvalidDataException("Bonus Games has no included stage.");
        return ScreenpackStagePortrait.Load(startup,
            included[stageBags.NextIndex("included", included.Length, random)].DefinitionPath);
    }
}
