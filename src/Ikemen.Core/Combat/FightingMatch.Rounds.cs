// Ikemen GO system.go roundState, roundEndDecision, stepRoundState and runNextRound.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Linq;
using System.Text.Json.Serialization;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public enum RoundFinish { Pending, Knockout, DoubleKnockout, Time, TimeDraw }

/// <summary>Ordering of the round clock for an actor tick.</summary>
public enum MatchRoundClockOrder
{
    /// <summary>Direct callers and replay keep the single-step opening preparation.</summary>
    Direct,
    /// <summary>The actor and collision clock boundaries fall on the same presentation.</summary>
    SharedPass,
    /// <summary>Advance the fight clock after actors but before collision.</summary>
    LaterCollision,
}

/// <summary>Consecutive match wins carried between battles by the selected game mode.</summary>
public readonly record struct MatchWinStreaks(int Player1, int Player2)
{
    internal int ForSide(int side) => side switch { 1 => Player1, 2 => Player2, _ => 0 };
}

/// <summary>Decisive match wins displayed for each side during a game mode session.</summary>
public readonly record struct MatchWinCounts(int Player1, int Player2)
{
    internal int ForSide(int side) => side == 1 ? Player1 : Player2;
}

public enum RoundWinQuality { Normal, Perfect, Clutch }
internal enum RoundWinTrigger { Normal, Special, Hyper }

public sealed record FighterRoundFrame(bool Alive = true, int DownTime = 0, bool Falling = false,
    int FallCount = 0, bool OverAlive = false, bool OverKo = false);

public sealed record RoundFrame(int Number = 1, int Intro = 0, RoundFinish Finish = RoundFinish.Pending,
    int Winner = -1, int FirstWins = 0, int SecondWins = 0, int Draws = 0, bool Over = false, bool MatchOver = false)
{
    internal RoundWinQuality WinQuality { get; init; }
    internal RoundWinTrigger WinTrigger { get; init; }
    internal int? FadeOutTick { get; init; }
    [JsonIgnore]
    public RoundWinIconsFrame? WinIcons { get; init; }
    [JsonIgnore]
    public RoundAnnouncementFrame Announcements { get; init; } = RoundAnnouncementFrame.Inactive;
}

internal readonly record struct RoundDecision(int WinningSide, RoundFinish Finish, RoundWinQuality Quality,
    RoundWinTrigger Trigger, int FirstWins, int SecondWins)
{
    internal bool Won(int side) => side != 0 && side == WinningSide;
    internal bool Lost(int side) => side is 1 or 2 && WinningSide == 3 - side;
    internal int RoundsWon(int side) => side switch { 1 => FirstWins, 2 => SecondWins, _ => 0 };
}

[Flags]
internal enum RoundAssertion
{
    None = 0,
    RoundNotOver = 1,
    NoBarDisplay = 2,
    GlobalNoKo = 4,
    SkipRoundDisplay = 8,
    SkipFightDisplay = 16,
    RoundNotSkip = 32,
    SkipKoDisplay = 64,
    SkipWinDisplay = 128,
    RoundFreeze = 256,
    NoKoSlow = 512,
    GlobalNoShadow = 1024,
    NoKoSound = 2048,
    NoTimeDisplay = 4096,
    NoMusic = 8192,
    Intro = 16384,
    NoBackground = 32768,
    NoForeground = 65536,
    TimerFreeze = 131072,
    CameraFreeze = 262144,
}

internal sealed class RoundAssertions
{
    private RoundAssertion active;

    internal RoundAssertions Copy() => (RoundAssertions)MemberwiseClone();

    internal bool Has(RoundAssertion assertion) => (active & assertion) != 0;

    internal void Apply(RoundAssertion assertions, bool enabled) =>
        active = enabled ? active | assertions : active & ~assertions;

    internal void BeginTick(bool paused = false) => active = paused
        ? active & (RoundAssertion.NoKoSlow | RoundAssertion.TimerFreeze) : RoundAssertion.None;
    internal void ClearForIntroSkip() => active &= RoundAssertion.SkipRoundDisplay | RoundAssertion.SkipFightDisplay;
    private int firstSideAttacker, secondSideAttacker;

