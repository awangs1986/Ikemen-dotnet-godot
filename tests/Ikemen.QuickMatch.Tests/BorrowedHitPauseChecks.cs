using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class BorrowedHitPauseChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string first = folder + "/pause-owner.def";
        const string second = folder + "/pause-body.def";
        const string stage = "stages/pause-owner.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("anim = robot.air", "anim = pause-owner.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = pause-owner.zss");
        string air = File.ReadAllText(Path.Combine(game, folder, "robot.air"));
        File.WriteAllText(Path.Combine(game, folder, "pause-owner.air"), air + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-40,160,-1
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -24
            p1facing = 1
            p2startx = 36
            p2facing = -1
            """);
        File.WriteAllText(Path.Combine(game, folder, "pause-owner.zss"), """
            [Statedef -4]
            if PlayerNo = 1 && RoundState = 2 && GameTime = 10 {
                TargetAdd { playerid: (P2, ID); }
                TargetState { value: 1810; }
            }

            [Statedef 1810; type: S; movetype: A; physics: N; anim: 1800; ctrl: 0;]
            if Time = 1 {
                AngleDraw { value: 31; scale: 2,3; }
                Trans { trans: addalpha; alpha: 111,55; }
                Offset { x: 5; y: 7; }
                HitDef {
                    attr: S, NA; hitflag: MAF; damage: 7,0; pausetime: 4,0;
                    ground.hittime: 9; ground.velocity: 0,0;
                    sparkno: -1; hitsound: -1;
                }
            }
            if Time >= 4 { SelfState { value: 0; ctrl: 1; } }
            """);

        const string win = "mugenversion = 0.5";
        const string mugen = "mugenversion = 1.0";
        const string ikemen = "ikemenversion = 1.0.0";
        foreach (var (author, actor) in new[] { (win, mugen), (mugen, win), (win, ikemen), (ikemen, win), (win, win), (mugen, mugen) })
        {
            File.WriteAllText(Path.Combine(game, first), definition.Replace(mugen, author));
            // Only P1 has state 1810. P2 must actually execute it as the attacker.
            File.WriteAllText(Path.Combine(game, second), definition.Replace(mugen, actor).Replace("st5 = pause-owner.zss", ""));
            var match = new MatchSetup(first, second, stage, "reference/fight.def", "reference/config.ini").Load(game).Start(783);
            for (int tick = 0; tick < 7; tick++) match.Step(new(tick, default, default));
            var hit = match.Step(new(7, default, default));
            int paused = actor == win ? 3 : 4;
            if (hit.Contacts.Count != 1 || hit.Player2 is not { State: 1810, DrawAngles.Z: -31,
                    DrawScale: { X: 2, Y: 3 }, Transparency: { SourceAlpha: 111, DestinationAlpha: 55 },
                    SpriteOffset: { X: 5, Y: 7 } } || hit.Player2.HitPauseTime != paused)
                throw new InvalidOperationException($"Missing authored contact for {author} / {actor}.");
            foreach (var branch in new[] { match, match.CaptureSnapshot().Restore() })
            {
                for (int i = 1; i <= paused + 3; i++)
                {
                    var frame = branch.Step(new(7 + i, default, default));
                    var p = frame.Player2;
                    bool keep = actor == win && i <= paused;
                    if (p.DrawAngles != (keep ? hit.Player2.DrawAngles : null)
                        || p.DrawScale != (keep ? hit.Player2.DrawScale : null)
                        || p.Transparency != (keep ? hit.Player2.Transparency : null)
                        || p.SpriteOffset != (keep ? hit.Player2.SpriteOffset : default)
                        || frame.Contacts.Count != 0 || frame.Player1.Life != 123
                        || p.HitPauseTime != Math.Max(0, paused - i) || p.Control != (i == paused + 3))
                        throw new InvalidOperationException($"Borrowed hit pause mismatch for {author} / {actor} after {i} ticks.");
                }
            }
        }
        Console.WriteLine("PASS actionPrepare uses body version for borrowed hit pause visuals and first resumed tick");
    }
}
