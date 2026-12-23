using System;
using System.Collections.Generic;
using System.IO;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

internal readonly record struct ConfirmedRollbackFrame(NetplayInputFrame Input, RollbackMatchFrame Outcome,
    BackgroundMusicTrack? Music, bool Opening, bool PostMatch, bool Ended);

internal sealed class RollbackPeerDisconnectedException(int player) : IOException($"Player {player} disconnected.")
{
    public int Player { get; } = player;
}

internal sealed class RollbackDesyncException(int frame, uint local, uint remote)
    : IOException($"Rollback desync at frame {frame} (local {local}, remote {remote}).");

/// <summary>Draws the corrected GGPO battle and releases its effects after input is confirmed.</summary>
internal sealed class DesktopRollbackBattle(RollbackPeer peer, RollbackMatch match,
    Action<NetplayInputFrame>? appendAbortedInput = null)
{
    private const int DesyncDrainMilliseconds = 1000;

    private sealed record DesyncDrain(int Carrier, long Deadline, RollbackDesyncException Error);

    private readonly RollbackTimeline timeline = new(peer.IsHost);
    private readonly Dictionary<int, (RollbackMatch Before, CombatFrame? VisualBefore, ConfirmedRollbackFrame Result)> simulated = new();
    private readonly Dictionary<int, uint> checksums = new();
    private readonly SortedDictionary<int, uint> remoteChecksums = new();
    private RollbackMatch active = match;
    private CombatFrame? visual;
    private int nextPublication;
    private int firstRetainedChecksum;
    private int? settlement;
    private DesyncDrain? desyncDrain;
    private bool postMatchStarted;
    private bool savedPartialReplay;

    public FightingMatch Match => active.Match;
    public int NextInputTick => timeline.NextFrame;
    public int NextInputSampleTick => desyncDrain is null ? NextInputTick : peer.LastLocalFrame + 1 - peer.FrameDelay;
    public bool HasConfirmedInput => nextPublication != 0;
    // The original can leave UDP without acknowledging our final sample after it has entered the next TCP phase.
    public bool Settled(bool peerReturningToTcp) => desyncDrain is null && settlement is { } frame && nextPublication > frame &&
        (peer.AcknowledgedLocalFrame >= frame || peerReturningToTcp);

    public DesktopRollbackBattle ResumeTurnsSegment(RollbackPeer nextPeer, int seed, int preMatchTime, int connectionTime)
    {
        active.ResumeTurnsSegment(seed, preMatchTime, connectionTime);
        return new(nextPeer, active, appendAbortedInput);
    }

    public int Advance(Func<ReplayControllerInput> sample,
        Func<RollbackMatch, NetplayInputFrame, bool, (RollbackMatchFrame Outcome, bool Ended)> simulate,
        Action<ConfirmedRollbackFrame> publish, Action<CombatFrame>? draw = null)
    {
        var previouslyDrawn = visual;
        int previouslyPublished = nextPublication;
        peer.Poll();
        if (desyncDrain is { } draining)
        {
            DrainDesync(draining, sample);
            return 0;
        }

        while (peer.TryReadInput(out var input))
        {
            timeline.AddRemoteInput(input.Frame, input.Input);
            int checksumFrame = input.Frame - RollbackPeer.ChecksumDistance;
            if (checksumFrame >= firstRetainedChecksum && input.Checksum is { } checksum)
                remoteChecksums[checksumFrame] = checksum;
        }

        if (peer.Disconnected)
        {
            SavePartialReplay(remoteDisconnected: true);
            if (postMatchStarted) throw new EndOfStreamException("The rollback peer left during results.");
            throw new RollbackPeerDisconnectedException(peer.IsHost ? 2 : 1);
        }

        if (timeline.FirstIncorrectFrame.HasValue)
        {
            int resumeAt = timeline.NextFrame;
            int rewindTo = timeline.Rewind();
            var checkpoint = simulated[rewindTo];
            active = checkpoint.Before;
            visual = checkpoint.VisualBefore;
            settlement = null;
            for (int index = rewindTo; index < resumeAt; index++)
            {
                simulated.Remove(index);
                checksums.Remove(index);
            }

            while (timeline.NextFrame < resumeAt && TrySimulate(simulate)) { }
        }

        if (FindDesync() is { } beforeAdvance)
        {
            DrainDesync(beforeAdvance, sample);
            return 0;
        }
        int presentations = Publish(publish);
        QueueLocalInput(sample);
        if (peer.Ready) TrySimulate(simulate);

        // Normal input may already have been sampled in this update. Drain on the next update.
        if (FindDesync() is not null) return presentations;
        presentations += Publish(publish);
        // The pinned rollback loop draws once after correcting old passes and trying the next pass.
        if (visual is { } latest && (!ReferenceEquals(previouslyDrawn, latest) || nextPublication != previouslyPublished))
            draw?.Invoke(latest);
        return presentations;
    }

    private void QueueLocalInput(Func<ReplayControllerInput> sample)
    {
        // The original associates the checksum with a delayed input 16 frames later.
        // A stalled simulation can queue a sample once, without resampling that frame on later polls.
        int wireFrame = timeline.NextFrame + peer.FrameDelay;
        if (!peer.Ready || settlement.HasValue || peer.LastLocalFrame >= wireFrame) return;

        uint checksum = checksums.GetValueOrDefault(wireFrame - RollbackPeer.ChecksumDistance);
        if (peer.TrySampleAndSendInput(wireFrame, sample, out var local, checksum))
            timeline.AddLocalInput(wireFrame, local);
    }

    private int Publish(Action<ConfirmedRollbackFrame> publish)
    {
        int presentations = 0;
        while (timeline.TryGetConfirmed(nextPublication, out var input))
        {
            var result = simulated[nextPublication].Result with { Input = input };
            simulated.Remove(nextPublication++);
            publish(result);
            if (result.Outcome.AtPresentationBoundary) presentations++;
        }
        timeline.DiscardBefore(nextPublication);

        // A checksum needs to survive its later input packet and the peer's prediction window.
        int retainFrom = Math.Max(0, nextPublication - 4 * RollbackPeer.ChecksumDistance);
        while (firstRetainedChecksum < retainFrom) checksums.Remove(firstRetainedChecksum++);
        return presentations;
    }

    private bool TrySimulate(Func<RollbackMatch, NetplayInputFrame, bool, (RollbackMatchFrame Outcome, bool Ended)> simulate)
    {
        if (settlement.HasValue) return false;
        bool postMatch = active.Match.Complete;
        // Commit the motif only after the final combat state and its input have both been confirmed.
        if (postMatch && (nextPublication != timeline.NextFrame || nextPublication > timeline.ConfirmedThrough))
            return false;
        if (!timeline.TryAdvance(out var input)) return false;
        bool opening = active.Match.IntroPending;
        var before = active.Fork();
        var (outcome, ended) = simulate(active, input, postMatch);
        checksums[input.Tick] = outcome.Checksum;
        simulated.Add(input.Tick, (before, visual, new(input, outcome, active.Match.StageMusic, opening, postMatch, ended)));
        visual = outcome.Combat ?? visual;
        postMatchStarted |= postMatch;
        if (ended) settlement = input.Tick;
        return true;
    }

    private DesyncDrain? FindDesync()
    {
        while (remoteChecksums.Count > 0)
        {
            using var entries = remoteChecksums.GetEnumerator();
            entries.MoveNext();
            var (frame, remote) = entries.Current;
            if (frame > timeline.ConfirmedThrough || frame >= timeline.NextFrame) return null;
            remoteChecksums.Remove(frame);
            if (checksums.TryGetValue(frame, out uint local) && local != remote)
            {
                SavePartialReplay(remoteDisconnected: false);
                // The peer can already be several input slots ahead. Keep the simulation and recording frozen
                // while the live transport advances far enough to send our corresponding checksum.
                return desyncDrain = new(frame + RollbackPeer.ChecksumDistance,
                    Environment.TickCount64 + DesyncDrainMilliseconds, new(frame, local, remote));
            }
        }
        return null;
    }

    private void DrainDesync(DesyncDrain draining, Func<ReplayControllerInput> sample)
    {
        if (peer.AcknowledgedLocalFrame >= draining.Carrier || peer.Disconnected ||
            Environment.TickCount64 >= draining.Deadline)
            throw draining.Error;

        // Once queued, let the transport poll/retransmit without sampling again or sending a later carrier.
        int wireFrame = peer.LastLocalFrame + 1;
        if (wireFrame > draining.Carrier) return;
        uint checksum = checksums.GetValueOrDefault(wireFrame - RollbackPeer.ChecksumDistance);
        peer.TrySampleAndSendInput(wireFrame, sample, out _, checksum);
    }

    private void SavePartialReplay(bool remoteDisconnected)
    {
        if (appendAbortedInput is null || savedPartialReplay) return;
        savedPartialReplay = true;
        // Go saves the simulated prefix at the error event. Only the recording receives this tail.
        for (int frame = nextPublication; frame < timeline.NextFrame; frame++)
            appendAbortedInput(timeline.ReadAbortedReplayFrame(frame, remoteDisconnected));
    }
}