    internal bool FirstAttack(int teamSide, int playerNumber) => teamSide is 1 or 2 && playerNumber > 0 &&
        playerNumber == (teamSide == 1 ? firstSideAttacker : secondSideAttacker);

    internal void SetFirstAttack(int firstAttacker, int secondAttacker)
    {
        if (firstSideAttacker != 0 || secondSideAttacker != 0) return;
        firstSideAttacker = firstAttacker;
        secondSideAttacker = secondAttacker;
    }

    internal void Reset()
    {
        BeginTick();
        firstSideAttacker = secondSideAttacker = 0;
    }
}

public sealed partial class FightingMatch
{
    private readonly int firstWinsRequired, secondWinsRequired;
    private RoundAssertions roundAssertions = new();
    private int roundNumber = 1, firstWins, secondWins, draws;
    // Hidden Turns slots are not actors in the scene. Only their allocated
    // script IDs must survive a later promotion (zero = not yet assigned).
    private (int First, int Second) stagedTurnsIds;
    private int winner = -1, winPoseTime, forceWinTime;
    private RoundFinish finish;
    private bool introSkipCall, winPoseSkipped;
    private bool firstRoundDecisive, secondRoundDecisive;
    private int knockoutSlowRemaining;
    private bool presentationDrivesAnnouncements;
    private int shutterRemaining;
    private int? fadeInTick = 0;
    private int? fadeOutTick;
    private RoundWinQuality firstWinQuality, secondWinQuality;
    private RoundWinTrigger firstWinTrigger, secondWinTrigger;
    private bool RoundOver => intro < -timing.OverWaitTime - timing.OverTime;
    private bool MatchOver => firstWins >= firstWinsRequired || secondWins >= secondWinsRequired;
    private bool AwardDraw => definition.Setup.MaxDraws.GetValueOrDefault() >= 0 && draws >= definition.Setup.MaxDraws.GetValueOrDefault();
    public bool Complete => !pendingLocalAction.HasValue && !AssetRestartPending && (PendingScriptRestore ?? this).CompleteAtBoundary;
    private bool CompleteAtBoundary => RoundReadyToAdvance && MatchOver;
    // System.runNextRound holds settlement through the decisive dialogue and its fade.
    private bool RoundReadyToAdvance => RoundOver && !HoldRoundForMatchEndDialogue;
    private bool HoldRoundForMatchEndDialogue => !startedPostMatch && !dialogue.Forced &&
        (dialogue.AtMatchEnd || ShouldStartMatchEndDialogue || dialogue.MatchEndDone && fadeOutTick.HasValue);
    private bool ShouldStartMatchEndDialogue => MatchOver && dialogue.LayoutEnabled && !dialogue.Active &&
        MatchEndDialoguePending &&
        intro <= -timing.OverWaitTime - timing.AuthoredOverTime;
    private bool MatchEndDialoguePending => !startedPostMatch && dialogue.MatchEndPending &&
        (MatchOver || finish != RoundFinish.Pending && (winner switch
        {
            0 => firstRoundDecisive,
            1 => secondRoundDecisive,
            _ => AwardDraw,
        }));
    private int NextFirstMember => definition.FirstSide.IsTurns ? definition.FirstSide.BattleStartIndex + secondWins : 0;
    private int NextSecondMember => definition.SecondSide.IsTurns ? definition.SecondSide.BattleStartIndex + firstWins : 0;

    /// <summary>The current zero-based roster index of both leading fighters.</summary>
    public (int First, int Second) ActiveLineup => (first.State.MemberIndex, second.State.MemberIndex);

    /// <summary>True at the boundary where an unfinished Turns match must load its next fighter.</summary>
    public bool TurnsMemberChangePending => !AssetRestartPending && (PendingScriptRestore ?? this).TurnsMemberChangeAtBoundary;
    private bool TurnsMemberChangeAtBoundary => RoundOver && !MatchOver &&
        (NextFirstMember != first.State.MemberIndex || NextSecondMember != second.State.MemberIndex);

