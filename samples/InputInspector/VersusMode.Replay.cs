using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Replay;
using Ikemen.Core.States;
using Ikemen.Godot;
using Ikemen.Samples;

public partial class VersusMode
{
    private ScreenpackMenuKeys? replayKeys;
    private ScreenpackTitleFades? replayFades;
    private ScreenpackSoundCue replayConfirmCue;
    private ScreenpackReplayMenu? replayMenu;
    private string? replayTitleGroup;
    private LocalVersusFlow? replayVersusReturn;
    private bool replayEnded;
    private bool replaySelectionClosing;
    private bool replayListInputGuard;
    private InterruptedReplayReturn interruptedReplayReturn;
    private string? interruptedReplayIssue;
    private ScreenpackMenuItem? renamingReplay;
    private string replayName = "";
    private Playback? playingReplay;
    private ScreenpackVideoDialogs? replayWarning;
    private LocalVersusFlow.Selection? replayRound;

    private enum InterruptedReplayReturn
    {
        None, OpenSelection, CancelSelection, ResumeServer, CancelServer, ReturnToList, ResumeCompletedServer,
    }

    private bool replayNavigationPressed;
    private long[,]? replayDirectionHolds;
    private int replayListDelay, replayListRate;
    private ReplayLifetimeEvidence? replayLifetime;
    private ReplayOwnershipEvidence? replayOwnership;
    internal IFightObjectOwnershipObserver? ReplayOwnershipObserver => replayOwnership;

    // Tracks only integer match ordinals and ulong Godot instance IDs for fight_texture
    // allocations; never retains references to scenes, textures, or owners, and never forces GC.
    private sealed class ReplayOwnershipEvidence(Func<int> currentUiTick) : IFightObjectOwnershipObserver
    {
        private readonly List<(int Match, List<ulong> Ids)> matches = new();
        private readonly List<(int Match, List<(ulong Id, string ClassName, string Role)> Objects)> subtrees = new();
        private readonly Dictionary<string, int> lastLiveCounts = new(StringComparer.Ordinal);
        private int nextMatch;
        private long lastSettledObjects = -1;

        public int BeginMatch(out Action<ulong, int> onFightTextureAllocated)
        {
            int seq = ++nextMatch;
            var ids = new List<ulong>();
            matches.Add((seq, ids));
            onFightTextureAllocated = (id, _) => ids.Add(id);
            return seq;
        }

        public void OnFightSubtreeSnapshot(int matchSeq, IReadOnlyList<(ulong Id, string ClassName, string Role)> objects)
        {
            var copy = new List<(ulong Id, string ClassName, string Role)>(objects);
            subtrees.Add((matchSeq, copy));
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (_, cls, role) in copy)
            {
                string key = $"{role}:{cls}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            string summary = string.Join(",", counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => $"{kv.Key}={kv.Value}"));
            GD.Print(FormattableString.Invariant(
                $"Replay ownership match={matchSeq} category=subtree_snapshot ui={currentUiTick()} total={copy.Count} classes=[{summary}]"));
        }

        public void OnDisposeRequested(int matchSeq, int fightTextureHeldCount, int stageTextureHeldCount, int explodTextureHeldCount)
        {
            var ids = FindIds(matchSeq);
            int valid = CountValid(ids);
            long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            GD.Print(FormattableString.Invariant(
                $"Replay ownership match={matchSeq} category=fight_texture stage=dispose_request ui={currentUiTick()} objects={objects} gc=({GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}) valid={valid} alloc={ids.Count} held={fightTextureHeldCount} stage_held={stageTextureHeldCount} explod_held={explodTextureHeldCount}"));
        }

        public void OnTreeExited(int matchSeq)
        {
            var ids = FindIds(matchSeq);
            int valid = CountValid(ids);
            long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            GD.Print(FormattableString.Invariant(
                $"Replay ownership match={matchSeq} category=fight_texture stage=tree_exited ui={currentUiTick()} objects={objects} gc=({GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}) valid={valid} alloc={ids.Count}"));
        }

