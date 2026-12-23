// Ikemen GO v1.0.0 start.lua f_randomChar, f_shuffleTable and f_selectMenu.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>Tracks one cursor's current random character and remaining shuffle draws.</summary>
public sealed class RosterCharacterPreview
{
    private readonly RosterRandomPreview preview = new();
    private readonly RosterShuffleBag choices;
    private readonly CombatRandom random;

    public RosterCharacterPreview(int seed) : this(new CombatRandom(seed)) { }

    internal RosterCharacterPreview(CombatRandom random) : this(random, new()) { }

    private RosterCharacterPreview(CombatRandom random, RosterShuffleBag choices) =>
        (this.random, this.choices) = (random, choices);

    // f_randomChar indexes its bag by side, but start.c[player] owns the
    // preview and its countdown. A teammate must not restart the first cursor.
    internal RosterCharacterPreview CreateTeammate() => new(random, choices);

    public SelectRosterCharacter? Fighter { get; private set; }

    /// <summary>Advances the preview one tick while the cursor is on a random cell.</summary>
    public bool Advance(IReadOnlyList<SelectRosterCharacter> roster, IReadOnlySet<int>? reservedRows, int switchTime)
    {
        bool refreshed = preview.Advance(switchTime, () => choices.Draw(
            roster.Where(character => reservedRows?.Contains(character.SourceLine) != true).Select(character => character.SourceLine),
            count => random.Range(0, count - 1)));
        Fighter = preview.Value is int line ? roster.FirstOrDefault(character => character.SourceLine == line) : null;
        return refreshed;
    }

    /// <summary>Chooses the select music on the same stream as the next shuffle draw.</summary>
    public BackgroundMusicTrack? ChooseMusic(BackgroundMusic music, string scope) => music.Select(scope, random);

    /// <summary>Requires a new draw when the next pick begins, without refilling the bag.</summary>
    public void Reset()
    {
        preview.Reset();
        Fighter = null;
    }
}