    /// <summary>Captures the next eligible reserve on each side for background loading.</summary>
    /// <remarks>Capture on the simulation thread. The returned work reads only shared character assets.</remarks>
    public Action? CaptureTurnsPreload()
    {
        if (!definition.PreloadsTurnsMembers) return null;
        var firstReserve = NextReserve(definition.FirstSide, first.State.MemberIndex);
        var secondReserve = NextReserve(definition.SecondSide, second.State.MemberIndex);
        if (firstReserve is null && secondReserve is null) return null;
        return () =>
        {
            firstReserve?.PrepareBattle();
            secondReserve?.PrepareBattle();
        };

        static MatchDefinition.Member? NextReserve(MatchDefinition.Side side, int member) =>
            side.IsTurns && member + 1 < side.BattleStartIndex + side.Team.Size ? side[member + 1] : null;
    }

    /// <summary>Loads the replacements at the round boundary without advancing the match or consuming input.</summary>
    public void PrepareTurnsReplacement()
    {
        if (!TurnsMemberChangePending)
            throw new InvalidOperationException("The match is not waiting for a Turns lineup change.");
        ApplyScriptCheckpoint();
        if (NextFirstMember != first.State.MemberIndex) definition.FirstSide[NextFirstMember].PrepareBattle();
        if (NextSecondMember != second.State.MemberIndex) definition.SecondSide[NextSecondMember].PrepareBattle();
    }

    /// <summary>Applies the synchronized seed and clock before the next Turns round consumes input.</summary>
    public void SynchronizeNextTurnsRound(int seed, int preMatchTime)
    {
        if (!TurnsMemberChangePending)
            throw new InvalidOperationException("The match is not waiting for a Turns lineup change.");
        if (seed is <= 0 or int.MaxValue) throw new ArgumentOutOfRangeException(nameof(seed));
        ApplyScriptCheckpoint();
        // System.fight synchronizes before loading the next round's fighter state.
        random.Reseed(seed);
        gameTime = turnsGameTimeOrigin = preMatchTime;
    }

    internal void BeginRollbackTurnsRound(int seed, int preMatchTime, int connectionTime)
    {
        SynchronizeNextTurnsRound(seed, unchecked(preMatchTime + connectionTime));
        NextRound();
        // runMatch starts a new rollback window at the TCP clock before its confirmation sample.
        rollbackMatchTime = connectionTime;
    }

    public MatchWinStreaks WinStreaks { get; private set; }
    public MatchWinCounts WinCounts { get; private set; }
    public int Player1Life => first.State.Life;
    /// <summary>The speed selected by the last completed tick for advancing the desktop match clock.</summary>
    public float PresentationSpeedMultiplier { get; private set; } = 1;
    private int ActiveKnockoutSlowTime => intro < 0 && time != 0 ? Math.Max(0, knockoutSlowRemaining) : 0;
    private int previousRoundsTime;
    private int scriptTimerHistory;
    private int? recordedFightTimer;

    private int ReadScriptTimeTotal() => (definition.Setup.ModeContext?.InitialTimeTicks ?? 0) +
        scriptTimerHistory + (announcements.FightTimerStarted && !recordedFightTimer.HasValue ? ReadRoundTimer().Elapsed : 0);

    private void RecordFinishedFightTimer()
    {
        // FightScreenRound.handleRoundOutro adds to timerRounds once, before the next round is loaded.
        if (!announcements.FightTimerStarted || !announcements.FightEnded || intro >= 0 || recordedFightTimer.HasValue ||
            (finish == RoundFinish.Pending && time != 0)) return;
        int elapsed = ReadRoundTimer().Elapsed;
        scriptTimerHistory += elapsed;
        recordedFightTimer = elapsed;
    }
    public int ElapsedMatchTicks => previousRoundsTime + ReadRoundTimer().Elapsed;
    public int? WinnerTeam => Complete ? ReadRoundResult().Winner : null;

    /// <summary>Final round side recorded by the original StatsLog, distinct from the match victor.</summary>
    public int? RankedResultSide => Complete ? winner + 1 : null;

    /// <summary>Returns the result and round timers the original saves when a fight exits.</summary>
    public (int Winner, int ElapsedTicks) ReadRecordedMatchResult() => WinnerTeam is { } completedWinner
        ? (completedWinner, ElapsedMatchTicks)
        : (winner + 1, previousRoundsTime + RecordedInterruptedRoundTime);

