"""Target controller and lifetime checkpoints observed in pinned Ikemen GO."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

from test_guard import DOTNET, PROJECT, cases


def controller(kind, condition, **parameters):
    fields = "\n".join(f"{key} = {value}" for key, value in parameters.items())
    return f"\n[State 200, {kind}]\ntype = {kind}\ntrigger1 = {condition}\n{fields}\n"


class TargetControllerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run([DOTNET, "build", PROJECT, "--nologo"], check=True, capture_output=True)
        cls.assembly = PROJECT / "bin/Debug/net8.0/MatchTrace.dll"

    def play(self, attacker_controllers, attacker_states="", defender_reaction="", defence=100):
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            content = base / "game"
            tape = cases.prepare(content, "hit")
            first = (content / cases.FIGHTER).parent
            second = content / "chars/second"
            shutil.copytree(first, second)
            other_definition = second / Path(cases.FIGHTER).name
            other_definition.write_text(other_definition.read_text().replace("320,240", "640,480"))
            first_cns, second_cns = first / "walker.cns", second / "walker.cns"
            common = (first_cns.read_text().replace("attr = S, NA", "attr = S, NA\nid = 71")
                      .replace("pausetime = 3,5", "pausetime = 0,0"))
            first_cns.write_text(common.replace("[State 200, release]", attacker_controllers + "[State 200, release]") +
                                 attacker_states)
            second_cns.write_text(common.replace("defence = 100", f"defence = {defence}"))
            if defender_reaction:
                second_cns.write_text(second_cns.read_text().replace("[State 5001,", defender_reaction + "[State 5001,", 1))
                air = second / "walker.air"
                air.write_text(air.read_text() + "\n[Begin Action 900]\nClsn1Default: 1\n"
                               "Clsn1[0] = -110,-55,110,10\nClsn2Default: 1\n"
                               "Clsn2[0] = -10,-22,10,0\n0,0,0,0,-1\n")
            source, trace, details = base / "input.json", base / "trace.json", base / "details.json"
            source.write_text(json.dumps(tape) + "\n")
            run = subprocess.run(
                [DOTNET, self.assembly, "--root", content, "--p1", cases.FIGHTER,
                 "--p2", other_definition.relative_to(content), "--stage", "stages/reference-flat.def",
                 "--fight", "reference/fight.def", "--config", "reference/config.ini", "--input", source,
                 "--output", trace, "--details", details], text=True, capture_output=True, timeout=30)
            self.assertEqual(0, run.returncode, run.stderr)
            return json.loads(details.read_bytes())

    def test_bind_selects_contact_id_and_keeps_expired_owner_for_one_frame(self):
        rows = self.play(
            controller("TargetBind", "Time = 3", id=91, pos="44,-8") +
            controller("TargetBind", "Time = 4", id=71, index=1, pos="44,-8") +
            controller("TargetBind", "Time = 5", id=71, index=0, pos="39,-6") +
            controller("TargetFacing", "Time = 5", id=71, index=0, value=1) +
            controller("TargetLifeAdd", "Time = 5", redirectid=99999, value="Random"))
        self.assertEqual([57], rows[5]["player1"]["target_ids"])
        self.assertNotIn("target_binding", rows[6]["player2"])
        self.assertNotIn("target_binding", rows[7]["player2"])
        selected = rows[8]["player2"]
        self.assertEqual({"binder_id": 56, "remaining": 0}, selected["target_binding"])
        self.assertEqual({"x": 42, "y": -12, "z": 0}, selected["position"])
        self.assertEqual(1, selected["facing"])
        self.assertEqual(783, rows[8]["rng_state"])
        self.assertNotIn("target_binding", rows[9]["player2"])
        self.assertNotIn("target_ids", rows[19]["player1"])

    def test_state_transfer_rescales_binding_and_target_life_obeys_defence_and_kill(self):
        rows = self.play(
            controller("TargetBind", "Time >= 3 && Time <= 5", pos="38,-4") +
            controller("TargetLifeAdd", "Time = 3", id=71, value=-22) +
            controller("TargetLifeAdd", "Time = 4", id=71, absolute=1, kill=0, value=-9999) +
            controller("TargetLifeAdd", "Time = 5", id=71, absolute=1, value=17) +
            controller("TargetState", "Time = 5", id=71, value=823),
            "\n[Statedef 823]\ntype = A\nmovetype = H\nphysics = N\nvelset = 1,-2\n",
            defence=75)
        self.assertEqual([911, 1, 18], [rows[i]["player2"]["life"] for i in (6, 7, 8)])
        released = rows[8]["player2"]
        self.assertEqual((823, 1, 1), (released["state"], released["state_time"], released["local_scale"]))
        self.assertEqual({"x": 20, "y": -4, "z": 0}, released["position"])
        self.assertEqual({"x": 19, "y": -6, "z": 0}, rows[9]["player2"]["position"])

    def test_binding_releases_into_own_fall_on_the_binders_hit_frame(self):
        rows = self.play(controller("TargetBind", "Time = 3", time=3, pos="38,-4"), defender_reaction="""
[State 5001, Prepare the interruption]
type = ChangeAnim
trigger1 = Time = 1
value = 900

[State 5001, Hit the binder]
type = HitDef
trigger1 = Time = 1
attr = S, NA
damage = 31
hitflag = MAF
pausetime = 0,0
ground.hittime = 9
ground.velocity = 0,0
sparkno = -1
hitsound = -1
""")
        self.assertEqual({"binder_id": 56, "remaining": 2}, rows[6]["player2"]["target_binding"])
        self.assertEqual(5000, rows[7]["player1"]["state"])
        target = rows[7]["player2"]
        self.assertEqual((5050, 0, .5), (target["state"], target["state_time"], target["local_scale"]))
        self.assertNotIn("target_binding", target)
