using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.Netplay;

/// <summary>Simulation values only. The detached branch never owns a host presentation clock.</summary>
public readonly record struct OfflineRollbackClock(int Tick, float AccumulatedTicks, float NextStep,
    long NextFrame, int GameTime, int MatchTime, int RngState);

public readonly record struct OfflineRollbackActor(int Slot, int State, int StateTime, int Action, int Life, int Facing);

/// <summary>A saved checkpoint or an actual fight pass. Checkpoints consume no inputs.</summary>
public readonly record struct OfflineRollbackObservation(bool Checkpoint, bool Replay,
    OfflineRollbackClock Before, OfflineRollbackClock After, TwoPlayerInputFrame? Requested,
    TwoPlayerInputFrame? Consumed, int? ScriptGameTime, int? CombatTick, int? CombatRng,
    OfflineRollbackActor? First, OfflineRollbackActor? Second, uint? Checksum, bool? PresentationBoundary);

/// <summary>Advances a local rollback match and replays saved windows without a peer.</summary>
/// <remarks>Only the returned live pass is for publication. The detailed local digest is
/// a gameplay projection, not the original serialized state or the network checksum.</remarks>
public sealed class OfflineRollbackMatch
{
    private readonly PassState live;
    private readonly OfflineRollbackAudit<PassState, Pass> audit;
    private List<Action<FightingMatch>>? postMatchChanges;
    private Pass postMatchPass;

    private enum PassKind { Fight, TurnsHandoff, Settlement, Motif }
    private readonly record struct Pass(TwoPlayerInputFrame Input, PassKind Kind = PassKind.Fight,
        bool CharacterSounds = false, bool MusicOpened = false, Action<FightingMatch>[]? Changes = null);

    public OfflineRollbackMatch(RollbackMatch match, int frames, bool detailed)
    {
        ArgumentNullException.ThrowIfNull(match);
        live = new(match);
        audit = new(frames, Save, (state, input) => AdvancePass(state, input, replay: true),
            detailed ? state => state.Digest() : null);
    }

    /// <summary>Optional value-only diagnostic for offline checkpoints and fight passes.</summary>
    public event Action<OfflineRollbackObservation>? Observed;

    private static OfflineRollbackClock ReadClock(PassState state)
    {
        var timing = state.Match.ReadTiming();
        var match = state.Match.Match;
        return new(timing.Tick, timing.AccumulatedTicks, timing.NextStep, match.NextFrame,
            match.GameTime, match.ReadMatchTime(collisionTickPending: false), match.RngState);
    }

    private PassState Save(PassState state)
    {
        var saved = new PassState(state.Match.Fork());
        Observed?.Invoke(new(true, false, ReadClock(state), ReadClock(saved), null, null, null,
            null, null, null, null, null, null));
        return saved;
    }

    private RollbackMatchFrame AdvancePass(PassState state, Pass pass, bool replay)
    {
        if (Observed is not { } observe || pass.Kind != PassKind.Fight) return state.Advance(pass);
        var before = ReadClock(state);
        var result = state.Advance(pass);
        var frame = result.Combat;
        observe(new(false, replay, before, ReadClock(state), pass.Input, frame?.Input, frame?.ScriptGameTime,
            frame?.Tick, frame?.RngState, Actor(frame?.Player1), Actor(frame?.Player2),
            result.Checksum, result.AtPresentationBoundary));
        return result;

        static OfflineRollbackActor? Actor(FighterFrame? actor) => actor is { } p
            ? new OfflineRollbackActor(p.Slot, p.State, p.StateTime, p.Action, p.Life, p.Facing) : null;
    }

    public FightingMatch Match => live.Match.Match;
    public bool Detailed => audit.Detailed;
    public long LivePasses => audit.LiveFrames;

    public void DiscardPartialWindow() => audit.DiscardPartialWindow();

    public RollbackMatchFrame Advance(TwoPlayerInputFrame input, out OfflineRollbackAuditWindow? checkedWindow)
    {
        var pass = new Pass(input);
        audit.BeginFrame(live);
        var outcome = AdvancePass(live, pass, replay: false);
        checkedWindow = audit.CompleteFrame(live, pass);
        return outcome;
    }

    /// <summary>Checks the original outgoing Turns confirmation without consuming new fighter input.</summary>
    public bool TryFinishTurnsSegment(out OfflineRollbackAuditWindow? checkedWindow)
    {
        checkedWindow = null;
        if (live.Match.FinishTurnsSegment() is null) return false;
        var pass = new Pass(default, PassKind.TurnsHandoff);
        audit.BeginFrame(live);
        live.Advance(pass);
        checkedWindow = audit.CompleteFrame(live, pass);
        // The original reopens its diagnostic backend for the incoming fighter.
        audit.DiscardPartialWindow();
        return true;
    }

    /// <summary>Whether a live actor step is waiting for its motif decisions.</summary>
    public bool HasPostMatchPass => postMatchChanges is not null;

