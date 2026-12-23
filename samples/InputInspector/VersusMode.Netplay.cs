// Ikemen GO v1.0.0 main.lua: serverhost, serverconnect and enterSyncedNetplayMenu.
// See ../../src/Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Replay;
using Ikemen.Core.States;
using Ikemen.Godot;

public partial class VersusMode
{
    private const int MenuLoopbackFrameDelay = 2;
    private const string MenuLoopbackSeedVariable = "IKEMEN_ACCEPTANCE_ROLLBACK_MENU_SEED";

    private DesktopNetplaySession? netplay;
    private ScreenpackMenu? netplayServer;
    private ScreenpackVideoDialogs? netplayWarning;
    private Action? afterNetplaySynchronization;
    private bool netplayReturnPending;
    private LocalVersusFlow.Selection? netplaySelection;
    private MatchWinCounts netplayWins;
    private IReadOnlyDictionary<string, string>? quickNetplayOptions;
    private bool quickNetplayAwaitingStart;
    private bool quickNetplayReturning;

    private void BeginQuickNetplay(IReadOnlyDictionary<string, string> options, string? address)
    {
        // Validate the same authored quick-match content before waiting for a peer.
        var match = QuickVersusMatch.Load(Startup, options);
        var gameplay = new DesktopGameplayOptions(Startup);
        bool loopbackOnly = System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_ROLLBACK_LOOPBACK") == "1";
        if (loopbackOnly)
        {
            if (!OperatingSystem.IsWindows() || System.Environment.UserInteractive || DisplayServer.GetName() != "headless" ||
                Acceptance is not { CaptureOpening: true, UsesRollbackInput: true, UsesDelayInput: false } ||
                gameplay.Get(DesktopGameplayOption.RollbackNetcode) == 0 || address is not (null or "127.0.0.1"))
                throw new InvalidDataException("Rollback loopback requires noninteractive Windows headless Quick VS acceptance and a local IPv4 peer.");
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            if (process.SessionId != 0)
                throw new InvalidDataException("Rollback loopback requires Windows Session 0.");
        }
        completedSessionFrames = match.StartupRefreshes;
        quickNetplayOptions = options;
        quickNetplayAwaitingStart = true;
        netplay = new(Startup, devices, gameplay.ListenPort, address, completedSessionFrames,
            Acceptance is { UsesDelayInput: true } delay ? delay.ReadDelayInput : null,
            Acceptance is { UsesRollbackInput: true } rollback ? rollback.ReadRollbackInput : null,
            recordPublicReplay: false, loopbackOnly: loopbackOnly);
    }

    private bool AdvanceQuickNetplay(ref int presentations)
    {
        if (quickNetplayOptions is not { } options || netplay is not { } session) return false;
        try
        {
            if (quickNetplayAwaitingStart)
            {
                if (!session.IsOpen && !session.CompleteConnection()) return true;
                // Rollback confirms a TCP sample during Synchronize, then the
                // original CLI's separate refresh consumes one before runMatch.
                if (session.UsesRollback && session.ReadInput(-1) is null) return true;
                quickNetplayAwaitingStart = false;
                var selection = QuickVersusMatch.Load(session.Startup, options);
                StartNetplayBattle(selection, preMatchTime: unchecked(session.Timing.PreMatchTime + 1),
                    commandLine: true);
                return true;
            }
            if (afterNetplaySynchronization is { } resume)
            {
                presentations = 0;
                if (session.CompleteSynchronization())
                {
                    afterNetplaySynchronization = null;
                    resume();
                }
                return true;
            }
            var active = battle!;
            if (!session.UsesRollback && active.NeedsTurnsSynchronization)
            {
                // Do not run a local replacement pass while old-phase input/loading is still pending.
                presentations = 0;
                if (active.TryFinishTurnsHandoff(() => session.ReadInput(-1).HasValue))
                    SynchronizeNetplay(() => active.SynchronizeTurnsRound(session.Timing.Seed, session.Timing.PreMatchTime),
                        preMatchTime: session.Timing.PreMatchTime);
                return true;
            }
            bool settled = session.UsesRollback
                ? active.AdvanceRollback(out presentations, () => null, (_, _) => null)
                : active.Advance(Engine.PhysicsTicksPerSecond, out presentations,
                    liveSettlement: true, sessionClock: completedSessionFrames);
            if (active.NeedsTurnsSynchronization)
            {
                if (session.UsesRollback)
                {
                    if (settled && active.TryPrepareTurnsReplacement())
                        SynchronizeNetplay(active.ResumeRollbackTurnsRound, preMatchTime: session.Timing.PreMatchTime,
                            forRollbackBattle: true);
                }
                return true;
            }
            if (settled) CompleteQuickNetplay(active, interrupted: false);
        }
        catch (Exception error) when (IsNetplayError(error))
        {
            GD.Print($"Network session ended: {error.Message}");
            ExitQuickNetplay();
        }
        return true;
    }