    /// <summary>Reads the round tallies and their match winner even if a motif ends the fight early.</summary>
    public (int Winner, MatchWinCounts Wins) ReadRoundResult()
    {
        bool wonFirst = firstWins >= firstWinsRequired, wonSecond = secondWins >= secondWinsRequired;
        return (wonFirst == wonSecond ? 0 : wonFirst ? 1 : 2, new(firstWins, secondWins));
    }

    private int ReadScriptIntroState()
    {
        if ((long)intro > timing.ControlTime + 1L) return 1;
        if (dialogue.Active && !dialogue.Forced || (long)intro == timing.ControlTime + 1L) return 2;
        if (intro == timing.ControlTime) return dialogue.HasScriptDialogue ? 2 : 3;
        return intro > 0 && intro < timing.ControlTime ? 4 : 0;
    }

    private int ReadScriptOutroState()
    {
        if (intro >= 0) return 0;
        if (RoundOver) return 5;
        if (winPoseTime <= 0) return 4;
        if (intro <= -timing.OverWaitTime) return 3;
        return intro < -timing.OverHitTime || timing.OverHitTime == 1 ? 2 : 1;
    }

    private RoundDecision ReadRoundDecision() => winner switch
    {
        0 => new(1, finish, firstWinQuality, firstWinTrigger, firstWins, secondWins),
        1 => new(2, finish, secondWinQuality, secondWinTrigger, firstWins, secondWins),
        _ => new(0, finish, RoundWinQuality.Normal, RoundWinTrigger.Normal, firstWins, secondWins),
    };

    internal int RecordedInterruptedRoundTime => announcements.OutroStarted ? ReadRoundTimer().Elapsed : 0;

    internal RoundFrame SampleRound()
    {
        var decision = ReadRoundDecision();
        return new(roundNumber, intro, finish, winner, firstWins, secondWins, draws, RoundReadyToAdvance, MatchOver)
        {
            WinQuality = decision.Quality,
            WinTrigger = decision.Trigger,
            FadeOutTick = startedPostMatch ? null : fadeOutTick,
            WinIcons = CaptureWinIcons(),
            Announcements = announcements.Capture(),
        };
    }

    private RoundAnnouncementClock BeginRoundAnnouncements(bool skipFight = false)
    {
        // The decisive sides are fixed at round entry, before the current round awards a win.
        firstRoundDecisive = firstWins >= firstWinsRequired - 1;
        secondRoundDecisive = secondWins >= secondWinsRequired - 1;
        return new(timing, roundNumber, firstRoundDecisive && secondRoundDecisive, AwardDraw, skipFight);
    }

    private bool IsDecisiveRound(int side) => side == 1 ? firstRoundDecisive : secondRoundDecisive;

    private void AdvanceKnockoutSlowdown()
    {
        PresentationSpeedMultiplier = 1;
        int remaining = ActiveKnockoutSlowTime;
        if (remaining == 0) return;
        knockoutSlowRemaining--;
        if (roundAssertions.Has(RoundAssertion.NoKoSlow)) return;

        float speed = timing.KnockoutSlowSpeed;
        int fade = timing.KnockoutSlowFadeTime;
        if (remaining < fade) speed += (1 - speed) * ((float)(fade - remaining) / fade);
        PresentationSpeedMultiplier = speed;
    }

    /// <summary>Advances the finish and result cues on each desktop presentation pass.</summary>
    public void AdvanceRoundPresentation(float step, bool logicPending, Action<RoundAnnouncementFrame> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        if (step < 0 || !float.IsFinite(step)) throw new ArgumentOutOfRangeException(nameof(step));
        if (!pendingLocalAction.HasValue) ApplyScriptCheckpoint();
        presentationDrivesAnnouncements = true;
        if (logicPending && RoundOver && !MatchOver || roundAssertions.Has(RoundAssertion.RoundFreeze) ||
            dialogue.Active || shutterRemaining > 0) return;
        AdvanceOutroPresentation(step, logicPending, present);
    }

