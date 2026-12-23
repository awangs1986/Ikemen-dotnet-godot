// Ikemen GO v1.0.0 rollback.go RollbackSession.LiveChecksum.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Netplay;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private int rollbackMatchTime;
    private int checksumRoundState, checksumRoundTime;

    /// <summary>Reads the engine match clock after the last completed collision phase.</summary>
    /// <param name="collisionTickPending">Whether the current logic tick has started but its collision phase is still due.</param>
    public int ReadMatchTime(bool collisionTickPending) =>
        unchecked(rollbackMatchTime - (collisionTickPending ? 1 : 0));

    internal uint ReadRollbackChecksum(bool collisionTickPending)
    {
        var crc = new IkemenCrc32();
        crc.AddLittleEndian(random.State);
        // During slowdown Go advances matchTime at the collision phase, at the end of the logic tick.
        crc.AddLittleEndian(ReadMatchTime(collisionTickPending));
        crc.AddLittleEndian(checksumRoundTime);
        for (int side = 1; side <= 2; side++)
        {
            crc.AddBigEndian(BitConverter.SingleToUInt32Bits(score.Current(side)));
            crc.AddBigEndian(roster.ComboCount(side));
        }

        if (checksumRoundState == 1)
        {
            crc.AddBigEndian(Stage.RollbackNameChecksum);
            foreach (var actor in AllRootActors()) crc.AddBigEndian(actor.Fighter.RollbackNameChecksum);
        }
        else if (checksumRoundState is 2 or 3)
        {
            foreach (var actor in AllRootActors())
            {
                var fighter = actor.State;
                crc.AddBigEndian(fighter.Life);
                crc.AddBigEndian(fighter.RedLife);
                crc.AddBigEndian(fighter.DizzyPoints);
                crc.AddBigEndian(fighter.GuardPoints);
                // The original hashes each slot's stored meter, even when gameplay reads the team owner's meter.
                crc.AddBigEndian(fighter.StoredPower);
                crc.AddBigEndian(fighter.ActionNumber);
            }
        }
        return crc.Value;
    }

    private void RecordRollbackRoundState()
    {
        // StepIntro prepares the next frame after capturing this one. GGPO checks the phase that just ran.
        checksumRoundState = RoundState;
        checksumRoundTime = time;
    }
}
