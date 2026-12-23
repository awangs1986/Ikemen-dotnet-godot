"""Exercise the same public match CLI that the Godot host consumes."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
MOVEMENT = ROOT / "tools/ikemen-reference/movement"
sys.path.insert(0, str(MOVEMENT))
from movement_cases import CASES, FIGHTER, prepare
from compare_movement import original, compare


def prepare_width(game, tape, name):
    prepare(game, tape, "size-only")
    tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": [[0, 0]] * 10}))
    stage = game / "stages/reference-flat.def"
    facing = -1 if name == "mirror" else 1
    stage.write_text(stage.read_text()
                     .replace("p1startx = -12", f"p1startx = {-18 * facing}")
                     .replace("p2startx = 12", f"p2startx = {18 * facing}")
                     .replace("p1facing = 1", f"p1facing = {facing}")
                     .replace("p2facing = -1", f"p2facing = {-facing}")
                     .replace("boundleft = -160", "boundleft = 0")
                     .replace("boundright = 160", "boundright = 0"))
    fields = {
        "push": "player = 20",
        "edge": "value = 8,14",
        "mirror": "edge = 7,14\nplayer = 20,4\nvalue = 100,100",
    }[name]
    cns = (game / FIGHTER).with_name("walker.cns")
    with cns.open("a") as file:
        file.write(f"""
[Statedef -3]
[State -3, apply width this frame]
type = Width
trigger1 = RoundState = 2 && Time = 5 && Facing = {facing}
{fields}
""")
        if name == "push":
            file.write("""
[State -3, restore the initial spacing]
type = PosSet
trigger1 = RoundState = 2 && Time = 6
x = -18 * Facing
""")
        else:
            file.write(f"""
[State -3, move the owner to the screen edge]
type = PosSet
trigger1 = RoundState = 2 && Time = 5 && Facing = {facing}
trigger2 = RoundState = 2 && Time = 6 && Facing = {facing}
x = -155 * Facing
""")


def prepare_screen_bound(game, tape, scenario):
    shutil.copytree(MOVEMENT.parent / "fixture", game)
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 8}))
    stage = game / "stages/reference-flat.def"
    stage_text = (stage.read_text().replace("autoturn = 1", "autoturn = 0")
                  .replace("rightbound = 1000", "rightbound = 180"))
    if scenario in ("clamps", "distances", "opponent-query"):
        stage_text = stage_text.replace("boundleft = -160", "boundleft = 0").replace("boundright = 160", "boundright = 0")
    stage.write_text(stage_text)
    script = (game / FIGHTER).with_name("walker.cns")
    states = {"clamps": r"""
[State -3, Move before both bounds]
type = PosSet
trigger1 = TeamSide = 1 && Time >= 5
x = 190
z = 9

[State -3, Exclude P1 from the screen clamp and camera]
type = ScreenBound
trigger1 = TeamSide = 1 && (Time = 5 || Time = 8)

[State -3, Release the stage clamp]
type = ScreenBound
trigger1 = TeamSide = 1 && (Time = 6 || Time = 8 || Time = 9)
value = Time = 9
stagebound = 0

[State -3, Keep the prior stage flag when omitted]
type = ScreenBound
trigger1 = TeamSide = 1 && Time = 8
movecamera = 0,1
""", "distances": r"""
[State -3, Use the native airborne edge-body offset]
type = StateTypeSet
trigger1 = TeamSide = 1
statetype = A

[State -3, Set a fractional point beyond the left edge]
type = PosSet
trigger1 = TeamSide = 1
x = -154.75

[State -3, Allow offscreen position]
type = ScreenBound
trigger1 = TeamSide = 1

[State -3, Change both directional edge widths]
type = Width
trigger1 = TeamSide = 1 && Time = 5
edge = 7,14

[State -3, Clear the previous sample]
type = ChangeAnim
trigger1 = TeamSide = 1 && Anim = 20 && Time <= 8
value = 0

[State -3, Confirm signed truncation and one tick of retained edge widths]
type = ChangeAnim
triggerall = TeamSide = 1 && BackEdgeDist = -9 && FrontEdgeDist = 299
trigger1 = (Time = 5 || Time = 6) && BackEdgeBodyDist = -24 && FrontEdgeBodyDist = 292
trigger2 = Time = 7 && BackEdgeBodyDist = -10 && FrontEdgeBodyDist = 299
value = 20
""", "opponent-query": r"""
[State -3, Start next to the right screen edge]
type = PosSet
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 4
x = 144