    private void CompleteQuickNetplay(VersusBattle finished, bool interrupted)
    {
        if (quickNetplayReturning || afterNetplaySynchronization is not null) return;
        quickNetplayReturning = true;
        SynchronizeNetplay(() =>
        {
            if (interrupted) finished.WriteInterruptedLog();
            else finished.WriteQuickNetplayResult();
            ExitQuickNetplay();
        }, preMatchTime: finished.GameTime, finalRollbackConfirmation: !interrupted && netplay!.UsesRollback);
    }

    private void ExitQuickNetplay()
    {
        afterNetplaySynchronization = null;
        quickNetplayOptions = null;
        battle?.Dispose();
        battle = null;
        netplay?.Dispose();
        netplay = null;
        QuitAfterQuickMatch();
    }

    private void BeginNetplay(ScreenpackMenuItem item, string? address) =>
        WaitForSelectionPreload(() => ConnectNetplay(item, address), force: true);

    private void ConnectNetplay(ScreenpackMenuItem item, string? address)
    {
        var view = screenpackMenu!;
        bool loopbackOnly = System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_ROLLBACK_LOOPBACK") == "1";
        if (loopbackOnly && !AllowsMenuRollbackLoopback(address))
        {
            const string reason = "Menu rollback loopback requires Windows Session 0 headless acceptance, scripted menu and battle inputs, two-frame rollback delay and a local IPv4 peer.";
            GD.Print(reason);
            view.Report(reason);
            return;
        }
        int? initialMenuSeed = null;
        if (loopbackOnly && address is null &&
            System.Environment.GetEnvironmentVariable(MenuLoopbackSeedVariable) is { } seedText)
        {
            if (!int.TryParse(seedText, NumberStyles.None, CultureInfo.InvariantCulture, out int seed) ||
                seed is <= 0 or int.MaxValue)
            {
                const string reason = MenuLoopbackSeedVariable + " requires an integer between 1 and 2147483646.";
                GD.Print(reason);
                view.Report(reason);
                return;
            }
            initialMenuSeed = seed;
        }
        var progress = new ScreenpackNetplayConnection(Startup);
        int port = gameplayOptions.ListenPort;
        var message = address is null ? progress.Host(port) : progress.Join(address, item.Label);
        view.PlayConfirm(address is null ? "serverhost" : "serverconnect");
        view.ShowDialog(progress.Overlay, title: null, message);
        netplay = new(Startup, devices, port, address, completedSessionFrames,
            Acceptance is { UsesDelayInput: true } delay ? delay.ReadDelayInput : null,
            Acceptance is { UsesRollbackInput: true } rollback ? rollback.ReadRollbackInput : null,
            loopbackOnly: loopbackOnly, requiredLoopbackFrameDelay: loopbackOnly ? MenuLoopbackFrameDelay : null,
            initialMenuSeed: initialMenuSeed);
    }

    private bool AllowsMenuRollbackLoopback(string? address)
    {
        if (!OperatingSystem.IsWindows() || System.Environment.UserInteractive || DisplayServer.GetName() != "headless" ||
            Acceptance is not { CaptureOpening: true, UsesDelayInput: true, UsesRollbackInput: true } ||
            address is not (null or "127.0.0.1") || gameplayOptions.Get(DesktopGameplayOption.RollbackNetcode) != 1 ||
            gameplayOptions.Get(DesktopGameplayOption.RollbackFrameDelay) != MenuLoopbackFrameDelay)
            return false;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.SessionId == 0;
    }