    /// <summary>Runs a live settlement or post-match actor step; the host presents only this returned frame.</summary>
    public CombatFrame BeginPostMatchPass(TwoPlayerInputFrame input, bool settlement,
        bool characterSounds, bool musicOpened)
    {
        audit.BeginFrame(live);
        postMatchPass = new(input, settlement ? PassKind.Settlement : PassKind.Motif, characterSounds, musicOpened);
        var frame = live.Advance(postMatchPass).Combat!;
        postMatchChanges = [];
        return frame;
    }

    /// <summary>Applies a deterministic match-state change now and retains it for detached replay.</summary>
    /// <remarks>The supplied operation may only act on its match argument and immutable values.
    /// The caller uses only the live return value; no view, device or campaign mutations belong here.</remarks>
    public T PostMatchChange<T>(Func<FightingMatch, T> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        T value = apply(Match);
        postMatchChanges?.Add(match => _ = apply(match));
        return value;
    }

    /// <summary>Commits the real pass once the host has applied the motif's choices.</summary>
    public OfflineRollbackAuditWindow? CompletePostMatchPass()
    {
        if (postMatchChanges is not { } changes) return null;
        postMatchChanges = null;
        return audit.CompleteFrame(live, postMatchPass with { Changes = changes.Count == 0 ? null : [.. changes] });
    }

    private sealed class PassState(RollbackMatch match)
    {
        internal RollbackMatch Match { get; } = match;
        private RollbackMatchFrame outcome;

        internal RollbackMatchFrame Advance(Pass pass)
        {
            if (pass.Kind == PassKind.Fight) return outcome = Match.Advance(pass.Input);
            if (pass.Kind == PassKind.TurnsHandoff)
                return outcome = Match.FinishTurnsSegment() ??
                    throw new InvalidOperationException("The replay did not reach the Turns handoff.");
            if (pass.MusicOpened) Match.Match.ObserveMusicControllerOpened();
            var frame = pass.Kind == PassKind.Settlement ? Match.Match.StepSettlement(pass.Input)
                : Match.Match.StepPostMatch(pass.Input, pass.CharacterSounds);
            foreach (var change in pass.Changes ?? []) change(Match.Match);
            return outcome = new(0, frame, [], true);
        }

        internal ulong Digest()
        {
            ulong digest = 14695981039346656037;
            var state = Match.Match;
            Add(state.NextFrame); Add(state.GameTime); Add(state.RngState);
            Add(state.WinCounts.Player1); Add(state.WinCounts.Player2);
            Add(state.IntroPending ? 1 : 0); Add(state.Complete ? 1 : 0);
            Add(state.OfflinePostMatchFlags);
            Add(outcome.AtPresentationBoundary ? 1 : 0);
            Add(outcome.Combat is null ? 0 : 1);
            if (outcome.Combat is { } frame)
            {
                Add(frame.Frame); Add(frame.Tick); Add(frame.Time); Add(frame.RoundState);
                Add(frame.Round.Number); Add(frame.Round.Intro); Add((int)frame.Round.Finish);
                Add(frame.Round.Winner); Add(frame.Round.FirstWins); Add(frame.Round.SecondWins); Add(frame.Round.Draws);
                Add(frame.RoundRestarted ? 1 : 0); Add(frame.TotalFightTimeTicks); Add(frame.StageAnimationTicks);
                Fighter(frame.Player1); Fighter(frame.Player2);
                Add(frame.Partners?.Count ?? 0);
                if (frame.Partners is { } partners)
                    foreach (var partner in partners) Fighter(partner);
                Add(frame.PartnerInputs?.Count ?? 0);
                if (frame.PartnerInputs is { } samples)
                    foreach (var sample in samples)
                    {
                        Add(sample.Slot); Add((int)sample.Buttons);
                    }
                Add(frame.Projectiles.Count);
                foreach (var projectile in frame.Projectiles)
                {
                    Add(projectile.Instance); Add(projectile.OwnerSlot); Add(projectile.Id); Add((int)projectile.Status);
                    Add(projectile.Age); Add(projectile.Hits); Add(projectile.Action);
                    Vector(projectile.Position); Vector(projectile.Velocity);
                }
            }
            return digest;

            void Add(long value) => digest = unchecked((digest ^ (ulong)value) * 1099511628211UL);
            void Vector(CombatVector vector)
            {
                Add(BitConverter.SingleToInt32Bits(vector.X));
                Add(BitConverter.SingleToInt32Bits(vector.Y));
                Add(BitConverter.SingleToInt32Bits(vector.Z));
            }
            void Fighter(FighterFrame fighter)
            {
                Add(fighter.Slot); Add(fighter.State); Add(fighter.StateTime); Add(fighter.Action);
                Add(fighter.Life); Add(fighter.PowerMeter.Points); Add(fighter.Facing); Add(fighter.HitPauseTime);
                Add(fighter.Control ? 1 : 0); Add(BitConverter.SingleToInt32Bits(fighter.AiLevel));
                Vector(fighter.Position); Vector(fighter.Velocity);
                Add(fighter.Commands.Count);
                foreach (string command in fighter.Commands)
                {
                    Add(command.Length);
                    foreach (char symbol in command) Add(symbol);
                }
            }
        }
    }
}
