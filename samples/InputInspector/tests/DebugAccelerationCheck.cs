using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Exercises the local desktop shortcut dispatcher and real battle clock, with no system input.</summary>
internal static class DebugAccelerationCheck
{
    internal static void Run(Node host, DesktopStartupPlan plan, GodotInputSource devices,
        DesktopFightDebugState session, VersusBattle firstBattle)
    {
        var args = OS.GetCmdlineUserArgs();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Require(OperatingSystem.IsWindows() && !System.Environment.UserInteractive && process.SessionId == 0 &&
            DisplayServer.GetName() == "headless" && AudioServer.GetDriverName() == "Dummy" &&
            args is ["--ikemen-launch-root", _, "-nojoy", "-nosound", "-p1", "hit-confirm/robot.def",
                "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def", "-rounds", "1",
                "-draws", "0", "-time", "99"] && Path.IsPathFullyQualified(args[1]) &&
            Path.GetFullPath(args[1]) == Path.GetFullPath(plan.ContentRoot),
            "Use the isolated noninteractive Windows QuickVS fixture with headless Dummy and -nojoy -nosound.");
        var root = new DirectoryInfo(args[1]);
        for (DirectoryInfo? d = root; d != null; d = d.Parent)
            Require(d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint), "Redirected fixture");
        Require(root.Name == "game" && File.ReadAllText(Path.Combine(root.FullName, "rate-fixture.txt")) ==
            "isolated-debug-acceleration-v1", "Not a prepared acceleration fixture");
        using var once = File.Open(Path.Combine(root.FullName, "rate-check.lock"), FileMode.CreateNew);
        Exercise(host, plan, devices, session, firstBattle);
        GD.Print("PASS debug acceleration");
    }

    private static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException(label);
    }

    private static T Read<T>(VersusBattle battle, string field) =>
        (T)typeof(VersusBattle).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;

    private static bool Press(VersusBattle battle, Key key, bool ctrl = true, bool shift = false, bool echo = false,
        bool pressed = true, bool alt = false)
    {
        using var input = new InputEventKey
        {
            Keycode = key, PhysicalKeycode = key, Pressed = pressed, CtrlPressed = ctrl,
            ShiftPressed = shift, Echo = echo, AltPressed = alt
        };
        return battle.HandleDebugInput(input);
    }

    private static void CheckSwitches(VersusBattle battle, bool keys, bool allow)
    {
        // A new line from this exact script tick is required, including negative controls.
        var match = Read<FightingMatch>(battle, "match");
        void Sample(string label, int mask)
        {
            for (int i = 0; i < 12; i++)
            {
                int previous = battle.GameTime;
                Require(!battle.Advance(60, out int shown) && shown == 1, "Switch scene ended");
                if (battle.GameTime == previous) continue;
                string? row = match.ConsoleHistory.LastOrDefault(x => x.StartsWith("[switch] ", StringComparison.Ordinal));
                if (row is null && label == "startup") continue;
                GD.Print("[host-switch] " + JsonSerializer.Serialize(new { label, previous, now = battle.GameTime, row }));
                Require(row == $"[switch] {previous} {mask} {mask}", $"{label} at {previous}, expected {mask}, got {row}");
                return;
            }
            throw new InvalidDataException("No script tick for " + label);
        }
        Sample("startup", 0);
        Require(!Press(battle, Key.C, shift:true) && !Press(battle, Key.W, echo:true) &&
            !Press(battle, Key.D, ctrl:false) && !Press(battle, Key.L, ctrl:false), "Wrong modifier accepted");
        Sample("wrong-modifier", 0);
        int current = 0;
        void Toggle(Key key, int bit, bool permitted, string label)
        {
            bool pressed = key == Key.D ? Press(battle, key, ctrl:false, shift:true) : Press(battle, key);
            Require(pressed == permitted, label + " shortcut gate");
            if (permitted) current ^= bit;
            Sample(label, current);
        }
        Toggle(Key.C, 1, allow, "collision");
        Toggle(Key.W, 2, allow, "wireframe");
        Toggle(Key.D, 4, allow, "debug-display");
        Toggle(Key.L, 8, keys, "lifebar");
        Toggle(Key.W, 2, allow, "wireframe-clear");
        Toggle(Key.C, 1, allow, "collision-clear");
        Toggle(Key.L, 8, keys, "lifebar-clear");
        Toggle(Key.D, 4, allow, "debug-display-clear");
        Require(!Press(battle, Key.F4, ctrl:true) && !Press(battle, Key.F4, ctrl:false, echo:true) &&
            !Press(battle, Key.F4, ctrl:false, pressed:false), "Modified, repeated or released F4 queued a reset");
        Sample("reset-control", 0);
        Require(Press(battle, Key.F4, ctrl:false) == keys, "F4 gate");
        Sample("reset", keys ? 16 : 0);
        Sample("consumed", 0);
    }

    // Same order as debug_playback.go.in. Count host passes separately from
    // script time, since several passes can visit the same saved game time.
    private static void CheckPlayback(VersusBattle battle)
    {
        var match = Read<FightingMatch>(battle, "match");
        var clock = Read<DesktopMatchClock>(battle, "clock");
        (string Label, Key Key)[] events =
        [
            ("start", Key.None), ("wrong-modifier", Key.F10), ("empty", Key.F9),
            ("step-running", Key.Scrolllock), ("pause", Key.Pause), ("held", Key.None),
            ("one", Key.Scrolllock), ("still", Key.None), ("save-paused", Key.F10),
            ("two", Key.Scrolllock), ("three", Key.Scrolllock), ("resume", Key.Pause),
            ("running", Key.None), ("restore-paused", Key.F9), ("restored", Key.None),
            ("repeat-step", Key.Scrolllock), ("resume-again", Key.Pause), ("save-live", Key.F10),
            ("more", Key.None), ("pause-again", Key.Pause), ("restore-live", Key.F9),
            ("after", Key.None)
        ];
        for (int pass = 0; battle.GameTime < 5 && pass < 8; pass++)
            Require(!battle.Advance(60, out int shown) && shown == 1, "Opening interrupted");
        Require(battle.GameTime == 5, "Missing first shortcut boundary");
        Require(!Press(battle, Key.Scrolllock, ctrl:false, echo:true) &&
            !Press(battle, Key.F10, ctrl:false, pressed:false) &&
            !Press(battle, Key.Pause, ctrl:false, shift:true), "Playback consumed a modified key");
        var counters = new CombatConsumption();
        match.ObserveConsumption(counters);
        int session = 5;
        foreach (var (label, key) in events)
        {
            var old = clock.ReadTiming();
            int before = battle.GameTime;
            long one = counters.Player1.CommandSamples, two = counters.Player2.CommandSamples;
            long draws = counters.RandomDraws, cursor = match.NextFrame;
            int prints = match.ConsoleHistory.Count;
            var accepted = key != Key.None && Press(battle, key, ctrl: label == "wrong-modifier");
            Require(!battle.Advance(60, out int shown, sessionClock: session) && shown == 1,
                "Playback unexpectedly ended");
            var now = clock.ReadTiming();
            string? row = match.ConsoleHistory.LastOrDefault(x => x.StartsWith("[r26play] ", StringComparison.Ordinal));
            GD.Print("[playback-check] " + JsonSerializer.Serialize(new
            {
                label, accepted, before, tickBefore = old.Tick, after = battle.GameTime, now.Tick,
                now.AccumulatedTicks, now.NextStep, match.NextFrame, match.RngState, row,
                p1 = counters.Player1.CommandSamples - one, p2 = counters.Player2.CommandSamples - two,
                writes = match.ConsoleHistory.Count - prints, randomDraws = counters.RandomDraws - draws,
                inputs = match.NextFrame - cursor,
                sessionBefore = session, sessionAfter = session + shown + battle.SessionClockAdjustment,
                matchTime = match.ReadMatchTime(collisionTickPending: false)
            }));
            session += shown + battle.SessionClockAdjustment;
        }
        match.ObserveConsumption(null);
    }

    private static void CheckPlayerSwitches(VersusBattle battle)
    {
        var match = Read<FightingMatch>(battle, "match");
        var clock = Read<DesktopMatchClock>(battle, "clock");
        (string Label, Key Key, bool Ctrl, bool Alt, bool Shift)[] events =
        [
            ("start", Key.None, false, false, false),
            ("wrong", Key.Key1, true, false, true),
            ("off1", Key.Key1, true, true, false),
            ("held1", Key.None, false, false, false),
            ("off2", Key.Key2, true, true, false),
            ("both", Key.None, false, false, false),
            ("on1", Key.Key1, true, true, false),
            ("only1", Key.None, false, false, false),
            ("on2", Key.Key2, true, true, false),
            ("both-live", Key.None, false, false, false),
            ("absent3", Key.Key3, true, true, false),
            ("absent4", Key.Key4, true, true, false),
            ("absent5", Key.Key5, true, true, false),
            ("absent6", Key.Key6, true, true, false),
            ("absent7", Key.Key7, true, true, false),
            ("absent8", Key.Key8, true, true, false),
            ("absent9", Key.Key9, true, true, false),
            ("pause", Key.Pause, false, false, false),
            ("paused-off2", Key.Key2, true, true, false),
            ("one", Key.Scrolllock, false, false, false),
            ("paused-on2", Key.Key2, true, true, false),
            ("resume", Key.Pause, false, false, false),
            ("finish", Key.None, false, false, false)
        ];
        for (int pass = 0; battle.GameTime < 5 && pass < 8; pass++)
            Require(!battle.Advance(60, out int shown) && shown == 1, "Slot opening interrupted");
        Require(battle.GameTime == 5, "Missing slot dispatch boundary");
        var counters = new CombatConsumption();
        match.ObserveConsumption(counters);
        int session = 5;
        foreach (var (label, key, ctrl, alt, shift) in events)
        {
            var timing = clock.ReadTiming();
            int before = battle.GameTime, writes = match.ConsoleHistory.Count;
            int seed = match.RngState;
            long first = counters.Player1.CommandSamples, second = counters.Player2.CommandSamples;
            var actors = match.ReadDebugPlayers();
            bool accepted = key != Key.None && Press(battle, key, ctrl:ctrl, shift:shift, alt:alt);
            Require(!battle.Advance(60, out int shown, sessionClock:session) && shown == 1, "Slot dispatch interrupted");
            GD.Print("[slot-check] " + JsonSerializer.Serialize(new
            {
                label, accepted, before, session, tick = timing.Tick, seed, actors, after = battle.GameTime,
                p1 = counters.Player1.CommandSamples - first, p2 = counters.Player2.CommandSamples - second,
                prints = match.ConsoleHistory.Skip(writes).Where(x => x.StartsWith("[r26slot] ", StringComparison.Ordinal)).ToArray()
            }));
            session += shown + battle.SessionClockAdjustment;
        }
        match.ObserveConsumption(null);
    }

    private static void Exercise(Node host, DesktopStartupPlan plan, GodotInputSource devices,
        DesktopFightDebugState session, VersusBattle firstBattle)
    {
        Require(!plan.JoystickEnabled && !plan.Configuration.IsKeyboardInputEnabled(1) &&
            !plan.Configuration.IsKeyboardInputEnabled(2), "The test requires neutral input profiles");
        var options = new DesktopGameplayOptions(plan);
        bool keys = options.Get(DesktopGameplayOption.DebugKeys) != 0;
        bool allow = options.Get(DesktopGameplayOption.DebugMode) != 0;
        VersusBattle New(bool replay = false, bool synchronized = false)
        {
            var selection = QuickVersusMatch.Load(plan, plan.CommandLine);
            return new(host, plan, selection, devices, displayHud: false, battleSeed: 783,
                replayInput: replay ? _ => null : null, synchronizedInput: synchronized ? _ => null : null,
                debugState: session);
        }
        void Observe(VersusBattle battle, string label, float expected)
        {
            var clock = Read<DesktopMatchClock>(battle, "clock");
            var match = Read<FightingMatch>(battle, "match");
            int rate = Math.Max(1, (int)(options.BaseMatchTicksPerSecond * expected));
            string expectedText = FormattableString.Invariant($"[rate] {expected:F5} {rate} {expected:F5} {rate}");
            var start = clock.ReadTiming();
            int first = battle.GameTime;
            // The previous speed can still own a pending interval. Bound the probe by
            // actual logic progress, not a fixed number of presentation callbacks.
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int step = 0; battle.GameTime - first < 12 && timer.Elapsed < TimeSpan.FromSeconds(12); step++)
            {
                Require(!battle.Advance(60, out int shown) && shown == 1, "Unexpected battle exit or missing presentation");
                var at = clock.ReadTiming();
                string? line = match.ConsoleHistory.LastOrDefault(x => x.StartsWith("[rate] ", StringComparison.Ordinal));
                GD.Print("[clock] " + JsonSerializer.Serialize(new { label, step, first, now = battle.GameTime,
                    start = start.NextStep, at.Tick, at.AccumulatedTicks, at.NextStep, line }));
                if (battle.GameTime > first && line == $"{expectedText} {battle.GameTime - 1}" &&
                    at.NextStep == rate / 60f) return;
            }
            throw new InvalidDataException(label + " missing script and clock agreement: " + expectedText);
        }

        {
            var battle = firstBattle;
            if (File.Exists(Path.Combine(plan.ContentRoot, "slot-fixture.txt")))
            {
                Require(!battle.UsesOfflineRollbackAudit, "Local slot switches only");
                using var slotBattle = New();
                CheckPlayerSwitches(slotBattle);
                return;
            }
            if (File.Exists(Path.Combine(plan.ContentRoot, "playback-fixture.txt")))
            {
                Require(!battle.UsesOfflineRollbackAudit, "Local playback only");
                using var playback = New();
                CheckPlayback(playback);
                return;
            }
            if (battle.UsesOfflineRollbackAudit)
            {
                Require(!Press(battle, Key.S) && !Press(battle, Key.KpAdd) &&
                    !Press(battle, Key.Pause, ctrl:false), "Offline rollback accepted a local shortcut");
                GD.Print("[rate-control] offline rollback");
                return;
            }
            if (File.Exists(Path.Combine(plan.ContentRoot, "switch-fixture.txt")))
            {
                CheckSwitches(battle, keys, allow);
                return;
            }
            Observe(battle, "default", 1);
            Require(!Press(battle, Key.S, ctrl:false) && !Press(battle, Key.S, shift:true) &&
                !Press(battle, Key.S, echo:true) && !Press(battle, Key.S, pressed:false) &&
                !Press(battle, Key.KpAdd, echo:true) && !Press(battle, Key.KpSubtract, pressed:false),
                "Modifier, repeat or release leaked");
            Observe(battle, "ignored", 1);
            if (!keys)
            {
                Require(!Press(battle, Key.S) && !Press(battle, Key.KpAdd), "Disabled debug keys changed speed");
                Observe(battle, "keys-off", 1);
                return;
            }
            void Change(Key key, string label, float expected)
            {
                var clock = Read<DesktopMatchClock>(battle, "clock");
                var before = clock.ReadTiming();
                Require(Press(battle, key), label + " ignored");
                Require(clock.ReadTiming() == before, label + " replaced a scheduled step");
                Observe(battle, label, expected);
            }
            Change(Key.S, "double", 2);
            Change(Key.S, "quadruple", 4);
            Change(Key.S, "wrap", .25f);
            Change(Key.S, "half", .5f);
            Change(Key.S, "normal", 1);
            Change(Key.KpAdd, "increment", 1.01f);
            Change(Key.KpSubtract, "decrement", 1);
            Change(Key.S, "carry", 2);
            Require(Press(battle, Key.F4, ctrl:false), "Round reset was not accepted");
            Observe(battle, "same-match-reset", 2);
        }
        using (var next = New())
        {
            Observe(next, "next-match", allow ? 2 : 1);
            if (allow)
            {
                Require(Press(next, Key.S), "Missing inherited acceleration");
                Observe(next, "inherited-double", 4);
                Require(Press(next, Key.S), "Missing second cycle");
                Observe(next, "inherited-wrap", .25f);
                float speed = .25f;
                for (int i = 0; i < 26; i++)
                {
                    Require(Press(next, Key.KpSubtract), "Missing keypad decrement");
                    speed = (float)Math.Max(.01, speed - .01);
                    Observe(next, $"floor-{i}", speed);
                }
                Require(speed == .01f, "Incorrect lower bound");
            }
        }
        using (var replay = New(replay:true))
            Require(!Press(replay, Key.S) && !Press(replay, Key.F10, ctrl:false), "Replay accepted a local shortcut");
        using (var synchronized = New(synchronized:true))
            Require(!Press(synchronized, Key.KpSubtract) && !Press(synchronized, Key.F9, ctrl:false),
                "Synchronized input accepted a local shortcut");
        GD.Print("[rate-control] replay and synchronized callbacks rejected");
    }
}