    private bool HandleNetplayInput(InputEvent input)
    {
        bool escape = input is InputEventKey { Keycode: Key.Escape, Echo: false };
        if (netplayWarning is { } warning)
        {
            bool cancel = escape || devices.MatchesPress(input, titleKeys.Cancel);
            if (cancel || input is InputEventKey { Echo: false } || devices.MatchesPress(input, titleKeys.Done))
            {
                screenpackMenu!.PlayCue(warning.WarningSound(cancel));
                screenpackMenu.CloseInfoBox();
                netplayWarning = null;
            }
            return true;
        }
        if (netplay is not { } session) return false;
        if (quickNetplayOptions is not null)
        {
            if (escape)
            {
                if (battle is null) ExitQuickNetplay();
                else CompleteQuickNetplay(battle, interrupted: true);
            }
            return true;
        }
        if (escape || !session.IsOpen && devices.MatchesPress(input, titleKeys.Cancel))
        {
            screenpackMenu!.PlayCancel();
            FinishNetplay();
        }
        return true;
    }

    private bool AdvanceNetplay(ref int presentations)
    {
        if (netplay is not { } session) return false;
        var view = screenpackMenu!;
        try
        {
            if (!session.IsOpen)
            {
                backdrop?.Advance();
                if (session.CompleteConnection())
                {
                    var server = ScreenpackMenus.LoadSyncedServer(session.Startup);
                    if (server.Items.Count == 0)
                        throw new NotSupportedException("The Screenpack has no synchronized server menu.");
                    netplayServer = server;
                    view.CloseInfoBox();
                    view.Open(server, "titlebg", "Title Info");
                    StartMenuFade(titleFades.Enter, entering: true);
                }
                return true;
            }
            if (afterNetplaySynchronization is { } resume)
            {
                presentations = 0;
                if (session.CompleteSynchronization())
                {
                    afterNetplaySynchronization = null;
                    resume();
                }
                return true;
            }
            if (battle is { UsesRollback: true } rollbackBattle)
            {
                AdvanceNetplayRollback(rollbackBattle, out presentations);
                return true;
            }
            if (battle is { IsComplete: false } active)
            {
                if (active.NeedsTurnsSynchronization)
                {
                    if (active.TryFinishTurnsHandoff(() => session.ReadInput(-1).HasValue))
                        SynchronizeNetplay(() => active.SynchronizeTurnsRound(session.Timing.Seed, session.Timing.PreMatchTime),
                            preMatchTime: session.Timing.PreMatchTime);
                    else presentations = 0;
                    return true;
                }
                active.Advance(Engine.PhysicsTicksPerSecond, out presentations);
                return true;
            }

            if (localVersus?.AdvanceAfterLocalVersusLoad() == true)
            {
                backdrop?.Advance();
                return true;
            }
            if (session.UsesRollback && arcade?.TryFinishExpiredVersus() == true)
            {
                presentations = 0;
                return true;
            }
            var loadingVersus = localVersus is { WaitingForPeerLoading: true } waiting ? waiting : null;
            if (session.ReadInput(-1, loadingVersus is not null) is not { } frame)
            {
                if (loadingVersus is not null)
                {
                    backdrop?.Advance();
                    loadingVersus.PresentPendingVersusLoad();
                }
                presentations = 0;
                return true;
            }
            backdrop?.Advance();
            var (pressed1, pressed2) = session.Presses;
            InputBits pressed = pressed1 | pressed2;
            if (victoryScreen is not null)
            {
                AdvanceVictory(frame, pressed);
                if (Acceptance is { CapturePostmatch: true } acceptance)
                    acceptance.ObserveConfirmedVictory(frame, completedSessionFrames);
                return true;
            }
            if (survivalResults is not null)
            {
                AdvanceSurvivalResults(frame, pressed);
                return true;
            }
            if (battle is { } finished)
            {
                // Ikemen synchronizes after game() returns. Settlement and Victory still use the match input phase.
                finished.StepSettlement(frame);
                if (survival is not null)
                {
                    modeWinCounts = finished.WinCounts;
                    SettleSurvival();
                }
                else if (arcade is not null)
                {
                    if (!TryShowVictory(finished, CompleteDesktopBattle)) CompleteDesktopBattle();
                }
                else if (!TryShowVictory(finished, CompleteNetplayVersus)) CompleteNetplayVersus();
                return true;
            }
            if (AdvanceMenuFade()) return true;
            if (arcade is { } campaign)
            {
                campaign.AdvanceSynchronized(frame, pressed1, pressed2);
                return true;
            }
            if (localVersus is { } selection)
            {
                selection.AdvanceReplay(frame, pressed1, pressed2);
                if (netplayReturnPending)
                {
                    netplayReturnPending = false;
                    Acceptance?.ObserveNetplayReturn(session.Timing.Seed, session.Timing.PreMatchTime);
                }
                return true;
            }
            view.Advance();
            bool next = session.Repeat.Move(frame, titleKeys.Next, 1);
            bool previous = session.Repeat.Move(frame, titleKeys.Previous, -1);
            if ((pressed & titleKeys.Cancel) != 0) FinishNetplay();
            else if (next) view.Move(1);
            else if (previous) view.Move(-1);
            else if ((pressed & titleKeys.Done) != 0) view.Confirm();
        }
        catch (Exception error) when (IsNetplayError(error))
        {
            if (error is RollbackPeerDisconnectedException or RollbackDesyncException &&
                battle is { } interrupted && interrupted.ObserveRollbackInterruption() &&
                interrupted.ModeName == "netplayversus" && netplaySelection is { } interruptedSelection)
                // The original initializes mode statistics, but gives no time, clear or rank credit for this aborted match.
                SaveNetplayVersusStatistics(session.Startup, interruptedSelection, null, winner: -1, elapsedTicks: 0);
            FinishNetplay();
            GD.Print($"Network session ended: {error.Message}");
            if (error is InvalidDataException or ReplayConfigurationMismatchException or
                RollbackPeerDisconnectedException or RollbackDesyncException)
            {
                netplayWarning = new(Startup);
                var text = error switch
                {
                    RollbackPeerDisconnectedException disconnected => netplayWarning.RollbackPeerDisconnected(disconnected.Player),
                    RollbackDesyncException => netplayWarning.RollbackDesync(),
                    _ => netplayWarning.SessionMismatch(error.Message),
                };
                view.ShowDialog(netplayWarning.WarningOverlay, netplayWarning.WarningTitle, text);
            }
            else if (error is not EndOfStreamException) view.Report(error.Message);
        }
        return true;
    }

