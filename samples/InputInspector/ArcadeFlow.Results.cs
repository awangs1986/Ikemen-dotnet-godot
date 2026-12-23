using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

internal sealed partial class ArcadeFlow
{
    private readonly SelectRoster roster;
    private CampaignRunStatistics? campaignStatistics;
    private string? campaignFighter;
    private ArcadeTeam? lastBattleTeam;
    private (ScreenpackMatchResults Layout, GodotScreenpackResults View)? results;
    private bool resultPose, cancelResults;
    private TimeAttackRanking? ranking;
    private MatchMotifActivity? rankingActivity;
    private DesktopStoryboardSequence? postMatchStoryboards;
    private (TwoPlayerInputFrame Sample, InputBits Pressed) endingRefresh;
    internal BehaviorAcceptanceRun.RankingObservation? AcceptanceRanking => ranking?.Observe();

    private bool IsTimeAttack => mode == Mode.TimeAttack;
    private string RankingMode => mode switch
    {
        Mode.TeamCoop => OnlineCoop ? "netplayteamcoop" : "teamcoop",
        Mode.TimeAttack => "timeattack",
        _ => "arcade",
    };
    private string RankingDefault => IsTimeAttack ? "time" : "score";
    private bool Cleared => campaign!.State == ArcadeCampaignState.Cleared;

    private bool ShowCampaignResults(VersusBattle battle)
    {
        var statistics = campaignStatistics!;
        var layout = IsTimeAttack
            ? ScreenpackMatchResults.LoadTimeAttack(startup, statistics.ElapsedTicks, statistics.WouldRank(Cleared))
            : ScreenpackMatchResults.LoadArcade(startup, statistics, Cleared, OnlineCoop ? RankingMode : "arcade");
        if (layout is null) return false;

        settledBattle = battle;
        battle.SetMenuPaused(true);
        battle.OpenPostMatchOverlay(layout.CharacterSounds);
        var surface = openSurface(layout.Background);
        surface.Name = IsTimeAttack ? "TimeAttackResults" : "ArcadeWinScreen";
        results = (layout, new(surface, screenpackAssets, layout, playThemeCue));
        battle.SetResultsScriptState(active: true);
        resultPose = cancelResults = false;
        page = Page.Result;
        PlayPostMatchMusic("results");
        return true;
    }

    private bool AdvancePostMatchScreens(TwoPlayerInputFrame? synchronizedInput = null, InputBits pressed = InputBits.None,
        int? sessionClock = null)
    {
        switch (page)
        {
            case Page.Result:
                AdvanceCampaignResults(synchronizedInput, pressed, sessionClock);
                return true;
            case Page.Ending:
                var closingPress = InputBits.None;
                var previousEndingRefresh = endingRefresh;
                bool localEnding = synchronizedInput is null && UsesLocalArcadeSelection;
                if (localEnding)
                {
                    var current = devices.SampleMenu(0);
                    var prior = previousEndingRefresh.Sample;
                    closingPress = (current.Player1 & ~prior.Player1) | (current.Player2 & ~prior.Player2);
                    endingRefresh = (current, closingPress);
                }
                if (!AdvanceStoryboards())
                    ShowRanking(localEnding ? previousEndingRefresh : null, closingPress);
                return true;
            case Page.Ranking:
                if (synchronizedInput is { } sample ? ranking!.Advance(sample, pressed) : ranking!.Advance())
                {
                    ranking = null;
                    ShowClosingStoryboards();
                }
                return true;
            case Page.Credits:
                if (!AdvanceStoryboards()) close();
                return true;
            default:
                return false;
        }

        bool AdvanceStoryboards()
        {
            if (synchronizedInput.HasValue) postMatchStoryboards!.HandlePress(pressed);
            return postMatchStoryboards!.Advance();
        }
    }

