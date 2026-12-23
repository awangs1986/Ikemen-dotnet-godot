using System.Numerics;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FightComboChecks
{
    internal static void CheckVersionedLayout(string game, MatchSetup setup, CombatInputTape tape, bool emit = false)
    {
        string moves = Path.Combine(game, "chars/hit-confirm/round.cns");
        string fight = Path.Combine(game, setup.Fight);
        string originalMoves = File.ReadAllText(moves);
        string originalFight = File.ReadAllText(fight);
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var fixtures = new (string? Version, bool LegacyTeam1, bool Modern)[]
        {
            (null, false, false), ("0.0.0", true, false), ("0.0.7", false, false),
            ("0.0.7", true, false), ("0.0.bad", false, false), ("0.1.0", false, true),
            ("1.bad", false, true), ("1.0", false, true),
        };
        try
        {
            File.WriteAllText(moves, originalMoves.Replace("damage = 65, 0", "damage = 65, 0\nnumhits = 2",
                StringComparison.Ordinal));
            foreach (var item in fixtures)
            {
                string combo = """
                    [Combo]
                    pos = 40,60
                    counter.text = LEGACY
                    start.x = -20
                    showspeed = 2
                    team*.pos = 70,80
                    team*.start.x = -12
                    team*.showspeed = 3
                    team*.counter.text = MODERN
                    """;
                if (item.LegacyTeam1) combo += "\nteam1.pos = 55,66\nteam1.start.x = -9\nteam1.counter.text = LEGACY SIDE";
                string existing = originalFight.Replace("[Combo]", combo, StringComparison.Ordinal);
                if (item.Version is { } version)
                    existing = existing.Replace("[Info]", "[Info]\nikemenversion = " + version, StringComparison.Ordinal);
                File.WriteAllText(fight, existing);
                var definition = setup.Load(game);
                var view = FightScreenCombos.Load(new FightScreenContent(startup, definition))
                    ?? throw new InvalidOperationException("Missing combo screen");
                int firstX = item.Modern ? 70 : item.LegacyTeam1 ? 55 : 40;
                int firstY = item.Modern ? 80 : item.LegacyTeam1 ? 66 : 60;
                string label = item.Modern ? "MODERN" : item.LegacyTeam1 ? "LEGACY SIDE" : "LEGACY";
                if (view.First.Position != new Vector2(firstX, firstY) ||
                    view.Second.Position != (item.Modern ? new Vector2(70, 80) : new Vector2(280, 60)) ||
                    view.First.Counters.Single().Template != label ||
                    view.Second.Counters.Single().Template != (item.Modern ? "MODERN" : "LEGACY"))
                    throw new Exception($"Version {item.Version ?? "<absent>"} resolved the wrong combo fields: {view.First.Position}/{view.Second.Position}.");

                var match = definition.Start(tape.Seed);
                FightComboFrame? result = null;
                foreach (var input in tape.Frames)
                {
                    var sample = match.Step(input).Combos.First;
                    if (sample is not null) { result = sample; break; }
                }
                int slide = item.Modern ? -24 : item.LegacyTeam1 ? -18 : -40;
                if (result is not { Hits: 2, Damage: 65, Slide: var actualSlide } || actualSlide != slide)
                    throw new Exception($"Version {item.Version ?? "<absent>"} produced wrong live combo motion: {result}.");
                if (emit)
                    Console.WriteLine(FormattableString.Invariant($"COMBO_VERSION|{item.Version}|{item.LegacyTeam1}|{view.First.Position.X},{view.First.Position.Y}|{view.First.Counters.Single().Template}|{actualSlide}|{view.Second.Position.X},{view.Second.Position.Y}|{view.Second.Counters.Single().Template}"));
            }
            Console.WriteLine("PASS legacy patch-only and modern fight screen combo field selection and live motion (eight definitions)");
        }
        finally
        {
            File.WriteAllText(moves, originalMoves);
            File.WriteAllText(fight, originalFight);
        }
    }

    internal static void Run(string game, MatchSetup setup, CombatInputTape tape)
    {
        string moves = Path.Combine(game, "chars/hit-confirm/round.cns");
        string fight = Path.Combine(game, setup.Fight);
        string originalMoves = File.ReadAllText(moves);
        string originalFight = File.ReadAllText(fight);
        try
        {
            File.WriteAllText(fight, originalFight.Replace("[Combo]", """
                [Combo]
                pos = 40,60
                start.x = -20
                showspeed = 2
                hidespeed = 20
                displaytime = 6
                counter.shake.time = 4
                counter.shake.phase = 90
                counter.shake.ampl = 5
                counter.shake.dir = 90
                """, StringComparison.Ordinal));
            var single = Start();
            foreach (var input in tape.Frames.Take(88))
                if (single.Step(input).Combos != default)
                    throw new Exception("A single hit should leave the combo HUD hidden.");

            File.WriteAllText(moves, originalMoves.Replace("damage = 65, 0", "damage = 65, 0\nnumhits = 2",
                StringComparison.Ordinal));
            var match = Start();
            CombatFrame? contact = null;
            foreach (var input in tape.Frames)
            {
                var frame = match.Step(input);
                if (frame.Combos != default) throw new Exception("The HUD advanced ahead of hit detection.");
                if (!frame.Contacts.Any(hit => hit.Attacker == 1 && hit.Target == 2 && !hit.Guarded)) continue;
                contact = frame;
                break;
            }
            if (contact is null) throw new Exception("The combo match never reached the authored hit.");
            var firstHit = match.Step(tape.Frames[(int)match.NextFrame]);
            var initial = firstHit.Combos.First;
            if (initial is not { Hits: 2, Damage: 65, Percentage: 50, Slide: -40, CounterShake.Offset.Y: -5 } ||
                firstHit.Combos.Second is not null)
                throw new Exception($"Expected a two-hit, 50 percent combo on just the attacker's side, found {firstHit.Combos}.");

            var restored = match.CaptureSnapshot().Restore();
            bool retired = false;
            var previous = firstHit;
            for (int index = 0; index < 70; index++)
            {
                var input = tape.Frames[0] with { Tick = match.NextFrame, Player1 = default, Player2 = default };
                var next = match.Step(input);
                if (next.Combos != restored.Step(input).Combos)
                    throw new Exception("Restoring the match must preserve the combo animation clock.");
                if (index == 0 && (next.Combos.First ?? next.Combos.Second) is not { Slide: -20 })
                    throw new Exception("The counter must slide in on the tick after it registers the combo.");
                if (next.Combos == default && previous.Combos != default) retired = true;
                previous = next;
            }
            if (!retired) throw new Exception("The combo counter did not slide out after the defender recovered.");
            Console.WriteLine("PASS combo damage, side, motion and snapshot follow the completed combat ticks");
        }
        finally
        {
            File.WriteAllText(moves, originalMoves);
            File.WriteAllText(fight, originalFight);
        }

        FightingMatch Start() =>
            MatchDefinition.Load(game, setup.Player1, setup.Player2, setup.Stage, setup.Fight, setup.Config, matchWins: 2)
                .Start(tape.Seed);
    }
}