    private void AdvanceNetplayRollback(VersusBattle active, out int presentations)
    {
        if (!active.AdvanceRollback(out presentations, OpenPostMatch, StepPostMatch)) return;
        if (active.NeedsTurnsSynchronization)
        {
            if (active.TryPrepareTurnsReplacement())
                SynchronizeNetplay(active.ResumeRollbackTurnsRound, preMatchTime: netplay!.Timing.PreMatchTime,
                    forRollbackBattle: true);
            return;
        }
        if (active.RollbackTurnsEndTime is { } endTime)
        {
            // game() advances the pre-match clock by the final runMatch segment's actual matchTime.
            // The confirmed battle clock already includes the logic ticks published in this update.
            completedSessionFrames = endTime;
            presentations = 0;
        }
        if (survival is not null)
        {
            CompleteSurvivalRollbackSettlement(active);
            return;
        }
        if (arcade is not { } campaign)
        {
            if (active.WinnerTeam is { } winner) Acceptance?.ObserveRollbackResult(winner);
            CompleteNetplayVersus();
            return;
        }

        modeWinCounts = active.WinCounts;
        battle = null;
        campaign.CompleteRollbackSettlement(active);

        bool? OpenPostMatch()
        {
            if (survival is not null) return BeginSurvivalRollbackSettlement(active);
            return TryShowVictory(active, resume: null)
                ? victoryScreen!.Layout.CharacterSounds : arcade?.BeginRollbackSettlement(active);
        }

        bool? StepPostMatch(InputBits pressed1, InputBits pressed2)
        {
            backdrop?.Advance();
            if (survival is not null) return AdvanceSurvivalRollbackResults(pressed1 | pressed2);
            if (victoryScreen is not { } victory) return arcade!.AdvanceRollbackSettlement(pressed1, pressed2);
            if (!StepVictoryView(pressed1 | pressed2)) return victory.Layout.CharacterSounds;
            ClearVictoryScreen();
            return arcade?.BeginRollbackSettlement(active);
        }
    }

