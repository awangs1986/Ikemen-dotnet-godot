// Ikemen GO v1.0.0 external/script/main.lua bonus and default.lua standalone match loop.
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class VersusMode
{
    private BonusGame? bonus;
    private LocalVersusFlow.Selection? bonusRound;

    private void OpenBonus(SelectRosterCharacter opponent)
    {
        bonus = new(Startup, opponent, demoSelection!.LocalSelection);
        OpenBonusSelection(null);
    }

    private void OpenBonusSelection(LocalVersusFlow.Selection? previous)
    {
        PreserveLocalSelectionRandomState();
        battle?.Dispose();
        battle = null;
        modeWinCounts = default;
        screenpackMatchNumber = 1;
        screenpackMenu!.Hide();
        var layout = ScreenpackSelectLayout.Load(Startup);
        bool remappedInput = previous is null && menuPlayer == 2 && titleFades.Leave is { Time: <= 1, Animation: < 0 };
        var selectionRandom = demoSelection!.LocalSelection;
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, () => ShowTitle(PlayDemoTitleMusic), (choice, _) => LaunchBonus(choice), selectionRandom.RandomState,
            LocalVersusFlow.Mode.Bonus, menuPlayer, previous: previous, remappedMenuInput: remappedInput, bonus: bonus,
            synchronizedVersus: selectionRandom, selectionAssets: SelectionAssets(Startup));
    }

    private void LaunchBonus(LocalVersusFlow.Selection choice)
    {
        localVersus?.Dispose();
        localVersus = null;
        bonusRound = choice;
        var opponent = choice.Second.Fighter;
        var flags = Selected(choice);
        flags["-p1.input"] = menuPlayer.ToString(CultureInfo.InvariantCulture);
        flags["-p2.ai"] = (opponent.Ai ?? gameplayOptions.Get(DesktopGameplayOption.Difficulty)).ToString(CultureInfo.InvariantCulture);
        if (opponent.Time is { } time) flags["-time"] = time.ToString(CultureInfo.InvariantCulture);
        var match = QuickVersusMatch.Load(Startup, flags, default, new MatchModeContext(1, 2) { Name = "bonus" },
            combatParameters: null, musicOverrides: choice.MusicOverrides);
        HideMenu();
        battle = new VersusBattle(this, Startup, match, devices, displayHud: true,
            player1WinsRequired: opponent.Rounds, allowOpponentInput: false, battleSeed: demoSelection!.RngState,
            preMatchTime: completedSessionFrames, music: music, screenpackAssets: screenpackAssets, debugState: fightDebugState);
    }

    private void SettleBonus(VersusBattle finished)
    {
        // default.lua finishes each standalone match before the selection loop starts again.
        var stats = new CampaignRunStatistics(Startup, "bonus", defaultRanking: "");
        int winner = finished.WinnerTeam ?? 0;
        stats.RecordMatch(winner, finished.ElapsedMatchTicks, finished.OpponentRoundsWon, (int)finished.RecordedScores.Player1);
        try
        {
            stats.FinishPublished(winner == 1, bonusRound!.First.Fighter.DefinitionPath!, gameplayOptions.Get(DesktopGameplayOption.Difficulty));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning(error.Message);
        }
        OpenBonusSelection(bonusRound);
    }
}
