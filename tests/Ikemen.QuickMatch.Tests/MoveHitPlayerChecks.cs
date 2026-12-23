using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class MoveHitPlayerChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/move-hit-player.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = move-hit-player.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/move-hit-player.cns"), """
            [Statedef -4]
            [State -4, clear the old MoveContact value only]
            type = MoveHitReset
            trigger1 = MoveHit > 0
            ignorehitpause = 1

            [State -4, manufacture a distinct total without touching the HitDef]
            type = HitAdd
            trigger1 = MoveHitVar(playerid) > 0
            trigger1 = Var(52) = 0
            value = 5
            ignorehitpause = 1

            [State -4, only add once]
            type = VarSet
            trigger1 = MoveHitVar(playerid) > 0
            v = 52
            value = 1
            ignorehitpause = 1

            [State -4, count frames where the original contact is known]
            type = VarAdd
            trigger1 = MoveHitVar(playerid) > 0
            v = 51
            value = 1
            ignorehitpause = 1

            [State -4, stop using this HitDef without resetting the character hit count]
            type = ChangeState
            trigger1 = Var(51) >= 5 && StateNo != 9311
            value = 9311

            [State -4, read previous actual opponent]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d %d %d %d %d %d %d"
            params = ID, MoveHitVar(playerid), MoveHitVar(id), MoveHitVar(playerno), MoveHit, MoveHitVar(uniqhit), UniqHitCount
            ignorehitpause = 1

            [Statedef 9311]
            type = S
            movetype = I
            physics = N
            hitcountpersist = 1
            """);
        var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", roundTimeTicks: 720, matchWins: 1).Start(783);

        var before = match.Step(Sample(0));
        var first = Read(before.Player1);
        var second = Read(before.Player2);
        if (first[0] == second[0] || !first.Skip(1).SequenceEqual(new[] { 0, 0, 1, 0, 0, 0 }) ||
            !second.Skip(1).SequenceEqual(new[] { 0, 0, 1, 0, 0, 0 }))
            throw new Exception("MoveHitVar must expose raw zero-based PlayerNo 0 as script-visible 1 before contact.");

        for (int i = 1; i < 140 && !match.Complete; i++)
        {
            var frame = match.Step(Sample(i));
            if (!frame.Contacts.Any(c => c.Attacker == 1 && c.Target == 2 && !c.Guarded)) continue;
            var snapshot = match.CaptureSnapshot().Restore();
            for (int following = i + 1; following <= i + 4; following++)
            {
                var live = match.Step(Sample(following));
                var replay = snapshot.Step(Sample(following));
                int[] expected = [first[0], second[0], second[0], 2, 0, 1, 6];
                if (!Read(live.Player1).SequenceEqual(expected) || !Read(replay.Player1).SequenceEqual(expected) ||
                    !Read(live.Player2).Skip(1).SequenceEqual(new[] { 0, 0, 1, 0, 0, 0 }))
                    throw new Exception($"MoveHitVar receiver data, alias or MoveHitReset lifetime diverged at {following}: " +
                        string.Join(",", Read(live.Player1)) + " / " + string.Join(",", Read(live.Player2)));
            }
            bool cleared = false;
            for (int following = i + 5; following <= i + 40; following++)
            {
                var live = match.Step(Sample(following));
                var replay = snapshot.Step(Sample(following));
                if (!Read(live.Player1).SequenceEqual(Read(replay.Player1)))
                    throw new Exception("The saved HitDef counter diverged at the state transition.");
                if (live.Player1.State == 9311 &&
                    Read(live.Player1).SequenceEqual(new[] { first[0], second[0], second[0], 2, 0, 0, 6 }))
                {
                    cleared = true;
                    break;
                }
            }
            if (!cleared) throw new Exception("Replacing the HitDef must clear only its count, not recipient ID or UniqHitCount.");
            Console.WriteLine("PASS MoveHitVar identity and committed HitDef count survive timer reset and snapshot, distinct from HitAdd");
            return;
        }
        throw new Exception("The controlled fighter never landed its normal hit.");

        static TwoPlayerInputFrame Sample(int tick) =>
            new(tick, InputBits.Right | (tick % 26 < 4 ? InputBits.A : InputBits.None), InputBits.None);
        static int[] Read(FighterFrame frame) => frame.DebugClipboard is [var row]
            ? row.Split(' ').Select(int.Parse).ToArray()
            : throw new Exception("Missing script-visible clipboard result.");
    }
}
