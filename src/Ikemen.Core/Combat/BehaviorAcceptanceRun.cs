using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ikemen.Core;

namespace Ikemen.Core.Combat;

/// <summary>Supplies fixed inputs and records the observations produced by an acceptance scenario.</summary>
public sealed class BehaviorAcceptanceRun
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record TapeRow(string Domain, int Tick, int[] Players);
    private sealed record NetworkRow(int Phase, int Tick, int[] Players);
    private sealed record StopPoint(string Domain, string? Event, int? Tick)
    {
        public bool IsValid(Limits limits)
        {
            int limit = limits.ForDomain(Domain);
            return limit > 0 && (Tick is { } tick ? Event is null && tick >= 0 && tick < limit : !string.IsNullOrWhiteSpace(Event));
        }
    }
    private sealed record Limits(int Battle, int Ui, int Postmatch = 0, int Pause = 0)
    {
        public int ForDomain(string domain) => domain switch
        {
            "battle" => Battle, "ui" => Ui, "postmatch" => Postmatch, "pause" => Pause, _ => 0
        };
    }
    private sealed record Scene(int Schema, string Id, string Entry, int? Seed, Limits Limits, TapeRow[] Input, StopPoint? Stop,
        NetworkRow[]? DelayInput, NetworkRow[]? RollbackInput, bool UiFromStartup = false, bool PreventFrameSkip = false,
        bool ObserveHelpers = false, bool ObserveDamage = false, bool ObserveEnvironmentColor = false,
        bool ObserveSpriteSelection = false, bool ObserveMatchLineup = false, bool ObserveContinueCredits = false, bool ObserveAnalogInput = false,
        bool ObserveWelcomeBoundary = false, bool ObserveCamera = false);
    private sealed record Observation(string Domain, string Phase, int Tick, object Values);
    private sealed record UiInputObservation(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Stage,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Selected,
        int SessionClock, int[] Input);
    private sealed record Event(string Domain, string Phase, int Tick, string Key, object Values);
    private sealed record PartnerObservation(int Slot, object? Sample);
    public sealed record RankingObservation(string Mode, int Place, bool Editing, string Initials);

    private readonly Scene scene;
    private readonly string tracePath;
    private readonly Dictionary<(string Domain, int Tick), (InputBits First, InputBits Second)> input = new();
    private readonly Dictionary<(int Phase, int Tick), (InputBits Host, InputBits Guest)> delayInput, rollbackInput;
    private readonly List<Observation> observations = new();
    private readonly List<Event> events = new();
    private string? previousStage;
    private string previousUiGroup = "", previousUiMode = "";
    private string? previousPostmatchStage;
    private object? pendingDemoRanking;
    private bool demoReturning, demoRankingDisplayed, demoRankingHasMatchResult, pendingDemoBattleReturn;
    private (int Tick, int InputIndex, bool DemoReturning)? pendingUiRefresh;
    private (int Tick, int SessionClock)? pendingContinueRefresh;
    private bool sawMatch, returningFromPause;
    private bool pendingUiStop;
    private bool pendingArcadeReturn, observeArcadeReturnContext;
    private bool pendingSurvivalReturn;
    private (int[][][] Selected, int Stage)? survivalSelection;
    // Before entering selection or battle, every presentation is a desktop refresh and both teams are empty.
    private bool inInitialMenus = true;
    private (int[][][] Selected, int SelectedStage)? arcadeTitleReturnSelection;
    private int uiTick, battleTick, postmatchTick, pauseTick;
    private int desktopUiRefreshes;
    private int? arcadeFightUiActions, arcadeFightStartClock;
    private Dictionary<string, object>? pendingPostmatchClock;
    private int? lastUiInput, welcomeRefreshes;
    private bool arcadeUiCleanupObserved;
    private string? completion;
    private readonly string? diagnosticStartupClockSha256;

    public int? Seed => scene.Seed;
    public bool CaptureOpening => scene.Entry == "game";
    public bool ObservingWelcome => welcomeRefreshes is not null && !Finished;
    public bool CapturesAnalogInput => scene.ObserveAnalogInput;
    public bool CapturePostmatch => scene.Limits.Postmatch > 0;
    public bool CapturePause => scene.Limits.Pause > 0;
    public bool UsesDelayInput => scene.DelayInput is not null;
    public bool UsesRollbackInput => scene.RollbackInput is not null;
    public bool Finished => completion is not null;
    /// <summary>The battle observation index that the next accepted frame will use.</summary>
    public int NextBattleObservationTick => battleTick;
    /// <summary>The input actually awaiting an interface refresh. Absent during battle-only updates.</summary>
    public int? PendingUiObservationTick => pendingUiRefresh?.Tick;
    public bool Passed => completion == "complete";
    public bool TimedOut => completion == "timeout";

    public static BehaviorAcceptanceRun Open(string source, string output) => Open(source, output, null);

    public static BehaviorAcceptanceRun Open(string source, string output, string? diagnosticStartupClockSha256)
    {
        if (diagnosticStartupClockSha256 is not null &&
            (diagnosticStartupClockSha256.Length != 64 || !diagnosticStartupClockSha256.All(char.IsAsciiHexDigit)))
            throw new InvalidDataException("Invalid diagnostic startup clock digest.");
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        if (File.Exists(output)) throw new IOException($"Acceptance trace already exists: {output}");
        using var stream = File.OpenRead(source);
        var scene = JsonSerializer.Deserialize<Scene>(stream, Json);
        if (scene is not { Schema: 1, Limits: not null, Input: not null } ||
            string.IsNullOrWhiteSpace(scene.Id) || scene.Entry is not ("engine" or "game") ||
            scene.Seed is <= 0 or int.MaxValue || scene.Limits is { Battle: < 0 } or { Ui: < 0 } or { Battle: 0, Ui: 0 } ||
            scene.UiFromStartup && (scene.Entry != "game" || scene.Limits.Ui == 0) ||
            scene.PreventFrameSkip && (scene.Limits.Battle == 0 || scene.DelayInput is not null || scene.RollbackInput is not null) ||
            (scene.ObserveHelpers || scene.ObserveDamage || scene.ObserveEnvironmentColor || scene.ObserveSpriteSelection ||
                scene.ObserveMatchLineup || scene.ObserveAnalogInput || scene.ObserveCamera) &&
                scene.Limits.Battle == 0 ||
            scene.ObserveContinueCredits && (scene.Entry != "game" || scene.Limits.Postmatch <= 0) ||
            scene.Limits is { Postmatch: < 0 } or { Pause: < 0 } || (scene.Entry == "engine" &&
                (scene.Limits.Battle == 0 || scene.Limits.Postmatch != 0 ||
                 scene.DelayInput is not null || scene.RollbackInput is not null)) ||
            scene.Limits.Pause > 0 && (scene.Entry != "game" || scene.Limits.Battle == 0 ||
                scene.DelayInput is not null || scene.RollbackInput is not null) ||
            scene.Stop is { } stop && !stop.IsValid(scene.Limits))
            throw new InvalidDataException("Invalid acceptance scenario, limits or stop point.");
        return new BehaviorAcceptanceRun(scene, Path.GetFullPath(output), diagnosticStartupClockSha256);
    }

    private BehaviorAcceptanceRun(Scene scene, string tracePath, string? diagnosticStartupClockSha256)
    {
        this.diagnosticStartupClockSha256 = diagnosticStartupClockSha256;
        this.scene = scene;
        this.tracePath = tracePath;
        foreach (var row in scene.Input)
        {
            int limit = scene.Limits.ForDomain(row.Domain);
            if (row.Tick < 0 || row.Tick >= limit || row.Players is not { Length: 2 } ||
                row.Players.Any(mask => mask is < 0 or > 0x3fff) ||
                !input.TryAdd((row.Domain, row.Tick), ((InputBits)row.Players[0], (InputBits)row.Players[1])))
                throw new InvalidDataException($"Invalid or duplicate acceptance input for {row.Domain} tick {row.Tick}.");
        }
        delayInput = ReadNetworkTape(scene.DelayInput, "delay");
        rollbackInput = ReadNetworkTape(scene.RollbackInput, "rollback");
    }

    private static Dictionary<(int Phase, int Tick), (InputBits Host, InputBits Guest)> ReadNetworkTape(
        NetworkRow[]? rows, string name)
    {
        Dictionary<(int Phase, int Tick), (InputBits Host, InputBits Guest)> result = new();
        foreach (var row in rows ?? [])
        {
            if (row is null || row.Phase < 0 || row.Tick < 0 || row.Players is not { Length: 2 } ||
                row.Players.Any(mask => mask is < 0 or > 0x3fff) ||
                !result.TryAdd((row.Phase, row.Tick), ((InputBits)row.Players[0], (InputBits)row.Players[1])))
                throw new InvalidDataException($"Invalid or duplicate acceptance {name} input.");
        }
        return result;
    }

    public InputBits ReadDelayInput(int phase, int tick, bool isHost)
    {
        var (host, guest) = delayInput.GetValueOrDefault((phase, tick));
        return isHost ? host : guest;
    }

    public InputBits ReadRollbackInput(int phase, int tick, bool isHost)
    {
        var (host, guest) = rollbackInput.GetValueOrDefault((phase, tick));
        return isHost ? host : guest;
    }

    /// <summary>Includes completed startup refreshes in the UI input tape before controls are active.</summary>
    public void ObserveStartupLoading(int sessionClock, int refreshes, string group = "")
    {
        if (scene.UiFromStartup) ObserveStartupRefreshes(sessionClock, refreshes, "loading", group, "");
    }

    /// <summary>The quick command processes each player flag and refreshes before selecting a stage or fighters.</summary>
    public void ObserveQuickStartup(int refreshes) => ObserveQuickStartup(refreshes, 0, "");

    /// <summary>Full-theme player registration continues the clock after any completed loading refreshes.</summary>
    public void ObserveQuickStartup(int refreshes, int sessionClock, string group) =>
        ObserveStartupRefreshes(sessionClock, refreshes, null, group, "quickvs");

    private void ObserveStartupRefreshes(int sessionClock, int refreshes, string? presentation, string group, string mode)
    {
        for (int refresh = 0; refresh < refreshes && !Finished; refresh++)
        {
            int clock = unchecked(sessionClock + refresh);
            StepUi(null, null, clock, static (_, _) => { });
            ObserveUiRefresh(presentation, clock, 1, initialGroup: group, initialMode: mode);
        }
    }

    public void ObserveWelcomeOpen(bool before, bool after, bool visible)
    {
        if (!scene.ObserveWelcomeBoundary || !CaptureOpening || Finished || uiTick >= scene.Limits.Ui) return;
        AddEvent("ui", "start", uiTick, "welcome-first-run", new { before, after, inputTick = lastUiInput });
        if (!visible) return;
        welcomeRefreshes = 0;
        AddEvent("ui", "start", uiTick, "welcome-enter", new { inputTick = lastUiInput });
    }

    public void ObserveWelcomeClose(bool cancel, bool visible, string source, int? controller, string? token)
    {
        if (!ObservingWelcome || visible || uiTick >= scene.Limits.Ui) return;
        AddEvent("ui", "end", uiTick, "welcome-dismissed", new
        {
            ret = !cancel, decision = cancel ? "cancel" : "confirm", refreshCount = welcomeRefreshes,
            inputTick = lastUiInput, source, controller, token
        });
        welcomeRefreshes = null;
    }

    public void StepUi(string? stage, string? selected, int sessionClock, Action<InputBits, InputBits> deliver,
        bool inTitleSection = false, bool replayEnded = false, bool refreshCommitted = false, RankingObservation? ranking = null,
        (string Group, string Mode)? arcadeReturnContext = null, (string Group, string Mode)? menuContext = null)
    {
        if (stage is "victory" or "results" or "continue")
        {
            if (CapturePostmatch) { StepPostmatch(stage, sessionClock, deliver); return; }
            stage = "results";
        }
        previousPostmatchStage = null;
        if (scene.Limits.Ui == 0 || Finished) return;
        if (uiTick == scene.Limits.Ui) { Finish("timeout"); return; }
        int tick = uiTick++;
        lastUiInput = tick;
        var (first, second) = input.GetValueOrDefault(("ui", tick));
        int inputIndex = observations.Count;
        var values = new UiInputObservation(stage, selected, sessionClock, [(int)first, (int)second]);
        observations.Add(new("ui", "input", tick, values));
        if (CaptureOpening) pendingUiRefresh = (tick, inputIndex, demoReturning);
        if (stage is not (null or "opening" or "title" or "info-box" or "menu" or "loading"))
            inInitialMenus = false;
        if (stage is not null && stage != previousStage)
        {
            bool closedInfoBox = previousStage == "info-box" && stage is "title" or "menu";
            previousStage = stage;
            AddEvent("ui", "input", tick, "ui-stage", new { stage });
            if (stage == "info-box") AddEvent("ui", "input", tick, "info-box-open", new { stage, selected });
            else if (closedInfoBox) AddEvent("ui", "input", tick, "info-box-dismissed", new { stage, selected });
            // A completed mode can return to a submenu of Title Info with its original focus.
            bool returning = sawMatch || returningFromPause;
            if (stage == "title" || stage == "menu" && inTitleSection && returning)
            {
                AddEvent("ui", "input", tick, returning ? "title-return" : "title", new { stage = "title" });
                returningFromPause = false;
            }
            else if (stage == "select")
                AddEvent("ui", "input", tick, "selection-open", new { stage });
        }
        if (stage == "replay-select" && replayEnded)
            AddEvent("ui", "input", tick, "replay-return", new { stage });
        if (!Finished && !pendingUiStop) deliver(first, second);
        if (!CaptureOpening) FinishAtTick("ui", tick);
        else if (refreshCommitted) ObserveUiRefresh(stage, sessionClock, 1, ranking,
            arcadeReturnContext: arcadeReturnContext, menuContext: menuContext);
    }

    /// <summary>Removes the outgoing Arcade screen label when the resulting refresh has no input stage.</summary>
    public void ObserveArcadeTransitionInput(string outgoingStage)
    {
        if (pendingUiRefresh is not { } refresh) return;
        var row = observations[refresh.InputIndex];
        if (row.Values is UiInputObservation sample && sample.Stage == outgoingStage)
            observations[refresh.InputIndex] = row with { Values = sample with { Stage = null, Selected = null } };
    }

    /// <summary>Records which screen actually refreshed after a demo ranking or its following storyboard ended.</summary>
    public void ObserveDemoIntermissionHandoffInput(string stage, string? titleFocus)
    {
        if (Finished || !demoRankingDisplayed || pendingUiRefresh is not { DemoReturning: true } refresh ||
            stage is not ("title" or "opening")) return;
        var row = observations[refresh.InputIndex];
        if (row.Values is not UiInputObservation sample || sample.Stage is not ("ranking" or "opening") ||
            sample.Stage == stage) return;

        // The terminal step stops refreshing its own screen. Keep the sampled buttons
        // and attribute the input to the screen that actually presented this refresh.
        observations[refresh.InputIndex] = row with
        {
            Values = sample with { Stage = stage, Selected = stage == "title" ? titleFocus : null },
        };
        previousStage = stage;
        AddEvent("ui", "input", refresh.Tick, "ui-stage", new { stage });
        if (stage == "title")
            AddEvent("ui", "input", refresh.Tick, demoRankingHasMatchResult ? "title-return" : "title", new { stage });
    }

    /// <summary>Starts counting fight motif steps after a complete desktop UI prefix.</summary>
    public bool BeginArcadeUiClock(int fightClock)
    {
        arcadeTitleReturnSelection = null;
        arcadeUiCleanupObserved = false;
        bool canTrack = scene.UiFromStartup && !CapturePause && battleTick == 0;
        arcadeFightStartClock = canTrack ? fightClock : null;
        arcadeFightUiActions = canTrack ? 0 : null;
        return canTrack;
    }

    public bool BeginSurvivalUiClock(int fightClock, bool continuation)
    {
        if (!continuation) return BeginArcadeUiClock(fightClock);
        // No intervening Lua refresh between encounters. Each wrapper has its own cleanup.
        bool tracked = arcadeUiCleanupObserved && arcadeFightUiActions.HasValue;
        arcadeUiCleanupObserved = false;
        if (!tracked) InvalidateArcadeUiClock();
        return tracked;
    }

    public void ObserveSurvivalSelection(SurvivalCampaign campaign, SelectRoster? roster)
    {
        survivalSelection = null;
        if (roster is null || campaign.Current?.OpponentTeam is not { } opponents) return;
        int[][][] sides = new int[2][][];
        int side = 0;
        foreach (var team in new[] { campaign.PlayerTeam, opponents })
        {
            var picks = new List<int[]>();
            foreach (var member in team.Members)
            {
                int index = -1;
                for (int i = 0; i < roster.Characters.Count; i++)
                {
                    var entry = roster.Characters[i];
                    if (!string.Equals(entry.DefinitionPath, member.DefinitionPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (index >= 0 || entry.Excluded || entry.Kind != SelectRosterEntryKind.Character) return;
                    index = i;
                }
                if (index < 0) return;
                picks.Add([index, member.Palette]);
            }
            sides[side++] = picks.ToArray();
        }
        int stage = -1;
        for (int i = 0; i < roster.Stages.Count; i++)
        {
            if (!string.Equals(roster.Stages[i].DefinitionPath, campaign.Stage, StringComparison.OrdinalIgnoreCase)) continue;
            if (stage >= 0) return;
            stage = i + 1;
        }
        if (stage > 0) survivalSelection = (sides, stage);
    }

    public void ObserveArcadeFightUiAction()
    {
        // A launch inside the last VS step precedes that step's end record.
        // Check the complete menu prefix at the first actual fight action.
        if (arcadeFightStartClock is { } startClock)
        {
            if (desktopUiRefreshes != startClock) arcadeFightUiActions = null;
            arcadeFightStartClock = null;
        }
        arcadeFightUiActions++;
        // uiAction increments the UI clock before the motif consumes the queued input.
        if (pendingPostmatchClock is { } pending && arcadeFightUiActions is { } actions)
            pending["ui_frame_counter"] = unchecked(desktopUiRefreshes + actions);
        pendingPostmatchClock = null;
    }

    public void InvalidateArcadeUiClock()
    {
        pendingPostmatchClock = null;
        arcadeFightStartClock = null;
        arcadeFightUiActions = null;
    }

    /// <summary>Counts the match wrapper's cleanup update before the campaign resumes.</summary>
    public void ObserveArcadeFightUiCleanup()
    {
        if (arcadeUiCleanupObserved) return;
        arcadeUiCleanupObserved = true;
        arcadeFightUiActions++;
    }

    /// <summary>Retains the engine selection submitted by the campaign returning to its title.</summary>
    public void ObserveArcadeTitleReturnSelection(int[][][] selected, int selectedStage)
    {
        if (CaptureOpening && observeArcadeReturnContext)
            arcadeTitleReturnSelection = (selected, selectedStage);
    }

    /// <summary>Records the stage refreshed after the UI step, using the pre-increment session clock.</summary>
    /// <returns>Whether this refresh recorded the supplied Local VS return.</returns>
    public bool ObserveUiRefresh(string? stage, int sessionClock, int presentations, RankingObservation? ranking = null,
        string? arcadeTitleFocus = null, string? initialGroup = null, string initialMode = "",
        (string Group, string Mode, int[][][] Selected, int SelectedStage)? selection = null,
        (string Group, string Mode)? arcadeReturnContext = null,
        (string Group, string Mode)? menuContext = null, bool arcadeIntroVersusRefresh = false,
        (string Group, string Mode)? demoReturnContext = null,
        (string Group, string Mode)? localVersusReturnContext = null) =>
        ObserveUiRefresh(null, stage, sessionClock, presentations, ranking, arcadeTitleFocus, initialGroup,
            initialMode, selection, arcadeReturnContext, menuContext, arcadeIntroVersusRefresh, demoReturnContext,
            localVersusReturnContext);

    /// <summary>Includes the roster actually used by the selection page. The original overload
    /// stays available to games already built against the public acceptance API.</summary>
    public bool ObserveUiRefresh(SelectRoster? selectionRoster, string? stage, int sessionClock, int presentations,
        RankingObservation? ranking = null, string? arcadeTitleFocus = null, string? initialGroup = null,
        string initialMode = "", (string Group, string Mode, int[][][] Selected, int SelectedStage)? selection = null,
        (string Group, string Mode)? arcadeReturnContext = null,
        (string Group, string Mode)? menuContext = null, bool arcadeIntroVersusRefresh = false,
        (string Group, string Mode)? demoReturnContext = null,
        (string Group, string Mode)? localVersusReturnContext = null)
    {
        if (pendingUiRefresh is not { } refresh) return false;
        bool recordedLocalVersusReturn = false;
        int tick = refresh.Tick;
        bool terminalTick = scene.Stop is { Domain: "ui", Tick: { } last } && last == tick;
        if (!Finished && presentations > 0)
        {
            desktopUiRefreshes++;
            // Each actual committed interface refresh advances the UI counter once.
            // A terminal battle action may share a session tick with this refresh.
            if (CaptureDemoRefresh) demoUiCounter = unchecked(demoUiCounter + 1);
            var sample = (UiInputObservation)observations[refresh.InputIndex].Values;
            if (ObservingWelcome && sample.Stage == "info-box") welcomeRefreshes++;
            if (demoTitleHandoff is { } title && title.Tick == tick && demoRankingDisplayed && demoReturning &&
                stage == "title" && sample.Stage == "ranking")
            {
                ObserveDemoIntermissionHandoffInput(stage, title.Focus);
            }
            if (arcadeIntroVersusRefresh && stage == "versus" && sample.Stage == "intro")
            {
                // The storyboard completed before the VS refresh polled this input.
                observations[refresh.InputIndex] = new("ui", "input", tick, sample with { Stage = stage });
                previousStage = stage;
                AddEvent("ui", "input", tick, "ui-stage", new { stage });
            }
            var values = new Dictionary<string, object>
            {
                ["input"] = sample.Input, ["session_clock"] = sessionClock, ["frame_counter"] = sessionClock
            };
            if (stage is not null) values["stage"] = stage;
            if (stage == "select" && selectionRoster?.SourcePath is { } rosterReference) values["roster_reference"] = rosterReference;
            if (ranking is not null) values["ranking"] = ranking;
            if (selection is null && inInitialMenus && initialGroup is not null)
                selection = (initialGroup, initialMode, [[], []], -1);
            var arcadeReturn = observeArcadeReturnContext ? arcadeReturnContext : null;
            var demoContext = pendingDemoBattleReturn || pendingDemoRanking is not null || demoRankingDisplayed
                ? demoReturnContext : null;
            // The original may run the intro after the demo ranking before its title loop resumes.
            if (demoRankingDisplayed && stage == "opening" && demoContext is { } opening)
                demoContext = (opening.Group, "demo");
            var demoReturn = pendingDemoBattleReturn ? demoContext : null;
            if (demoReturnContext is null || selection is not null) loadedDemo = null;
            if (loadedDemo is { } lineup && (demoContext ?? demoReturnContext) is { } owner)
            {
                selection = (owner.Group, owner.Mode, lineup.Fighters, lineup.Stage);
                values["ui_frame_counter"] = demoUiCounter;
            }
            (string Group, string Mode)? context = arcadeReturn ?? demoContext ?? menuContext;
            if (stage == "ranking" && context is { Mode: "survival" or "survivalcoop" })
            {
                if (survivalSelection is { } lineupAtReturn)
                {
                    values["selected"] = lineupAtReturn.Selected;
                    values["selected_stage"] = lineupAtReturn.Stage;
                }
                if (arcadeUiCleanupObserved && arcadeFightUiActions is { } survivalActions)
                    values["ui_frame_counter"] = unchecked(desktopUiRefreshes + survivalActions);
            }
            // The reference reports the demo's stage event before the context and battle handoff.
            if (demoContext is not null) ObserveUiRefreshEvents(stage, arcadeTitleFocus, refresh);
            if (selection is { } state)
            {
                context ??= (state.Group, state.Mode);
                values["selected"] = state.Selected;
                values["selected_stage"] = state.SelectedStage;
                if (battleTick == 0) values["ui_frame_counter"] = unchecked(sessionClock + 1);
            }
            // The score table still belongs to the submitted fight. start.lua
            // clears the engine selection on the next launch, not when the table opens.
            bool returnedTitle = stage == "title" && arcadeReturn is { Mode: "" };
            if (returnedTitle || stage == "ranking" && arcadeReturn is { Mode: "arcade" })
            {
                if (arcadeTitleReturnSelection is { } submitted)
                {
                    values["selected"] = submitted.Selected;
                    values["selected_stage"] = submitted.SelectedStage;
                }
                // Go counts Lua refreshes and fight uiAction calls independently
                // of presentations, then advances the UI clock during cleanup.
                if (arcadeUiCleanupObserved && arcadeFightUiActions is { } actions)
                    values["ui_frame_counter"] = unchecked(desktopUiRefreshes + actions);
                if (returnedTitle) arcadeTitleReturnSelection = null;
            }
            if (context is null && (previousUiMode is "arcade" or "versus") && initialGroup is not null)
                context = (initialGroup, initialMode);
            if (context is { } ui)
            {
                values["mode"] = ui.Mode;
                values["group"] = ui.Group;
                if (ui.Mode != previousUiMode)
                    AddEvent("ui", "end", tick, "mode_changed", new { mode = ui.Mode });
                if (ui.Group != previousUiGroup)
                    AddEvent("ui", "end", tick, "group_changed", new { group = ui.Group });
                previousUiMode = ui.Mode;
                previousUiGroup = ui.Group;
            }
            var versusReturn = stage == "select" ? localVersusReturnContext : null;
            if (versusReturn is { } returnedVersus)
            {
                values["group"] = returnedVersus.Group;
                values["mode"] = returnedVersus.Mode;
            }
            observations.Add(new("ui", "end", tick, values));
            if (demoContext is null) ObserveUiRefreshEvents(stage, arcadeTitleFocus, refresh);
            if (pendingSurvivalReturn && context is { } survivalReturn)
            {
                pendingSurvivalReturn = false;
                AddEvent("ui", "end", tick, "return_to_ui", new { group = survivalReturn.Group, mode = survivalReturn.Mode });
            }
            if (demoReturn is { } returnedDemo)
            {
                pendingDemoBattleReturn = false;
                AddEvent("ui", "end", tick, "return_to_ui", new { group = returnedDemo.Group, mode = returnedDemo.Mode });
            }
            if (arcadeReturn is { } returned)
            {
                if (pendingArcadeReturn)
                {
                    pendingArcadeReturn = false;
                    AddEvent("ui", "end", tick, "return_to_ui", new { group = returned.Group, mode = returned.Mode });
                }
                if (returned.Mode == "") observeArcadeReturnContext = false;
            }
            if (versusReturn is { } localReturn)
            {
                AddEvent("ui", "end", tick, "return_to_ui", new { group = localReturn.Group, mode = localReturn.Mode });
                recordedLocalVersusReturn = true;
            }
        }
        pendingUiRefresh = null;
        if (pendingUiStop || terminalTick)
        {
            pendingUiStop = false;
            Finish(presentations > 0 ? "complete" : "early-exit");
        }
        return recordedLocalVersusReturn;
    }

    private void ObserveUiRefreshEvents(string? stage, string? arcadeTitleFocus,
        (int Tick, int InputIndex, bool DemoReturning) refresh)
    {
        int tick = refresh.Tick;
        if (arcadeTitleFocus is not null && sawMatch && stage is "title" or "menu")
        {
            // The final storyboard reuses this refresh for the restored title. Keep the
            // sampled buttons and publish the stage and focus that actually refreshed.
            var row = observations[refresh.InputIndex];
            var sample = (UiInputObservation)row.Values;
            observations[refresh.InputIndex] = row with { Values = sample with { Stage = "title", Selected = arcadeTitleFocus } };
            previousStage = stage;
            returningFromPause = false;
            AddEvent("ui", "input", tick, "ui-stage", new { stage = "title" });
            AddEvent("ui", "input", tick, "title-return", new { stage = "title" });
            return;
        }
        if (!refresh.DemoReturning) return;
        // runHiscore's terminal step can refresh the restored title or the next storyboard.
        if (stage == "ranking" && pendingDemoRanking is { } demoRanking)
        {
            pendingDemoRanking = null;
            demoRankingDisplayed = true;
            demoRankingHasMatchResult = pendingDemoBattleReturn;
            AddEvent("ui", "end", tick, "demo-ranking", demoRanking);
        }
        if (stage == "title" && demoReturning)
        {
            demoReturning = false;
            pendingDemoRanking = null;
            AddEvent("ui", "end", tick, "demo-title-return", new { stage });
            if (demoRankingDisplayed)
                AddEvent("ui", "end", tick, "demo-cycle-complete", new { stage });
            demoRankingDisplayed = false;
            demoRankingHasMatchResult = false;
        }
    }

    // The title selection table in the reference survives a demo until a real
    // selection replaces it. Capture only unique row identities; guessing an index for
    // repeated, excluded or filtered definitions would turn a missing field into evidence.
    private (int[][][] Fighters, int Stage)? loadedDemo;
    private int demoUiCounter;
    private bool demoCounting;
    private (int Tick, string Focus)? demoTitleHandoff;

    public bool CaptureDemoRefresh { get; private set; }

    /// <summary>Opt in before the first host refresh. Existing public tapes stay unchanged by default.</summary>
    public void EnableDemoRefreshCapture()
    {
        if (uiTick != 0 || battleTick != 0) throw new InvalidOperationException("Start capture before the run.");
        CaptureDemoRefresh = CaptureOpening;
    }

    public void ObserveDemoTitleHandoff(string? focus)
    {
        if (CaptureDemoRefresh && pendingUiRefresh is { } refresh && !string.IsNullOrEmpty(focus))
            demoTitleHandoff = (refresh.Tick, focus);
    }

    /// <summary>Counts a real demo motif action, not a redraw, a clock sample or an input row.</summary>
    public void ObserveDemoUiAction()
    {
        if (demoCounting && !Finished) demoUiCounter = unchecked(demoUiCounter + 1);
    }

    private static (int[][][] Fighters, int Stage)? ReadDemoRoster(QuickVersusMatch match, SelectRoster? roster)
    {
        if (roster is null) return null;
        int Player(string path)
        {
            int result = -1;
            for (int i = 0; i < roster.Characters.Count; i++)
            {
                var entry = roster.Characters[i];
                if (!string.Equals(entry.DefinitionPath, path, StringComparison.OrdinalIgnoreCase)) continue;
                if (result >= 0 || entry.Excluded || entry.Kind != SelectRosterEntryKind.Character) return -1;
                result = i;
            }
            return result;
        }
        var setup = match.Definition.Setup;
        int first = Player(setup.Player1), second = Player(setup.Player2), stage = -1;
        if (first < 0 || second < 0) return null;
        for (int i = 0; i < roster.Stages.Count; i++)
        {
            if (!string.Equals(roster.Stages[i].DefinitionPath, setup.Stage, StringComparison.OrdinalIgnoreCase))
                continue;
            if (stage >= 0) return null;
            stage = i + 1;
        }
        if (stage < 1) return null;
        int[][][] fighters = [[[first, match.Player1.Palette]], [[second, match.Player2.Palette]]];
        return (fighters, stage);
    }

    public void ObserveDemoStart(QuickVersusMatch match, bool showBars) => ObserveDemoStart(match, showBars, null);

    public void ObserveDemoStart(QuickVersusMatch match, bool showBars, SelectRoster? roster)
    {
        if (battleTick >= scene.Limits.Battle) return;
        demoCounting = CaptureDemoRefresh && !sawMatch && (battleTick == 0 || loadedDemo is not null);
        loadedDemo = demoCounting ? ReadDemoRoster(match, roster) : null;
        AddEvent("battle", "demo", battleTick, "demo-start", new
        {
            fighters = new[] { match.Definition.Setup.Player1, match.Definition.Setup.Player2 },
            palettes = new[] { match.Player1.Palette, match.Player2.Palette },
            ai = new[] { match.Player1.AiLevel, match.Player2.AiLevel },
            stage = match.Definition.Setup.Stage, bars = showBars
        });
    }

    /// <summary>Records the loaded matchup at its first playable battle frame.</summary>
    public void ObserveMatchLineup(QuickVersusMatch match, CombatFrame frame)
    {
        if (!scene.ObserveMatchLineup || !CaptureOpening || Finished || battleTick >= scene.Limits.Battle) return;
        observations.Add(new("battle", "match-lineup", battleTick, new
        {
            fighters = new[] { match.Definition.Setup.Player1, match.Definition.Setup.Player2 },
            // Report the in-battle resolved choice, not the input button's requested slot.
            palettes = new[] { frame.Player1.PaletteNumber ?? match.Player1.Palette,
                frame.Player2.PaletteNumber ?? match.Player2.Palette },
            stage = match.Definition.Setup.Stage
        }));
    }

    public void ObserveDemoEnd((int Winner, MatchWinCounts Wins, int MatchTime)? result = null)
    {
        demoReturning = true;
        // script.go game(): the completed match returns to the title script and
        // advances its UI counter before the next refresh. Aborts are not returns.
        if (demoCounting && result is not null) demoUiCounter = unchecked(demoUiCounter + 1);
        else loadedDemo = null;
        demoCounting = false;
        if (battleTick == 0 || Finished) return;
        int tick = battleTick - 1;
        if (result is { } match)
        {
            pendingDemoBattleReturn = true;
            RecordMatchReturn(tick, match.Winner, match.Wins, "demo", match.MatchTime, demo: true);
        }
        else
            AddEvent("battle", "demo", tick, "demo-end", new { mode = "demo" });
    }

    public void ObserveDemoRanking(IEnumerable<TimeAttackRecord> rows) =>
        pendingDemoRanking = new
        {
            mode = "arcade", readOnly = true,
            rows = rows.Select(row => new { row.Name, row.Score, row.Time, row.Win, chars = row.Characters }).ToArray()
        };

    public void ObservePublishedDemoRanking(IEnumerable<PublishedRankingRecord> rows) =>
        pendingDemoRanking = new
        {
            mode = "arcade", readOnly = true,
            rows = rows.Select(row => new { row.Name, row.Score, row.Time, row.Win, chars = row.Characters }).ToArray()
        };

    public void ObserveConfirmedVictory(TwoPlayerInputFrame frame, int sessionClock) =>
        StepPostmatch("victory", sessionClock, deliver: null, frame);

    public void ObserveNetplayReturn(int seed, int preMatchTime)
    {
        if ((UsesDelayInput || UsesRollbackInput) && sawMatch && uiTick > 0)
            AddEvent("ui", "input", uiTick - 1, "netplay-return", new { seed, preMatchTime });
    }

    public void ObserveRollbackFrame(int networkPhase, int wireTick, uint checksum, InputBits first, InputBits second)
    {
        if (!UsesRollbackInput || Finished) return;
        if (battleTick == scene.Limits.Battle) { Finish("timeout"); return; }
        observations.Add(new("battle", "rollback", battleTick++, new
        {
            networkPhase, wireTick, checksum, input = new[] { (int)first, (int)second }
        }));
    }

    public void ObserveRollbackResult(int winner)
    {
        if (!UsesRollbackInput || battleTick == 0 || Finished) return;
        sawMatch = true;
        AddEvent("battle", "rollback", battleTick - 1, "rollback-result", new { winner });
    }

    private void StepPostmatch(string stage, int sessionClock, Action<InputBits, InputBits>? deliver,
        TwoPlayerInputFrame? replayFrame = null)
    {
        if (Finished) return;
        pendingContinueRefresh = null;
        if (postmatchTick == scene.Limits.Postmatch) { Finish("timeout"); return; }
        int tick = postmatchTick++;
        var (first, second) = replayFrame is { } frame ? (frame.Player1, frame.Player2)
            : input.GetValueOrDefault(("postmatch", tick));
        var values = new Dictionary<string, object>
        {
            ["stage"] = stage, ["session_clock"] = sessionClock, ["input"] = new[] { (int)first, (int)second }
        };
        pendingPostmatchClock = scene.ObserveContinueCredits && arcadeFightUiActions.HasValue ? values : null;
        observations.Add(new("postmatch", "input", tick, values));
        if (stage != previousPostmatchStage)
        {
            previousPostmatchStage = stage;
            AddEvent("postmatch", "input", tick, "postmatch-stage", new { stage });
            if (stage == "continue") AddEvent("postmatch", "input", tick, "continue-open", new { stage });
        }
        if (scene.ObserveContinueCredits && stage == "continue")
            pendingContinueRefresh = (tick, sessionClock);
        if (!Finished) deliver?.Invoke(first, second);
        if (pendingContinueRefresh is null) FinishAtTick("postmatch", tick);
    }

    public void ObserveContinueRefresh(int sessionClock, (int Before, int After, bool Accepted)? decision)
    {
        if (Finished || pendingContinueRefresh is not { } refresh || refresh.SessionClock != sessionClock) return;
        pendingContinueRefresh = null;
        if (decision is { } credits)
            observations.Add(new("postmatch", "continue-credits", refresh.Tick,
                new { credits.Before, credits.After, credits.Accepted }));
        FinishAtTick("postmatch", refresh.Tick);
    }

    public bool TryReadBattle(long frame, out TwoPlayerInputFrame result)
    {
        result = default;
        if (Finished || frame < 0 && !CaptureOpening || battleTick >= scene.Limits.Battle) return false;
        result = BattleInput(frame, battleTick);
        return true;
    }

    /// <summary>Samples the real pause menu before dispatching the next paused UI input.</summary>
    public void StepPause(string? selected, int sessionClock, int gameTime, Action<InputBits, InputBits> deliver)
    {
        if (Finished || !CapturePause) return;
        if (pauseTick == scene.Limits.Pause) { Finish("timeout"); return; }
        int tick = pauseTick++;
        var (first, second) = input.GetValueOrDefault(("pause", tick));
        observations.Add(new("pause", "input", tick, new
        {
            stage = "pause", selected, sessionClock, gameTime, battleTick = battleTick - 1,
            input = new[] { (int)first, (int)second }
        }));
        deliver(first, second);
        FinishAtTick("pause", tick);
    }

    public void ObservePauseOpened()
    {
        if (CapturePause && battleTick > 0)
            AddEvent("battle", "motif-end", battleTick - 1, "pause-open", new { stage = "pause" });
    }

    public void ObservePauseClosed()
    {
        if (!CapturePause) return;
        previousStage = null;
        if (pauseTick > 0)
            AddEvent("pause", "input", pauseTick - 1, "pause-close", new { stage = "pause" });
    }

    public void ObservePauseTitleReturn()
    {
        if (CapturePause) returningFromPause = true;
    }

    public CombatInputTape CreateEngineTape()
    {
        if (scene.Entry != "engine" || scene.Seed is not { } seed)
            throw new InvalidDataException("A MatchTrace scenario requires an engine entry and a seed.");
        return new(seed, Array.AsReadOnly(Enumerable.Range(0, scene.Limits.Battle)
            .Select(tick => BattleInput(tick, tick)).ToArray()));
    }

    private TwoPlayerInputFrame BattleInput(long frame, int tick)
    {
        var (first, second) = input.GetValueOrDefault(("battle", tick));
        const InputBits skip = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z;
        return new(frame, first, second) { RoundSkipRequested = ((first | second) & skip) != 0 };
    }

    public void ObserveBattle(CombatFrame frame, int? winnerTeam, string? mode = null, int? sessionClock = null) =>
        ObserveBattleFrame(frame, winnerTeam, mode, resolvesMatch: true, completesMatch: true, sessionClock: sessionClock);

    public void ObserveBattleResolution(CombatFrame frame, int winnerTeam, string? mode = null, int? sessionClock = null) =>
        ObserveBattleFrame(frame, winnerTeam, mode, resolvesMatch: true, completesMatch: false, sessionClock: sessionClock);

    public void ObserveBattleSettlement(CombatFrame frame, int winnerTeam, string? mode = null, int? sessionClock = null,
        int? returnedMatchTime = null) =>
        ObserveBattleFrame(frame, winnerTeam, mode, resolvesMatch: false, completesMatch: true, sessionClock: sessionClock,
            returnedMatchTime: returnedMatchTime);

    /// <summary>Samples an actual battle tick while the motif owns the results screen.</summary>
    public void ObserveBattlePostmatch(CombatFrame frame, int? winnerTeam, string? mode, int motifRngState, int? sessionClock = null) =>
        ObserveBattlePostmatch(frame, winnerTeam, mode, motifRngState, sessionClock, null);

    public void ObserveBattlePostmatch(CombatFrame frame, int? winnerTeam, string? mode, int motifRngState, int? sessionClock,
        int? returnedMatchTime) =>
        ObserveBattleFrame(frame, winnerTeam, mode, resolvesMatch: false, completesMatch: winnerTeam.HasValue,
            motifRngState: motifRngState, sessionClock: sessionClock, returnedMatchTime: returnedMatchTime);

    /// <summary>Records the return from the live match after its last simulated tick.</summary>
    public void ObserveBattleReturn(int winner, MatchWinCounts wins, string? mode, int matchTime)
    {
        if (battleTick > 0 && !Finished)
        {
            pendingArcadeReturn = observeArcadeReturnContext = mode == "arcade";
            RecordMatchReturn(battleTick - 1, winner, wins, mode, matchTime);
        }
    }

    private void RecordMatchReturn(int tick, int winner, MatchWinCounts wins, string? mode, int? matchTime, bool demo = false)
    {
        if (!demo) sawMatch = true;
        if (matchTime is { } ticks)
        {
            if (CaptureOpening && mode is ("survival" or "survivalcoop" or "teamcoop")) pendingSurvivalReturn = true;
            // The original publishes both the engine return value and the normalized result,
            // even when the scenario requests a stop at the first event.
            events.Add(new("battle", "end", tick, "match_complete", new { winner, matchTime = ticks, mode }));
        }
        if (demo)
            events.Add(new("battle", "demo", tick, "demo-end", new { mode }));
        AddEvent("battle", "end", tick, "match-complete",
            new { winner = winner == 0 ? -1 : winner, wins = new[] { wins.Player1, wins.Player2 } });
        if (scene.Stop is { Domain: "battle", Event: { } stop } &&
            (matchTime.HasValue && stop == "match_complete" || demo && stop == "demo-end"))
            Finish("complete");
    }

    public void ObserveExperimentalChallengerArcadeLaunch(int encounter, int controller, string stage, string opponent)
    {
        if (battleTick < scene.Limits.Battle)
            AddEvent("battle", "start", battleTick, "challenger-arcade-launch", new { encounter, controller, stage, opponent });
    }

    public void ObserveExperimentalChallengerResult(int winner, int? nextController)
    {
        if (battleTick > 0)
            AddEvent("battle", "end", battleTick - 1, "challenger-bout-result", new { winner, nextController });
    }

    /// <summary>Lets the next input sample observe a rebuilt selection after a settled match.</summary>
    public void ObserveSelectionReopened() => previousStage = null;

    /// <summary>Lets the next input sample observe the selection reopened by a settled replay.</summary>
    public void ObserveReplaySelectionReopened() => ObserveSelectionReopened();

    public void ObserveBattleInterruption(string? mode) => ObserveBattleInterruption(mode, null);

    public void ObserveBattleInterruption(string? mode, int? matchTime)
    {
        if (battleTick > 0)
        {
            if (CaptureOpening && mode == "randomtest") pendingSurvivalReturn = true;
            var values = matchTime is { } ticks
                ? (object)new { winner = -1, mode, match_time = ticks }
                : new { winner = -1, mode };
            AddEvent("battle", "end", battleTick - 1, "match_interrupted", values);
        }
        previousStage = null;
    }

    private void ObserveBattleFrame(CombatFrame frame, int? winnerTeam, string? mode, bool resolvesMatch, bool completesMatch,
        int? motifRngState = null, int? sessionClock = null, int? returnedMatchTime = null)
    {
        if (Finished || battleTick >= scene.Limits.Battle) return;
        inInitialMenus = false;
        int tick = battleTick++;
        var inputBits = new[] { (int)frame.Input.Player1, (int)frame.Input.Player2 };
        observations.Add(new("battle", "input", tick, sessionClock is { } clock
            ? (object)new { engine_tick = frame.Tick, input = inputBits, game_time = frame.ScriptGameTime, session_clock = clock }
            : new { engine_tick = frame.Tick, input = inputBits, game_time = frame.ScriptGameTime }));
        if (scene.ObserveAnalogInput)
        {
            // A victory screen can consume a replay record without either root polling its axes.
            var skipped = frame.SkippedAnalogInput;
            observations.Add(new("battle", "analog-input", tick, new
            {
                engine_tick = frame.Tick,
                players = new[] { skipped.First ? null : frame.Input.Analog1.ToArray(),
                    skipped.Second ? null : frame.Input.Analog2.ToArray() },
                replay_frame_offset = skipped.First && skipped.Second ? null : frame.Input.ObservedReplayFrameOffset
            }));
        }
        if (tick == 0)
        {
            var (first, second) = frame.Lineup;
            observations.Add(new("battle", "lineup", tick, new
            {
                team_modes = new[] { (int)first.Mode, (int)second.Mode },
                team_sizes = new[] { first.Size, second.Size }
            }));
        }
        if (frame.PartnerInputs is { Count: > 0 } partnerInputs)
            observations.Add(new("battle", "partner-input", tick, new
            {
                partners = partnerInputs.Select(input => new
                {
                    input.Slot,
                    buttons = frame.Partners?.Any(fighter => fighter.Slot == input.Slot && fighter.ExecutionDisabled) == true
                        ? (int?)null : (int)input.Buttons
                }).ToArray()
            }));
        observations.Add(new("battle", "script-start", tick, new
        {
            players = new[] { frame.Player1.ScriptStart, frame.Player2.ScriptStart }
        }));
        if (frame.Player1.BeforePushBoxes.HasValue) ObserveCollisions(frame, tick);
        observations.Add(new("battle", "end", tick, new
        {
            engine_tick = frame.Tick, round_state = frame.RoundState, time = frame.Time,
            rng_state = frame.PreMotifRngState ?? frame.RngState,
            input = inputBits, mode,
            players = new[] { Player(frame.Player1), Player(frame.Player2) },
            partners = Partners(frame, Player)
        }));
        if (scene.ObserveCamera)
        {
            // Sample the committed frame. A rounded viewport midpoint is not the source camera.
            float x = frame.CapturedCameraX ?? throw new InvalidDataException("Missing frame camera centre.");
            var draw = frame.DrawCamera;
            observations.Add(new("battle", "camera", tick, new
            {
                engine_tick = frame.Tick, center = new[] { x, frame.CameraY },
                scale = frame.CameraScale, base_scale = frame.CameraBaseScale,
                viewport = new[] { frame.ViewLeft, frame.ViewRight },
                offset = new[] { frame.CameraOffset.X, frame.CameraOffset.Y },
                anchor_y = frame.CameraZoomAnchorY, draw = new[] { draw.X, draw.Y, draw.Scale }
            }));
        }
        if (scene.ObserveEnvironmentColor)
        {
            var effect = frame.EnvironmentColor is { } fill
                ? new { color = new[] { fill.Color.Red, fill.Color.Green, fill.Color.Blue }, fill.Time, fill.Under }
                : null;
            observations.Add(new("battle", "environment-color", tick, new { effect }));
        }
        if (scene.ObserveSpriteSelection)
            observations.Add(new("battle", "sprite-selection", tick, new
            {
                players = new[] { SelectedSprite(frame.Player1), SelectedSprite(frame.Player2) },
                partners = Partners(frame, SelectedSprite)
            }));
        if (scene.ObserveDamage)
            observations.Add(new("battle", "damage", tick, new
            {
                players = new[] { Damage(frame.Player1), Damage(frame.Player2) },
                partners = Partners(frame, Damage)
            }));
        if (scene.ObserveHelpers)
        {
            observations.Add(new("battle", "object-contacts", tick, new
            {
                contacts = frame.Contacts.Select(c => new { c.Attacker, c.Target, c.AttackerId, c.TargetId,
                    c.Guarded, c.Reversed, c.ProjectileId }).ToArray()
            }));
            observations.Add(new("battle", "helpers", tick, new { helpers = frame.Helpers?.Select(Helper).ToArray() ?? [] }));
        }
        if (frame.Player1.Tag.HasValue || frame.Player2.Tag.HasValue)
        {
            var fighters = new[] { frame.Player1, frame.Player2 }.Concat(frame.Partners ?? [])
                .Where(fighter => fighter.Tag.HasValue)
                .Select(fighter =>
                {
                    var tag = fighter.Tag!.Value;
                    return new { fighter.Slot, leader = tag.LeaderSlot, tag.Standby, fighter.Control };
                }).ToArray();
            observations.Add(new("battle", "tag", tick, new { fighters }));
        }
        if (frame.Partners is { Count: > 0 })
            observations.Add(new("battle", "recovery", tick, new
            {
                players = new[] { Recovery(frame.Player1), Recovery(frame.Player2) },
                partners = Partners(frame, Recovery)
            }));
        observations.Add(new("battle", "motif-end", tick, new
        {
            rng_state = motifRngState ?? frame.ArcadeMotifEnd?.RngState ?? frame.RngState,
            dialogue_active = frame.ArcadeMotifEnd?.DialogueActive ?? (frame.Dialogue is not null)
        }));
        if (frame.Frame == 0) AddEvent("battle", "end", tick, "battle-start", new { round = frame.Round.Number });
        if (winnerTeam is { } winner)
        {
            if (resolvesMatch)
                AddEvent("battle", "resolution", tick, "match-resolved",
                    new { winner = winner == 0 ? -1 : winner, wins = new[] { frame.Round.FirstWins, frame.Round.SecondWins } });
            if (completesMatch && !Finished)
                RecordMatchReturn(tick, winner, new(frame.Round.FirstWins, frame.Round.SecondWins), mode, returnedMatchTime);
        }
        FinishAtTick("battle", tick);
        if (!Finished && battleTick == scene.Limits.Battle)
        {
            if (scene.Entry == "engine" && scene.Stop is null) Finish("complete");
            else if (winnerTeam is null || !completesMatch) Finish("timeout");
        }
    }

    public void OnExit(bool successful = false) =>
        Finish(successful && sawMatch && scene.Stop is null ? "complete" : "early-exit");

    private void FinishAtTick(string domain, int tick)
    {
        if (scene.Stop is { } stop && stop.Domain == domain && stop.Tick == tick) Finish("complete");
    }

    private void AddEvent(string domain, string phase, int tick, string key, object values)
    {
        if (Finished) return;
        events.Add(new(domain, phase, tick, key, values));
        if (scene.Stop is { } stop && stop.Domain == domain && stop.Event == key ||
            scene.Stop is null && scene.Entry == "game" && key == "title-return")
        {
            // The original writes the rest of the current refresh even when a UI event requests a stop.
            if (domain == "ui" && pendingUiRefresh is not null) pendingUiStop = true;
            else Finish("complete");
        }
    }

    private void Finish(string result)
    {
        if (Finished) return;
        // A failed capture must not start a second write during desktop error handling.
        completion = result;
        string temporary = tracePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                created = true;
                if (diagnosticStartupClockSha256 is null)
                    JsonSerializer.Serialize(stream, new { schema = 1, observations, events, completion = result }, Json);
                else
                    JsonSerializer.Serialize(stream, new { schema = 1, observations, events, completion = result,
                        diagnostic_startup_clock_sha256 = diagnosticStartupClockSha256 }, Json);
            }
            File.Move(temporary, tracePath);
        }
        catch
        {
            if (created) File.Delete(temporary);
            throw;
        }
    }

    private static PartnerObservation[] Partners(CombatFrame frame, Func<FighterFrame, object?> sample) =>
        frame.Partners?.Select(player => new PartnerObservation(player.Slot, sample(player))).ToArray() ?? [];

    private static object SelectedSprite(FighterFrame fighter) => new
    {
        sprite = fighter.Presented?.GetSpriteElement() is { IsBlankSprite: false } element
            ? new[] { unchecked((ushort)element.Group), unchecked((ushort)element.Number) } : null
    };

    private static object Helper(HelperFrame helper)
    {
        var f = helper.Fighter;
        return new
        {
            helper.Id, helper.RootId, helper.ParentId, helper.HelperId, helper_type = (int)helper.Type, helper.TeamSide, f.Slot,
            clsn_proxy = helper.CollisionProxy, own_clsn_scale = helper.OwnCollisionScale,
            f.State, f.StateTime, f.Action, f.Facing, f.Life, f.Hit.Power, f.HitPauseTime,
            position = new[] { f.Position.X, f.Position.Y, f.Position.Z },
            velocity = new[] { f.Velocity.X, f.Velocity.Y, f.Velocity.Z },
            size_box = new[] { f.SizeBox.Left, f.SizeBox.Top, f.SizeBox.Right, f.SizeBox.Bottom },
            target_ids = f.TargetIds ?? Array.Empty<int>(), helper.BinderId, helper.BindTime, target_bound = f.TargetBinding is not null
        };
    }

    private void ObserveCollisions(CombatFrame frame, int tick)
    {
        observations.Add(new("battle", "collision", tick, new
        {
            players = new[] { WorldBoxes(frame.Player1), WorldBoxes(frame.Player2) },
            partners = Partners(frame, WorldBoxes),
            contacts = frame.Contacts,
            resolved_contacts = frame.Contacts.Select(contact => new
            {
                contact.Attacker, contact.Target, contact.Guarded, contact.Reversed, contact.ProjectileId
            }).ToArray()
        }));
        var players = new[] { CheckedWorldBoxes(frame.Player1), CheckedWorldBoxes(frame.Player2) };
        var partners = Partners(frame, CheckedWorldBoxes);
        object hitCheck = scene.ObserveHelpers
            ? new { players, partners, helpers = (frame.Helpers ?? []).Where(h => h.TeamSide != 0)
                .Select(h => new { h.Id, sample = CheckedWorldBoxes(h.Fighter) }).ToArray() }
            : new { players, partners };
        observations.Add(new("battle", "hit-check", tick, hitCheck));
    }

    private static object? WorldBoxes(FighterFrame player) => player.BeforePushBoxes is { } boxes
        ? new { world_attack = boxes.Attack.WorldBounds(), world_hurt = boxes.Hurt.WorldBounds() }
        : null;

    private static object? CheckedWorldBoxes(FighterFrame player)
    {
        if (player.CheckedBoxes is not { } boxes) return null;
        var transform = boxes.Attack.Transform;
        return new
        {
            origin = new[] { transform.X, transform.Y },
            world_attack = boxes.Attack.WorldBounds(), world_hurt = boxes.Hurt.WorldBounds()
        };
    }

    private static object Recovery(FighterFrame player) => new
    {
        down_time = player.Recovery.DownTime, fall_count = player.Recovery.FallCount
    };

    private static object Damage(FighterFrame player) => new
    {
        player.Life, player.Recovery.Alive, player.Hit.PendingDamage, player.Hit.HitDamage, player.Hit.GuardDamage,
        player.Hit.Kill, player.Hit.GuardKo, guarded = player.Hit.GetHitGuarded
    };

    private static object Player(FighterFrame player) => new
    {
        state = player.State, state_time = player.StateTime, action = player.Action,
        air_element = player.Animation?.ElementIndex, air_element_time = player.Animation?.ElementTime,
        draw_element = player.Presented?.ElementIndex,
        position = new[] { player.Position.X, player.Position.Y, player.Position.Z },
        facing = player.Facing, life = player.Life, power = player.Hit.Power, hit_pause_time = player.HitPauseTime,
        guarded = player.Hit.GetHitGuarded, hit_time = player.Hit.HitTime
    };
}
