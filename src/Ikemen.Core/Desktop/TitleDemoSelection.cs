// Ikemen GO v1.0.0 external/script/main.lua f_demoStart and f_getUniquePalette.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public sealed record TitleDemoMatch(string Player1, int Palette1, string Player2, int Palette2, string Stage);

/// <summary>Draws successive idle demos from the title's random roster and normally included stages.</summary>
public sealed class TitleDemoSelection
{
    private readonly DesktopStartupPlan startup;
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly SelectRosterCharacter[] characters;
    private readonly string[] stages;
    private readonly CombatRandom random;
    private SynchronizedVersusSelection? localSelection;
    private readonly StageShuffleBags<string> stageBags = new();
    private readonly Dictionary<string, IReadOnlyList<int>> palettes = new(StringComparer.OrdinalIgnoreCase);

    public TitleDemoSelection(DesktopStartupPlan startup, int seed)
        : this(startup, seed, seed is > 0 and < int.MaxValue ? SelectRoster.LoadIfAvailable(startup) : null) { }

    /// <summary>Uses the roster prepared while the desktop Screenpack was loading.</summary>
    public TitleDemoSelection(DesktopStartupPlan startup, int seed, SelectRoster? roster)
        : this(startup, seed, roster, null) { }

    /// <summary>Reuses selectable palettes from artwork registered during synchronous startup.</summary>
    public TitleDemoSelection(DesktopStartupPlan startup, int seed, SelectRoster? roster,
        ScreenpackSelectionAssets? selectionAssets)
    {
        if (seed <= 0 || seed >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(seed));
        this.startup = startup;
        this.selectionAssets = selectionAssets;
        characters = roster?.RandomCandidates.ToArray() ?? [];
        stages = roster?.Stages.Where(stage => stage.IncludeStage == 1).Select(stage => stage.DefinitionPath).ToArray() ?? [];
        random = new(seed);
    }

    public bool CanStart => characters.Length > 0 && stages.Length > 0;

    /// <summary>The current seed, including the roster and stage draws, for the next combat tick.</summary>
    public int RngState => random.State;

    /// <summary>Shares the desktop title's stream and retains the local roster and stage shuffle bags.</summary>
    public SynchronizedVersusSelection LocalSelection => localSelection ??= new(random);

    /// <summary>Continues the demo stream at the completed fight's state while retaining stage order.</summary>
    public void ResumeFromMatch(int state)
    {
        if (state <= 0 || state >= int.MaxValue) throw new ArgumentOutOfRangeException(nameof(state));
        random.Reseed(state);
    }

    /// <summary>Reads motif music on the same stream used by the previous fight and next demo.</summary>
    public BackgroundMusicTrack? ChooseMusic(BackgroundMusic motif, string scope) => motif.Select(scope, random);

    public TitleDemoMatch Next()
    {
        if (!CanStart) throw new InvalidOperationException("The title demo requires a playable fighter and a stage.");

        int first = random.Range(0, characters.Length - 1);
        string player1 = characters[first].DefinitionPath!;
        int palette1 = DrawPalette(player1, null);
        int second = random.Range(0, characters.Length - 1);
        string player2 = characters[second].DefinitionPath!;
        int palette2 = DrawPalette(player2, first == second ? palette1 : null);
        return new(player1, palette1, player2, palette2, stageBags.Next("includeStage", stages, random));
    }

    private int DrawPalette(string definition, int? used)
    {
        if (!palettes.TryGetValue(definition, out var available))
            palettes[definition] = available = (selectionAssets?.Character(definition) ??
                SelectPortraits.Load(startup, definition)).AvailablePalettes;
        var choices = used is not null && available.Count > 1
            ? available.Where(palette => palette != used).ToArray()
            : available;
        return choices[random.Range(0, choices.Count - 1)];
    }
}