    private void AdvanceOutroPresentation(float step, bool logicPending, Action<RoundAnnouncementFrame>? present = null)
    {
        if (!announcements.FightEnded || intro >= 0 || finish == RoundFinish.Pending) return;
        int ticks = announcements.CountOutroTicks(step, logicPending);
        if (ticks == 0) return;
        var firstTeam = Team(1);
        var secondTeam = Team(2);
        for (int i = 0; i < ticks; i++)
        {
            announcements.AdvanceOutro(roundAssertions, finish, winner, intro < -timing.OverWaitTime,
                firstTeam, secondTeam);
            present?.Invoke(announcements.Capture());
        }

        RoundAnnouncementTeam Team(int side)
        {
            var team = roster.Team(side);
            int size = team.Mode is TeamMode.Simul or TeamMode.Tag ? team.Size : 1;
            return new(size, roots.Any(actor => actor.State.TeamSide == side && actor.State.AiLevel == 0));
        }
    }

    private void AdvanceOutro(bool skipRequested)
    {
        if (intro >= -timing.OverHitTime && !DecideRound())
        {
            intro = 0;
            return;
        }
        bool matchEndDialoguePending = MatchEndDialoguePending;
        intro--;
        if (intro == -timing.OverHitTime && finish != RoundFinish.Pending)
        {
            if (winner == 0 || winner < 0 && AwardDraw) AwardRoundWin(1);
            if (winner == 1 || winner < 0 && AwardDraw) AwardRoundWin(2);
        }

        int endWait = -timing.OverWaitTime;
        int fadeOutStart = endWait - 2 - timing.OverTime + timing.FadeOutDuration;
        if (!matchEndDialoguePending && !winPoseSkipped && winPoseTime < 0 && skipRequested &&
            !roundAssertions.Has(RoundAssertion.RoundNotSkip))
        {
            intro = Math.Min(intro, fadeOutStart);
            winPoseSkipped = true;
        }
        bool holdTransition = !matchEndDialoguePending && !winPoseSkipped && roundAssertions.Has(RoundAssertion.RoundNotOver);
        if (matchEndDialoguePending) fadeOutTick = null;
        else if (intro == fadeOutStart && !holdTransition && fadeOutTick is null && timing.FadeOutDuration > 0)
            fadeOutTick = 0;
        if (winPoseTime > 0 && intro == endWait - 1)
        {
            if (forceWinTime > 0 && roots.Any(actor => actor.DelaysWinPose)) intro = endWait;
            else
                foreach (var actor in roots) actor.State.DisableRoundControl();
        }
        if (intro < endWait) winPoseTime--;
        if (winPoseTime == 0)
        {
            RegisterWinIcons();
            UpdateMatchWinCounts();
            if (winner < 0 && !AwardDraw) draws++;
            forceWinTime = 0;
        }
        if (winPoseTime <= 0)
            foreach (var actor in roots)
                actor.EnterWinPose(winner < 0 ? 175 : winner == actor.State.TeamSide - 1 ? 180 : 170);
        if (forceWinTime > 0) forceWinTime--;
        // System.stepRoundState turns the clock back at the fade start while the global flag is asserted.
        if (holdTransition && intro == fadeOutStart) intro++;
    }

    private void AdvanceIntroShutter()
    {
        if (shutterRemaining <= 0) return;
        if (shutterRemaining == timing.ShutterTime + 1)
        {
            introSkipCall = true;
            // The closed shutter interrupts the opening fade.
            fadeInTick = null;
        }
        shutterRemaining--;
    }

    // System.stepRoundState updates the HUD count when the decisive win pose begins.
    private void UpdateMatchWinCounts()
    {
        if (!MatchOver) return;
        if (winner < 0 && AwardDraw) WinCounts = default;
        else if (winner == 0 && firstWins >= firstWinsRequired)
            WinCounts = WinCounts with { Player1 = WinCounts.Player1 + 1 };
        else if (winner == 1 && secondWins >= secondWinsRequired)
            WinCounts = WinCounts with { Player2 = WinCounts.Player2 + 1 };
    }

    private void SkipCharacterIntro(bool requested)
    {
        if (intro <= timing.ControlTime || roundAssertions.Has(RoundAssertion.RoundNotSkip) ||
            !roundAssertions.Has(RoundAssertion.Intro)) return;
        if (shutterRemaining == 0 && requested) shutterRemaining = timing.ShutterTime * 2;
        if (!introSkipCall) return;

        introSkipCall = false;
        intro = timing.ControlTime;
        roundAssertions.ClearForIntroSkip();
        pause.Reset();
        environmentShake.Clear();
        cameraZoomEffect.Clear();
        environmentColor = default;
        sounds.StopAll();
        fightTexts.Clear();
        foreach (var actor in roots)
        {
            actor.ResetPosition();
            actor.State.ResetSkippedIntro();
        }
        ResetHelpers(keepPreserved: true);
        projectileFrames = [];
    }

