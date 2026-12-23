using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodHelperBindingForkChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/explod-helper-fork.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-helper-fork.zss"));
        File.WriteAllText(Path.Combine(folder, "explod-helper-fork.zss"), """
            [Statedef -3]
            if RoundState = 2 && !IsHelper {
                PlayerPush { value: 0; }
                if GameTime = 6 {
                    if TeamSide = 1 { PosSet { x: -20; } }
                    else {
                        PosSet { x: 105; }
                        Helper { helpertype: player; id: 23; stateno: 1822; }
                    }
                }
                if TeamSide = 1 && GameTime = 8 {
                    Explod { id: 77; anim: 0; postype: p2; bindtime: -1; removetime: -1; }
                }
                if TeamSide = 2 && GameTime = 10 && InputTime(x) > 0 {
                    Var(27) := 1;
                }
                if TeamSide = 2 && GameTime = 12 && Var(27) = 1 {
                    Helper { helpertype: player; id: 23; stateno: 1822; }
                }
            }
            [Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            PlayerPush { value: 0; }
            if Time = 0 {
                if GameTime >= 12 { PosSet { x: 72; } }
                else { PosSet { x: 16; } }
            }
            if GameTime = 10 {
                PosSet { x: 58; }
                if (Parent, Var(27)) = 1 { DestroySelf {} }
            }
            if GameTime = 14 && (Parent, Var(27)) = 0 {
                PosSet { x: 62; }
            }
            """);

        var original = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        CombatFrame before = original.Step(new(0, InputBits.None, InputBits.None));
        while (before.ScriptGameTime < 9 && original.NextFrame < 30)
            before = original.Step(new(original.NextFrame, InputBits.None, InputBits.None));

        var (effectId, helperId, effectX, helperX) = Observe(before);
        if (before.ScriptGameTime != 9 || helperId is null || effectX != 16f || helperX != 16f)
            throw new InvalidOperationException($"No live initial Explod binding at script tick 9: {Observe(before)}.");

        var snapshot = original.CaptureSnapshot();
        // Run the retiring branch first: accidentally sharing the helper object must affect the live control.
        var retireFork = Replay(original.Fork(), true);
        var retireRestore = Replay(snapshot.Restore(), true);
        var liveFork = Replay(original.Fork(), false);
        var liveRestore = Replay(snapshot.Restore(), false);
        var liveOriginal = Replay(original, false);
        if (!retireFork.SequenceEqual(retireRestore) || !liveFork.SequenceEqual(liveRestore) ||
            !liveFork.SequenceEqual(liveOriginal))
            throw new InvalidOperationException("Fork and independent snapshot replays diverged around Explod binding.");

        var invisible = retireFork[1]; // Script tick 11: after DestroySelf and before the replacement.
        var recreated = retireFork[^1];
        var followed = liveFork[^1];
        if (invisible.HelperId is not null || invisible.ExplodX != 16f ||
            recreated.HelperId is null || recreated.HelperId == helperId ||
            recreated.HelperX != 72f || recreated.ExplodX != 16f ||
            followed.HelperId != helperId || followed.HelperX != 62f || followed.ExplodX != 62f ||
            !liveFork.Concat(retireFork).All(row => row.EffectId == effectId))
            throw new InvalidOperationException($"Incorrect captured binding: retired={invisible}; recreated={recreated}; live={followed}.");

        Console.WriteLine("PASS Explod binding forks retain the live helper instance and do not attach to its same-ID replacement");
    }

    private static (long EffectId, int? HelperId, float ExplodX, float? HelperX) Observe(CombatFrame frame)
    {
        var effect = frame.Explods.Single(explod => explod.Id == 77);
        var helper = frame.Helpers?.SingleOrDefault(helper => helper.HelperId == 23);
        return (effect.Instance, helper?.Id, effect.Position.X, helper?.Fighter.Position.X);
    }

    private static (long EffectId, int? HelperId, float ExplodX, float? HelperX)[] Replay(FightingMatch match, bool retire)
    {
        var rows = new (long, int?, float, float?)[6];
        for (int index = 0; index < rows.Length; index++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, retire ? InputBits.X : InputBits.None));
            if (frame.ScriptGameTime != 10 + index)
                throw new InvalidOperationException($"Unexpected replay tick {frame.ScriptGameTime} at offset {index}.");
            rows[index] = Observe(frame);
        }
        return rows;
    }
}
