// Ikemen GO v1.0.0 system.go resetFrameTime, tickFrame, tickNextFrame and addFrameTime.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>Schedules match ticks at the authored rate while the desktop input host keeps its own fixed rate.</summary>
public sealed class DesktopMatchClock(int logicRate, int presentationRate)
{
    private float step = (float)logicRate / presentationRate;
    private int presentationPhase;
    private bool hasPresented;
    private int tick, previousTick = -1;
    private float accumulatedTicks, lastTick, nextStep = 1;

    public int BeginHostTick(int hostRate)
    {
        if (!hasPresented)
        {
            hasPresented = true;
            return 1;
        }
        long phase = (long)presentationPhase + presentationRate;
        int presentations = (int)(phase / hostRate);
        presentationPhase = (int)(phase % hostRate);
        return presentations;
    }

    public bool LogicPending => previousTick < tick;

    /// <summary>Change the rate adopted at the next logic boundary without replacing a scheduled step.</summary>
    public void SetLogicRate(int ticksPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        step = (float)ticksPerSecond / presentationRate;
    }

    /// <summary>Raw scheduler values for pass diagnostics. The pending step can differ from the
    /// current gameplay multiplier until EndPass crosses a tick boundary.</summary>
    public (int Tick, float AccumulatedTicks, float NextStep) ReadTiming() => (tick, accumulatedTicks, nextStep);

    /// <summary>Whether this pass reaches the trailing boundary of the current logic tick.</summary>
    public bool CompletesLogicTick => (int)(accumulatedTicks + nextStep) > tick;

    /// <summary>For an actor pass, identifies whether its collision boundary follows on a separate presentation.</summary>
    public MatchRoundClockOrder RoundClockOrder => CompletesLogicTick
        ? MatchRoundClockOrder.SharedPass : MatchRoundClockOrder.LaterCollision;

    /// <summary>Position interpolation for this presentation pass, snapped at the end of a logic tick.</summary>
    public float PositionInterpolation => CompletesLogicTick ? 1 : Math.Clamp(accumulatedTicks - lastTick + nextStep, 0, 1);

    internal DesktopMatchClock Copy() => (DesktopMatchClock)MemberwiseClone();

    // A state load restores the in-game scheduler, not the host's sampling phase
    // or the current speed option. Keep any already scheduled fractional step.
    internal void RestorePass(DesktopMatchClock saved)
    {
        tick = saved.tick;
        previousTick = saved.previousTick;
        lastTick = saved.lastTick;
        accumulatedTicks = saved.accumulatedTicks;
        nextStep = saved.nextStep;
    }

    /// <summary>Advances round cues at the authored rate, including between slowed gameplay ticks.</summary>
    public float RoundAnnouncementStep => step / Math.Max(1, nextStep);

    /// <summary>Advances the match clock and returns false while another tick is due before presentation.</summary>
    public bool EndPass() => EndPass(1);

    /// <summary>Adopts the gameplay rate when the current logic tick's trailing phase is due.</summary>
    public bool EndPass(float gameplayMultiplier) => AdvancePass(step * gameplayMultiplier);

    /// <summary>A single-frame step schedules one whole tick even during slowdown.</summary>
    public bool EndSingleStep() => AdvancePass(1);

    private bool AdvancePass(float scheduledStep)
    {
        previousTick = tick;
        if ((int)accumulatedTicks > tick)
        {
            tick++;
            return false;
        }
        accumulatedTicks += nextStep;
        if ((int)accumulatedTicks > tick)
        {
            tick++;
            lastTick = accumulatedTicks;
            nextStep = scheduledStep;
        }
        return true;
    }

    public void ResetRound()
    {
        previousTick = -1;
        tick = 0;
        accumulatedTicks = lastTick = 0;
        nextStep = 1;
    }
}