    // System.stepRoundState visits awarded sides in order. A draw can award both sides.
    private void AwardRoundWin(int side)
    {
        if (side == 1) firstWins++;
        else secondWins++;
        int opponentWins = side == 1 ? secondWins : firstWins;
        int streak = WinStreaks.ForSide(side);
        if (MatchOver && opponentWins == 0) streak++;
        WinStreaks = side == 1 ? new(streak, 0) : new(0, streak);
    }

    private bool DecideRound()
    {
        var previousFinish = finish;
        bool p1Ko = TeamKnockedOut(definition.FirstSide), p2Ko = TeamKnockedOut(definition.SecondSide);
        // A KO can acquire a quality during hit time. Once set, WinType.SetPerfect/SetClutch
        // preserve that marking. Time over rebuilds both win types on each decision.
        if (p1Ko && secondWinQuality == RoundWinQuality.Normal) secondWinQuality = ClassifyWin(2);
        if (p2Ko && firstWinQuality == RoundWinQuality.Normal) firstWinQuality = ClassifyWin(1);
        if (time == 0)
        {
            float p1 = TeamLifeFraction(definition.FirstSide), p2 = TeamLifeFraction(definition.SecondSide);
            bool same = MathF.Round(p1 * 1000, MidpointRounding.AwayFromZero) == MathF.Round(p2 * 1000, MidpointRounding.AwayFromZero)
                && (p1 >= 1) == (p2 >= 1);
            winner = same ? -1 : p1 < p2 ? 1 : 0;
            finish = same ? RoundFinish.TimeDraw : RoundFinish.Time;
            firstWinQuality = winner == 0 ? ClassifyWin(1) : RoundWinQuality.Normal;
            secondWinQuality = winner == 1 ? ClassifyWin(2) : RoundWinQuality.Normal;
        }
        if (intro >= -1 && (p1Ko || p2Ko))
        {
            finish = p1Ko && p2Ko ? RoundFinish.DoubleKnockout : RoundFinish.Knockout;
            winner = p1Ko && p2Ko ? -1 : p1Ko ? 1 : 0;
        }
        if (finish != previousFinish)
        {
            // System.roundEndDecision uses the slot's parity, not the current alliance.
            // Only the root's neutral flag gates the whole slot, including its helpers.
            foreach (var actor in AllRootActors())
            {
                if (actor.State.TeamSide == 0) continue;
                if (p2Ko && actor.State.SlotTeamSide == 1) firstWinTrigger = ReadWinTrigger(actor.State, firstWinTrigger);
                if (p1Ko && actor.State.SlotTeamSide == 2) secondWinTrigger = ReadWinTrigger(actor.State, secondWinTrigger);
            }
        }
        return p1Ko || p2Ko || time == 0;
    }

    private RoundWinTrigger ReadWinTrigger(FighterStateMachine fighter, RoundWinTrigger previous)
    {
        int attributes = fighter.TargetHitAttributes();
        foreach (var helper in helpers)
            if (helper.Slot == fighter.PlayerNumber) attributes |= helper.State.TargetHitAttributes();
        if ((attributes & HitFilterDefinition.HyperHitMask) != 0) return RoundWinTrigger.Hyper;
        if ((attributes & HitFilterDefinition.SpecialHitMask) != 0 && previous == RoundWinTrigger.Normal)
            return RoundWinTrigger.Special;
        return previous;
    }

    private bool TeamKnockedOut(MatchDefinition.Side side)
    {
        bool anyAlive = false;
        foreach (var actor in roots)
        {
            if (actor.State.TeamSide == 0 || actor.State.SlotTeamSide != side.Team.Leader) continue;
            if (actor.State.Alive) anyAlive = true;
            else if (side.IsSimul && definition.SimulLoseOnKo && actor.State.AiLevel == 0 ||
                side.IsTag && definition.TagLoseOnKo) return true;
        }
        return !anyAlive;
    }

