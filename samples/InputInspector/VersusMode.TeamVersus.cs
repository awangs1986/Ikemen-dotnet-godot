using System;
using Ikemen.Core;
using Ikemen.Godot;

public partial class VersusMode
{
    private (LocalVersusFlow.Mode Mode, LocalVersusFlow.Selection Selection)? teamVersusRound;

    private void OpenTeamVersus(LocalVersusFlow.Mode mode, LocalVersusFlow.Selection? previous = null)
    {
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        teamVersusRound = null;
        screenpackMatchNumber = 1;
        screenpackMenu!.Hide();
        var selectionRandom = demoSelection!.LocalSelection;
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        localVersus = new(Startup, devices, ScreenpackSelectLayout.Load(Startup), new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic), (selection, loaded) => LaunchTeamVersus(mode, selection, loaded),
            selectionRandom.RandomState, mode, previous: previous, synchronizedVersus: selectionRandom, returnFromVersus: selection => OpenTeamVersus(mode, selection),
            playVersusMusic: () => music.PlayMotif("vs", selectionRandom),
            prepareMatch: choice => PrepareLocalVersus(choice, mode), selectionAssets: SelectionAssets(Startup),
            openLoadingStoryboard: OpenSkippedVersusLoadingStoryboard);
    }

    private void LaunchTeamVersus(LocalVersusFlow.Mode mode, LocalVersusFlow.Selection selection, QuickVersusMatch? loaded)
    {
        localVersus?.Dispose();
        localVersus = null;
        teamVersusRound = (mode, selection);
        // The motif voices outlive menu pages. Cut them at handoff, not when VS preloading starts.
        if (mode == LocalVersusFlow.Mode.TeamVersus) screenpackMenu?.StopCues();
        StartLoadedBattle(loaded ?? PrepareLocalVersus(selection, mode)(default), isDemo: false,
            modeName: mode == LocalVersusFlow.Mode.VersusCoop ? "versuscoop" : "versus", teams: selection);
    }
}
