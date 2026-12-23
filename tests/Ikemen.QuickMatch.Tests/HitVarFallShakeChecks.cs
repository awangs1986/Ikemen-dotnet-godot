using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarFallShakeChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-fall-shake.def";
        const string scaled = "chars/hit-confirm/hitvar-fall-shake-640.def";
        const string stage = "stages/robot-duel.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-fall-shake.cns")
            .Replace("anim = robot.air", "anim = hitvar-fall-shake.air");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, scaled), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(folder, "hitvar-fall-shake.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,120,-1
            0,0,0,0,-1
            """);
        string script = Path.Combine(folder, "hitvar-fall-shake.cns");
        foreach (var (time, frequency, ampl, stored, mul, direction, step, decay) in new[]
        {
            (4, 390, "5.875", 10, 2f, -15, 30, .5f),
            (4, -120, "(FVar(20) := -5.875)", -11, .5f, 60, -35, -.5f),
            (0, 390, "5.875", 10, 2f, -15, 30, .5f),
            (-3, -120, "(FVar(20) := -5.875)", -11, .5f, 60, -35, -.5f),
        })
        {
            string Invariant(FormattableString value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(script, Invariant($"""
                [Statedef -3]
                [State -3, keep GetHitVar storage across active ticks]
                type = ChangeState
                trigger1 = RoundState = 2 && GameTime = 10
                value = 1802

                [Statedef 1802]
                type = S
                movetype = H
                physics = N
                ctrl = 0
                [State 1802, author fields in reverse of native order]
                type = GetHitVarSet
                trigger1 = TeamSide = 1 && GameTime = 11
                redirectid = EnemyNear, ID
                fall.envshake.decay = {decay}
                fall.envshake.diradd = {step}
                fall.envshake.dir = {direction}
                fall.envshake.mul = {mul}
                fall.envshake.ampl = {ampl}
                fall.envshake.phase = (EnemyNear, GetHitVar(fall.envshake.freq)) + 30
                fall.envshake.freq = {frequency - 5} + (EnemyNear, GetHitVar(fall.envshake.time))
                fall.envshake.time = 5

                [State 1802, partial edit retaining seven fields]
                type = GetHitVarSet
                trigger1 = TeamSide = 1 && GameTime = 12
                redirectid = EnemyNear, ID
                fall.envshake.time = {time}

                [State 1802, invalid reference must not evaluate operands]
                type = GetHitVarSet
                trigger1 = TeamSide = 1 && GameTime = 12
                redirectid = 98761
                fall.envshake.ampl = (Var(22) := 1)

                [State 1802, attempt consume every tick without a restart]
                type = FallEnvShake
                trigger1 = TeamSide = 1 && GameTime >= 13
                redirectid = EnemyNear, ID

                [State 1802, observe amplitude in reader units and invalid redirect side effects]
                type = DisplayToClipboard
                trigger1 = TeamSide = 1 && GameTime >= 12
                text = "%d %d %d"
                params = EnemyNear, GetHitVar(fall.envshake.ampl), Var(22), EnemyNear, GetHitVar(fall.envshake.time)

                [State 1802, observe raw remaining slots on the subject]
                type = DisplayToClipboard
                trigger1 = TeamSide = 2 && GameTime >= 12
                text = "%d %.0f %.0f %d %.1f %.0f"
                params = GetHitVar(fall.envshake.time), GetHitVar(fall.envshake.freq), GetHitVar(fall.envshake.phase), GetHitVar(fall.envshake.ampl), GetHitVar(fall.envshake.mul), GetHitVar(fall.envshake.dir)
                """));

            var match = MatchDefinition.Load(game, probe, scaled, stage, "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            for (int tick = 0; tick < 8; tick++) match.Step(new(tick, InputBits.None, InputBits.None));
            var before = match.Step(new(8, InputBits.None, InputBits.None));
            CheckReadback(before, time);
            if (before.Shake != default) throw new InvalidOperationException("A setter alone must not start a stage shake.");
            var restored = match.CaptureSnapshot().Restore();
            CheckWave(match, 0);
            CheckWave(restored, 0);

            void CheckReadback(CombatFrame frame, int remaining, bool consumptionTick = false)
            {
                string expected = Invariant($"{remaining} {frequency} {frequency + 30} {stored} {mul:F1} {direction}");
                string beforeConsumer = Invariant($"{time} {frequency} {frequency + 30} {stored} {mul:F1} {direction}");
                string callerExpected = $"{stored / 2} 0 {remaining}";
                if (frame.Player1.DebugClipboard is not [var caller] || caller != callerExpected ||
                    frame.Player2.DebugClipboard is not [var subject] ||
                    (subject != expected && !(consumptionTick && subject == beforeConsumer)))
                    throw new InvalidOperationException($"Fall shake readback expected {callerExpected} | {expected}, got " +
                        $"{string.Join(", ", frame.Player1.DebugClipboard ?? [])} | {string.Join(", ", frame.Player2.DebugClipboard ?? [])}.");
            }

            void CheckWave(FightingMatch replay, int start)
            {
                for (int elapsed = start; elapsed <= 5; elapsed++)
                {
                    var frame = replay.Step(new(9 + elapsed, InputBits.None, InputBits.None));
                    CheckReadback(frame, Math.Min(0, time), consumptionTick: elapsed == 0);
                    var expected = elapsed < time ? Sample(time, stored, frequency + 30, frequency, mul, direction, step, decay, elapsed) : default;
                    if (!Near(frame.Shake.X, expected.X) || !Near(frame.Shake.Y, expected.Y))
                        throw new InvalidOperationException($"Fall shake {time}/{frequency} sample {elapsed}: expected {expected}, got {frame.Shake}.");
                    if (start == 0 && elapsed == 1) CheckWave(replay.CaptureSnapshot().Restore(), 2);
                }
            }
        }

        CheckNativeDefaultPhase(game, probe, stage, script);
        Console.WriteLine("PASS GetHitVarSet fall shake edits all eight settings, retains omissions, scales amplitudes, and drives one signed waveform across rollback");
    }

    private static void CheckNativeDefaultPhase(string game, string probe, string stage, string script)
    {
        File.WriteAllText(script, """
            [Statedef -3]
            [State -3, start a physical hit with default phase]
            type = ChangeState
            trigger1 = TeamSide = 1 && RoundState = 2 && GameTime = 10
            value = 1800
            [State -3, rearm duration without overwriting the HitDef default markers]
            type = GetHitVarSet
            trigger1 = TeamSide = 2 && GameTime = 12
            fall.envshake.time = 2
            [State -3, run actual consumer]
            type = FallEnvShake
            trigger1 = TeamSide = 2 && GameTime >= 12

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 1800
            ctrl = 0
            [State 1800, hit]
            type = HitDef
            trigger1 = Time = 1
            attr = S, NA
            hitflag = MAF
            damage = 17,0
            pausetime = 0,0
            fall.envshake.freq = 120
            sparkno = -1
            hitsound = -1
            """);
        var match = MatchDefinition.Load(game, probe, probe, stage, "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        for (int tick = 0; tick < 7; tick++) match.Step(new(tick, InputBits.None, InputBits.None));
        var contact = match.Step(new(7, InputBits.None, InputBits.None));
        var first = match.Step(new(8, InputBits.None, InputBits.None));
        var second = match.Step(new(9, InputBits.None, InputBits.None));
        var cleared = match.Step(new(10, InputBits.None, InputBits.None));
        if (contact.Contacts is not [{ Attacker: 1, Target: 2 }] ||
            !Near(first.Shake.Y, -4) || !Near(second.Shake.Y, 2) || cleared.Shake != default)
            throw new InvalidOperationException($"A time-only edit should preserve HitDef's default phase and amplitude: {first.Shake}, {second.Shake}, {cleared.Shake}.");
    }

    private static CombatVector Sample(int time, int ampl, float phase, float frequency, float mul, float direction,
        float step, float decay, int elapsed)
    {
        double envelope = Math.Pow(mul, Math.Floor(frequency * elapsed / 360d))
            * Math.Pow((time - elapsed) / (double)time, decay);
        double wave = ampl * envelope * Math.Sin((phase + frequency * elapsed) * Math.PI / 180);
        double rotation = -(direction + step * elapsed) * Math.PI / 180;
        return new((float)(wave * Math.Sin(rotation)), (float)(wave * Math.Cos(rotation)), 0);
    }

    private static bool Near(float left, float right) => Math.Abs(left - right) < .0001f;
}