[State -3, Move beyond the right screen edge]
type = VelSet
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 5
x = 4

[State -3, Read the opponent's position during the same tick]
type = ChangeAnim
trigger1 = TeamSide = 2 && RoundState = 2 && Time = 5 && (P2, Pos X) = 145
value = 20
"""}
    if scenario in ("track", "ignore"):
        horizontal = 1 if scenario == "track" else 0
        states[scenario] = f"""
[State -3, Move before the camera tracks]
type = PosSet
trigger1 = TeamSide = 1 && Time >= 5
x = -140

[State -3, Toggle horizontal tracking]
type = ScreenBound
trigger1 = TeamSide = 1 && Time >= 5
value = 0
movecamera = {horizontal},1

[State -3, Observe the right edge after the prior camera update]
type = ChangeAnim
trigger1 = TeamSide = 2 && Time = 7 && BackEdgeDist < 85
value = 20
"""
    script.write_text(script.read_text() + "\n[Statedef -3]\n" + states[scenario])


class MovementTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dotnet = os.environ.get("DOTNET", "dotnet")
        subprocess.run([cls.dotnet, "build", "tools/MatchTrace/MatchTrace.csproj", "-c", "Release"],
                       cwd=ROOT, check=True, capture_output=True)

    def run_match(self, game, tape, out, details, player2=FIGHTER):
        return subprocess.run([self.dotnet, str(ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll"),
             "--root", str(game), "--config", "reference/config.ini", "--p1", FIGHTER, "--p2", player2,
             "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def", "--input", str(tape),
             "--output", str(out), "--details", str(details)], capture_output=True, text=True)

    def test_jump_cross_landing_and_command_use_real_facing(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
            prepare(game, tape, "cross")
            run = self.run_match(game, tape, out, detail)
            self.assertEqual(run.returncode, 0, run.stderr)
            f = json.loads(out.read_bytes())["frames"]
            self.assertEqual((f[4]["players"][0]["position"], f[4]["players"][0]["state"]), ([-22, -6, 0], 50))
            self.assertEqual([f[i]["players"][1]["facing"] for i in (17,18)], [-1,1])
            self.assertEqual((f[32]["players"][0]["position"], f[32]["players"][0]["state"]), ([90,0,0],52))
            self.assertEqual([f[i]["players"][0]["facing"] for i in (34,35)], [1,-1])
            self.assertEqual(f[36]["input"], [4,8])
            after_turn = json.loads(detail.read_bytes())[36]
            self.assertIn("holdfwd", after_turn["player1"]["commands"])

    def test_two_pass_push_settles_at_fixed_screen_corner(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
            prepare(game, tape, "right-corner")
            run = self.run_match(game, tape, out, detail)
            self.assertEqual(run.returncode, 0, run.stderr)
            frames = json.loads(out.read_bytes())["frames"]
            self.assertEqual([p["position"][0] for p in frames[4]["players"]], [110, 134])
            self.assertEqual([p["position"][0] for p in frames[15]["players"]], [121, 145])
            self.assertEqual([p["position"][0] for p in frames[-1]["players"]], [123.75, 145])

    def test_width_adjusts_push_and_screen_edge_for_only_the_authored_tick(self):
        for name, expected_x, expected_width in (
            ("push", [-22, -18], (-12, 32)),
            ("edge", [-131, -145], (-26, 20)),
            ("mirror", [131, 145], (-16, 32)),
        ):
            with self.subTest(case=name), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
                prepare_width(game, tape, name)
                run = self.run_match(game, tape, out, detail)
                self.assertEqual(run.returncode, 0, run.stderr)
                frames = json.loads(detail.read_bytes())
                p1 = [frame["player1"] for frame in frames[1:3]]
                self.assertEqual([player["position"]["x"] for player in p1], expected_x)
                if name == "push":
                    self.assertEqual([frame["player2"]["position"]["x"] for frame in frames[1:3]], [22, 18])
                actual_widths = [(player["size_box"]["left"], player["size_box"]["right"]) for player in p1]
                self.assertEqual(actual_widths, [expected_width, (-12, 12)])

    def test_p2_body_distance_uses_live_width_and_signed_legacy_truncation(self):
        subpixel = [(-127000, -127375), (-127375, -131625), (-131625, -131625), (-127375, -127375)]
        truncated = [(-127000, -127000), (-127000, -131000), (-131000, -131000), (-127000, -127000)]
        for version, expected in (
            ("mugenversion = 1.0", subpixel),
            ("mugenversion = 2002,04,14", truncated),
            ("mugenversion = 2002,04,14\nikemenversion = 1.0", subpixel),
        ):
            with self.subTest(version=version), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                game, tape, out, details = (root / name for name in ("game", "input.json", "trace.json", "details.json"))
                shutil.copytree(MOVEMENT.parent / "fixture", game)
                source = (game / FIGHTER).parent
                other = game / "chars/second"
                shutil.copytree(source, other)
                other_def = other / Path(FIGHTER).name
                other_def.write_text(other_def.read_text().replace("320,240", "640,480"))
                first_def = game / FIGHTER
                first_def.write_text(first_def.read_text().replace("mugenversion = 1.0", version))
                stage = game / "stages/reference-flat.def"
                stage.write_text(stage.read_text().replace("p1startx = -60", "p1startx = 60")
                                 .replace("p2startx = 60", "p2startx = -60").replace("autoturn = 1", "autoturn = 0"))
                query = """
[State 0, Read distance before updated geometry]
type = VarSet
trigger1 = RoundState = 2
var(0) = Floor(P2BodyDist X * 1000)

[State 0, Add subpixel movement]
type = PosAdd
trigger1 = RoundState = 2 && Time = 4
x = .375

[State 0, Set body width for one tick]
type = Width
trigger1 = RoundState = 2 && Time = 5
player = 4.25,-1.5

[State 0, Observe both readings]
type = SprPriority
trigger1 = RoundState = 2
value = Var(0)
layerno = Floor(P2BodyDist X * 1000)
"""
                first_cns, other_cns = source / "walker.cns", other / "walker.cns"
                first_cns.write_text(first_cns.read_text().replace("ground.front = 12", "ground.front = 13")
                                     .replace("[Statedef 20]", query + "\n[Statedef 20]", 1))
                other_cns.write_text(other_cns.read_text().replace("ground.front = 12", "ground.front = 29"))
                tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 4}))
                run = self.run_match(game, tape, out, details, str(other_def.relative_to(game)))
                self.assertEqual(run.returncode, 0, run.stderr)
                frames = json.loads(details.read_text())
                actual = [(frame["player1"]["sprite_priority"], frame["player1"]["sprite_layer"]) for frame in frames]
                self.assertEqual(expected, actual)

    def test_screen_bound_clamps_tracks_and_queries_in_native_order(self):
        for scenario in ("clamps", "distances", "track", "ignore", "opponent-query"):
            with self.subTest(scenario=scenario), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
                prepare_screen_bound(game, tape, scenario)
                run = self.run_match(game, tape, out, detail)
                self.assertEqual(run.returncode, 0, run.stderr)
                frames = json.loads(out.read_text())["frames"]
                if scenario == "clamps":
                    observed = [(p["position"][0], p["position"][2]) for frame in frames[1:6]
                                for p in frame["players"][:1]]
                    self.assertEqual(observed, [(180, 0), (190, 9), (145, 0), (190, 9), (145, 9)])
                elif scenario == "distances":
                    self.assertEqual([f["players"][0]["action"] for f in frames[1:5]], [20, 20, 20, 0])
                elif scenario == "opponent-query":
                    movers, readers = zip(*(frame["players"] for frame in frames[:2]))
                    self.assertEqual([p["position"][0] for p in movers], [144, 145])
                    self.assertEqual([p["action"] for p in readers], [0, 20])
                else:
                    self.assertEqual(frames[3]["players"][1]["action"], 20 if scenario == "track" else 0)
                if build := os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    oracle = root / "original.json"
                    recorder = MOVEMENT.parent / "reference.py"
                    recorded = subprocess.run([sys.executable, recorder, "record", "--build", build,
                                               "--fixture", game, "--input", tape, "--output", oracle],
                                              capture_output=True, text=True, timeout=40)
                    self.assertEqual(recorded.returncode, 0, recorded.stdout + recorded.stderr)
                    compared = subprocess.run([sys.executable, recorder, "compare", oracle, out],
                                              capture_output=True, text=True, timeout=15)
                    self.assertEqual(compared.returncode, 0, compared.stdout + compared.stderr)

    def test_posfreeze_preserves_velocity_gravity_and_scripted_offsets(self):
        for mode, facing, y, physics, expected in (
            ("x = Random\ny = Random", 1, -2, "A", [(-57, -34, 2), (-57, -34, 2), (-56, -36, 5)]),
            ("value = Time = 2", -1, 2, "N", [(57, -30, 2), (54, -28, 4), (53, -30, 7)]),
            ("value = 0", 1, -2, "N", [(-57, -34, 2), (-54, -36, 4), (-50, -40, 9)]),
        ):
            with self.subTest(mode=mode, facing=facing), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
                shutil.copytree(MOVEMENT.parent / "fixture", game)
                tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 8}))
                stage = game / "stages/reference-flat.def"
                stage.write_text(stage.read_text()
                                 .replace("autoturn = 1", "autoturn = 0")
                                 .replace("p1startx = -60", f"p1startx = {-60 * facing}")
                                 .replace("p2startx = 60", f"p2startx = {60 * facing}")
                                 .replace("p1facing = 1", f"p1facing = {facing}")
                                 .replace("p2facing = -1", f"p2facing = {-facing}")
                                 .replace("leftbound = -1000", "leftbound = -1000\ntopbound = -40\nbotbound = 40"))
                script = (game / FIGHTER).with_name("walker.cns")
                with script.open("a") as state:
                    state.write(f"""
[Statedef -3]
[State -3, Start in playable time]
type = ChangeState
trigger1 = StateNo = 0 && RoundState = 2 && TeamSide = 1
value = 200

[Statedef 200]
type = A
movetype = I
physics = {physics}
anim = 0
ctrl = 0
velset = 3,{y},2

[State 200, Enter at a known roof clearance]
type = PosSet
trigger1 = Time = 0
y = -32

[State 200, Freeze velocity integration]
type = PosFreeze
trigger1 = Time = 1 || Time = 2
{mode}

[State 200, Setting zero does not clear the active freeze]
type = PosFreeze
trigger1 = Time = 1
value = 0

[State 200, Scripted motion still applies]
type = PosAdd
trigger1 = Time = 2
x = 1
y = -2
z = 3
""")
                run = self.run_match(game, tape, out, detail)
                self.assertEqual(run.returncode, 0, run.stderr)
                frames = json.loads(out.read_text())["frames"]
                position = [tuple(frame["players"][0]["position"]) for frame in frames]
                self.assertEqual(position[:3], expected)
                self.assertNotEqual(position[3], position[2])
                for frame in frames:
                    self.assertEqual(frame["rng_state"], 783)
                if physics == "A":
                    details = json.loads(detail.read_text())
                    self.assertAlmostEqual(details[2]["player1"]["velocity"]["y"], -0.68, places=5)
                if build := os.environ.get("IKEMEN_REFERENCE_BUILD"):
                    oracle = root / "original.json"
                    reference = MOVEMENT.parent / "reference.py"
                    recorded = subprocess.run([sys.executable, reference, "record", "--build", build,
                                               "--fixture", game, "--input", tape, "--output", oracle],
                                              capture_output=True, text=True, timeout=40)
                    self.assertEqual(recorded.returncode, 0, recorded.stdout + recorded.stderr)
                    compared = subprocess.run([sys.executable, reference, "compare", oracle, out],
                                              capture_output=True, text=True, timeout=15)
                    self.assertEqual(compared.returncode, 0, compared.stdout + compared.stderr)

    def test_all_observed_ticks_match_the_pinned_engine(self):
        oracle = original(MOVEMENT / "original.jsonl")
        self.assertEqual(set(oracle), set(CASES))
        for name in CASES:
            with self.subTest(case=name), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                game, tape, out, detail = (root / n for n in ("game", "tape.json", "trace.json", "details.json"))
                prepare(game, tape, name)
                player2 = "chars/second/reference-walker.def" if name == "weighted" else FIGHTER
                run = self.run_match(game, tape, out, detail, player2)
                self.assertEqual(run.returncode, 0, run.stderr)
                self.assertIsNone(compare(oracle[name], out, detail))