    private static bool IsNetplayError(Exception error) => error is IOException or SocketException or InvalidDataException
        or UnauthorizedAccessException or OperationCanceledException or TimeoutException or NotSupportedException
        or ReplayConfigurationMismatchException or StateCompileException;

    private void ActivateNetplayServer(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        if (netplay is { LoopbackOnly: true } && item.Id is not ("netplayversus" or "back"))
        {
            const string message = "Menu rollback loopback is available for Network Versus only.";
            GD.Print(message);
            view.Report(message);
            return;
        }
        switch (item.Id)
        {
            case "back":
                view.PlayCancel();
                FinishNetplay();
                break;
            case "netplayversus":
            case "netplayteamcoop":
            case "netplaysurvivalcoop":
                Action open = item.Id switch
                {
                    "netplayversus" => () => OpenNetplayVersus(),
                    "netplayteamcoop" => () => OpenArcade(ArcadeFlow.Mode.TeamCoop),
                    _ => () => OpenSurvival(cooperative: true),
                };
                LeaveTitle(open, item.Id);
                break;
            default:
                view.Report($"Unavailable action: {item.Label}");
                break;
        }
    }

    private void OpenNetplayVersus(LocalVersusFlow.Selection? previous = null)
    {
        var session = netplay!;
        var plan = session.Startup;
        screenpackMenu!.Hide();
        localVersus = new(plan, devices, ScreenpackSelectLayout.Load(plan), new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, ReturnToSynchronizedServer, PrepareNetplayBattle, session.Timing.Seed,
            LocalVersusFlow.Mode.NetplayVersus, previous: previous, returnFromVersus: choice => OpenNetplayVersus(choice),
            playVersusMusic: () => music.PlayMotif("vs", session.VersusSelection),
            synchronizedVersus: session.VersusSelection,
            prepareMatch: choice =>
            {
                var wins = netplayWins;
                return token => LoadNetworkVersus(plan, choice, wins, token);
            },
            pollPeerLoading: session.PollLoadingReady);
        music.PlayMotif("select", session.VersusSelection, clearWhenUndefined: true);
    }

    private void PrepareNetplayBattle(LocalVersusFlow.Selection choice, QuickVersusMatch? prepared)
    {
        var session = netplay!;
        var plan = session.Startup;
        var fight = prepared ?? LoadNetworkVersus(plan, choice, netplayWins);
        localVersus?.Dispose();
        localVersus = null;
        netplaySelection = choice;
        StartNetplayBattle(fight);
    }

    private QuickVersusMatch LoadNetworkVersus(DesktopStartupPlan plan, LocalVersusFlow.Selection choice, MatchWinCounts wins,
        CancellationToken cancellationToken = default)
    {
        var mode = new MatchModeContext(1, 1) { Name = "netplayversus", InitialWinCounts = wins };
        int difficulty = new DesktopGameplayOptions(plan).Get(DesktopGameplayOption.Difficulty);
        return QuickVersusMatch.LoadSelected(plan, Selected(choice), default, mode,
            TurnsReserves(choice.FirstTeam), TurnsReserves(choice.SecondTeam),
            SimulPartners(choice.FirstTeam, human: false, difficulty), SimulPartners(choice.SecondTeam, human: false, difficulty),
            TagPartners(choice.FirstTeam, human: true), TagPartners(choice.SecondTeam, human: true),
            combatParameters: null, musicOverrides: choice.MusicOverrides, cancellationToken: cancellationToken);
    }