    private float TeamLifeFraction(MatchDefinition.Side side)
    {
        if (!side.HasPartnerSlots)
        {
            var actor = side.Team.Leader == 1 ? first : second;
            return actor.State.TeamSide == 0 ? 0 : actor.LifeFraction;
        }
        float life = 0;
        foreach (var actor in roots)
            if (actor.State.TeamSide != 0 && actor.State.SlotTeamSide == side.Team.Leader)
                life += ((float)actor.State.Life / side.Team.Size) / actor.State.LifeMax;
        return life;
    }

    private RoundWinQuality ClassifyWin(int side)
    {
        float clutchRatio = definition.ClutchThreshold / 100f;
        bool perfect = true, clutch = true;
        foreach (var actor in roots)
        {
            if (actor.State.TeamSide == 0 || actor.State.SlotTeamSide != side) continue;
            perfect &= actor.State.Life >= actor.State.LifeMax;
            clutch &= actor.State.Life <= actor.State.LifeMax * clutchRatio;
        }
        return perfect ? RoundWinQuality.Perfect : clutch ? RoundWinQuality.Clutch : RoundWinQuality.Normal;
    }

    private void ResetCombos()
    {
        if (definition.ComboMotions is not { } motions) return;
        firstCombo = new(motions.First);
        secondCombo = new(motions.Second);
    }

