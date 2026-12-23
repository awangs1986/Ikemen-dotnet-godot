"""Exercise ZSS through the normal importer and the two-player match entry point."""

import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import wave


ROOT = Path(__file__).resolve().parents[3]
REFERENCE = ROOT / "tools/ikemen-reference"
FIGHTER = "chars/reference-walker/reference-walker.def"
NAMED_OPPONENT = "chars/reference-walker/named-opponent.def"
BUTTON = """
[Command]
name = "pulse"
command = a
time = 1
buffer.time = 1
"""
ENTER = """
[State -1, enter]
type = ChangeState
trigger1 = RoundState = 2 && StateNo = 0 && command = "pulse"
value = 210
"""

ZSS = """# UTF-8 test state
[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0; anim: 20;]
if time = 0 {
    let amount = 1.25; # Only assigned on the first tick
    let soundgroup = 0;
    PlaySnd{value: S$soundgroup, 0}
    VelSet{x: 2}
    if vel x = 2 {
        VelSet{x: 4}
        VelAdd{x: $amount}
        ChangeAnim{value: 0}
    } else {
        VelSet{x: 99}
    }
} else if time = 1 {
    VelSet{x: $amount}
} else {
    ChangeState{value: 0}
    VelSet{x: 99}
}
"""

CNS = """[StateDef 210]
type = S
movetype = I
physics = N
ctrl = 0
anim = 20

[State 210, enter]
type = VelSet
trigger1 = Time = 0
x = 4
[State 210, add]
type = VelAdd
trigger1 = Time = 0
x = 1.25
[State 210, animate]
type = ChangeAnim
trigger1 = Time = 0
value = 0
[State 210, local expires]
type = VelSet
trigger1 = Time = 1
x = 0
[State 210, leave]
type = ChangeState
trigger1 = Time >= 2
value = 0
"""


VELOCITY_MULTIPLIER = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    VelSet{x: 8; y: 0.5; z: 4}
    VelMul{y: vel x; x: -0.5}
    VelMul{z: -0.5}
    if vel x != -4 || vel y != -2 || vel z != -2 {
        VelSet{x: 99}
    }
} else if time = 1 {
    VelMul{x: 0}
}
"""


PERSISTENCE = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
persistent(0) if time = 2 {
    map(hits) := map(hits) + 1;
} else {
    map(retries) := map(retries) + 1;
}
persistent(3) if time != 3 {
    map(beats) := map(beats) + 1;
}
persistent(0) {
    map(entries) := map(entries) + 1;
}
VelSet{x: map(hits) + map(retries) * .125 + map(entries) * .25 + map(beats) * .5}
if time >= 7 {
    ChangeState{value: 0}
}
"""

