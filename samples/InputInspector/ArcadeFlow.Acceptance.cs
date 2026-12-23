using System;
using Ikemen.Core;

internal sealed partial class ArcadeFlow
{
    internal bool IsPresentingVersus => page == Page.Versus && versus is not null;

    private bool enteredVersus;
    private bool launchedBattle;
    private int? cancelledVersusStage;
    internal (int[][][] Selected, int SelectedStage)? LastSubmittedAcceptanceSelection { get; private set; }

    private bool ObservesPreBattleVersusCancel =>
        UsesLocalSingleArcade && !launchedBattle && !gameplayOptions.LoadDuringVersus;

    // Only called by the opt-in headless startup-clock diagnostic. The cursor,
    // random preview and committed choice can all refer to different entries.
    internal object? ReadSelectionEvidence()
    {
        if (!UsesLocalSingleArcade) return null;
        // LaunchFight can release the VS view while the outgoing refresh still
        // belongs to VS. Its final counter and fade direction remain available.
        if (IsPresentingVersus || page == Page.Battle)
            return new { counter = versusTicks, fadeOutStarted = versusExit != VersusExit.None };
        if (page != Page.Selection || teamMenu is not null) return null;

        var position = cursor.Position;
        int index = position.Row * grid.Settings.Columns + position.Column;
        var cell = cursor.Cell;
        var member = cell.IsRandom ? characterPreview.Fighter
            : cell.CharacterId is int id ? cells[id] : null;
        var palette = paletteSelection?.State;
        return new
        {
            cell = index, selX = position.Column, selY = position.Row, cell.IsRandom, cell.IsEmpty,
            memberInitialized = rosterEntered, hoverRef = Reference(member),
            candidateRef = Reference(paletteSelection?.Candidate),
            palettePhase = palette?.Phase.ToString(), previewPalette = palette?.PreviewPalette,
            confirmedPalette = palette?.ConfirmedPalette,
            pickedRef = Reference(confirmedRosterChoice?.Fighter), pickedPal = confirmedRosterChoice?.Palette,
            exit = rosterExit?.Kind.ToString()
        };

        int? Reference(SelectRosterCharacter? character) =>
            character?.DefinitionPath is { } path ? FindAcceptanceCharacterRef(path) : null;
    }

    internal (string Group, string Mode, int[][][] Selected, int SelectedStage)? ObserveAcceptanceSelection()
    {
        if (mode != Mode.Arcade || OnlineCoop) return null;

        // In start.lua the roster and intro keep their picks in Lua tables.
        // launchFight first clears the engine selection, then f_setStage writes the stage.
        if ((page is Page.Selection or Page.Intro) && (!enteredVersus || cancelledVersusStage.HasValue))
            return ("title_info", "arcade", [[], []], cancelledVersusStage ?? -1);

        if ((requestedVersusExit == VersusExit.Selection && !ObservesPreBattleVersusCancel) ||
            ReadAcceptanceVersusStage() is not { } stage)
            return null;

        // With background loading, f_selectVersus submits sides that have no order
        // selection before its first refresh. Otherwise submission follows the VS loop.
        if (!gameplayOptions.LoadDuringVersus)
            return ("title_info", "arcade", [[], []], stage);
        if (matchLoading is null) return null;

        return ReadAcceptanceFightSelection(campaign!.Current!, stage) is { } submitted
            ? ("title_info", "arcade", submitted.Selected, submitted.SelectedStage) : null;
    }

    private (int[][][] Selected, int SelectedStage)? ReadAcceptanceFightSelection(ArcadeEncounter encounter, int stage)
    {
        int player = FindAcceptanceCharacterRef(encounter.Player);
        int opponent = FindAcceptanceCharacterRef(encounter.Opponent);
        if (player < 0 || opponent < 0) return null;
        return ([[[player, selectedPalette]], [[opponent, encounter.OpponentPalette]]], stage);
    }

    private int? ReadAcceptanceVersusStage()
    {
        if (!IsPresentingVersus ||
            campaign?.Current is not { PlayerTeam: null, OpponentTeam: null } encounter ||
            !stageNumbers.TryGetValue(encounter.Stage, out int stage))
            return null;

        int matchingStages = 0;
        foreach (var entry in roster.Stages)
            if (entry.DefinitionPath.Equals(encounter.Stage, StringComparison.OrdinalIgnoreCase))
                matchingStages++;
        return matchingStages == 1 ? stage : null;
    }

    private int FindAcceptanceCharacterRef(string definitionPath)
    {
        int reference = -1;
        for (int i = 0; i < rosterCharacters.Count; i++)
        {
            var entry = rosterCharacters[i];
            if (!string.Equals(entry.DefinitionPath, definitionPath, StringComparison.OrdinalIgnoreCase)) continue;
            // Excluded rows in the original follow the padded character grid.
            // Repeated definitions lose their row identity in the encounter paths.
            if (entry.Kind != SelectRosterEntryKind.Character || entry.Excluded || reference >= 0) return -1;
            reference = i;
        }
        return reference;
    }
}