    private void StartNetplayBattle(QuickVersusMatch fight, bool waitForLoading = false, int? playerWins = null,
        int? preMatchTime = null, bool commandLine = false)
    {
        var session = netplay!;
        SynchronizeNetplay(() =>
        {
            HideMenu();
            if (commandLine) completedSessionFrames = session.Timing.PreMatchTime;
            battle = new VersusBattle(this, session.Startup, fight, devices, displayHud: true, battleSeed: session.Timing.Seed,
                player1WinsRequired: playerWins,
                preMatchTime: session.Timing.PreMatchTime, music: music, screenpackAssets: screenpackAssets,
                networkInput: session.UsesRollback ? null : session.ReadBattleInput, debugState: fightDebugState,
                rollbackSession: session.UsesRollback ? session : null, commandLineNetplay: commandLine);
        }, waitForLoading, preMatchTime, forRollbackBattle: session.UsesRollback);
    }

    private void SynchronizeNetplay(Action resume, bool waitForLoading = false, int? preMatchTime = null,
        bool forRollbackBattle = false, bool finalRollbackConfirmation = false)
    {
        netplay!.Synchronize(preMatchTime ?? completedSessionFrames, waitForLoading, forRollbackBattle, finalRollbackConfirmation);
        afterNetplaySynchronization = resume;
    }

    private static void SaveNetplayVersusStatistics(DesktopStartupPlan startup, LocalVersusFlow.Selection selection,
        VersusBattle? finished, int winner, int elapsedTicks) =>
        SaveVersusStatistics(startup, selection, finished, winner, elapsedTicks, "netplayversus");

    private static void SaveVersusStatistics(DesktopStartupPlan startup, LocalVersusFlow.Selection selection,
        VersusBattle? finished, int winner, int elapsedTicks, string mode)
    {
        var team = selection.FirstTeam;
        var stats = new CampaignRunStatistics(startup, mode, defaultRanking: "");
        if (finished is not null)
            stats.RecordMatch(winner, elapsedTicks, finished.OpponentRoundsWon, (int)finished.RecordedScores.Player1);
        try
        {
            // The stock single-match flow saves its results before returning to selection.
            stats.FinishPublished(winner == 1, team.Members.Select(pick => pick.Fighter.DefinitionPath!).ToArray(), team.Mode,
                new DesktopGameplayOptions(startup).Get(DesktopGameplayOption.Difficulty));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning(error.Message);
        }
    }

    private void CompleteNetplayVersus()
    {
        var finished = battle!;
        SaveNetplayVersusStatistics(netplay!.Startup, netplaySelection!, finished, finished.WinnerTeam ?? 0,
            finished.ElapsedMatchTicks);
        netplayWins = finished.WinCounts;
        finished.Dispose();
        battle = null;
        SynchronizeNetplay(() =>
        {
            OpenNetplayVersus(netplaySelection);
            netplayReturnPending = true;
        });
    }

    private void ReturnToSynchronizedServer()
    {
        ClearSynchronizedMode();
        HideMenu();
        screenpackMenu!.Show();
        music.PlayMotif("title", clearWhenUndefined: true);
        StartMenuFade(titleFades.Enter, entering: true);
    }

    private void FinishNetplay()
    {
        bool hadServer = netplayServer is not null;
        netplay?.Dispose();
        netplay = null;
        netplayServer = null;
        afterNetplaySynchronization = null;
        ClearSynchronizedMode();
        afterMenuFade = null;
        ClearMenuFade();
        HideMenu();
        var view = screenpackMenu!;
        view.CloseInfoBox();
        if (hadServer)
        {
            view.Back();
            music.PlayMotif("title", clearWhenUndefined: true);
        }
        idleTicks = 0;
    }

    private void ClearSynchronizedMode()
    {
        netplayReturnPending = false;
        ClearVictoryScreen();
        replayRound = null;
        netplaySelection = null;
        netplayWins = modeWinCounts = default;
        localVersus?.Dispose();
        localVersus = null;
        arcade?.Dispose();
        arcade = null;
        survival = null;
        survivalResults = null;
        survivalRollbackStatistics = null;
        resumeAfterSurvivalRollback = null;
        battle?.Dispose();
        battle = null;
    }
}