        public void ObserveSettled(SceneTree tree, int sample, int tick)
        {
            int totalValid = 0;
            int totalAlloc = 0;
            var parts = new List<string>(matches.Count);
            var sampleValidIds = new List<ulong>(5);
            foreach (var (match, ids) in matches)
            {
                int valid = 0;
                foreach (ulong id in ids)
                {
                    if (!GodotObject.IsInstanceIdValid(id)) continue;
                    valid++;
                    if (sampleValidIds.Count < 5) sampleValidIds.Add(id);
                }
                totalValid += valid;
                totalAlloc += ids.Count;
                parts.Add(FormattableString.Invariant($"m{match}:{valid}/{ids.Count}"));
            }
            string detail = string.Join(",", parts);
            string idHint = sampleValidIds.Count > 0 ? $" sample_ids={string.Join(",", sampleValidIds)}" : "";
            GD.Print(FormattableString.Invariant(
                $"Replay ownership sample={sample} ui={tick} category=fight_texture stage=list_settled matches={matches.Count} total_valid={totalValid} total_alloc={totalAlloc} per_match=[{detail}]{idHint}"));

            long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            long deltaObjects = lastSettledObjects < 0 ? 0 : objects - lastSettledObjects;
            lastSettledObjects = objects;
            var survivedByClass = new Dictionary<string, int>(StringComparer.Ordinal);
            int subtreeTotalValid = 0;
            int subtreeTotalAlloc = 0;
            foreach (var (_, list) in subtrees)
            {
                subtreeTotalAlloc += list.Count;
                foreach (var (id, cls, role) in list)
                {
                    if (!GodotObject.IsInstanceIdValid(id)) continue;
                    subtreeTotalValid++;
                    string key = $"{role}:{cls}";
                    survivedByClass[key] = survivedByClass.GetValueOrDefault(key) + 1;
                }
            }
            string survivedSummary = string.Join(",", survivedByClass.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => $"{kv.Key}={kv.Value}"));
            var liveCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var liveSeen = new HashSet<ulong>();
            if (tree.Root is not null) CollectLiveTree(tree.Root, liveSeen, liveCounts);
            var liveDeltas = new List<string>();
            foreach (var key in liveCounts.Keys.Union(lastLiveCounts.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
            {
                int now = liveCounts.GetValueOrDefault(key);
                int prev = lastLiveCounts.GetValueOrDefault(key);
                if (now != prev) liveDeltas.Add($"{key}:{prev}->{now}");
            }
            lastLiveCounts.Clear();
            foreach (var (k, v) in liveCounts) lastLiveCounts[k] = v;
            GD.Print(FormattableString.Invariant(
                $"Replay ownership sample={sample} ui={tick} category=class_breakdown objects={objects} delta_objects={deltaObjects} gc=({GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}) subtree_valid={subtreeTotalValid}/{subtreeTotalAlloc} survived=[{survivedSummary}] live_total={liveSeen.Count} live_delta=[{string.Join(",", liveDeltas)}]"));
        }

        private static void CollectLiveTree(Node root, HashSet<ulong> seen, Dictionary<string, int> counts)
        {
            void Count(GodotObject? obj, string role)
            {
                if (obj is null || !GodotObject.IsInstanceValid(obj)) return;
                if (!seen.Add(obj.GetInstanceId())) return;
                string key = $"{role}:{obj.GetClass()}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            Count(root, "node");
            if (root is CanvasItem item && item.Material is { } material)
            {
                Count(material, "material");
                if (material is ShaderMaterial sm && sm.Shader is { } shader)
                    Count(shader, "shader");
            }
            if (root is Sprite2D sprite && sprite.Texture is { } spriteTex)
                Count(spriteTex, "texture");
            if (root is TextureRect rect && rect.Texture is { } rectTex)
                Count(rectTex, "texture");
            if (root is AudioStreamPlayer player && player.Stream is { } stream)
                Count(stream, "audio");
            foreach (var child in root.GetChildren())
                CollectLiveTree(child, seen, counts);
        }

        private List<ulong> FindIds(int matchSeq)
        {
            foreach (var (match, ids) in matches)
                if (match == matchSeq) return ids;
            return [];
        }

        private static int CountValid(List<ulong> ids)
        {
            int valid = 0;
            foreach (ulong id in ids)
                if (GodotObject.IsInstanceIdValid(id)) valid++;
            return valid;
        }
    }

    // One sample per settled list visit or failed selection. Do not force collection
    // or retain scene objects in the observer.
    private sealed class ReplayLifetimeEvidence
    {
        private int stableFrames;
        private int samples;

        public void Reset() => stableFrames = 0;

        public void Observe(SceneTree tree, GodotScreenpackMenu menu, int tick, ReplayOwnershipEvidence? ownership = null)
        {
            if (samples >= 32 || stableFrames >= 20 || ++stableFrames != 20) return;
            long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            long resources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
            long orphans = (long)Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
            var cue = menu.ReadCuePlayback();
            GD.Print(FormattableString.Invariant($"Replay lifetime sample={++samples} ui={tick} tree={tree.GetNodeCount()} objects={objects} resources={resources} orphans={orphans} submitted={cue.Submitted} voices={cue.Voices} playing={cue.Playing} mixer={cue.Mixer} gain={cue.Gain:R}"));
            ownership?.ObserveSettled(tree, samples, tick);
        }
    }

    private void OpenReplayMenu()
    {
        replayListInputGuard = false;
        replayNavigationPressed = false;
        replayDirectionHolds = null;
        replayListDelay = Math.Max(0, Timing("UiRepeatDelay", 30));
        replayListRate = Math.Max(1, Timing("UiRepeatRate", 4));

        int Timing(string key, int fallback) =>
            int.TryParse(Startup.Configuration.GetValue("Input", key), CultureInfo.InvariantCulture, out int value)
                ? value : fallback;

        const string section = ScreenpackReplayMenu.Section;
        replayKeys ??= ScreenpackMenuKeys.Load(Startup, section);
        replayFades ??= ScreenpackTitleFades.Load(Startup, section);
        replayConfirmCue = ScreenpackMenuSounds.Load(Startup).Confirm("Title Info");
        replayMenu = new(Startup);
        var view = screenpackMenu!;
        // The replay list has its own artwork, but runs inside the owning title group.
        replayTitleGroup = view.IsTitleSection ? view.SectionGroup : null;
        view.Open(replayMenu.Page, "replaybg", section);
        // These are local title-menu draws, before a tape opens its own session.
        music.PlayMotif("replay", demoSelection!);
        StartMenuFade(replayFades.Enter, entering: true);
    }

    // main.f_replay -> f_menuCommonCalc -> uiRawInput: the first press is
    // delivered by _Input; only directions repeat, on the logical UI clock.
    private void AdvanceReplayListHold()
    {
        bool pressed = replayNavigationPressed;
        replayNavigationPressed = false;
        if (replayMenu is not { } replay || playingReplay is not null || renamingReplay is not null ||
            afterSelectionPreload is not null || menuFade is { IsFading: true } || afterMenuFade is not null ||
            screenpackMenu is not { IsVisible: true, IsInfoBoxOpen: false } view || !view.IsCurrentPage(replay.Page))
        {
            replayLifetime?.Reset();
            replayDirectionHolds = null;
            return;
        }

        if (replayLifetime is { } lifetime && netplay is null && battle is null && Acceptance?.PendingUiObservationTick is { } tick)
            lifetime.Observe(GetTree(), view, tick, replayOwnership);
        // Match the two local profiles used by MatchesPress. Do not combine
        // counters when changing controller, or D -> F on a multi-key action.
        ReadOnlySpan<InputBits> directions = [InputBits.Up, InputBits.Down, InputBits.Left, InputBits.Right];
        var holds = replayDirectionHolds ??= new long[2, directions.Length];
        var repeated = InputBits.None;
        for (int player = 0; player < holds.GetLength(0); player++)
        {
            var buttons = devices.SampleMenuPlayer(player + 1).Buttons;
            for (int index = 0; index < directions.Length; index++)
            {
                var bit = directions[index];
                ref long held = ref holds[player, index];
                held = (buttons & bit) == 0 ? 0 : held + 1;
                long elapsed = held - 1 - replayListDelay;
                if (held > 1 && elapsed >= 0 && elapsed % replayListRate == 0) repeated |= bit;
            }
        }

        if (pressed || replayListInputGuard || replayKeys is not { } keys) return;
        int direction = (repeated & keys.Next) != 0 ? 1 : (repeated & keys.Previous) != 0 ? -1 : 0;
        if (direction != 0) MoveMenuFocus(view, direction, isOptions: false);
    }

    private void CloseReplayMenu(GodotScreenpackMenu view)
    {
        replayListInputGuard = false;
        view.PlayCancel();
        LeaveMenu(replayFades!.Leave, () =>
        {
            replayMenu = null;
            replayTitleGroup = null;
            view.Back();
            PlayDemoTitleMusic();
            StartMenuFade(titleFades.Enter, entering: true);
        });
    }

    private bool HandleReplayEditing(GodotScreenpackMenu view, InputEvent input, bool escape)
    {
        if (replayMenu is not { } replay) return false;
        var dialog = replay.RenameDialog;
        if (renamingReplay is { } selected)
        {
            if (input is not InputEventKey key) return true;
            bool confirm = GodotScreenpackMenu.MatchesAuthoredKey(key, dialog.ConfirmKey);
            if (escape || confirm)
            {
                renamingReplay = null;
                view.CloseInfoBox();
                if (confirm && replay.TryRename(selected, replayName))
                {
                    view.PlayConfirm(selected.Id);
                    view.RefreshRows();
                }
                else view.PlayCancel();
            }
            else
            {
                replayName = GodotScreenpackMenu.EditText(key, replayName, dialog.TrimKey, dialog.TruncateKey, dialog.PasteKey);
                view.SetDialogBody(dialog.Prompt.Text + "\\n\\n" + replayName);
            }
            return true;
        }
        if (input is not InputEventKey { Echo: false } shortcut || view.SelectedItem is not { Id: not "back" } row)
            return false;
        if (GodotScreenpackMenu.MatchesAuthoredKey(shortcut, replay.DeleteKey))
        {
            if (replay.TryDelete(row))
            {
                view.PlayCancel();
                view.RefreshRows();
            }
            return true;
        }
        if (!GodotScreenpackMenu.MatchesAuthoredKey(shortcut, replay.RenameKey)) return false;
        view.PlayMove();
        renamingReplay = row;
        replayName = row.Label;
        view.ShowDialog(dialog.Overlay, title: null, body: dialog.Prompt);
        view.SetDialogBody(dialog.Prompt.Text + "\\n\\n" + replayName);
        return true;
    }

    private void ActivateReplayItem(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        if (item.Id == "back")
        {
            CloseReplayMenu(view);
            return;
        }
        WaitForSelectionPreload(() => PlaySelectedReplay(view, item), force: true);
    }

    private void PlaySelectedReplay(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        replayLifetime?.Reset();
        view.PlayCue(replayConfirmCue);
        try
        {
            var server = ScreenpackMenus.LoadSyncedServer(Startup);
            if (server.Items.Count == 0)
                throw new NotSupportedException("The Screenpack has no synchronized server menu.");
            playingReplay = Playback.Open(Startup, replayMenu!, item, Acceptance?.CapturesAnalogInput == true);
            view.Open(server, "titlebg", "Title Info");
            StartMenuFade(titleFades.Enter, entering: true);
        }
        catch (ReplayConfigurationMismatchException error)
        {
            GD.Print(error.Message);
            replayWarning = new(Startup);
            view.Open(new ScreenpackMenu("", []), "titlebg", "Title Info");
            view.ShowDialog(replayWarning.WarningOverlay, replayWarning.WarningTitle,
                replayWarning.SessionMismatch(error.Message));
        }
        catch (Exception error) when (IsPlaybackError(error))
        {
            GD.Print($"Replay entry failed: {error.Message}");
            var message = error is NotSupportedException ? error.Message : null;
            if (playingReplay is not null) FinishReplay(message);
            else if (message is not null) view.Report(message);
        }
    }

    private void ActivateSyncedReplayItem(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        if (item.Id != "back") playingReplay!.MenuMode = item.Id;
        switch (item.Id)
        {
            case "back":
                view.PlayCancel();
                FinishReplay();
                break;
            case "netplayversus":
                LeaveTitle(() => OpenReplayVersus(), item.Id);
                break;
            case "netplayteamcoop":
                LeaveTitle(() => OpenArcade(ArcadeFlow.Mode.TeamCoop), item.Id);
                break;
            case "netplaysurvivalcoop":
                LeaveTitle(() => OpenSurvival(cooperative: true), item.Id);
                break;
            default:
                FinishReplay($"Replay mode '{item.Label}' is unavailable.");
                break;
        }
    }

    private (string Group, string Mode)? ReplayVersusUiContext()
    {
        if (replayTitleGroup is not { } group) return null;
        if (playingReplay is { } replay)
        {
            // f_menuCommonDraw presents the server before the confirmation starts its fade.
            // The initial fade sample corresponds to that last uncommitted server refresh.
            if (replay.MenuMode == "netplayversus" && screenpackMenu is { IsVisible: true } &&
                menuFade is { IsEntering: false, IsFirstFrame: true })
                return (group, "");
            return replay.MenuMode is "" or "netplayversus" ? (group, replay.MenuMode) : null;
        }
        return replayMenu is { } list && screenpackMenu is { IsVisible: true } view && view.IsCurrentPage(list.Page)
            ? (group, "") : null;
    }

    private static bool IsReplayVersusServerRefresh(string stage, (string Group, string Mode)? context) =>
        context is { Mode: "netplayversus" } && stage is ("title" or "menu");

    private bool IsReplayVersusScreen => playingReplay is not null && localVersus is { IsVersusScreen: true };

    private void OpenReplayVersus(LocalVersusFlow.Selection? previous = null, Action? close = null)
    {
        var session = playingReplay!;
        var plan = session.Startup;
        screenpackMenu!.Hide();
        localVersus?.Dispose();
        localVersus = new(plan, devices, ScreenpackSelectLayout.Load(plan), new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu.PlayCue, close ?? ResumeCancelledReplaySelection, (choice, _) => LaunchReplayBattle(choice), session.Sync.Seed,
            LocalVersusFlow.Mode.NetplayVersus, reportUnsupported: label => screenpackMenu.Report($"Replay team mode '{label}' is unavailable."),
            previous: previous, playVersusMusic: () => music.PlayMotif("vs", session.VersusSelection),
            synchronizedVersus: session.VersusSelection);
        if (previous is not null)
            Acceptance?.ObserveReplaySelectionReopened();
        music.PlayMotif("select", session.VersusSelection, clearWhenUndefined: true);
    }

    private void LaunchReplayBattle(LocalVersusFlow.Selection choice)
    {
        var session = playingReplay!;
        var selection = LoadNetworkVersus(session.Startup, choice, session.WinCounts);
        localVersus?.Dispose();
        localVersus = null;
        replayRound = choice;
        StartReplayBattle(selection);
    }

    private void StartReplayBattle(QuickVersusMatch selection, int? playerWins = null)
    {
        var session = playingReplay!;
        session.ReportPhase("selection");
        session.Synchronize();
        HideMenu();
        var definition = selection.Definition;
        var timing = definition.Timing;
        var mode = definition.Setup.ModeContext;
        GD.Print($"Replay match: {definition.Setup.Player1} ({selection.Player1.Palette}) vs "
            + $"{definition.Setup.Player2} ({selection.Player2.Palette}) at {definition.Setup.Stage}");
        GD.Print($"Replay battle rules: mode={mode?.Name} match={mode?.MatchNumber} timer={timing.TimeLimit} "
            + $"controlTime={timing.ControlTime} framesPerCount={timing.FramesPerCount}");
        battle = new VersusBattle(this, session.Startup, selection, devices, displayHud: true,
            player1WinsRequired: playerWins, battleSeed: session.Sync.Seed, preMatchTime: session.Sync.PreMatchTime,
            music: music, replayInput: mode?.Name switch
            {
                "netplayversus" => session.ReadVersusCombat,
                "netplayteamcoop" or "netplaysurvivalcoop" => session.ReadCooperativeCombat,
                _ => session.ReadCombat,
            },
            screenpackAssets: screenpackAssets, debugState: fightDebugState);
    }

    private void FinishReplayVersusBeforeRefresh()
    {
        if (playingReplay is not { MenuMode: "netplayversus", ReachedEnd: false } session ||
            localVersus is not { HasExpiredReplayVersusLaunch: true } versus)
            return;
        try
        {
            // A completed VS fade exits before refresh. The match's existing sync
            // can skip whole input records. Let the menu reader handle EOF or truncation.
            if (!session.HasCompleteRecord()) return;
            var cursor = session.MenuCursor();
            versus.FinishExpiredReplayVersusLaunch();
            if (replayEdgeEvidence?.Captures(cursor.Index - 1) == true)
                GD.Print($"Replay VS sync before refresh: clock={completedSessionFrames} offset={cursor.ByteOffset}");
        }
        catch (Exception error) when (IsPlaybackError(error))
        {
            GD.Print($"Replay stopped: {error.Message}");
            FinishReplay(error is NotSupportedException or InvalidDataException or StateCompileException ? error.Message : null);
        }
    }

    private void AdvanceReplay(ref int presentations)
    {
        try
        {
            var session = playingReplay!;
            if (AdvanceInterruptedReplayReturn()) return;
            if (victoryScreen is { } victory)
            {
                if (session.ReadVictory(victory.Battle.ReplayVictoryRemappedControllers) is { } sample)
                {
                    AdvanceVictory(sample.Input, sample.Pressed);
                    if (Acceptance is { CapturePostmatch: true } acceptance)
                        acceptance.ObserveConfirmedVictory(sample.Input, completedSessionFrames);
                }
                else
                {
                    session.ReportPhase("victory");
                    if (battle?.ModeName == "netplayversus")
                    {
                        // EOF exits the victory loop before the next presentation.
                        // Preserve the resolved statistics when reopening selection.
                        presentations = 0;
                        ClearVictoryScreen();
                        BeginInterruptedReplayReturn(session, victory.Battle);
                    }
                    else FinishReplay();
                }
                return;
            }
            if (survivalResults is not null)
            {
                var sample = session.ReadMenu();
                if (sample.Status == ReplayFrameReadResult.EndOfFile)
                {
                    session.ReportPhase("campaign");
                    FinishReplay();
                }
                else AdvanceSurvivalResults(sample.Input, sample.Pressed1 | sample.Pressed2);
                return;
            }
            if (battle is { } match)
            {
                if (match.NeedsTurnsSynchronization)
                {
                    // Go consumes a final input on the old clock before calling System.fight for the reserve.
                    bool ended = false;
                    bool ready = match.TryFinishTurnsHandoff(() =>
                    {
                        ended = session.ReadSettlement() is null;
                        return !ended;
                    });
                    if (!ready && !ended)
                    {
                        presentations = 0;
                        return;
                    }
                    session.ReportPhase("turns");
                    if (ended || !session.TrySynchronizeNextPhase()) FinishReplay();
                    else match.SynchronizeTurnsRound(session.Sync.Seed, session.Sync.PreMatchTime);
                    return;
                }
                if (!match.IsComplete)
                {
                    if (!match.Advance(Engine.PhysicsTicksPerSecond, out presentations,
                        sessionClock: completedSessionFrames)) return;
                    session.ReportPhase("battle");
                    if (match.EndedAtReplayEof)
                    {
                        if (match.ModeName == "netplayversus")
                        {
                            // An exhausted input pass ends the fight before its presentation refresh.
                            presentations--;
                            BeginInterruptedReplayReturn(session, match);
                        }
                        else FinishReplay();
                    }
                    return;
                }

                if (session.ReadSettlement() is not { } handoff)
                {
                    FinishReplay();
                    return;
                }
                var settlementFrame = match.StepSettlement(handoff);
                session.ReportPhase("settlement");
                string winner = match.WinnerTeam is 0 ? "0 (draw)"
                    : match.WinnerTeam?.ToString(CultureInfo.InvariantCulture) ?? "unresolved";
                GD.Print($"Replay match complete: winner={winner}");
                bool showsVictory = TryShowVictory(match, ResumeAfterVictory, UsesVictoryScreen(match.ModeName));
                match.ObserveReplayPostmatch(settlementFrame, completedSessionFrames);
                if (!showsVictory) CompleteReplayBattle(session);
                return;

                void ResumeAfterVictory()
                {
                    session.ReportPhase("victory");
                    CompleteReplayBattle(session);
                }
            }

            if (session.UsesRollback && arcade?.TryFinishExpiredVersus() == true)
            {
                presentations = 0;
                return;
            }
            if (session.ReachedEnd)
            {
                AdvanceReplaySelectionExit();
                return;
            }
            bool globalMenu = arcade is null && localVersus is null;
            bool globalVersusStage = localVersus?.ReadsGlobalReplayStageInput == true;
            bool globalVersusTeamCancel = localVersus?.ReadsGlobalReplayTeamCancel == true;
            int? versusRemappedControllers = localVersus?.ReplayVersusRemappedControllers;
            bool globalVersusCancel = versusRemappedControllers.HasValue;
            var edge = replayEdgeEvidence;
            (int Index, long ByteOffset, long SyncOffset)? recordedCursor = edge is not null ? session.MenuCursor() : null;
            var cursor = recordedCursor is { } readSample && session.MenuMode == "netplayversus" && localVersus is not null &&
                session.InInitialSync && edge!.Captures(readSample.Index) ? recordedCursor : null;
            var stageCommands = globalVersusStage ? session.StageCommands : (ReplayStageCommands?)null;
            bool publicReplayVersus = session.MenuMode == "netplayversus";
            // f_selectVersus queries the commands before refresh advances them.
            (InputBits First, InputBits Second)? versusPresses = publicReplayVersus ? session.VersusPresses : null;
            int readClock = completedSessionFrames;
            var frame = session.ReadMenu(globalMenu || globalVersusStage || globalVersusTeamCancel || globalVersusCancel,
                versusRemappedControllers.GetValueOrDefault(), recordedCursor);
            // ReadMenu advances commands before the current page queries them or changes pages.
            var commandUpdate = session.StageCommands;
            if (frame.Status == ReplayFrameReadResult.EndOfFile)
            {
                session.ReportPhase("menu");
                // Only the menu segment after a resolved VS match unwinds through
                // the existing server. Combat/victory EOF has its own return path.
                if (replayRound is not null && localVersus?.CanUnwindReplaySelection == true)
                    interruptedReplayReturn = InterruptedReplayReturn.CancelSelection;
                AdvanceReplaySelectionExit();
                // With no outgoing fade, f_selectScreen exits before refresh.
                if (interruptedReplayReturn == InterruptedReplayReturn.ResumeCompletedServer)
                    AdvanceInterruptedReplayReturn();
                return;
            }
            if (AdvanceMenuFade()) return;
            if (arcade is { } campaign)
            {
                if (frame.Status == ReplayFrameReadResult.SyncMarker && !campaign.ReadyForReplaySync)
                    throw new InvalidDataException("The replay reached match synchronization before Arcade was ready.");
                campaign.AdvanceSynchronized(frame.Input, frame.Pressed1, frame.Pressed2);
                return;
            }
            if (localVersus is { } selecting)
            {
                if (frame.Status == ReplayFrameReadResult.SyncMarker && !selecting.ReadyForReplaySync)
                    throw new InvalidDataException("The replay reached match synchronization before selection finished.");
                var before = cursor is not null ? selecting.ObserveReplayEdge() : null;
                var rawButtons = cursor is not null ? session.RecordedButtons() : null;
                var consumed = selecting.AdvanceReplay(frame.Input, frame.Pressed1, frame.Pressed2,
                    globalVersusTeamCancel ? session.AdditionalMenuPresses : InputBits.None,
                    // The previous screen can finish its fade on this exact sample.
                    globalVersusCancel ? session.AdditionalMenuPresses : InputBits.None, stageCommands?.Input,
                    publicReplayVersusPresses: versusPresses);
                if (publicReplayVersus)
                    session.ClaimLoadedStageCommands(consumed.Player1, consumed.Player2);
                if (cursor is { } read && frame.Status == ReplayFrameReadResult.Frame)
                    edge!.Observe(new
                    {
                        read.Index, read.ByteOffset, read.SyncOffset, readClock, rawButtons,
                        menuButtons = new[] { (int)frame.Input.Player1, (int)frame.Input.Player2 },
                        pressed = new[] { (int)frame.Pressed1, (int)frame.Pressed2 },
                        additionalPresses = (int)session.AdditionalMenuPresses,
                        rosterClaimed = new[] { (int)consumed.Player1, (int)consumed.Player2 },
                        stageCommandUpdate = commandUpdate.Observe(),
                        stageConsumed = consumed.Stage ? stageCommands?.Observe() : null,
                        versusExitFadeStarted = consumed.VersusExitFadeStarted,
                        before, after = selecting.ObserveReplayEdge(),
                    });
                return;
            }
            if (frame.Status == ReplayFrameReadResult.SyncMarker)
                throw new InvalidDataException("The replay reached match synchronization before entering versus.");
            var view = screenpackMenu!;
            view.Advance();
            InputBits pressed = frame.Pressed1 | frame.Pressed2 | session.AdditionalMenuPresses;
            bool next = session.MenuPulse(frame.Input, titleKeys.Next, direction: 1);
            bool previous = session.MenuPulse(frame.Input, titleKeys.Previous, direction: -1);
            if ((pressed & titleKeys.Cancel) != 0) FinishReplay();
            else if (next) view.Move(1);
            else if (previous) view.Move(-1);
            else if ((pressed & titleKeys.Done) != 0) view.Confirm();
        }
        catch (Exception error) when (IsPlaybackError(error))
        {
            GD.Print($"Replay stopped: {error.Message}");
            FinishReplay(error is NotSupportedException or InvalidDataException or StateCompileException ? error.Message : null);
        }
    }

    private void BeginInterruptedReplayReturn(Playback session, VersusBattle match)
    {
        // Both combat and victory can interrupt on an exhausted recording.
        match.ObserveReplayInterruption();
        interruptedReplayIssue = session.CombatReadIssue;
        if (interruptedReplayIssue is not null) GD.Print($"Replay stopped: {interruptedReplayIssue}");
        SaveReplayVersusStatistics(session, match);
        match.Dispose();
        battle = null;
        interruptedReplayReturn = InterruptedReplayReturn.OpenSelection;
        OpenReplayVersus(replayRound, ResumeInterruptedReplayServer);
        replayVersusReturn = localVersus;
    }

    private void ResumeCancelledReplaySelection()
    {
        if (interruptedReplayReturn == InterruptedReplayReturn.CancelSelection &&
            playingReplay is { ReachedEnd: true } && replayRound is not null)
        {
            replayRound = null;
            replaySelectionClosing = false;
            // start.f_selectScreen returned false. exitReplay has not run yet:
            // reopen title music on the synchronized stream, exactly once.
            ShowReplayServer(synchronizedExit: true);
            interruptedReplayReturn = InterruptedReplayReturn.ResumeCompletedServer;
            return;
        }
        if (playingReplay is not { ReachedEnd: false } || localVersus?.ResumesReplayServerOnCancel != true)
        {
            FinishReplay();
            return;
        }

        // A menu cancel unwinds selection, not the synchronized server page.
        // Keep the same tape cursor for the next recorded server action.
        bool fromVersus = localVersus.ReplayVersusRemappedControllers.HasValue;
        replayRound = null;
        replaySelectionClosing = false;
        // Go returns to the existing server menu after the VS screen's own outgoing fade.
        ShowReplayServer(fadeIn: !fromVersus);
    }

    private void ShowReplayServer(bool fadeIn = true, bool synchronizedExit = false)
    {
        if (playingReplay is { } replay) replay.MenuMode = "";
        replayVersusReturn = null;
        localVersus?.Dispose();
        localVersus = null;
        HideMenu();
        screenpackMenu!.Show();
        if (fadeIn) StartMenuFade(titleFades.Enter, entering: true);
        else ClearMenuFade();
        // Go reopens the title BGM on the same RNG stream while the tape is still active.
        if (playingReplay is { } session && (synchronizedExit || !session.ReachedEnd))
            music.PlayMotif("title", session.VersusSelection, clearWhenUndefined: true);
        else
            music.PlayMotif("title", clearWhenUndefined: true);
    }

    private void ResumeInterruptedReplayServer()
    {
        ShowReplayServer();
        interruptedReplayReturn = menuFade is null
            ? InterruptedReplayReturn.CancelServer : InterruptedReplayReturn.ResumeServer;
    }

    private void CommitReplayReturn()
    {
        // The selection loop exits before refresh once its outgoing fade has finished.
        if (interruptedReplayReturn == InterruptedReplayReturn.CancelSelection)
        {
            var selection = localVersus!;
            BeginReplaySelectionCancel(selection);
            if (localVersus == selection) selection.FinishExpiredReplayCancel();
        }
        else if (interruptedReplayReturn == InterruptedReplayReturn.ReturnToList)
            FinishReplay();
        else if (interruptedReplayReturn == InterruptedReplayReturn.None &&
            playingReplay is { MenuMode: "netplayversus", ReachedEnd: false })
            localVersus?.FinishPresentedReplaySelectionCancel();
    }

    private bool AdvanceInterruptedReplayReturn()
    {
        switch (interruptedReplayReturn)
        {
            case InterruptedReplayReturn.OpenSelection:
                // The closed replay supplies Escape on the first selection refresh.
                localVersus!.AdvanceReplay(default, InputBits.None, InputBits.None);
                interruptedReplayReturn = InterruptedReplayReturn.CancelSelection;
                return true;
            case InterruptedReplayReturn.CancelSelection:
                AdvanceReplaySelectionExit();
                return true;
            case InterruptedReplayReturn.ResumeCompletedServer:
                // main.f_menuCommonDraw refreshes the server (including its fade
                // cue) before testing Escape. Only a still-active fade eats Escape.
                screenpackMenu!.Advance();
                if (menuFade is not null) AdvanceMenuFade();
                if (menuFade is { IsFading: true })
                    interruptedReplayReturn = InterruptedReplayReturn.CancelServer;
                else
                {
                    screenpackMenu!.PlayCancel();
                    interruptedReplayReturn = InterruptedReplayReturn.ReturnToList;
                }
                return true;
            case InterruptedReplayReturn.ResumeServer:
                // The resumed synchronized menu refreshes once before the closed replay skips its incoming fade.
                screenpackMenu!.Advance();
                interruptedReplayReturn = InterruptedReplayReturn.CancelServer;
                return true;
            case InterruptedReplayReturn.CancelServer:
                // The resumed menu draws before consuming the closed replay's Escape.
                ClearMenuFade();
                screenpackMenu!.Advance();
                screenpackMenu!.PlayCancel();
                interruptedReplayReturn = InterruptedReplayReturn.ReturnToList;
                return true;
            default:
                return false;
        }
    }

    private void AdvanceReplaySelectionExit()
    {
        if (localVersus is not { } selection)
        {
            FinishReplay();
            return;
        }
        BeginReplaySelectionCancel(selection);
        // EOF cancels selection in the original. Its fade continues on neutral input
        // after the replay has stopped providing frames.
        if (localVersus == selection)
            selection.AdvanceReplay(default, InputBits.None, InputBits.None);
    }

    private void BeginReplaySelectionCancel(LocalVersusFlow selection)
    {
        if (replaySelectionClosing) return;
        replaySelectionClosing = true;
        selection.Cancel();
    }

    private void CompleteReplayBattle(Playback session)
    {
        if (arcade is not null || survival is not null)
        {
            CompleteDesktopBattle();
            return;
        }

        var finished = battle!;
        finished.ObserveReplayReturn();
        if (!session.ReachedEnd) session.SynchronizeAfterVersus();
        SaveReplayVersusStatistics(session, finished);
        session.WinCounts = finished.WinCounts;
        bool returnsToVersusSelection = finished.ModeName == "netplayversus" && replayRound is not null;
        finished.Dispose();
        battle = null;
        OpenReplayVersus(replayRound);
        if (returnsToVersusSelection) replayVersusReturn = localVersus;
        if (session.MissingContinuationSync)
            interruptedReplayReturn = InterruptedReplayReturn.OpenSelection;
    }

    private void SynchronizeCampaignAfterMatch(Action<int> resume)
    {
        if (playingReplay is { } replay)
        {
            replay.ReportPhase("campaign");
            if (replay.TrySynchronizeNextPhase()) resume(replay.Sync.Seed);
            else FinishReplay();
            return;
        }

        var session = netplay!;
        SynchronizeNetplay(() => resume(session.Timing.Seed));
    }

    private bool HandlePlaybackInput(InputEvent input)
    {
        bool escape = input is InputEventKey { Keycode: Key.Escape, Echo: false };
        if (replayWarning is { } warning)
        {
            var view = screenpackMenu!;
            bool cancel = escape || devices.MatchesPress(input, titleKeys.Cancel);
            if (cancel || input is InputEventKey { Echo: false } || devices.MatchesPress(input, titleKeys.Done))
            {
                view.PlayCue(warning.WarningSound(cancel));
                view.CloseInfoBox();
                view.Back();
                replayWarning = null;
            }
            return true;
        }
        if (playingReplay is null) return false;
        if (escape)
        {
            if (menuFade is { IsFading: true })
                ClearMenuFade();
            else
                FinishReplay();
        }
        return true;
    }

    private void FinishReplay(string? issue = null)
    {
        issue ??= interruptedReplayIssue;
        interruptedReplayIssue = null;
        interruptedReplayReturn = InterruptedReplayReturn.None;
        replayVersusReturn = null;
        bool wasPlaying = localVersus is not null || battle is not null || replayRound is not null
            || arcade is not null || survival is not null;
        bool hadReplay = playingReplay is not null;
        replayEnded = issue is null && playingReplay is { ReachedEnd: true, MissingContinuationSync: false };
        replaySelectionClosing = false;
        if (playingReplay is { } session && battle is { ModeName: "netplayversus" } interrupted)
            SaveReplayVersusStatistics(session, interrupted);
        ClearSynchronizedMode();
        playingReplay?.Dispose();
        playingReplay = null;
        afterMenuFade = null;
        ClearMenuFade();
        HideMenu();
        var view = screenpackMenu!;
        while (replayMenu is { } menu && !view.IsCurrentPage(menu.Page) && view.Back()) { }
        view.Show();
        // Go exitReplay calls uiResetTokenGuard: authored inputs are ignored on
        // the first Replay Select refresh; direct Escape and editing keys are not.
        replayListInputGuard = hadReplay && replayMenu is { } replay && view.IsCurrentPage(replay.Page);
        if (wasPlaying) music.PlayMotif("title", clearWhenUndefined: true);
        if (issue is not null) view.Report(issue);
        if (hadReplay) GD.Print("Replay playback returned to Replay Select.");
    }

    private void SaveReplayVersusStatistics(Playback session, VersusBattle finished)
    {
        if (replayRound is not { } selection) return;
        var (winner, elapsedTicks) = finished.ReadRecordedMatchResult();
        SaveNetplayVersusStatistics(session.Startup, selection, finished, winner, elapsedTicks);
    }

    private static bool IsPlaybackError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or StateCompileException;

    private readonly record struct ReplayStageCommands(LocalVersusFlow.ReplayStageInput Input,
        (int Index, long ByteOffset, long SyncOffset)? Source, InputBits Claimed1, InputBits Claimed2)
    {
        public object Observe() => new
        {
            source = Source is { } sample ? new { sample.Index, sample.ByteOffset, sample.SyncOffset } : null,
            menuButtons = new[] { (int)Input.Player1, (int)Input.Player2 },
            pressed = (int)Input.Pressed,
            repeatedDirections = (int)Input.RepeatedDirections,
            rosterClaimed = new[] { (int)Claimed1, (int)Claimed2 },
        };
    }

    private sealed class Playback : IDisposable
    {
        private const InputBits Buttons = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y
            | InputBits.Z | InputBits.S | InputBits.D | InputBits.W | InputBits.M;
        private readonly Stream stream;
        private readonly bool observeAnalogInput;
        private readonly PublicReplayReader source;
        private readonly ReplayControllerInput[] slots = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
        private readonly int repeatDelay, repeatRate, menuControllers;
        private readonly int[,] menuHeld = new int[ReplayControllerInput.ControllerCount, 2];
        private readonly InputBits[] extraMenuButtons = new InputBits[ReplayControllerInput.ControllerCount];
        private readonly InputBits[] loadedStageButtons = new InputBits[ReplayControllerInput.ControllerCount];
        private readonly InputBits[] commandStageButtons = new InputBits[ReplayControllerInput.ControllerCount];
        private readonly int[,] stageDirectionHolds = new int[ReplayControllerInput.ControllerCount, 4];
        private (int Index, long ByteOffset, long SyncOffset)? loadedStageSample;
        private InputBits loadedStageClaim1, loadedStageClaim2;
        private InputBits previous1, previous2;
        private (InputBits First, InputBits Second) loadedVersusPresses;
        private long menuFrame;
        private readonly long initialSyncOffset;
        private int inputSamples, pendingSyncTicks, introTicks, battleTicks, settlementTicks, victoryTicks;

        public DesktopStartupPlan Startup { get; }
        public bool UsesRollback { get; }
        public bool ReachedEnd { get; private set; }
        public bool MissingContinuationSync { get; private set; }
        public InputBits AdditionalMenuPresses { get; private set; }
        public (InputBits First, InputBits Second) VersusPresses { get; private set; }
        public ReplayStageCommands StageCommands { get; private set; }
        public string? CombatReadIssue { get; private set; }
        public ReplaySync Sync { get; private set; }
        public bool InInitialSync => source.LastSyncOffset == initialSyncOffset;
        public (int Index, long ByteOffset, long SyncOffset) MenuCursor() => (inputSamples, stream.Position, source.LastSyncOffset);
        public int[] RecordedButtons() => Array.ConvertAll(slots, slot => (int)slot.Buttons);
        public string MenuMode { get; set; } = "";
        public SynchronizedVersusSelection VersusSelection { get; } = new();
        public MatchWinCounts WinCounts { get; set; }

        public static Playback Open(DesktopStartupPlan startup, ScreenpackReplayMenu menu, ScreenpackMenuItem item,
            bool observeAnalogInput)
        {
            Stream stream = menu.OpenRecording(item);
            try { return new(startup, stream, observeAnalogInput); }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private Playback(DesktopStartupPlan startup, Stream stream, bool observeAnalogInput)
        {
            this.stream = stream;
            this.observeAnalogInput = observeAnalogInput;
            source = new PublicReplayReader(stream);
            var settings = ReplaySessionSettings.Create(startup.Configuration, source.Header);
            Startup = startup with { Configuration = settings.Configuration };
            // Playback allows a different local rollback setting. The recording determines its input boundaries.
            UsesRollback = source.Header.Strict.Any(setting => setting is { Path: "Netplay.RollbackNetcode", Value: "1" });
            repeatDelay = Timing("UiRepeatDelay", 30);
            repeatRate = Math.Max(1, Timing("UiRepeatRate", 4));
            menuControllers = int.TryParse(startup.Configuration.GetValue("Config", "Players"),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
                ? Math.Clamp(count, 1, ReplayControllerInput.ControllerCount)
                : 2;
            foreach (var issue in settings.HostSettingIssues)
                GD.Print($"Replay host setting {issue.Setting.Path}: {issue.Kind}");
            Synchronize();
            initialSyncOffset = source.LastSyncOffset;
        }

        public void Synchronize()
        {
            long previousPosition = stream.Position;
            ApplySync(source.ReadSync(), previousPosition);
        }

        public void SynchronizeAfterVersus()
        {
            long previousPosition = stream.Position;
            if (source.TryReadNextSync(out var sync))
            {
                ApplySync(sync, previousPosition);
                return;
            }
            ReachedEnd = true;
            if (previousPosition == stream.Length) return;
            // Go closes the replay when post-match sync cannot find a marker, then
            // unwinds the reopened selection and server before leaving replay mode.
            MissingContinuationSync = true;
            GD.Print($"Replay synchronization failed: replay sync marker not found from offset {previousPosition}.");
        }

        private void ApplySync(ReplaySync sync, long previousPosition)
        {
            Sync = sync;
            VersusSelection.Reseed(Sync.Seed);
            long marker = source.LastSyncOffset;
            previous1 = previous2 = InputBits.None;
            loadedVersusPresses = VersusPresses = default;
            menuFrame = 0;
            inputSamples = pendingSyncTicks = introTicks = battleTicks = settlementTicks = victoryTicks = 0;
            Array.Clear(menuHeld);
            Array.Clear(extraMenuButtons);
            AdditionalMenuPresses = InputBits.None;
            ResetStageCommands();
            GD.Print($"Replay synchronized: seed={Sync.Seed} pmTime={Sync.PreMatchTime} marker={marker} skippedBytes={marker - previousPosition}");
        }

        public bool HasCompleteRecord()
        {
            const int syncRecordBytes = sizeof(long) + 2 * sizeof(int);
            long position = stream.Position;
            if (stream.Length - position < syncRecordBytes) return false;
            Span<ReplayControllerInput> scratch = stackalloc ReplayControllerInput[ReplayControllerInput.ControllerCount];
            try { return source.ReadFrame(scratch) is ReplayFrameReadResult.Frame or ReplayFrameReadResult.SyncMarker; }
            catch (InvalidDataException) { return false; }
            finally { stream.Position = position; }
        }

        public bool TrySynchronizeNextPhase()
        {
            var status = source.ReadFrame(slots);
            if (status == ReplayFrameReadResult.EndOfFile)
            {
                ReachedEnd = true;
                return false;
            }
            if (status == ReplayFrameReadResult.Frame)
                throw new InvalidDataException("Recorded input remained at the game's replay synchronization boundary.");
            Synchronize();
            return true;
        }

        public (ReplayFrameReadResult Status, TwoPlayerInputFrame Input, InputBits Pressed1, InputBits Pressed2) ReadMenu(
            bool globalMenu = false, int remappedControllers = 0,
            (int Index, long ByteOffset, long SyncOffset)? stageSample = null)
        {
            // Go's refresh steps command buffers from the previously loaded
            // tape sample. The update at the end loads the next sample.
            StepStageCommands();
            VersusPresses = loadedVersusPresses;
            loadedStageClaim1 = loadedStageClaim2 = InputBits.None;
            var frame = ReadUiInput(menuFrame++, globalMenu, remappedControllers);
            loadedVersusPresses = frame.Status == ReplayFrameReadResult.Frame ? (frame.Pressed1, frame.Pressed2) : default;
            if (frame.Status == ReplayFrameReadResult.EndOfFile) ResetStageCommands();
            else
            {
                float threshold = Startup.Configuration.ControllerSensitivity.Stick;
                for (int i = 0; i < menuControllers; i++)
                    loadedStageButtons[i] = (remappedControllers & (1 << i)) != 0
                        ? InputBits.None : slots[i].Buttons | slots[i].Analog.MenuDirections(threshold);
                loadedStageSample = frame.Status == ReplayFrameReadResult.Frame ? stageSample : null;
            }
            return frame;
        }

        // The select loop shares input consumption between roster and stage
        // queries. Keep that ownership with the loaded sample and controller.
        public void ClaimLoadedStageCommands(InputBits first, InputBits second)
        {
            loadedStageClaim1 |= first;
            loadedStageClaim2 |= second;
        }

        private void StepStageCommands()
        {
            ReadOnlySpan<InputBits> directions = [InputBits.Up, InputBits.Down, InputBits.Left, InputBits.Right];
            InputBits pressed = InputBits.None;
            InputBits repeated = InputBits.None;
            for (int controller = 0; controller < menuControllers; controller++)
            {
                InputBits current = loadedStageButtons[controller];
                InputBits claimed = controller == 0 ? loadedStageClaim1
                    : controller == 1 ? loadedStageClaim2 : InputBits.None;
                pressed |= current & ~commandStageButtons[controller] & ~claimed;
                commandStageButtons[controller] = current;
                for (int direction = 0; direction < directions.Length; direction++)
                {
                    InputBits bit = directions[direction];
                    ref int held = ref stageDirectionHolds[controller, direction];
                    if (LocalVersusFlow.MenuRepeat(current, bit, ref held, repeatDelay, repeatRate) && held > 1 &&
                        (claimed & bit) == 0)
                        repeated |= bit;
                }
            }
            StageCommands = new(new(commandStageButtons[0] & ~loadedStageClaim1,
                    commandStageButtons[1] & ~loadedStageClaim2, pressed, repeated),
                loadedStageSample, loadedStageClaim1, loadedStageClaim2);
        }

        private void ResetStageCommands()
        {
            Array.Clear(loadedStageButtons);
            Array.Clear(commandStageButtons);
            Array.Clear(stageDirectionHolds);
            loadedStageSample = null;
            loadedStageClaim1 = loadedStageClaim2 = InputBits.None;
            StageCommands = default;
        }

        private (ReplayFrameReadResult Status, TwoPlayerInputFrame Input, InputBits Pressed1, InputBits Pressed2) ReadUiInput(
            long tick, bool globalMenu = false, int remappedControllers = 0)
        {
            var frame = Read(tick, out var status, allowUnmappedSlots: globalMenu);
            // Replay restores the signed axes, then applies the menu-only overlay just like local input.
            float threshold = Startup.Configuration.ControllerSensitivity.Stick;
            frame = frame with
            {
                Player1 = frame.Player1 | frame.Analog1.MenuDirections(threshold),
                Player2 = globalMenu && menuControllers == 1
                    ? InputBits.None : frame.Player2 | frame.Analog2.MenuDirections(threshold)
            };
            AdditionalMenuPresses = InputBits.None;
            if (globalMenu)
            {
                // The synchronized server chooser uses Go's getInput(-1): all configured
                // controller lists can operate it, without assigning these slots to fighters.
                for (int i = 2; i < menuControllers; i++)
                {
                    InputBits current = (remappedControllers & (1 << i)) != 0
                        ? InputBits.None : slots[i].Buttons | slots[i].Analog.MenuDirections(threshold);
                    AdditionalMenuPresses |= current & ~extraMenuButtons[i];
                    extraMenuButtons[i] = current;
                }
            }
            else
            {
                // Unsupported nonzero slots would already have been rejected by Read.
                Array.Clear(extraMenuButtons);
            }
            var pressed1 = frame.Player1 & ~previous1;
            var pressed2 = frame.Player2 & ~previous2;
            previous1 = frame.Player1;
            previous2 = frame.Player2;
            return (status, frame, pressed1, pressed2);
        }

        public TwoPlayerInputFrame? ReadCombat(long tick) => ReadCombat(tick, allowUnmappedSlots: false);

        private TwoPlayerInputFrame? ReadCombat(long tick, bool allowUnmappedSlots)
        {
            var frame = Read(tick, out var status, allowUnmappedSlots);
            if (status == ReplayFrameReadResult.EndOfFile) return null;
            if (tick < 0) introTicks++;
            else battleTicks++;
            return frame;
        }

        public TwoPlayerInputFrame? ReadCooperativeCombat(long tick) => ReadCombat(tick, allowUnmappedSlots: true);

        public TwoPlayerInputFrame? ReadVersusCombat(long tick)
        {
            try
            {
                return ReadCombat(tick, allowUnmappedSlots: true);
            }
            catch (InvalidDataException error)
            {
                // An incomplete frame exits the fight just like EOF, but keeps its read failure.
                CombatReadIssue = error.Message;
                return null;
            }
        }

        public TwoPlayerInputFrame? ReadSettlement()
        {
            var frame = Read(-1, out var status);
            if (status == ReplayFrameReadResult.EndOfFile) return null;
            previous1 = frame.Player1;
            previous2 = frame.Player2;
            settlementTicks++;
            return frame;
        }

        public (TwoPlayerInputFrame Input, InputBits Pressed)? ReadVictory(int? remappedControllers)
        {
            var frame = ReadUiInput(-1, remappedControllers.HasValue, remappedControllers.GetValueOrDefault());
            if (frame.Status == ReplayFrameReadResult.EndOfFile) return null;
            victoryTicks++;
            // Victory UI follows the current controller remap, not the raw all-slot round-skip signal.
            var input = frame.Input with { RoundSkipRequested = ((slots[0].Buttons | slots[1].Buttons) & Buttons) != 0 };
            return (input, frame.Pressed1 | frame.Pressed2 | AdditionalMenuPresses);
        }

        public void ReportPhase(string phase) =>
            GD.Print($"Replay {phase}: recorded={inputSamples} markerNeutral={pendingSyncTicks} intro={introTicks} "
                + $"battle={battleTicks} settlement={settlementTicks} victory={victoryTicks}");

        public bool MenuPulse(TwoPlayerInputFrame input, InputBits mask, int direction)
        {
            int column = direction > 0 ? 0 : 1;
            bool pulse = Repeat(input.Player1, ref menuHeld[0, column]) | Repeat(input.Player2, ref menuHeld[1, column]);
            for (int i = 2; i < menuControllers; i++)
                pulse |= Repeat(extraMenuButtons[i], ref menuHeld[i, column]);
            return pulse;

            bool Repeat(InputBits buttons, ref int held)
            {
                held = (buttons & mask) == 0 ? 0 : held + 1;
                int elapsed = held - 1 - repeatDelay;
                return held == 1 || held > 1 && elapsed >= 0 && elapsed % repeatRate == 0;
            }
        }

        private int Timing(string key, int fallback) =>
            int.TryParse(Startup.Configuration.GetValue("Input", key), CultureInfo.InvariantCulture, out int value)
                ? value : fallback;

        private TwoPlayerInputFrame Read(long tick, out ReplayFrameReadResult status, bool allowUnmappedSlots = false)
        {
            long? offset = observeAnalogInput ? stream.Position : null;
            status = source.ReadFrame(slots);
            if (status == ReplayFrameReadResult.Frame) inputSamples++;
            else if (status == ReplayFrameReadResult.EndOfFile) ReachedEnd = true;
            // The original supplies neutral input until the current screen or match reaches its sync call.
            else if (status == ReplayFrameReadResult.SyncMarker) pendingSyncTicks++;
            // The stock network modes bind fighters from the two selected controllers.
            // The cooperative second controller can drive fighter slot 3; raw slot 3 does not.
            // Go still scans all raw action buttons for global intro/win-pose requests.
            InputBits actionButtons = slots[0].Buttons | slots[1].Buttons;
            for (int i = 2; i < slots.Length; i++)
            {
                if (!allowUnmappedSlots && slots[i] != default)
                    throw new NotSupportedException($"Replay input uses controller slot {i + 1}.");
                actionButtons |= slots[i].Buttons;
            }
            return new(tick, slots[0].Buttons, slots[1].Buttons)
            {
                Analog1 = slots[0].Analog,
                Analog2 = slots[1].Analog,
                ObservedReplayFrameOffset = status == ReplayFrameReadResult.Frame ? offset : null,
                RoundSkipRequested = (actionButtons & Buttons) != 0,
            };
        }

        public void Dispose() => stream.Dispose();
    }
}
