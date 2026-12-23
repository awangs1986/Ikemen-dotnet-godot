// Ikemen GO v1.0.0 System.action, Char.setPauseTime and Char.setSuperPauseTime.
// See ../THIRD-PARTY-NOTICES.txt.
namespace Ikemen.Core.Combat;

internal sealed class MatchPause
{
    internal PauseTimer Regular { get; private set; } = new();
    internal PauseTimer Super { get; private set; } = new();
    internal PauseTimer Active => Super.IsActive ? Super : Regular;
    internal bool IsActive => Active.IsActive;
    internal bool StopsBackground => Super.StopsBackground || Regular.StopsBackground;
    internal float SuperBrightness { get; set; } = 1;

    internal MatchPause Copy()
    {
        var copy = (MatchPause)MemberwiseClone();
        copy.Regular = Regular.Copy();
        copy.Super = Super.Copy();
        return copy;
    }

    internal void BeginCharacterTick()
    {
        Active.Advance();
        Super.ApplyRequest();
        Regular.ApplyRequest();
    }

    internal void Reset()
    {
        Regular.Reset();
        Super.Reset();
        SuperBrightness = 1;
    }
}

internal sealed class PauseTimer
{
    internal PauseTimer Copy() => (PauseTimer)MemberwiseClone();

    private int queuedTime, ownerSlot, commandBufferTime;
    private bool pauseBackground;

    internal int Remaining { get; private set; }
    internal bool IsActive => Remaining > 0;
    internal bool StopsBackground => IsActive && pauseBackground;
    internal bool BuffersCommands => IsActive && Remaining <= commandBufferTime;

    internal void Request(int slot, bool foreignState, int duration, bool background, int commands)
    {
        pauseBackground = background;
        commandBufferTime = commands;
        // A negative buffer is the complemented duration of a request for the next tick.
        if (~duration >= queuedTime && ownerSlot != slot && !foreignState) return;
        queuedTime = ~duration;
        ownerSlot = slot;
        if (commands < 0 || commands > duration) commandBufferTime = 0;
    }

    internal void Advance()
    {
        if (Remaining > 0) Remaining--;
    }

    internal void ApplyRequest()
    {
        if (queuedTime >= 0) return;
        queuedTime = ~queuedTime;
        Remaining = queuedTime;
    }

    internal void Reset()
    {
        Remaining = queuedTime = ownerSlot = commandBufferTime = 0;
        pauseBackground = false;
    }
}