FORCE_FEEDBACK = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if TeamSide = 1 {
    if Time = 0 {
        ForceFeedback {waveform: square; time: 3; freq: map(test) := 1000; ampl: 64, 1, 1, map(extra) := 2000}
        ForceFeedback {time: 6; lo: map(test); hi: map(extra); self: 0}
    } else if Time = 1 {
        ForceFeedback {waveform: "off"; time: 2; ampl: 32; self: 0}
    } else if Time = 2 {
        ForceFeedback {time: 0; lo: 0; hi: 0}
    }
}
"""


class ZssTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dotnet = os.environ.get("DOTNET", "dotnet")
        tool = ROOT / "tools/MatchTrace"
        cls.match_trace = tool / "bin/Debug/net8.0/MatchTrace.dll"
        subprocess.run([cls.dotnet, "build", str(tool)], check=True, capture_output=True, text=True)

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)
        self.inputs = self.directory / "input.json"
        self.inputs.write_text(json.dumps({"schema": 1, "seed": 1729,
            "inputs": [[0, 0], [16, 0], [0, 16], [0, 0], [0, 0], [16, 0], [0, 0], [0, 0], [0, 0]]}))

    def prepare(self, name, extension, script, implicit_extension=False):
        game = self.directory / name
        shutil.copytree(REFERENCE / "fixture", game)
        definition = game / FIGHTER
        file_name = "pulse." + extension
        reference = "pulse" if implicit_extension else file_name
        definition.write_text(definition.read_text().replace("st = walker.cns", f"st = walker.cns\nst1 = {reference}"))
        command = definition.with_name("walker.cmd")
        command.write_text(BUTTON + command.read_text() + ENTER)
        definition.with_name(file_name).write_text(script)
        return game

    def match(self, game, output, extra=(), opponent=FIGHTER):
        return subprocess.run([self.dotnet, str(self.match_trace), "--root", str(game),
            "--p1", FIGHTER, "--p2", opponent, "--stage", "stages/reference-flat.def",
            "--fight", "reference/fight.def", "--config", "reference/config.ini",
            "--input", str(self.inputs), "--output", str(output), *extra], capture_output=True, text=True, timeout=30)

    def test_matches_cns_each_tick_with_independent_local_state(self):
        outputs = {}
        candidates = [("zss", ZSS, True), ("cns", CNS, False)]
        for ext, script, implicit_extension in candidates:
            game = self.prepare(ext, ext, script, implicit_extension)
            output = self.directory / f"{ext}.json"
            result = self.match(game, output)
            self.assertEqual(result.returncode, 0, result.stderr)
            outputs[ext] = output
        self.assertEqual(outputs["zss"].read_bytes(), outputs["cns"].read_bytes())
        frames = json.loads(outputs["zss"].read_text())["frames"]
        self.assertEqual([frame["players"][0]["state"] for frame in frames], [0, 210, 210, 0, 0, 210, 210, 0, 0])
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 5.25)
        self.assertEqual(frames[1]["players"][0]["position"][0], frames[2]["players"][0]["position"][0])
        self.assertEqual(frames[2]["players"][1]["state"], 210)

    def test_state_number_accepts_spaced_plus_without_allowing_trailing_text(self):
        for suffix, accepted in (("+ 210", True), ("+ 210 label", False)):
            with self.subTest(suffix=suffix):
                script = ZSS.replace("[StateDef 210;", f"[StateDef {suffix};", 1)
                name = "spaced-plus" if accepted else "spaced-plus-invalid"
                output = self.directory / (name + ".json")
                result = self.match(self.prepare(name, "zss", script), output)
                self.assertEqual(result.returncode, 0 if accepted else 1, result.stderr)
                if accepted:
                    frames = json.loads(output.read_text())["frames"]
                    self.assertEqual(frames[1]["players"][0]["state"], 210)
                else:
                    self.assertIn("pulse.zss:", result.stderr)
                    self.assertFalse(output.exists())

    def test_root_else_after_comment_keeps_the_following_statement_boundary(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 { VelSet {x: 11;} }
# The branch may continue on its own line.
else { VelSet {x: 22;} }
if Time = 0 { Var(50) := 3; }
VelAdd {x: Var(50);}
"""
        output = self.directory / "else-layout.json"
        result = self.match(self.prepare("else-layout", "zss", script), output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        positions = [frames[i]["players"][0]["position"][0] for i in (0, 1, 2)]
        self.assertEqual([positions[1] - positions[0], positions[2] - positions[1]], [14, 25])

    def test_blank_cns_velocity_axis_is_omitted_without_zeroing_it(self):
        script = """[StateDef 210]
type = S
movetype = I
physics = N
ctrl = 0
velset = 5, 0

[State 210, optional axes]
type = VelSet
trigger1 = Time = 0
{x}y = -2
"""
        positions = {}
        for label, x in (("blank", "x =   \n"), ("omitted", ""), ("zero", "x = 0\n")):
            with self.subTest(label=label):
                output = self.directory / f"{label}.json"
                game = self.prepare(label, "cns", script.format(x=x))
                result = self.match(game, output)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(output.read_text())["frames"]
                self.assertEqual(frames[1]["players"][0]["state"], 210)
                before, after = [frames[i]["players"][0]["position"] for i in (0, 1)]
                positions[label] = [after[0] - before[0], after[1] - before[1]]
        self.assertEqual(positions, {"blank": [5, -2], "omitted": [5, -2], "zero": [0, -2]})

    def test_reports_exact_source_line_for_zss_compile_errors(self):
        cases = [
            (ZSS.replace("$amount", "$missing", 1), "veladd", "x", "Undeclared ZSS local 'missing'"),
            (ZSS + "\n[StateDef 210]\n", "zss", "number", "Duplicate ZSS StateDef"),
            (ZSS.replace("VelSet{x: 2}", "VelSet{x: 2; x: 3}"), "zss", "x", "Duplicate or reserved ZSS field"),
            (ZSS.replace("VelSet{x: 2}", "SomeUnported{x: 2}"), "someunported", "type", "Unsupported state controller"),
            (ZSS.replace("VelSet{x: 2}", "HitBy{value: S, NA; value2: C, SA; time: 1}"),
             "hitby", "value2", "Unused ZSS hit filter field"),
        ]
        for index, (script, controller, field, message) in enumerate(cases):
            with self.subTest(controller=controller, field=field):
                game = self.prepare(f"bad-{index}", "zss", script)
                result = self.match(game, self.directory / "unexpected.json")
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                original_lines = ZSS.splitlines()
                changed = next((i for i, (a, b) in enumerate(zip(original_lines, script.splitlines()), 1) if a != b),
                               len(original_lines) + 2)
                self.assertIn(f"chars/reference-walker/pulse.zss:{changed}: {controller} {field}:", result.stderr)
                self.assertIn(message, result.stderr)

    def test_calls_forward_function_and_uses_multiple_returns(self):
        script = """[Function impulse(base)]
let left, right = call split($base);
VelSet{x: $left + $right}

[Function split(base) twice, increment]
let twice, increment = $base * 2, $base + 1;

[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0; anim: 20;]
if time = 0 {
    call impulse(1 + 2);
}
"""
        game = self.prepare("functions", "zss", script)
        output = self.directory / "function-trace.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 10)
        self.assertEqual(frames[2]["players"][1]["position"][0] - frames[1]["players"][1]["position"][0], -10)

    def test_map_assignment_mutates_only_the_selected_fighter_and_returns_the_value(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    map(CHarge) := map(charge) + 1.25;
    let value = map(left) := map(right) := map(charge) + 0.5;
    MapAdd{map: "LEFT"; value: $value}
    VelSet{x: map(left) + map(right)}
    map(CHarge) := map(left);
}
"""
        game = self.prepare("map-assignment", "zss", script)
        output = self.directory / "map-trace.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 5.25)
        self.assertEqual(frames[2]["players"][1]["position"][0] - frames[1]["players"][1]["position"][0], -5.25)

    def prepare_persistence(self):
        inputs = [[0, 0] for _ in range(19)]
        inputs[1][0] = inputs[11][0] = inputs[2][1] = 16
        self.inputs.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}))
        return self.prepare("block-persistence", "zss", PERSISTENCE)

    def test_persistent_blocks_wait_for_a_true_guard_and_reset_on_state_reentry(self):
        game = self.prepare_persistence()
        output, details = self.directory / "persistent.json", self.directory / "persistent-details.json"
        result = self.match(game, output, ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(details.read_text())
        first_entry = [.875, 1, 2, 2, 2.5, 2.5, 2.5, 0]
        second_entry = [3.875, 4, 5, 5, 5.5, 5.5, 5.5, 0]
        self.assertEqual([frame["player1"]["velocity"]["x"] for frame in frames[1:9]], first_entry)
        self.assertEqual([frame["player2"]["velocity"]["x"] for frame in frames[2:10]], first_entry)
        self.assertEqual([frame["player1"]["velocity"]["x"] for frame in frames[11:19]], second_entry)

    def prepare_enemy_name(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if enemy(1), name != "" || enemy(-1), name = "" {
    VelSet{x: 99}
} else if enemy, NAME = "RÓCK wReN" && enemy(0), name != "Wren on the roster" && enemy, name != "róck wren " {
    VelSet{x: .75}
} else if enemy, name = "garden FOX" {
    VelSet{x: 1.25}
}
"""
        game = self.prepare("enemy-name", "zss", script)
        original = game / FIGHTER
        first = original.read_text().replace('name = "Reference Walker"', 'name = "Garden Fox"', 1)
        original.write_text(first)
        (game / NAMED_OPPONENT).write_text(first + '\n[en.Info]\nname = "róck Wren"\ndisplayname = "Wren on the roster"\n')
        lua = game / "reference/match.lua"
        script = lua.read_text().replace('assert(addStage(', 'assert(addChar("reference-walker/named-opponent.def"))\nassert(addStage(')
        lua.write_text(script.replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
        return game

    def test_enemy_name_uses_the_other_slots_localized_def_name(self):
        game = self.prepare_enemy_name()
        output = self.directory / "enemy-name.json"
        result = self.match(game, output, opponent=NAMED_OPPONENT)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], .75)
        self.assertEqual(frames[2]["players"][1]["position"][0] - frames[1]["players"][1]["position"][0], -1.25)

    def prepare_team_side(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 && TeamSide = 1 {
    Turn{}
}
VelSet{x: TeamSide * 1.25}
"""
        return self.prepare("team-side", "zss", script)

    def test_team_side_follows_root_ownership_even_when_both_face_left(self):
        game = self.prepare_team_side()
        output = self.directory / "team-side.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual([player["facing"] for player in frames[2]["players"]], [-1, -1])
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], -1.25)
        self.assertEqual(frames[2]["players"][1]["position"][0] - frames[1]["players"][1]["position"][0], -2.5)

    def test_statedef_facep2_turns_directly_and_respects_facing_assertions(self):
        for name, enabled, self_flag, protected, direction in (
            ("explicit", 1, "", 0, -1), ("false", 0, "", 0, 1),
            ("no-self-facing", 1, "AssertSpecial {flag: nofacep2}", 0, 1),
            ("no-target-facing", 1, "", 1, 1),
        ):
            with self.subTest(case=name):
                script = f"""[StateDef -2]
if TeamSide = 1 && {protected} {{
    AssertSpecial {{flag: noturntarget}}
}}

[StateDef 210; type: S; movetype: A; physics: N; ctrl: 0;]
if Time = 0 {{
    AssertSpecial {{flag: noautoturn}}
    {self_flag}
    VelSet {{x: 1.5}}
    ChangeState {{value: 211}}
}}

[StateDef 211; type: S; movetype: A; physics: N; ctrl: 0; facep2: {enabled};]
"""
                game = self.prepare("face-" + name, "zss", script)
                stage = game / "stages/reference-flat.def"
                stage.write_text(stage.read_text().replace("autoturn = 1", "autoturn = 0").replace("p2facing = -1", "p2facing = 1"))
                air = (game / FIGHTER).with_name("walker.air")
                air.write_text(air.read_text() + "\n[Begin Action 5]\n0,0,0,0,-1\n")
                output = self.directory / ("face-" + name + ".json")
                details = output.with_name(output.stem + "-details.json")
                result = self.match(game, output, ("--details", str(details)))
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(output.read_text())["frames"]
                target = frames[2]["players"][1]
                self.assertEqual((target["state"], target["facing"], target["action"]), (211, direction, 0))
                self.assertEqual(target["position"][0] - frames[1]["players"][1]["position"][0], 1.5)
                self.assertEqual(json.loads(details.read_text())[2]["player2"]["velocity"]["x"], 1.5 * direction)
                if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    self.compare_with_go(game, output)

    def test_statedef_facep2_uses_depth_only_to_break_a_horizontal_tie(self):
        for name, depth_rules, player_depth, direction in (
            ("front", True, -6, 1), ("back", True, 10, -1), ("flat", False, 0, -1),
        ):
            with self.subTest(case=name):
                script = f"""[StateDef -2]
if TeamSide = 1 && RoundState = 2 {{
    PosSet {{x: 18; y: -100; z: 6}}
}}

[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 && TeamSide = 2 {{
    PosSet {{x: 18; z: {player_depth}}}
    ChangeState {{value: 211}}
}}

[StateDef 211; type: S; movetype: I; physics: N; ctrl: 0; facep2: 1;]
"""
                game = self.prepare("face-depth-" + name, "zss", script)
                stage = game / "stages/reference-flat.def"
                settings = stage.read_text().replace("autoturn = 1", "autoturn = 0")
                if depth_rules:
                    settings = settings.replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -16\nbotbound = 16")
                stage.write_text(settings)
                output = self.directory / ("face-depth-" + name + ".json")
                result = self.match(game, output)
                self.assertEqual(result.returncode, 0, result.stderr)
                frame = json.loads(output.read_text())["frames"][2]
                self.assertEqual(frame["players"][0]["position"][0], frame["players"][1]["position"][0])
                self.assertEqual((frame["players"][1]["state"], frame["players"][1]["facing"]), (211, direction))
                if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    self.compare_with_go(game, output)

    def test_self_anim_exist_uses_the_current_fighters_own_action_table(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {
    let action = 44.75;
    ChangeAnim {value: ifElse(SelfAnimExist($action), 44, 20)}
    if SelfAnimExist(1 / Time) || SelfAnimExist(1 / Time) = [0, 0] || !SelfAnimExist(6000) {
        ChangeAnim {value: 0}
    }
}
"""
        game = self.prepare("self-animation", "zss", script)
        player = game / FIGHTER
        air = player.with_name("walker.air")
        source = air.read_text()
        air.write_text(source + "\n[Begin Action 44]\n0,0,0,0,-1\n\n[Begin Action 6000]\n")
        player.with_name("other.air").write_text(source + "\n[Begin Action 6000]\n")
        player.with_name("named-opponent.def").write_text(player.read_text().replace("anim = walker.air", "anim = other.air"))
        lua = game / "reference/match.lua"
        lua.write_text(lua.read_text().replace('assert(addStage(',
            'assert(addChar("reference-walker/named-opponent.def"))\nassert(addStage(')
            .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
        output = self.directory / "self-animation.json"
        result = self.match(game, output, opponent=NAMED_OPPONENT)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual((frames[1]["players"][0]["action"], frames[2]["players"][1]["action"]), (44, 20))
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_state_type_set_updates_live_types_without_changing_state_or_animation(self):
        zss = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 && StateType = Standing && MoveType != A && Physics = N {
    StateTypeSet {statetype: C; movetype: A; physics: C}
}
if StateType = C && MoveType = A && Physics = C {
    VelSet {x: 4}
    if Time = 1 {
        StateTypeSet {value: A; physics: N}
    }
}
if StateType = A && MoveType = A && Physics != C {
    ChangeAnim {value: 20}
}
"""
        cns = """[StateDef 210]
type = S
movetype = I
physics = N
ctrl = 0
[State 210, change posture]
type = StateTypeSet
trigger1 = Time = 0 && StateType = S && MoveType != A && Physics = N
statetype = C
movetype = A
physics = C
[State 210, move only in the new posture]
type = VelSet
trigger1 = StateType = C && MoveType = A && Physics = C
x = 4
[State 210, switch only posture and physics]
type = StateTypeSet
trigger1 = Time = 1 && StateType = C && MoveType = A && Physics = C
value = A
physics = N
[State 210, expose the observed types]
type = ChangeAnim
trigger1 = StateType = A && MoveType = A && Physics != C
value = 20
"""
        traces = []
        for extension, script in (("zss", zss), ("cns", cns)):
            game = self.prepare("type-change-" + extension, extension, script)
            output = self.directory / ("type-change-" + extension + ".json")
            result = self.match(game, output)
            self.assertEqual(result.returncode, 0, result.stderr)
            frames = json.loads(output.read_text())["frames"]
            first = [frame["players"][0] for frame in frames]
            self.assertEqual([(p["state"], p["state_time"], p["action"]) for p in first[1:3]],
                             [(210, 1, 0), (210, 2, 20)])
            self.assertEqual(first[1]["position"][0] - first[0]["position"][0], 4)
            if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                self.compare_with_go(game, output)
            traces.append(frames)
        self.assertEqual(*traces)

    def test_state_type_set_redirects_the_supplied_fields_only(self):
        script = """[StateDef -2]
if TeamSide = 2 && StateNo = 0 && StateType = C && MoveType = I && Physics = N {
    ChangeAnim {value: 20}
}

[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 && TeamSide = 1 {
    StateTypeSet {redirectid: 57; statetype: C}
    StateTypeSet {redirectid: 999; statetype: L; movetype: H}
}
"""
        game = self.prepare("type-change-redirect", "zss", script)
        output = self.directory / "type-change-redirect.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual((frames[1]["players"][0]["action"], frames[1]["players"][1]["action"]), (0, 20))
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_gravity_constant_and_air_physics_share_the_character_acceleration(self):
        script = """[StateDef 210; type: A; movetype: I; physics: A; ctrl: 0;]
if Time = 0 {
    PosSet {y: -50}
    VelSet {y: -3}
}
VelAdd {y: const(movement.yAccel)}
"""
        for name, width, movement, gravity in (
            ("scaled-default", 640, "[Movement]\n", .88),
            ("authored", 320, "[Movement]\nyaccel = .625\n", .625),
            ("localized", 320, "[en.Movement]\nyaccel = .75\n\n[Movement]\nyaccel = .5\n", .75),
        ):
            with self.subTest(case=name):
                game = self.prepare("gravity-" + name, "zss", script)
                definition = game / FIGHTER
                definition.write_text(definition.read_text().replace("localcoord = 320,240", f"localcoord = {width},{width * 3 // 4}"))
                constants = definition.with_name("walker.cns")
                constants.write_text(constants.read_text().replace("[Movement]\nyaccel = 0.44\n", movement))
                output = self.directory / ("gravity-" + name + ".json")
                details = output.with_name(output.stem + "-details.json")
                result = self.match(game, output, ("--details", str(details)))
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(output.read_text())["frames"]
                self.assertAlmostEqual(frames[1]["players"][0]["position"][1], -53 + gravity, places=5)
                self.assertAlmostEqual(json.loads(details.read_text())[1]["player1"]["velocity"]["y"], -3 + 2 * gravity, places=6)
                if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    self.compare_with_go(game, output)

    def test_force_feedback_preserves_output_order_recipient_and_authoring_expressions(self):
        game = self.prepare("rumble-request", "zss", FORCE_FEEDBACK)
        output, details = self.directory / "rumble.json", self.directory / "rumble-details.json"
        result = self.match(game, output, ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(details.read_text())
        requests = [[(request["controller_slot"], request["recipient_slot"], request["ticks"], request["low"],
                      request["high"], request["legacy"]) for request in f.get("force_feedback", [])] for f in frames]
        self.assertEqual(requests[1], [(1, 1, 3, 0, 0, {"start": 64, "first": 1, "second": 1}),
                                      (1, 1, 6, 1000, 2000, None)])
        self.assertEqual(requests[2], [(1, 2, 2, 0, 0, {"start": 32, "first": 0, "second": 0})])
        self.assertEqual(requests[3], [(1, 1, 0, 0, 0, None)])
        self.assertTrue(all(not row for row in requests[4:]))
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_random_range_shares_the_match_rng_with_reversed_and_wide_bounds(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
let localrange = RandomRange(-3.9, -1.2);
let reversed = RandomRange(5, -5);
let equal = RandomRange(17, 17);
let wide = RandomRange(2147483647, -2147483647 - 1);
let boundary = RandomRange(0, 2147483647);
let discarded = RandomRange(1 / (Time - Time), map(second) := 2);
if $equal = 17 && map(second) = 2 {
    VelSet { x: $localrange / 16.0 + $reversed / 32.0 + ($wide % 7) / 64.0 + ($boundary % 11) / 128.0;
             y: $equal / 128.0 }
}
if $discarded = [0, 0] {
    VelSet {x: 99}
}
"""
        game = self.prepare("random-range", "zss", script)
        output = self.directory / "random-range.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][1], 17 / 128)
        expected_rng = frames[0]["rng_state"]
        for _ in range(5):
            expected_rng = expected_rng * 16807 % 2147483647
        self.assertEqual(frames[1]["rng_state"], expected_rng)
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_cond_is_lazy_and_ifelse_evaluates_both_branches_in_order(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    map(sequence) := 0;
    let lazy = CoNd(time = 0 && 2 + 3 * 4 = 14,
        (map(sequence) := 1) + 2, map(sequence) := 99);
    let eager = IFElse(map(sequence) := map(sequence) + 1,
        map(sequence) := map(sequence) * 10 + 2, map(sequence) := map(sequence) * 10 + 3);
    let literal = Cond(1 / 0, 4, 1000);
    let runtime = Cond(1 / time, 1000, 5);
    let typed = 7 / Cond(1, 2, 2.0) + IfElse(1 / 0, 1000, 4);
    PrintToConsole { text: "folded Cond: %d / %d"; params: $literal, !$literal; }
    if $lazy = 3 && $eager = 22 && map(sequence) = 223 && Cond($literal, 0, 1) && $runtime = 5 && $typed = 7 {
        VelSet{x: 5.25}
    }
}
"""
        game = self.prepare("conditional-expressions", "zss", script)
        output = self.directory / "conditional-trace.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        # Pinned Ikemen preserves undefined even through logical NOT. A runtime
        # Cond still selects its false branch when the condition is undefined.
        self.assertIn("folded Cond: (Undefined) / (Undefined)", result.stdout)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 5.25)
        self.assertEqual(frames[2]["players"][1]["position"][0] - frames[1]["players"][1]["position"][0], -5.25)

    def test_absolute_value_preserves_float_and_wrapping_integer_types(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0; anim: 20;]
if time = 0 {
    VelSet{x: -2.75}
    if abs(vel x) != 2.75 || abs(-5) / 2 != 2 || abs(-2147483647 - 1) >= 0 {
        VelSet{x: 80}
    } else {
        VelSet{x: abs(vel x)}
    }
}
"""
        game = self.prepare("absolute-value", "zss", script)
        output = self.directory / "absolute-value.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 2.75)

    def test_friction_thresholds_scale_defaults_and_use_authored_local_values(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    VelSet{x: const(movement.stand.friction.threshold) + const(movement.crouch.friction.threshold);
        y: const(movement.down.friction.threshold)}
}
"""
        cases = [
            ("default", "", (4, 0.1)),
            ("authored", "stand.friction.threshold = 1.125\ncrouch.friction.threshold = .375\n"
                         "down.friction.threshold = .625\n", (1.5, 0.625)),
        ]
        for name, movement, expected in cases:
            with self.subTest(name=name):
                game = self.prepare(f"friction-{name}", "zss", script)
                definition = game / FIGHTER
                definition.write_text(definition.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                constants = definition.with_name("walker.cns")
                constants.write_text(constants.read_text().replace("[Movement]\n", "[Movement]\n" + movement))
                details = self.directory / f"friction-{name}-details.json"
                result = self.match(game, self.directory / f"friction-{name}.json", ("--details", str(details)))
                self.assertEqual(result.returncode, 0, result.stderr)
                velocity = json.loads(details.read_text())[1]["player1"]["velocity"]
                self.assertEqual((velocity["x"], velocity["y"]), expected)

    def test_velocity_multiplier_evaluates_in_axis_order_and_skips_omitted_axes(self):
        game = self.prepare("multiply-velocity", "zss", VELOCITY_MULTIPLIER)
        output = self.directory / "multiply-velocity.json"
        details = self.directory / "multiply-velocity-details.json"
        result = self.match(game, output, ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(details.read_text())
        actual = [frame["player1"]["velocity"] for frame in frames[1:3]]
        expected = [(-4, -2, -2), (0, -2, -2)]
        self.assertEqual([(item["x"], item["y"], item["z"]) for item in actual], expected)
        battle = json.loads(output.read_text())["frames"]
        self.assertTrue(all(player["position"][2] == 0 for row in battle for player in row["players"]))
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_three_axis_locomotion_reads_authored_offsets_and_stops_at_stage_depth_bounds(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {
    VelSet{x: const(velocity.walk.up.x) + const(velocity.run.down.y);
        z: const(velocity.walk.up.z) + const(velocity.airjump.up.z)}
} else if Time = 1 {
    VelSet{x: 0; z: const(velocity.run.down.z)}
}
"""
        game = self.prepare("three-axis", "zss", script)
        constants = (game / FIGHTER).with_name("walker.cns")
        constants.write_text(constants.read_text().replace("[Velocity]\n", "[Velocity]\n"
                             "walk.up = 2.25, , -1.5\nrun.down = , -.5, 4\n", 1))
        stage = game / "stages/reference-flat.def"
        stage.write_text(stage.read_text().replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -4\nbotbound = 5", 1))
        output = self.directory / "three-axis.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        position = [row["players"][0]["position"] for row in frames]
        self.assertEqual(position[1][0] - position[0][0], 1.75)
        self.assertEqual([row[2] for row in position[1:4]], [-1.5, 2.5, 5])
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_locomotion_constants_use_authored_values_and_inherited_jump_axes(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    VelSet{x: const(velocity.run.fwd.x) + const(velocity.run.fwd.y) - const(velocity.run.back.x);
        y: const(velocity.run.back.y)}
} else if time = 1 {
    VelSet{x: const(velocity.runjump.fwd.x) + const(velocity.airjump.neu.x) + const(velocity.airjump.fwd.x);
        y: const(velocity.runjump.y) + const(velocity.runjump.back.y)}
} else {
    VelSet{x: const(velocity.runjump.back.x); y: const(velocity.airjump.y)}
}
"""
        authored = """run.fwd = 4.5, .25
run.back = -2.25, -1.75
jump.neu = .5, -3.25
jump.fwd = 2
jump.back = -1.5
runjump.fwd = 3.5,
runjump.back = , -4
airjump.neu = , -2.5
"""
        cases = [
            ("defaults", "[Velocity]\n", [(0, 0), (0, 0), (0, 0)]),
            ("authored", "[Velocity]\n" + authored, [(7, -1.75), (6, -7.25), (-1.5, -2.5)]),
            ("localized", "[en.Velocity]\nrun.fwd = 8\n[Velocity]\n" + authored, [(8, 0), (0, 0), (0, 0)]),
        ]
        for name, velocity, expected in cases:
            with self.subTest(name=name):
                game = self.prepare(name, "zss", script)
                constants = (game / FIGHTER).with_name("walker.cns")
                constants.write_text(constants.read_text().replace("[Velocity]\n", velocity))
                output = self.directory / f"{name}.json"
                details = self.directory / f"{name}-details.json"
                result = self.match(game, output, ("--details", str(details)))
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(details.read_text())
                values = [frame["player1"]["velocity"] for frame in frames[1:4]]
                self.assertEqual([(value["x"], value["y"]) for value in values], expected)

    def test_position_add_evaluates_axes_in_order_and_applies_destination_facing_and_scale(self):
        direct = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {
    PosAdd {z: 1.75; y: Pos X; x: 2.25}
}
"""
        redirected = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 && TeamSide = 1 {
    PosAdd {redirectid: 57; x: 3; y: -.75; z: 1}
    PosAdd {redirectid: 999; x: 100; y: 100}
}
"""
        for name, script in (("direct", direct), ("redirected", redirected)):
            with self.subTest(case=name):
                game = self.prepare("posadd-" + name, "zss", script)
                stage = game / "stages/reference-flat.def"
                stage.write_text(stage.read_text().replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -8\nbotbound = 8", 1))
                opponent = FIGHTER
                if name == "redirected":
                    defender = game / NAMED_OPPONENT
                    defender.write_text((game / FIGHTER).read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    lua = game / "reference/match.lua"
                    source = lua.read_text().replace('assert(addStage(',
                        'assert(addChar("reference-walker/named-opponent.def"))\nassert(addStage(')
                    lua.write_text(source.replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
                    opponent = NAMED_OPPONENT
                output = self.directory / ("position-" + name + ".json")
                result = self.match(game, output, opponent=opponent)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(output.read_text())["frames"]
                if name == "direct":
                    self.assertEqual(frames[1]["players"][0]["position"], [-57.75, -57.75, 1.75])
                    self.assertEqual(frames[2]["players"][1]["position"], [57.75, 57.75, 1.75])
                else:
                    before, after = [frame["players"][1]["position"] for frame in frames[:2]]
                    self.assertEqual([b - a for a, b in zip(before, after)], [-6, -1.5, 2])
                    self.assertEqual(frames[0]["players"][0]["position"], frames[1]["players"][0]["position"])
                if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    self.compare_with_go(game, output)

    def test_f_prefixed_local_plays_the_fight_effect_sound(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    let group = 42;
    PlaySnd{value: F $group, 7; channel: 2}
}
"""
        game = self.prepare("fight-sound", "zss", script)
        config = game / "reference/fight.def"
        config.write_text(config.read_text().replace("[Files]\n", "[Files]\ncommon.snd = menu-tone.snd\n", 1)
                          + "\n[en.Files]\ncommon.snd = unused-localized.snd\n")
        wav = self.directory / "tone.wav"
        with wave.open(str(wav), "wb") as output:
            output.setparams((1, 1, 8000, 0, "NONE", "not compressed"))
            output.writeframes(bytes([128]) * 800)
        wave_data = wav.read_bytes()
        config.with_name("menu-tone.snd").write_bytes(b"ElecbyteSnd\0" +
            struct.pack("<IIIIii", 0, 1, 24, 0, len(wave_data), 42) + struct.pack("<i", 7) + wave_data)
        output = self.directory / "rounds.json"
        result = self.match(game, self.directory / "trace.json", ("--rounds", str(output)))
        self.assertEqual(result.returncode, 0, result.stderr)
        rounds = json.loads(output.read_text())
        self.assertFalse(rounds[0]["players"][0]["victory_sound"])
        self.assertTrue(rounds[1]["players"][0]["victory_sound"])
        self.assertTrue(rounds[2]["players"][1]["victory_sound"])

    def test_no_crouch_suppresses_only_the_next_hardcoded_crouch_transition(self):
        script = """[StateDef -4]
if RoundState = 2 && command = "prevent-crouch" {
    AssertSpecial{flag: NoCrouch}
}
[StateDef 10; type: C; movetype: I; physics: N; ctrl: 1;]
"""
        game = self.prepare("no-crouch", "zss", script)
        commands = (game / FIGHTER).with_name("walker.cmd")
        commands.write_text(commands.read_text() + """
[Command]
name = "prevent-crouch"
command = b
time = 1
buffer.time = 1

[Command]
name = "hold-down"
command = /D
time = 1
buffer.time = 1
""")
        inputs = [[32, 0], [2, 2], [32, 34], [10, 2], [2, 2]]
        self.inputs.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}))
        output, details = self.directory / "no-crouch.json", self.directory / "no-crouch-details.json"
        result = self.match(game, output, ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual([frame["input"] for frame in frames], inputs)
        trace = json.loads(details.read_text())
        prepared = [[frame[slot]["script_start"]["state"] for slot in ("player1", "player2")] for frame in trace]
        self.assertEqual(prepared, [[0, 0], [0, 10], [0, 10], [20, 10], [10, 10]])
        self.assertIn("hold-down", trace[1]["player1"]["script_start"]["commands"])

    def test_no_crouch_expires_during_mugen1_hitpause_and_persists_for_winmugen(self):
        script = """[StateDef 210; type: S; movetype: A; physics: N; ctrl: 1; anim: 210;]
if time = 0 {
    AssertSpecial{flag: NoCrouch}
    HitDef{attr: S, NA; damage: 10; pausetime: 4, 0}
}
[StateDef 10; type: C; movetype: I; physics: N; ctrl: 1;]
"""
        self.inputs.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": [[16, 0], [0, 0], [2, 0]]}))
        versions = [("mugen1", "1.0", 10), ("ikemen", "0.0\nikemenversion = 1.0", 10), ("winmugen", "0.0", 210)]
        for name, version, expected in versions:
            with self.subTest(version=name):
                game = self.prepare(name, "zss", script)
                definition = game / FIGHTER
                definition.write_text(definition.read_text().replace("mugenversion = 1.0", "mugenversion = " + version))
                animation = definition.with_name("walker.air")
                animation.write_text(animation.read_text() + """
[Begin Action 210]
Clsn1Default: 1
Clsn1[0] = 0,-22,140,0
0,0,0,0,8
""")
                output = self.directory / f"{name}.json"
                result = self.match(game, output)
                self.assertEqual(result.returncode, 0, result.stderr)
                players = [frame["players"][0] for frame in json.loads(output.read_text())["frames"]]
                self.assertGreater(players[1]["hit_pause_time"], 0)
                self.assertEqual([player["state"] for player in players], [210, 210, expected])

    def test_intro_assertion_defers_first_playable_tick(self):
        script = """[StateDef 5900; type: S; movetype: I; physics: N; ctrl: 0; anim: 0;]
if time < 6 {
    AssertSpecial{flag: Intro}
} else {
    ChangeState{value: 0}
}
"""
        first_ticks = {}
        for name, body in (("intro", script), ("no-intro", script.replace("AssertSpecial{flag: Intro}", "Null{}"))):
            game = self.prepare(name, "zss", body)
            output = self.directory / f"{name}.json"
            result = self.match(game, output)
            self.assertEqual(result.returncode, 0, result.stderr)
            first = json.loads(output.read_text())["frames"][0]
            self.assertEqual(first["round_state"], 2)
            first_ticks[name] = first["tick"]
        self.assertEqual(first_ticks["intro"] - first_ticks["no-intro"], 6)

    def test_palfx_applies_on_the_controller_tick_and_expires_per_fighter(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    let red = 10;
    PalFX{time: 4; add: $red, 20, 30; mul: 128, 256, 384;
        sinadd: 8, 0, -4, 4; sinmul: 0, 20, 0, -2;
        color: 128; sincolor: 64, 4; hue: 64; sinhue: 32, 4; invertall: 1}
}
"""
        game = self.prepare("palette-effect", "zss", script)
        details = self.directory / "details.json"
        result = self.match(game, self.directory / "trace.json", ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(details.read_text())
        expected = [
            (10, 30, 242, 0.5, 0.125),
            (18, 26, 270, 0.75, 0.1875),
            (10, 30, 242, 0.5, 0.125),
            (2, 34, 270, 0.25, 0.0625),
        ]
        for player, start in (("player1", 1), ("player2", 2)):
            self.assertNotIn("palette_effect", frames[start - 1][player])
            self.assertNotIn("palette_effect", frames[start + len(expected)][player])
            for phase, (red, blue, green_mul, color, hue) in enumerate(expected):
                effect = frames[start + phase][player]["palette_effect"]
                self.assertEqual(effect["add"], {"red": red, "green": 20, "blue": blue})
                self.assertEqual(effect["multiply"], {"red": 128, "green": green_mul, "blue": 384})
                self.assertAlmostEqual(effect["color"], color)
                self.assertAlmostEqual(effect["hue"], hue)
                self.assertTrue(effect["invert"])

    def test_statedef_sprite_priority_changes_on_entry_and_persists_when_omitted(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0; sprpriority: 5 - 2;]
if time = 1 {
    ChangeState{value: 211}
}
[StateDef 211; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 1 {
    ChangeState{value: 212}
}
[StateDef 212; type: S; movetype: I; physics: N; ctrl: 0; sprpriority: -4;]
"""
        game = self.prepare("priority", "zss", script)
        details = self.directory / "priority.json"
        result = self.match(game, self.directory / "trace.json", ("--details", str(details)))
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(details.read_text())
        for player, start in (("player1", 1), ("player2", 2)):
            self.assertNotIn("sprite_priority", frames[start - 1][player])
            self.assertEqual([frame[player]["sprite_priority"] for frame in frames[start:start + 4]], [3, 3, -4, -4])

    def test_expression_intervals_preserve_endpoint_and_undefined_rules(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    let lower = .5;
    let upper = (1 + .25);
    if $lower = [$lower,$upper) && $upper = ($lower,$upper] && $lower != ($lower,$upper) && $upper != [$lower,$upper) {
        if $lower = (0.25) + 0.25 && !(1 = [4,0]) {
            VelSet{x: 4}
        }
    }
    if sysVar(-1) = [-1,1] || sysVar(-1) != [2,3] {
        VelSet{x: 91}
    }
}
"""
        game = self.prepare("expression-intervals", "zss", script)
        output = self.directory / "intervals.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]
        self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], 4)
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_variable_banks_are_typed_and_separate_per_fighter(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    let key = 2048 * 2;
    let integer = sysVar($key) := sysVar($key) + 3.75;
    let floating = sysFVar($key) := sysFVar($key) + 1.25;
    var($key) := var($key) + 1;
    fVar($key) := fVar($key) + 0.25;
    sysVar(-1) := (sysFVar(16) := 1.5);
    VelSet{x: $integer + $floating + var($key) + fVar($key) + sysFVar(16) + sysVar(-1)}
} else {
    VelSet{x: 0}
    ChangeState{value: 0}
}
"""
        game = self.prepare("variable-banks", "zss", script)
        output = self.directory / "variables.json"
        result = self.match(game, output)
        self.assertEqual(result.returncode, 0, result.stderr)
        frames = json.loads(output.read_text())["frames"]

        def delta(tick, player):
            return (frames[tick]["players"][player]["position"][0]
                    - frames[tick - 1]["players"][player]["position"][0])

        self.assertEqual((delta(1, 0), delta(2, 1), delta(5, 0)), (7, -7, 12.5))
        if os.environ.get("IKEMEN_REFERENCE_BUILD"):
            self.compare_with_go(game, output)

    def test_gameoption_reads_typed_defaults_and_selected_configuration(self):
        script = """[StateDef 210; type: S; movetype: I; physics: N; ctrl: 0;]
if time = 0 {
    let stick = GameOption(Input.ControllerStickSensitivity) * 8;
    let recovery = GameOption(Options.Turns.Recovery.Base) + GameOption(Options.Turns.Recovery.Bonus) / 10;
    let sharing = cond(GameOption(Options.Team.LifeShare), 0.75, 0);
    VelSet{x: $stick + $recovery + $sharing}
}
"""
        for label, expected in (("defaults", 6.75), ("selected", 4.5)):
            with self.subTest(label=label):
                game = self.prepare("game-option-" + label, "zss", script)
                if label == "selected":
                    config = game / "reference/config.ini"
                    with config.open("a") as file:
                        file.write("\n[Input]\nControllerStickSensitivity = .25\n[Options]\n"
                                   "Turns.Recovery.Base = .5\nTurns.Recovery.Bonus = 12.5\nTeam.LifeShare = 1\n")
                output = self.directory / (label + ".json")
                result = self.match(game, output)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(output.read_text())["frames"]
                self.assertEqual(frames[1]["players"][0]["position"][0] - frames[0]["players"][0]["position"][0], expected)
                if os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    self.compare_with_go(game, output)

    @unittest.skipUnless(os.environ.get("IKEMEN_REFERENCE_BUILD"), "requires the pinned Go observation build")
    def test_live_go_comparison(self):
        # Explicit filename for both programs. The .zss fallback is exercised separately.
        game = self.prepare("same-zss", "zss", ZSS)
        csharp_trace = self.directory / "csharp.json"
        result = self.match(game, csharp_trace)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.compare_with_go(game, csharp_trace)

    def compare_with_go(self, game, csharp_trace):
        go_trace = self.directory / (csharp_trace.stem + "-go.json")
        reference = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record",
            "--build", os.environ["IKEMEN_REFERENCE_BUILD"], "--fixture", str(game),
            "--input", str(self.inputs), "--output", str(go_trace)], capture_output=True, text=True, timeout=40)
        self.assertEqual(reference.returncode, 0, reference.stdout + reference.stderr)
        compared = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "compare",
            str(go_trace), str(csharp_trace)], capture_output=True, text=True, timeout=15)
        self.assertEqual(compared.returncode, 0, compared.stdout + compared.stderr)