    private bool HandlePostMatchPress(InputEvent input)
    {
        if (page == Page.Result)
        {
            var keys = ScreenpackMenuKeys.ParseMask(results!.Value.Layout.CancelKeys);
            if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false } || devices.MatchesPress(input, keys))
                cancelResults = true;
            return true;
        }
        if (page == Page.Ranking)
        {
            ranking!.HandlePress(input);
            return true;
        }
        if (page is not (Page.Ending or Page.Credits)) return false;
        postMatchStoryboards!.HandleInput(input);
        return true;
    }

    private void AdvanceCampaignResults(TwoPlayerInputFrame? synchronizedInput, InputBits pressed, int? sessionClock)
    {
        var layout = results!.Value.Layout;
        if (synchronizedInput is { } sample)
        {
            settledBattle!.StepPostMatch(sample, layout.CharacterSounds);
            cancelResults = (pressed & ScreenpackMenuKeys.ParseMask(layout.CancelKeys)) != 0;
        }
        else
        {
            // The original System.action runs before the motif's results step. The
            // pose change belongs to the next actor pass, and the final UI pass
            // still has an actor sample even when it closes the results screen.
            settledBattle!.StepPostMatch(layout.CharacterSounds, sessionClock, afterMotif: UsesLocalArcadeSelection && mode is (Mode.TeamArcade or Mode.TimeAttack));
        }
        var battle = settledBattle!;
        if (!StepCampaignResults(cancelResults))
        {
            cancelResults = false;
            battle.CommitLocalMotifObservation();
            return;
        }

        var next = FinishCampaignResults();
        battle.CommitLocalMotifObservation();
        if (next is { } resume) FinishSettledBattle(battle, resume);
    }

    private bool StepCampaignResults(bool cancel)
    {
        var (layout, view) = results!.Value;
        if (!resultPose && view.Tick >= layout.StateTime)
        {
            settledBattle!.PresentResultsStates(layout);
            resultPose = true;
        }
        return view.Advance(cancel);
    }

    private Action? FinishCampaignResults()
    {
        settledBattle!.SetResultsScriptState(active: false);
        results = null;
        if (campaign!.State != ArcadeCampaignState.Continue) return Advance;
        ShowContinue();
        return null;
    }

    private void FinishCampaign()
    {
        if (!IsTimeAttack && Cleared && ScreenpackStoryboard.ArcadeEndingPath(startup, campaignFighter!) is { } ending)
        {
            var surface = openSurface(null);
            surface.Name = "ArcadeEnding";
            postMatchStoryboards = new(surface, startup, music, devices, [ending], SelectClosingMusic,
                stepOnLoad: UsesLocalArcadeSelection);
            page = Page.Ending;
            if (postMatchStoryboards.Advance())
            {
                if (UsesLocalArcadeSelection) endingRefresh = (devices.SampleMenu(0), InputBits.None);
                return;
            }
        }
        ShowRanking();
    }

    private void ShowRanking((TwoPlayerInputFrame Sample, InputBits Pressed)? priorRefresh = null,
        InputBits firstRefreshPress = InputBits.None)
    {
        var run = campaignStatistics!;
        int difficulty = gameplayOptions.Get(DesktopGameplayOption.Difficulty);
        PublishedRankingPlacement result;
        try
        {
            result = lastBattleTeam is { } team
                ? run.FinishPublished(Cleared, team.Members.Select(member => member.DefinitionPath).ToArray(), team.Mode, difficulty)
                : run.FinishPublished(Cleared, campaignFighter!, difficulty);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning(error.Message);
            ShowClosingStoryboards();
            return;
        }
        if (result.Place <= 0)
        {
            ShowClosingStoryboards();
            return;
        }

        var surface = openSurface("hiscorebg");
        surface.Name = IsTimeAttack ? "TimeAttackRanking" : "ArcadeRanking";
        ranking = new(surface, startup, devices, screenpackAssets, result.Ranking,
            result.Place, roster, playThemeCue, name =>
            {
                try { run.SaveName(result.Place, name); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    GD.PushWarning(error.Message);
                }
            },
            new ScreenpackTimeAttackRanking(startup, RankingMode, RankingDefault),
            readPreviousRefresh: UsesLocalArcadeSelection, activity: rankingActivity);
        page = Page.Ranking;
        if (arcadeSelection is { } selection) music.PlayMotif("hiscore", selection, clearWhenUndefined: true);
        else music.PlayMotif("hiscore", clearWhenUndefined: true);
        // The last ending refresh feeds the first ranking step. The ending's
        // terminal step doesn't refresh, so this refresh's input belongs to ranking.
        if (priorRefresh is { } prior) ranking.SeedOpeningInput(prior.Sample, prior.Pressed, firstRefreshPress);
        // The campaign runs its first ranking step before refreshing the screen.
        if (UsesLocalArcadeSelection && ranking.Advance())
        {
            ranking = null;
            ShowClosingStoryboards();
        }
    }

    private void ShowClosingStoryboards()
    {
        var paths = ScreenpackStoryboard.ClosingPaths(startup, Cleared, continueLayout.SeparateGameOver).ToArray();
        if (paths.Length == 0)
        {
            close();
            return;
        }
        var surface = openSurface(null);
        surface.Name = "CampaignClosingStoryboards";
        postMatchStoryboards = new(surface, startup, music, devices, paths, SelectClosingMusic,
            stepOnLoad: UsesLocalArcadeSelection);
        page = Page.Credits;
        if (!postMatchStoryboards.Advance()) close();
    }

    private Func<StoryboardScene, BackgroundMusicTrack?>? SelectClosingMusic =>
        arcadeSelection is { } selection ? selection.ChooseStoryboardMusic : null;
}
