using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class VersusMode
{
    private SurvivalCampaign? survival;
    private (ScreenpackMatchResults Layout, GodotScreenpackResults View, VersusBattle Owner)? survivalResults;
    private bool cancelSurvivalResults, survivalResultPose;
    private CampaignRunStatistics? survivalStatistics;
    private bool survivalCleared;
    private SelectRoster? survivalObservationRoster;
    private CampaignRunStatistics? survivalRollbackStatistics;
    private Action? resumeAfterSurvivalRollback;

    private void OpenSurvival(bool cooperative)
    {
        screenpackMatchNumber = 1;
        var synchronizedPlan = playingReplay?.Startup ?? netplay?.Startup;
        var plan = synchronizedPlan ?? Startup;
        bool synchronized = synchronizedPlan is not null;
        var layout = ScreenpackSelectLayout.Load(plan);
        var mode = synchronized ? LocalVersusFlow.Mode.NetplaySurvivalCoop
            : cooperative ? LocalVersusFlow.Mode.SurvivalCoop : LocalVersusFlow.Mode.Survival;
        Action close = synchronized ? ReturnToSynchronizedServer : ShowTitle;
        int seed = playingReplay?.Sync.Seed ?? netplay?.Timing.Seed ?? demoSelection!.RngState;
        var selectionRandom = playingReplay?.VersusSelection ?? netplay?.VersusSelection ?? demoSelection!.LocalSelection;
        // Music, slots and both cooperative cursors share the synchronized stream.
        music.PlayMotif("select", selectionRandom, clearWhenUndefined: true);
        if (synchronized) seed = selectionRandom.RandomState;
        screenpackMenu!.Hide();
        localVersus = new(plan, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, close, launch: null, seed, mode,
            selectionController: cooperative ? null : menuPlayer,
            launchCampaign: choice => LaunchSelectedSurvival(choice, cooperative, close, selectionRandom.RandomState, synchronizedPlan),
            synchronizedVersus: selectionRandom, selectionAssets: SelectionAssets(plan));
    }

    private void LaunchSelectedSurvival(LocalVersusFlow.CampaignSelection choice, bool cooperative, Action close,
        int seed, DesktopStartupPlan? synchronizedPlan)
    {
        survivalObservationRoster = synchronizedPlan is null && Acceptance is { CaptureOpening: true }
            ? localVersus?.ActiveSelectionRoster : null;
        localVersus?.Dispose();
        localVersus = null;
        var members = choice.Members.Select(member => (member.Fighter, member.Palette)).ToArray();
        survival = synchronizedPlan is not null
            ? SurvivalCampaign.OpenNetplaySelected(synchronizedPlan, members, choice.Format, choice.OpponentFormat,
                choice.OpponentSize, choice.Stage, seed)
            : SurvivalCampaign.OpenFromStageMenu(Startup, members, choice.Format, choice.OpponentFormat,
                choice.OpponentSize, choice.StageMenu, demoSelection!.LocalSelection, cooperative);
        if (synchronizedPlan is null) survivalStatistics = new(Startup, survival.ModeName, defaultRanking: "win");
        if (survival.Current is null) close();
        else LaunchSurvivalFight(survival);
    }

    private void LaunchSurvivalFight(SurvivalCampaign campaign, int? preMatchTime = null)
    {
        int controller = campaign.IsCooperative ? 1 : menuPlayer;
        var combatParameters = playingReplay is null && netplay is null ? LocalCombatParameters : null;
        var match = campaign.LoadBattle(controller, modeWinCounts, combatParameters);
        screenpackMatchNumber = campaign.MatchNumber;
        if (playingReplay is not null)
        {
            StartReplayBattle(match);
            return;
        }
        if (netplay is not null)
        {
            StartNetplayBattle(match, preMatchTime: preMatchTime);
            return;
        }
        HideMenu();
        battle = new VersusBattle(this, Startup, match, devices, displayHud: true, allowOpponentInput: false,
            menuButtons: InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S,
            battleSeed: campaign.RngState, preMatchTime: preMatchTime ?? completedSessionFrames, music: music,
            screenpackAssets: screenpackAssets,
            debugState: fightDebugState);
        if (Acceptance is { CaptureOpening: true } observer)
        {
            battle.BeginSurvivalUiClock(completedSessionFrames, preMatchTime.HasValue);
            observer.ObserveSurvivalSelection(campaign, survivalObservationRoster);
        }
    }

    private void SettleSurvival()
    {
        var finished = battle!;
        var campaign = survival!;
        var synchronizedPlan = playingReplay?.Startup ?? netplay?.Startup;
        bool synchronized = synchronizedPlan is not null;
        int winner = finished.WinnerTeam ?? throw new InvalidOperationException("Survival match ended without a result.");
        if (!synchronized)
        {
            // Survival progresses by match victory, but the original ranking counts StatsLog.WinSide.
            // Turns can award both sides a round on a draw, leaving a match victor but no ranked winner.
            int rankedSide = finished.RankedResultSide ??
                throw new InvalidOperationException("Survival statistics require a completed match.");
            survivalStatistics!.RecordMatch(rankedSide, finished.ElapsedMatchTicks, finished.OpponentRoundsWon,
                (int)finished.RecordedScores.Player1);
        }
        if (finished.RecordSurvivalResult(campaign))
        {
            int nextGameTime = finished.GameTime;
            finished.CompleteOfflineMotifPass();
            finished.ObserveSurvivalHandoff(settled: true);
            finished.Dispose();
            battle = null;
            if (synchronized) SynchronizeNextSurvivalFight(campaign);
            // The handoff carries the script clock. KO slowdown can spend extra presentation frames.
            else LaunchSurvivalFight(campaign, preMatchTime: nextGameTime);
            return;
        }

        var plan = synchronizedPlan ?? Startup;
        var layout = synchronized
            ? ScreenpackMatchResults.LoadSurvival(plan, campaign.MatchesWon, lost: winner != 1, online: true)
            : ScreenpackMatchResults.LoadSurvivalRun(plan, campaign.ModeName, survivalStatistics!, campaign.MatchNumber,
                lost: winner != 1, out survivalCleared);
        if (layout is null)
        {
            finished.CompleteOfflineMotifPass();
            finished.ObserveSurvivalHandoff(settled: true);
            CloseSurvival();
            return;
        }

        ShowSurvivalResults(finished, layout);
        finished.CompleteOfflineMotifPass();
        finished.ObserveSurvivalHandoff(settled: false);
    }

    private void SynchronizeNextSurvivalFight(SurvivalCampaign campaign)
    {
        SynchronizeCampaignAfterMatch(seed =>
        {
            campaign.AdvanceAfterSynchronization(seed);
            // The next battle marker immediately follows this seed exchange, with no intervening menu frames.
            int? preMatchTime = netplay is { UsesRollback: true } session ? session.Timing.PreMatchTime : null;
            LaunchSurvivalFight(campaign, preMatchTime);
        });
    }

    private bool? BeginSurvivalRollbackSettlement(VersusBattle finished)
    {
        var campaign = survival!;
        var plan = netplay!.Startup;
        int winner = finished.WinnerTeam ?? throw new InvalidOperationException("Survival match ended without a result.");
        var statistics = survivalRollbackStatistics ??= new(plan, campaign.ModeName, defaultRanking: "win");
        statistics.RecordMatch(winner, finished.ElapsedMatchTicks, finished.OpponentRoundsWon, (int)finished.RecordedScores.Player1);
        if (finished.RecordSurvivalResult(campaign))
        {
            resumeAfterSurvivalRollback = () => SynchronizeNextSurvivalFight(campaign);
            return null;
        }

        var layout = ScreenpackMatchResults.LoadOnlineSurvival(plan, statistics, campaign.MatchNumber,
            lost: winner != 1, out bool cleared);
        resumeAfterSurvivalRollback = () => FinishSurvivalRollbackRun(campaign, plan, statistics, cleared);
        if (layout is null) return null;
        ShowSurvivalResults(finished, layout);
        return layout.CharacterSounds;
    }

    private bool? AdvanceSurvivalRollbackResults(InputBits pressed)
    {
        var layout = survivalResults!.Value.Layout;
        bool cancel = (pressed & ScreenpackMenuKeys.ParseMask(layout.CancelKeys)) != 0;
        // The rollback driver has already stepped the actors for this confirmed input.
        return StepSurvivalResults(cancel) ? null : layout.CharacterSounds;
    }

    private void CompleteSurvivalRollbackSettlement(VersusBattle finished)
    {
        var resume = resumeAfterSurvivalRollback ?? throw new InvalidOperationException("Survival has no confirmed outcome.");
        resumeAfterSurvivalRollback = null;
        survivalResults = null;
        modeWinCounts = finished.WinCounts;
        finished.Dispose();
        battle = null;
        resume();
    }

    private void FinishSurvivalRollbackRun(SurvivalCampaign campaign, DesktopStartupPlan plan,
        CampaignRunStatistics statistics, bool cleared)
    {
        screenpackMatchNumber = -1;
        SynchronizeCampaignAfterMatch(_ =>
        {
            var team = campaign.PlayerTeam;
            try
            {
                statistics.Finish(cleared, team.Members.Select(member => member.DefinitionPath).ToArray(), team.Mode,
                    new DesktopGameplayOptions(plan).Get(DesktopGameplayOption.Difficulty));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                GD.PushWarning(error.Message);
            }
            ReturnToSynchronizedServer();
        });
    }

    private void ShowSurvivalResults(VersusBattle finished, ScreenpackMatchResults layout)
    {
        finished.OpenPostMatchOverlay(layout.CharacterSounds);
        finished.SetMenuPaused(true);
        var surface = MenuSurface(layout.Background);
        surface.Name = "SurvivalResults";
        survivalResults = (layout, new(surface, screenpackAssets!, layout, screenpackMenu!.PlayCue), finished);
        finished.SetResultsScriptState(active: true);
        survivalResultPose = cancelSurvivalResults = false;
        if (finished.UsesRollback || netplay is null && playingReplay is null) finished.PlayPostMatchMusic("results");
        else music.PlayMotif("results");
    }

    private void AdvanceSurvivalResults(TwoPlayerInputFrame? recordedInput = null, InputBits pressed = InputBits.None)
    {
        var layout = survivalResults!.Value.Layout;
        if (recordedInput is { } input)
        {
            battle!.StepPostMatch(input, layout.CharacterSounds);
            cancelSurvivalResults = (pressed & ScreenpackMenuKeys.ParseMask(layout.CancelKeys)) != 0;
        }
        // The original applies results poses and closes the results after the actors step.
        var localFrame = recordedInput.HasValue ? null : battle!.StepPostMatch(layout.CharacterSounds);
        bool settled = StepSurvivalResults(cancelSurvivalResults);
        if (localFrame is not null)
        {
            battle!.CompleteOfflineMotifPass();
            battle.ObserveSurvivalResultFrame(localFrame, settled, completedSessionFrames);
        }
        if (settled) CloseSurvival();
        cancelSurvivalResults = false;
    }

    private bool StepSurvivalResults(bool cancel)
    {
        var (layout, view, owner) = survivalResults!.Value;
        if (!survivalResultPose && view.Tick >= layout.StateTime)
        {
            owner.PresentResultsStates(layout);
            survivalResultPose = true;
        }
        bool complete = view.Advance(cancel);
        if (complete) owner.SetResultsScriptState(active: false);
        return complete;
    }

    private void HandleSurvivalResultsInput(InputEvent input)
    {
        var cancelKeys = ScreenpackMenuKeys.ParseMask(survivalResults!.Value.Layout.CancelKeys);
        bool pressed = survival!.IsCooperative ? devices.MatchesAnyPress(input, cancelKeys) : devices.MatchesPress(input, cancelKeys);
        if (input is InputEventKey { Keycode: Key.Escape, Echo: false } || pressed)
            cancelSurvivalResults = true;
    }

    private void CloseSurvival()
    {
        screenpackMatchNumber = -1;
        if (netplay is null && playingReplay is null)
        {
            if (battle is { } finished) demoSelection!.ResumeFromMatch(finished.RngState);
            if (FinishLocalSurvivalRanking()) return;
            ShowTitle(PlayDemoTitleMusic);
        }
        else SynchronizeCampaignAfterMatch(_ => ReturnToSynchronizedServer());
    }

    private bool FinishLocalSurvivalRanking()
    {
        if (survivalStatistics is not { } statistics || survival is not { } campaign) return false;
        survivalStatistics = null;
        var team = campaign.PlayerTeam;
        PublishedRankingPlacement placement;
        try
        {
            placement = statistics.FinishPublished(survivalCleared, team.Members.Select(member => member.DefinitionPath).ToArray(),
                team.Mode, gameplayOptions.Get(DesktopGameplayOption.Difficulty));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning(error.Message);
            return false;
        }

        var layout = new ScreenpackTimeAttackRanking(Startup, campaign.ModeName, "win");
        if (placement.Place <= 0 || !layout.Enabled) return false;
        survivalResults = null;
        var activity = battle?.MotifActivity;
        battle?.Dispose();
        battle = null;
        ShowMenuRanking(layout, placement.Ranking, placement.Place,
            name =>
            {
                try { statistics.SaveName(placement.Place, name); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    GD.PushWarning(error.Message);
                }
            }, () => ShowTitle(PlayDemoTitleMusic), activity: activity);
        music.PlayMotif("hiscore", demoSelection!, clearWhenUndefined: true);
        return true;
    }
}
