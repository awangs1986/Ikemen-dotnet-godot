using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class HelperSpawnChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/helper-spawn.def";
        string script = Path.Combine(game, "chars/hit-confirm/helper-spawn.zss");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-spawn.zss"));
        File.WriteAllText(script, """
            [StateDef -4]
            if !IsHelper && TeamSide = 1 {
                if InputTime(m) = 1 {
                    Map(saved) := 12;
                    Map(copied) := 70;
                    MapSet { redirectid: (P2, ID); map: "saved"; value: 17; }
                    Var(30) := 0;
                    Helper {
                        id: 71; stateno: 8871; ownpal: 1; remappal: 1,2; extendsmap: 1;
                        map.zulu: Var(30) + 0.25;
                        map.copied: (Var(30) := Var(30) + 3);
                        immortal: (Map(saved) := 42);
                        map.beta: (Helper(71), Map(alpha)) + (Helper(71), Map(saved));
                        map.alpha: (Var(30) := Var(30) + 1);
                    }
                    Helper { id: 72; stateno: 8871; remappal: (Var(29) := 1), 2; }
                    Helper { id: 73; stateno: 8871; redirectid: (P2, ID); extendsmap: 1; map.caller: Map(saved); }
                    Helper { id: 74; stateno: 8871; redirectid: -999; map.skip: (Var(29) := 99); }
                }
                if InputTime(m) = 2 {
                    Map(saved) := 99;
                    MapSet { redirectid: (Helper(71), ID); map: "saved"; value: 90; }
                    RemapPal { source: -1,0; dest: 1,2; }
                }
                if NumHelper(71) > 0 {
                    DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d:%d:%d:%d:%d";
                        params: Floor(Map(saved)), Floor((Helper(71),Map(saved))), Floor((Helper(71),Map(alpha))),
                            Floor((Helper(71),Map(beta))), Floor((Helper(71),Map(copied))), Floor(4 * (Helper(71),Map(zulu))),
                            Floor((Helper(72),Map(saved))), Floor((P2,Helper(73),Map(saved))),
                            Floor((P2,Helper(73),Map(caller))), Var(29); }
                }
            }
            [StateDef 8871; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            PlayerPush { value: 0; }
            """);

        var authored = setup with { Player1 = actor, Player2 = actor };
        var match = authored.Load(game).Start(783);
        var opening = Step(match, InputBits.M);
        Check(opening, "42:12:1:13:4:17:0:17:42:1", remapped: false);
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
            Check(Step(run, InputBits.M), "99:90:1:13:4:17:0:17:42:1", remapped: true);
        Check(Step(snapshot.Restore(), default), "42:12:1:13:4:17:0:17:42:1", remapped: false);

        File.WriteAllText(script, "[StateDef -4]\nHelper { map.: 1; }\n");
        try
        {
            authored.Load(game).Start(783);
            throw new Exception("An empty Helper map key compiled.");
        }
        catch (StateCompileException error) when (error.Diagnostic.Field == "map." && error.Diagnostic.SourceLine == 2) { }
        Console.WriteLine("PASS Helper creation order, sorted map overrides, redirect, remappal ownership and snapshot isolation");

        static CombatFrame Step(FightingMatch session, InputBits input) => session.Step(new(session.NextFrame, input, default));

        static void Check(CombatFrame frame, string row, bool remapped)
        {
            if (frame.Player1.DebugClipboard is not [var current] || current != row || frame.Helpers is not { Count: 3 } helpers)
                throw new Exception($"Wrong Helper maps at {frame.Frame}: expected {row}, got " +
                    $"{string.Join(", ", frame.Player1.DebugClipboard ?? [])} with {frame.Helpers?.Count} helpers.");
            var forced = helpers.Single(h => h.HelperId == 71).Fighter.PaletteRemap;
            var shared = helpers.Single(h => h.HelperId == 72).Fighter.PaletteRemap;
            var redirected = helpers.Single(h => h.HelperId == 73);
            if (forced is not { Indices.Count: > 0 } || !Equals(shared, frame.Player1.PaletteRemap) ||
                Equals(forced, shared) != remapped || redirected.Fighter.Slot != 2 ||
                !Equals(redirected.Fighter.PaletteRemap, frame.Player2.PaletteRemap))
                throw new Exception($"Wrong independent, shared, or redirected Helper palette at {frame.Frame}.");
        }
    }
}
