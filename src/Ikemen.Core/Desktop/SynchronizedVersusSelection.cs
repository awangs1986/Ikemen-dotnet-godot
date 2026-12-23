// Ikemen GO v1.0.0 start.lua f_selectMenu, f_setStage and main.lua enterSyncedNetplayMenu.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>Tracks the random previews and shuffle bags of a selection session.</summary>
public sealed class SynchronizedVersusSelection
{
    private readonly CombatRandom random;
    private readonly StageShuffleBags<int> stageBag = new();
    private readonly RosterCharacterPreview[] characterPreviews;
    private readonly Dictionary<int, RosterShuffleBag> palettes = new();
    private readonly Dictionary<int, RosterRandomPreview> palettePreviews = new();
    private readonly Dictionary<(int Side, int Player), RosterCharacterPreview> teammates = new();

    public SynchronizedVersusSelection() : this(new CombatRandom(1)) { }

    internal CombatRandom SharedRandom => random;
    public int RandomState => random.State;
    internal int LastStageShuffleIndex
    {
        get => stageBag.LastIndex;
        set => stageBag.LastIndex = value;
    }


    internal SynchronizedVersusSelection(CombatRandom random)
    {
        this.random = random;
        characterPreviews = [new(random), new(random)];
    }

    /// <summary>Applies the next session seed while retaining the remaining menu draws.</summary>
    public void Reseed(int seed) => random.Reseed(seed);

    /// <summary>The persistent character preview for one side of this selection session.</summary>
    public RosterCharacterPreview CharacterPreview(int side) => characterPreviews[side - 1];

    private RosterCharacterPreview CharacterPreview(int side, int player)
    {
        if (player == 0 || player == side) return CharacterPreview(side);
        if (!teammates.TryGetValue((side, player), out var preview))
            teammates.Add((side, player), preview = CharacterPreview(side).CreateTeammate());
        return preview;
    }

    /// <summary>Advances the hovering player's random character preview by one selection tick.</summary>
    public (SelectRosterCharacter? Fighter, bool Refreshed) AdvanceCharacterPreview(int side,
        IReadOnlyList<SelectRosterCharacter> roster, IReadOnlySet<int>? reservedRows, int switchTime, int player = 0)
    {
        var preview = CharacterPreview(side, player);
        bool refreshed = preview.Advance(roster, reservedRows, switchTime);
        return (preview.Fighter, refreshed);
    }

    /// <summary>Starts the next team member with a fresh preview without refilling the shuffle bag.</summary>
    public void CompleteRandomCharacterPick(int side, int player = 0) => CharacterPreview(side, player).Reset();

    /// <summary>Opens a palette panel with a per-player preview and one shared bag for the roster entry.</summary>
    public RosterPaletteSelection OpenPalette(int side, SelectRosterCharacter character, ScreenpackSelectPlayerLayout style,
        IEnumerable<int> available, int button, Func<int, int> mapButton, int player = 0)
    {
        // start.lua f_getPlayerNo and f_palMenu: P1 and P2 on a cooperative
        // side have separate cursors, even when drawing from the same character.
        if (player == 0) player = side;
        if (!palettePreviews.TryGetValue(player, out var preview))
            palettePreviews.Add(player, preview = new RosterRandomPreview());
        if (!palettes.TryGetValue(character.SourceLine, out var bag))
            palettes.Add(character.SourceLine, bag = new RosterShuffleBag());
        var menu = style.PaletteMenu;
        return new(menu.Mode, available, button, mapButton, preview,
            choices => bag.Draw(choices, RandomIndex), menu.RandomSwitchTime, menu.RandomApplyPalette,
            style.PrimaryPortrait.ApplyPalette || style.SecondaryPortrait.ApplyPalette);
    }

    /// <summary>Menu music and stage selection consume the same stream, even if an authored track is absent.</summary>
    public BackgroundMusicTrack? ChooseMusic(BackgroundMusic music, string scope) => music.Select(scope, random);

    /// <summary>Chooses the track when its storyboard scene begins.</summary>
    public BackgroundMusicTrack? ChooseStoryboardMusic(StoryboardScene scene) =>
        scene.MusicCandidates is { } authored ? authored.Select("", random) : scene.Music;

    /// <summary>Resolves the confirmed stage after the selection screen ends.</summary>
    public ScreenpackStagePortrait? ConfirmStage(ScreenpackStageSelection selection) => selection.Confirm(random, stageBag);

    private int RandomIndex(int count) => random.Range(0, count - 1);
}