    private void NextRound()
    {
        int firstIndex = NextFirstMember;
        int secondIndex = NextSecondMember;
        bool replaceFirst = firstIndex != first.State.MemberIndex;
        bool replaceSecond = secondIndex != second.State.MemberIndex;
        bool replacesMember = replaceFirst || replaceSecond;
        // Load the replacements before changing the clock or live lineup.
        if (replacesMember)
        {
            PrepareTurnsReplacement();
            scriptCheckpoint = null;
        }
        if (definition.FirstSide.IsTurns && ModeContext?.PersistLife == true)
            previousSurvivalTurns = [.. previousSurvivalTurns, ReadSurvivalLife(first)];
        int firstId = replaceFirst ? -1 : first.State.ScriptId;
        int secondId = replaceSecond ? -1 : second.State.ScriptId;
        int previousWinner = winner;
        previousRoundsTime = ElapsedMatchTicks;
        recordedFightTimer = null;
        score.BeginNextRound();
        roundNumber++;
        if (Stage.ResetBackground) stageBackgrounds.RewindAnimations();
        else stageTicksBeforeRound += tick - pausedStageTicks;
        tick = playedRoundTicks = pausedStageTicks = 0;
        pause.Reset();
        stagePalette.Reset(Stage.ResetBackground);
        environmentColor = default;
        introSkipCall = winPoseSkipped = false;
        announcements = BeginRoundAnnouncements();
        shutterRemaining = 0;
        fadeInTick = 0;
        fadeOutTick = null;
        winner = -1;
        finish = RoundFinish.Pending;
        firstWinQuality = secondWinQuality = RoundWinQuality.Normal;
        firstWinTrigger = secondWinTrigger = RoundWinTrigger.Normal;
        intro = timing.StartWait + timing.ControlTime + 1;
        time = timing.TimeLimit;
        knockoutSlowRemaining = timing.KnockoutSlowTime;
        winPoseTime = timing.OverWinTime;
        forceWinTime = timing.ForceWinTime;
        camera = camera.NextRound();
        var previousFirst = first;
        var previousSecond = second;
        var previousRoots = roots;
        var previousStageActors = stageActors;
        first = CreateRoot(definition.FirstSide, firstIndex, firstCpu?.Level ?? 0, previousFirst);
        second = CreateRoot(definition.SecondSide, secondIndex, secondCpu?.Level ?? 0, previousSecond);
        // The new roots can process input before the next presentation pass rebinds the observer.
        ObserveConsumption(random.Consumption);
        if (replacesMember)
        {
            // System.runMatch resets matchTime for a new Turns lineup. Scripts keep the pre-match offset.
            gameTime = turnsGameTimeOrigin;
            rollbackMatchTime = 0;
            if (definition.PreloadsTurnsMembers)
            {
                // activateNextTurnsFighters promotes P1 then P2 BEFORE initPlayerID
                // prunes the counter. Reuse an ID already issued to a waiting root.
                if (replaceFirst) firstId = stagedTurnsIds.First != 0 ? stagedTurnsIds.First : NextId(ref lastCharacterId);
                if (replaceSecond) secondId = stagedTurnsIds.Second != 0 ? stagedTurnsIds.Second : NextId(ref lastCharacterId);
                // Outgoing roots remain in hidden slots. An unchanged Turns side
                // can also have a fresh standby when initPlayerID walks P3/P4.
                lastCharacterId = Math.Max(firstId, secondId);
                foreach (var actor in AllRootActors()) lastCharacterId = Math.Max(lastCharacterId, actor.State.ScriptId);
                lastCharacterId = Math.Max(lastCharacterId, Math.Max(stagedTurnsIds.First, stagedTurnsIds.Second));
                stagedTurnsIds = (WaitingId(definition.FirstSide, firstIndex, replaceFirst, stagedTurnsIds.First),
                    WaitingId(definition.SecondSide, secondIndex, replaceSecond, stagedTurnsIds.Second));
            }
            else
            {
                // The legacy loader prunes using retained roots. Its old ID map
                // still contains outgoing roots until the replacements get IDs.
                int lastId = Math.Max(definition.FirstPlayerId - 1, Math.Max(firstId, secondId));
                foreach (var partner in roots.Skip(2)) lastId = Math.Max(lastId, partner.State.ScriptId);
                if (replaceFirst) firstId = NextId(ref lastId);
                if (replaceSecond) secondId = NextId(ref lastId);
            }
            firstCpu = CpuCommandInput.ForLevel(firstCpu?.Level ?? 0);
            secondCpu = CpuCommandInput.ForLevel(secondCpu?.Level ?? 0);
        }
        roundAssertions.Reset();
        dialogue.ResetRound();
        lifebarActions?.Clear();
        ResetCombos();
        first.State.CharacterId = firstId;
        second.State.CharacterId = secondId;
        SetRoots();
        if (replacesMember)
        {
            // runNextRound retains every slot that did not change fighters, including the other team's partners.
            foreach (var (actor, previous) in roots.Zip(previousRoots))
            {
                bool fresh = actor.State.MemberIndex != previous.State.MemberIndex;
                if (!fresh) CarryTurnsLife(actor, previous);
                ApplyStartingStats(actor, fresh, firstRound: false);
            }
        }
        else
        {
            // runNextRound refills life but leaves the stun meters on each active character.
            foreach (var (actor, previous) in roots.Zip(previousRoots).Concat(stageActors.Zip(previousStageActors)))
                actor.State.RestoreStunMeters(previous.State.DizzyPoints, previous.State.GuardPoints);
        }
        ConnectActors(keepIdTracker: !replacesMember || definition.PreloadsTurnsMembers);
        SaveRoundStart();

        int WaitingId(MatchDefinition.Side side, int active, bool replaced, int assigned)
        {
            if (replaced || !side.IsTurns || active + 1 >= side.BattleStartIndex + side.Team.Size) return 0;
            return assigned != 0 ? assigned : NextId(ref lastCharacterId);
        }

        int NextId(ref int lastId)
        {
            do lastId++; while (roster.ContainsCharacterId(lastId));
            return lastId;
        }

        void CarryTurnsLife(Actor actor, Actor previous)
        {
            var state = previous.State;
            // On an awarded draw the retained Single fighter restarts at its
            // authored base life. A winner retains life and red life as-is.
            int life = previousWinner < 0 ? Math.Max(1, actor.Fighter.Program.BaseLife) : state.Life;
            actor.State.CarryRoundLife(life, state.RedLife);
        }
    }

    private sealed partial class Actor
    {
        internal float LifeFraction => State.Life / (float)State.LifeMax;
        internal bool DelaysWinPose => !State.Standby && !ExecutionDisabled && !State.OverAlive && !State.OverKo &&
            !(State.Control && State.MoveType == 'I' && State.StateType == 'S');

        internal void EnterWinPose(int state)
        {
            if (!State.Alive || State.Standby || State.OverAlive || State.HitPauseTime > 0) return;
            State.EnterRoundPose(state);
        }
    }
}
