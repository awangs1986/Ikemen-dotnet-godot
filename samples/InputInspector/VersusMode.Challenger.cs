using System;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class VersusMode
{
    // Opting into local rollback diagnostics also opts into their verified
    // synthetic Challenger route. Standard physical play is still experimental.
    private static bool ChallengerEnabledFor(VersusBattle live) =>
        System.Environment.GetEnvironmentVariable("IKEMEN_EXPERIMENTAL_CHALLENGER") switch
        {
            "0" => false,
            "1" => true,
            _ => live.UsesOfflineRollbackAudit,
        };

    // The official diagnostic setting opts in. A disabled motif or unsupported host
    // layout must not route synthetic commands into a partially supported VS screen.
    internal static bool SupportsTeamChallengerDiagnostics(DesktopStartupPlan startup,
        ScreenpackChallenger layout, int playerCount, TeamMode format, TeamMode guestFormat, (int First, int Second) sizes) =>
        System.Environment.GetEnvironmentVariable("IKEMEN_EXPERIMENTAL_TEAM_CHALLENGER") != "0" &&
        System.Environment.GetEnvironmentVariable("IKEMEN_EXPERIMENTAL_CHALLENGER") != "0" &&
        layout.Enabled && layout.PauseTick <= 0 && layout.DisplayTicks >= 0 && playerCount >= 2 &&
        ScreenpackMenuKeys.ParseMask(layout.TriggerKeys) != InputBits.None &&
        ScreenpackMenuKeys.ReadValue(startup, "Attract Mode", "enabled").Trim() is not ("1" or "true" or "True") &&
        ScreenpackSelectLayout.Load(startup).IsDeclared &&
        HasTeamMenu(startup, "arcade", 1, format, sizes.First) &&
        HasTeamMenu(startup, "versus", 1, format, sizes.First) &&
        HasTeamMenu(startup, "versus", 2, guestFormat, sizes.Second);

    private sealed record ChallengerBout(ArcadeFlow? Campaign, int Owner, int Guest, MatchWinCounts ArcadeWins,
        bool UsesOfflineAudit, TeamMode? TeamFormat, TeamMode GuestFormat, (int First, int Second) TeamSizes,
        LocalVersusFlow.Selection? Selection = null, int? NativeSelectClock = null, int? RuntimeSelectClock = null);

    private sealed record ChallengerPresentation(Control Surface, Node2D Art, ScreenpackChallenger Layout,
        GodotScreenpackFade Fade, ScreenpackColorFade FadeIn, ScreenpackColorFade FadeOut, int OutgoingTicks)
    {
        internal int Tick { get; set; }
    }

    private ChallengerPresentation? challengerPresentation;
    private ChallengerBout? challengerBout;
    private ScreenpackChallenger? challengerLayout;
    private ScreenpackSelectLayout? challengerSelectionLayout;
    private bool challengerRequestHeld;

    private bool TryBeginChallenger(VersusBattle live, TwoPlayerInputFrame physical) =>
        TryBeginChallenger(live, physical, auditedInput: false);

    private bool TryBeginAuditedChallenger(VersusBattle live, TwoPlayerInputFrame synthetic) =>
        TryBeginChallenger(live, synthetic, auditedInput: true);

    private bool TryBeginChallenger(VersusBattle live, TwoPlayerInputFrame commandInput, bool auditedInput)
    {
        // A physical input can never enter the diagnostic command list, or vice versa.
        if (arcade is not { } campaign || challengerBout is not null ||
            live.UsesRollback || live.UsesOfflineRollbackAudit != auditedInput || matchPause is not null || victoryScreen is not null ||
            playingReplay is not null || netplay is not null || demo || exitAfterMatch)
            return false;
        TeamMode? teamFormat = auditedInput && live.TeamChallengerDiagnosticFormat is { } format &&
            campaign.CanOpenTeamChallenger(format) ? format : null;
        if (!campaign.CanOpenChallenger && !teamFormat.HasValue) return false;
        var layout = challengerLayout ??= ScreenpackChallenger.Load(Startup);
        // A live lead-in consumes physical commands. The independent rollback auditor
        // still owns its synthetic command stream and only accepts an immediate pause.
        bool attract = ScreenpackMenuKeys.ReadValue(Startup, "Attract Mode", "enabled").Trim() is "1" or "true" or "True";
        if (!layout.Enabled || (auditedInput && layout.PauseTick > 0) || layout.DisplayTicks < 0 || devices.PlayerCount < 2 ||
            attract || campaign.ChallengerLeadController != 1 ||
            !(challengerSelectionLayout ??= ScreenpackSelectLayout.Load(Startup)).IsDeclared)
            return false;
        var start = ScreenpackMenuKeys.ParseMask(layout.TriggerKeys);
        bool held = ((commandInput.Player1 | commandInput.Player2) & start) != 0;
        bool edge = held && !challengerRequestHeld;
        challengerRequestHeld = held;
        if (!edge) return false;
        int owner = campaign.ChallengerLeadController, guest = 3 - owner;
        var requester = layout.FindRequester([owner, guest], (slot, token) =>
        {
            int controller = slot == 0 ? owner : guest;
            var buttons = controller == 1 ? commandInput.Player1 : commandInput.Player2;
            return (buttons & ScreenpackMenuKeys.ParseMask(token)) != 0;
        }, localArcadeEligible: true, attractMode: false, credits: 0);
        if (requester != 1) return false;
        campaign.SuspendForChallenger(guest, teamFormat);
        challengerBout = new(campaign, owner, guest, modeWinCounts, live.UsesOfflineRollbackAudit,
            teamFormat, live.TeamChallengerGuestFormat, live.TeamChallengerSizes,
            NativeSelectClock: auditedInput ? unchecked(live.GameTime - live.InterruptionMatchTime + 1) : null);
        live.SetPauseHudHidden(true);
        if (layout.PauseTick <= 0)
        {
            live.BeginChallengerPause();
            CommitChallengerInterruption(live);
        }
        else live.BeginChallengerLeadIn();
        ShowChallengerPresentation(layout);
        return true;
    }

    private void CommitChallengerInterruption(VersusBattle live)
    {
        // Even a few extra actor passes can consume random values. Transfer the state of
        // the last live pass, not that of the earlier frame on which Start was accepted.
        demoSelection!.ResumeFromMatch(live.RngState);
        Acceptance?.ObserveBattleInterruption(live.ModeName, live.InterruptionMatchTime);
    }

    private static bool HasTeamMenu(DesktopStartupPlan startup, string mode, int side, TeamMode format, int size)
    {
        return System.Linq.Enumerable.Any(ScreenpackTeamMenu.Load(startup, mode, side).Modes, m =>
            m.Id.Equals(format.ToString(), StringComparison.OrdinalIgnoreCase) && m.Minimum <= size && m.Maximum >= size);
    }

    private void ShowChallengerPresentation(ScreenpackChallenger layout)
    {
        var surface = MenuSurface("challengerbg");
        surface.Name = "ArcadeChallenger";
        var sprites = new GodotScreenpackSprite(screenpackAssets!);
        var select = challengerSelectionLayout ??= ScreenpackSelectLayout.Load(Startup);
        var size = new System.Numerics.Vector2(select.LocalSize.X, select.LocalSize.Y);
        var fade = new GodotScreenpackFade(surface, 4096, sprites, size);
        int outgoing = Math.Max(Math.Max(0, layout.Fades.Leave.Time), fade.AnimationLength(layout.Fades.Leave.Animation));
        var artNode = new Node2D { Name = "ChallengerArt", ZIndex = 5 };
        surface.AddChild(artNode);
        const string section = "Challenger Info";
        string Value(string key) => ScreenpackMenuKeys.ReadValue(Startup, section, key);
        int Int(string key, int fallback) => int.TryParse(Value(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
            ? n : fallback;
        System.Numerics.Vector2 Pair(string key, System.Numerics.Vector2 fallback)
        {
            var parts = Value(key).Split(',', StringSplitOptions.TrimEntries);
            return parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                ? new(x, y) : fallback;
        }
        var style = new ScreenpackSpriteStyle(Int("bg.anim", -1), -1, -1, Pair("bg.offset", default),
            Pair("bg.scale", System.Numerics.Vector2.One), Int("bg.facing", 1));
        int bgDelay = Int("bg.displaytime", 0);
        artNode.Draw += () =>
        {
            if (challengerPresentation is not { } current || current.Tick < bgDelay) return;
            sprites.DrawScreenpackAnimation(artNode, style, surface.Size, size, current.Tick - bgDelay);
        };
        challengerPresentation = new(surface, artNode, layout, fade,
            new(layout.Fades.Enter, entering: true, fade.AnimationLength(layout.Fades.Enter.Animation)),
            new(layout.Fades.Leave, entering: false, fade.AnimationLength(layout.Fades.Leave.Animation)), outgoing);
    }

    private bool AdvanceChallengerPresentation()
    {
        if (challengerPresentation is not { } p) return false;
        var sample = p.Layout.Sample(p.Tick, p.OutgoingTicks);
        // system.go runs action, then motif.step, then motif.act. Activation is in act:
        // the first overlay sample is the pass AFTER Start, not the triggering pass.
        if (!sample.FreezeBattle && battle is { } live &&
            live.AdvanceChallengerLeadIn(completedSessionFrames,
                freezeAfter: p.Tick == p.Layout.PauseTick - 1 || sample.ReadyToTransfer))
            CommitChallengerInterruption(live);
        backdrop?.Advance();
        if (p.Tick == p.Layout.PauseTick) battle?.StopChallengerCharacterSounds();
        if (sample.PlaySound)
        {
            var parts = ScreenpackMenuKeys.ReadValue(Startup, "Challenger Info", "snd")
                .Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int group) && int.TryParse(parts[1], out int sound))
                screenpackMenu!.PlayCue(new(group, sound));
        }
        if (sample.ReadyToTransfer)
        {
            challengerPresentation = null;
            battle?.Dispose();
            battle = null;
            OpenChallengerSelection();
            return true;
        }
        bool leaving = p.Tick >= p.Layout.DisplayTicks;
        var animation = leaving ? p.FadeOut : p.FadeIn;
        p.Fade.Present(leaving ? p.Layout.Fades.Leave : p.Layout.Fades.Enter,
            animation.Alpha, animation.AnimationTick, p.Surface.Size);
        animation.Advance();
        p.Tick++;
        p.Art.QueueRedraw();
        return true;
    }

    private void OpenChallengerSelection(LocalVersusFlow.Selection? previous = null)
    {
        if (challengerBout is { NativeSelectClock: not null, RuntimeSelectClock: null } first)
            challengerBout = first with { RuntimeSelectClock = completedSessionFrames };
        var layout = challengerSelectionLayout ??= ScreenpackSelectLayout.Load(Startup);
        var random = demoSelection!.LocalSelection;
        challengerBout!.Campaign?.TransferChallengerStageHistory(random, returning: false);
        music.PlayMotif("select", random, clearWhenUndefined: true);
        localVersus = new(Startup, devices, layout, new GodotScreenpackSprite(screenpackAssets!),
            MenuSurface, screenpackMenu!.PlayCue, () => ShowTitle(PlayDemoTitleMusic), LaunchChallengerBout, random.RandomState,
            mode: challengerBout.TeamFormat.HasValue ? LocalVersusFlow.Mode.TeamVersus : LocalVersusFlow.Mode.Versus,
            previous: previous, synchronizedVersus: random,
            playVersusMusic: () => music.PlayMotif("vs", random),
            selectionAssets: SelectionAssets(Startup), fixedChallengerFormat: challengerBout.TeamFormat,
            fixedChallengerGuestFormat: challengerBout.GuestFormat, fixedChallengerSizes: challengerBout.TeamSizes);
    }

    private void LaunchChallengerBout(LocalVersusFlow.Selection choice, QuickVersusMatch? unused)
    {
        var bout = challengerBout!;
        challengerBout = bout with { Selection = choice };
        localVersus?.Dispose();
        localVersus = null;
        var options = Selected(choice);
        options["-p1.input"] = bout.Owner.ToString(CultureInfo.InvariantCulture);
        options["-p2.input"] = bout.Guest.ToString(CultureInfo.InvariantCulture);
        var match = QuickVersusMatch.LoadSelected(Startup, options, default, new MatchModeContext(1, 1)
            { Name = "challenger" }, null, null, SimulPartners(choice.FirstTeam, human: false),
            SimulPartners(choice.SecondTeam, human: false), TagPartners(choice.FirstTeam, human: true),
            TagPartners(choice.SecondTeam, human: true),
            combatParameters: LocalCombatParameters, musicOverrides: choice.MusicOverrides);
        // Offline rollback keeps the native menu frame clock at the interrupted
        // fight's origin. UI samples still use the monotonic host counter.
        int? nativeClock = bout is { NativeSelectClock: { } origin, RuntimeSelectClock: { } menuStart }
            ? unchecked(origin + completedSessionFrames - menuStart) : null;
        StartLoadedBattle(match, isDemo: false, modeName: "challenger", auditChallenger: bout.UsesOfflineAudit,
            preMatchTimeOverride: nativeClock);
    }

    private bool CompleteChallengerBout()
    {
        if (challengerBout is not { Selection: { } selection } bout || battle?.ModeName != "challenger") return false;
        int? result = battle.WinnerTeam;
        int winner = result ?? 0;
        demoSelection!.ResumeFromMatch(battle.RngState);
        bout.Campaign?.TransferChallengerStageHistory(demoSelection.LocalSelection, returning: true);
        battle.ObserveLocalMotifReturn();
        // The engine discards every Challenger match from the tally. Only a
        // fresh local selection loop after a draw publishes its mode summary.
        if (bout.Campaign is null && result.HasValue)
            SaveVersusStatistics(Startup, selection, finished: null, winner, elapsedTicks: 0, mode: "challenger");
        battle.Dispose();
        battle = null;
        challengerBout = null;
        int? arcadeController = bout.Campaign is not null
            ? winner == 1 ? bout.Owner : winner == 2 ? bout.Guest : null : null;
        Acceptance?.ObserveExperimentalChallengerResult(winner, arcadeController);
        if (result == 0 || (result.HasValue && bout.Campaign is null))
        {
            // A draw unwinds the suspended Arcade route. The original select loop
            // remains in the active Challenger mode and starts a fresh selection.
            bout.Campaign?.AbandonChallengerForLocalSelection();
            if (arcade == bout.Campaign) arcade = null;
            modeWinCounts = default;
            screenpackMatchNumber = 1;
            challengerBout = bout with { Campaign = null, ArcadeWins = default, Selection = null, NativeSelectClock = null, RuntimeSelectClock = null };
            OpenChallengerSelection(selection);
            return true;
        }
        modeWinCounts = bout.ArcadeWins;
        var cursor = winner == 2 ? selection.SecondCursor ?? selection.Second.Cell : selection.FirstCursor ?? selection.First.Cell;
        var winningTeam = winner == 2 ? selection.SecondTeam : selection.FirstTeam;
        if (bout.Campaign?.FinishChallenger(winner, cursor, winningTeam.Mode, winningTeam.Members.Count) != true)
            ShowTitle(PlayDemoTitleMusic);
        return true;
    }

    private (string Group, string Mode)? ChallengerUiContext()
    {
        var group = screenpackMenu?.SectionGroup ?? "title_info";
        if (challengerBout is { Selection: null } && challengerPresentation is null)
            return (group, "challenger");
        return arcade is { ReselectingAfterChallenger: true } ? (group, "arcade") : null;
    }

    private void ClearChallenger()
    {
        challengerBout = null;
        challengerPresentation = null;
        challengerRequestHeld = false;
        challengerLayout = null;
        challengerSelectionLayout = null;
    }

}
