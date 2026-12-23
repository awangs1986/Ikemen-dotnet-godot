from copy import deepcopy
import hashlib
from importlib.util import find_spec
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(os.environ.get("IKEMEN_ACCEPTANCE_TOOL", Path(__file__).resolve().parents[1] / "tools" / "parity_acceptance.py"))
BASE = Path(os.environ.get("IKEMEN_ACCEPTANCE_TEST_ROOT", tempfile.gettempdir()))


class ParityAcceptanceTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory(prefix="acceptance-", dir=BASE)
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.scenario = {
            "schema": 1, "id": "standing-strike", "entry": "engine", "seed": 123,
            "input": [{"domain": "battle", "tick": 0, "players": [16, 0]}],
            "limits": {"battle": 3, "ui": 0},
        }
        self.trace = {
            "schema": 1, "completion": "complete", "events": [],
            "observations": [
                {"domain": "battle", "phase": "end", "tick": tick,
                 "values": {"p1": {"box": [0, 5, 10, 15]}, "cancel": allowed}}
                for tick, allowed in enumerate([False, True, False])
            ],
        }
        self.plan = {
            "schema": 1, "scenario": self.write("scenario.json", self.scenario),
            "checks": [
                {"assertion": "T67-A02", "case": "strike",
                 "windows": [{"domain": "battle", "phase": "end", "first": 0, "last": 2,
                              "fields": ["/p1/box", "/cancel"]}]}
            ],
        }
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)

    def write(self, name, value):
        path = self.root / name
        raw = json.dumps(value).encode("utf-8")
        path.write_bytes(raw)
        return {"path": name, "sha256": hashlib.sha256(raw).hexdigest()}

    def capture(self, role, trace, *, identity_change=None, artifacts=None):
        installation = self.write(f"{role}-installation.json", {"test_build": role})
        identity = {"build": role, "installation_sha256": installation["sha256"],
                    "platform": "windows-x64", "architecture": "x64"}
        raw = self.write(f"{role}-trace.json", trace)
        scenario = self.plan.get("network_scenarios", {}).get(role, self.plan["scenario"])
        capture = {"schema": 1, "role": role, "identity": identity | (identity_change or {}),
                   "scenario_sha256": scenario["sha256"],
                   "command": ["test-adapter", role], "installation": installation, "trace": raw}
        if artifacts:
            capture["artifacts"] = artifacts
        self.plan[role] = {"identity": identity, "capture": self.write(f"{role}.json", capture)}

    def execute(self, operation, name, data, *options):
        self.write(name, data)
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), operation, str(self.root / name), *options],
                                check=False, capture_output=True, text=True, encoding="utf-8")
        self.assertTrue(result.stdout, result.stderr)
        return result.returncode, json.loads(result.stdout)

    def compare(self):
        return self.execute("compare", "compare.json", self.plan)

    def test_camera_keeps_native_center_and_requires_the_committed_tick(self):
        self.scenario["observe_camera"] = True
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["checks"][0]["windows"] = [
            {"domain": "battle", "phase": "camera", "first": 0, "last": 2,
             "fields": ["/center", "/draw", "/viewport"]}]
        trace = deepcopy(self.trace)
        for tick, clock in enumerate((39, 0, 1)):
            trace["observations"][tick]["values"]["engine_tick"] = clock
            trace["observations"].append({"domain": "battle", "phase": "camera", "tick": tick,
                "values": {"engine_tick": clock, "center": [0.000001, -5], "scale": 1, "base_scale": 1,
                           "offset": [0, 0], "anchor_y": 0, "viewport": [-160, 160], "draw": [0.000001, -5, 1]}})
        for side in ("reference", "candidate"):
            self.capture(side, trace)
        self.assertEqual(self.compare()[0], 0)
        for key, value, status in (("center", [0, -5], 1), ("engine_tick", 40, 2), ("draw", [1, 0], 2),
                                   ("scale", False, 2), ("viewport", [10, -10], 2)):
            with self.subTest(key=key):
                altered = deepcopy(trace)
                altered["observations"][4]["values"][key] = value
                self.capture("candidate", altered)
                self.assertEqual(self.compare()[0], status)
        trace["observations"].pop()
        self.capture("candidate", trace)
        self.assertEqual(self.compare()[0], 2)

    def test_rejects_diagnostic_startup_clock_even_without_its_sidecar(self):
        for role in ("reference", "candidate"):
            for value in (None, "", "a" * 64):
                with self.subTest(role=role, value=value):
                    self.capture(role, dict(self.trace, diagnostic_startup_clock_sha256=value))
                    code, report = self.compare()
                    self.assertEqual(code, 2)
                    self.assertIn("diagnostic startup clock", json.dumps(report))
                    self.capture(role, self.trace)
        self.assertEqual(self.compare()[0], 0)

    def test_window_uses_each_trace_event_to_locate_the_next_bout(self):
        reference = deepcopy(self.trace)
        candidate = deepcopy(self.trace)
        self.scenario["limits"]["battle"] = 5
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        check = self.plan["checks"][0]["windows"][0]
        check.update(first=0, last=1, after_event={"phase": "end", "key": "match-complete"})
        for trace, tick in ((reference, 0), (candidate, 1)):
            trace["events"] = [{"domain": "battle", "phase": "end", "tick": tick,
                                "key": "match-complete", "values": {"winner": 1}}]
            trace["observations"] = [dict(row, tick=row["tick"] + tick) for row in trace["observations"]]
        self.capture("reference", reference)
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 0)
        anchors = report["checks"][0]["measurements"][0]["anchors"]
        self.assertEqual([anchors[role]["tick"] for role in ("reference", "candidate")], [0, 1])

        candidate["observations"][1]["values"]["cancel"] = False
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 1)
        difference = report["checks"][0]["strict_first_difference"]
        self.assertEqual((difference["tick"], difference["candidate_tick"], difference["field"]), (1, 2, "/cancel"))

    def test_anchored_window_requires_matching_event_and_contiguous_capture(self):
        check = self.plan["checks"][0]["windows"][0]
        check.update(first=0, last=1, after_event={"phase": "end", "key": "match-complete"})
        reference = deepcopy(self.trace)
        reference["events"] = [{"domain": "battle", "phase": "end", "tick": 0,
                                "key": "match-complete", "values": {"winner": 1}}]
        self.capture("reference", reference)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("candidate: missing occurrence 1", report["checks"][0]["reason"])

        candidate = deepcopy(reference)
        candidate["events"][0]["values"]["winner"] = 2
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["field"], "event match-complete values")

        candidate["observations"].pop()
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("missing observation tick", report["checks"][0]["reason"])

    def test_network_input_ticks_are_unique_within_each_phase(self):
        first = {"phase": 0, "tick": 5, "players": [16, 0]}
        second = {"phase": 1, "tick": 5, "players": [0, 8]}
        for kind in ("delay_input", "rollback_input"):
            with self.subTest(kind=kind):
                self.scenario.update(entry="game")
                self.scenario[kind] = [first, second]
                self.plan["scenario"] = self.write("scenario.json", self.scenario)
                for role in ("reference", "candidate"):
                    self.capture(role, self.trace)
                self.assertEqual(self.compare()[0], 0)
                self.scenario[kind].append(first)
                self.plan["scenario"] = self.write("scenario.json", self.scenario)
                code, report = self.compare()
                self.assertEqual(code, 2)
                self.assertIn("unique phase ticks", report["checks"][0]["reason"])
                del self.scenario[kind]

    def test_ordinary_tape_rejects_invalid_masks_without_network_input(self):
        self.scenario["input"][0]["players"] = [0, 16384]
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("two 14-bit masks", report["checks"][0]["reason"])

    def test_network_peers_bind_their_own_menu_inputs_and_share_the_wire_tape(self):
        self.scenario.update(entry="game", limits={"battle": 3, "ui": 2},
                             rollback_input=[{"phase": 0, "tick": 1, "players": [16, 0]}])
        self.scenario["input"].append({"domain": "ui", "tick": 0, "players": [16, 0]})
        guest = deepcopy(self.scenario)
        guest["id"] = "peer-guest"
        guest["input"][-1] = {"domain": "ui", "tick": 1, "players": [32, 0]}
        guest["stop"] = {"domain": "ui", "tick": 1}
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["network_scenarios"] = {
            "reference": self.plan["scenario"], "candidate": self.write("guest.json", guest)}
        guest_trace = deepcopy(self.trace)
        guest_trace["observations"].extend(
            {"domain": "ui", "phase": "input", "tick": tick, "values": {}}
            for tick in (0, 1))
        self.capture("reference", self.trace)
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("incomplete terminal observation window", report["checks"][0]["reason"])
        self.capture("candidate", guest_trace)
        code, report = self.compare()
        self.assertEqual(code, 0)
        self.assertEqual(report["network_scenarios"], self.plan["network_scenarios"])
        guest["rollback_input"][0]["players"] = [0, 0]
        self.plan["network_scenarios"]["candidate"] = self.write("guest.json", guest)
        self.capture("candidate", guest_trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("shared inputs", report["checks"][0]["reason"])

    def test_no_frame_skip_scenario_checks_both_reference_phases(self):
        self.scenario["prevent_frame_skip"] = True
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        reference = deepcopy(self.trace)
        reference["observations"].extend(
            {"domain": "battle", "phase": phase, "tick": tick, "values": {"frame_skipped": False}}
            for phase in ("input", "collision") for tick in range(3))
        self.capture("candidate", self.trace)
        self.capture("reference", reference)
        self.assertEqual(self.compare()[0], 0)

        reference["observations"][-1]["values"]["frame_skipped"] = True
        self.capture("reference", reference)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("battle/collision lacks a continuous record without frame skips", report["checks"][0]["reason"])

    def test_helper_capture_distinguishes_same_slot_contacts_and_rejects_missing_evidence(self):
        self.scenario["observe_helpers"] = True
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["checks"][0].update(assertion="T44-A01", case="helper-same-slot-siblings")
        self.plan["checks"][0]["windows"] += [
            {"domain": "battle", "phase": phase, "first": 0, "last": 2, "fields": [field]}
            for phase, field in (("object-contacts", "/contacts"), ("helpers", "/helpers"))
        ]
        contact = {"attacker": 1, "target": 2, "guarded": False, "reversed": False, "projectile_id": None}
        helper = {"slot": 2, "team_side": 2, "root_id": 57, "parent_id": 57, "helper_id": 9, "helper_type": 1,
                  "clsn_proxy": False, "own_clsn_scale": False,
                  "state": 100, "state_time": 0, "action": 0, "facing": -1, "life": 1000, "power": 0,
                  "hit_pause_time": 0, "position": [0, 0, 0], "velocity": [0, 0, 0], "size_box": [-12, -24, 12, 0],
                  "target_ids": [], "binder_id": -1, "bind_time": 0, "target_bound": False}
        original = deepcopy(self.trace)
        for tick in range(3):
            for phase, values in (
                ("collision", {"resolved_contacts": [contact] if tick > 0 else []}),
                ("hit-check", {"helpers": [{"id": n, "sample": {"origin": [0, 0], "facing": 1,
                    "scale": [1, 1], "angle": 0, "attack": [], "hurt": [], "world_attack": [], "world_hurt": []}}
                    for n in (58, 59)]}),
                ("object-contacts", {"contacts": [contact | {"attacker_id": 56, "target_id": 57 + tick}] if tick > 0 else []}),
                ("helpers", {"helpers": [helper | {"id": 58}, helper | {"id": 59}]}),
            ):
                original["observations"].append({"domain": "battle", "phase": phase, "tick": tick, "values": values})
        self.capture("reference", original)
        self.capture("candidate", original)
        self.assertEqual(self.compare()[0], 0)
        changed = deepcopy(original)
        row = next(r for r in changed["observations"] if r["phase"] == "object-contacts" and r["tick"] == 1)
        row["values"]["contacts"][0]["target_id"] = 59
        self.capture("candidate", changed)
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["tick"], 1)
        self.capture("reference", changed)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("two distinct siblings", report["checks"][0]["reason"])
        self.capture("reference", original)
        for broken in ("missing-tick", "duplicate-id"):
            with self.subTest(broken=broken):
                changed = deepcopy(original)
                last = changed["observations"][-1]
                if broken == "missing-tick":
                    changed["observations"].remove(last)
                else:
                    last["values"]["helpers"][1]["id"] = 58
                self.capture("candidate", changed)
                self.assertEqual(self.compare()[0], 2)

    def test_damage_capture_requires_both_players_and_checks_the_actual_pending_value(self):
        self.scenario["observe_damage"] = True
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        check = self.plan["checks"][0]
        check["damage_contact"] = {"target": 2, "count": 1, "at_contact": {"pending_damage": 19, "kill": False},
                                   "after_contact": {"life": 1, "pending_damage": 0}}
        check["windows"] += [
            {"domain": "battle", "phase": "damage", "first": 0, "last": 2, "fields": ["/players/1/pending_damage", "/players"]},
            {"domain": "battle", "phase": "collision", "first": 0, "last": 2, "fields": ["/resolved_contacts"]},
        ]
        original = deepcopy(self.trace)
        for end in list(original["observations"]):
            sample = {"life": 20, "alive": True, "pending_damage": 0, "kill": False, "guarded": False,
                      "guard_ko": False, "hit_damage": 0, "guard_damage": 0}
            target = dict(sample, pending_damage=19 if end["tick"] == 1 else 0, life=1 if end["tick"] == 2 else 20)
            end["values"].update(players=[sample, {"life": target["life"], "guarded": False}], partners=[])
            original["observations"].append({"domain": "battle", "phase": "collision", "tick": end["tick"],
                                             "values": {"resolved_contacts": [{"target": 2}] if end["tick"] == 1 else []}})
            original["observations"].append({"domain": "battle", "phase": "damage", "tick": end["tick"],
                                             "values": {"players": [sample, target], "partners": []}})
        self.capture("reference", original)
        self.capture("candidate", original)
        self.assertEqual(self.compare()[0], 0)
        changed = deepcopy(original)
        first_hit = next(r for r in changed["observations"] if r["phase"] == "damage" and r["tick"] == 1)
        first_hit["values"]["players"][1]["pending_damage"] = 20
        self.capture("candidate", changed)
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["tick"], 1)
        for problem in ("missing-tick", "missing-field", "wrong-life"):
            with self.subTest(problem=problem):
                broken = deepcopy(original)
                last = broken["observations"][-1]
                if problem == "missing-tick":
                    broken["observations"].pop()
                elif problem == "missing-field":
                    del last["values"]["players"][1]["kill"]
                else:
                    last["values"]["players"][1]["life"] = 0
                self.capture("candidate", broken)
                self.assertEqual(self.compare()[0], 2)
        idle = deepcopy(original)
        for row in idle["observations"]:
            if row["phase"] == "collision":
                row["values"]["resolved_contacts"] = []
        for role in ("reference", "candidate"):
            self.capture(role, idle)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("one tick with contacts", report["checks"][0]["reason"])

    def test_pause_stop_requires_contiguous_pause_input_samples(self):
        self.scenario.update(entry="game", stop={"domain": "pause", "tick": 1})
        self.scenario["limits"].update(ui=2, pause=2)
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["checks"][0]["windows"].append(
            {"domain": "pause", "phase": "input", "first": 0, "last": 1, "fields": ["/battle_tick"]})
        self.trace["observations"].extend(
            {"domain": "pause", "phase": "input", "tick": tick, "values": {"battle_tick": 2}}
            for tick in (0, 1))
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        self.assertEqual(self.compare()[0], 0)

        self.trace["observations"].pop()
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("incomplete terminal observation window for pause", report["checks"][0]["reason"])

    def test_rejects_same_dropped_tick_on_both_sides(self):
        self.trace["observations"].pop(1)
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("missing observation tick", report["checks"][0]["reason"])

    def test_rejects_missing_guard_raw_artifact_as_unverifiable(self):
        self.plan["checks"][0]["artifacts"] = [{"name": "pcm", "mode": "sha256"}]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("pcm", report["checks"][0]["reason"])

    def test_rejects_repeated_ticks(self):
        self.trace["observations"].insert(1, self.trace["observations"][0])
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("repeated", report["checks"][0]["reason"])

    def test_missing_required_field_is_unverifiable(self):
        del self.trace["observations"][1]["values"]["cancel"]
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("required field /cancel", report["checks"][0]["reason"])

    def test_one_world_box_edge_change_identifies_first_tick(self):
        self.trace["observations"][1]["values"]["p1"]["box"][3] += 1
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["tick"], 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["field"], "/p1/box")

    def fighter_box_traces(self):
        self.plan["checks"][0]["windows"] = [
            {"domain": "battle", "phase": "hit-check", "first": 0, "last": 2, "fighter_boxes": True}
        ]
        reference = {"origin": [10, 20], "scale": [-2, 3], "facing": -1, "angle": 90,
                     "attack": [[-2, -1, 4, 2]], "hurt": None}
        candidate = {"origin": [10, 20], "world_attack": [{"left": 4, "top": 16, "right": 13, "bottom": 28}],
                     "world_hurt": []}
        traces = []
        for pose in (reference, candidate):
            trace = {**self.trace, "observations": [
                {"domain": "battle", "phase": "hit-check", "tick": tick,
                 "values": {"players": [None, None], "partners": [{"slot": 4, "sample": deepcopy(pose)}]}}
                for tick in range(3)
            ]}
            traces.append(trace)
        return traces

    def test_hit_check_detects_a_single_helper_edge_by_instance_id(self):
        reference, candidate = self.fighter_box_traces()
        for trace in (reference, candidate):
            for row in trace["observations"]:
                pose = row["values"]["partners"].pop()["sample"]
                row["values"]["helpers"] = [{"id": 58, "sample": pose}, {"id": 59, "sample": deepcopy(pose)}]
        self.capture("reference", reference)
        self.capture("candidate", candidate)
        self.assertEqual(self.compare()[0], 0)
        candidate["observations"][1]["values"]["helpers"][1]["sample"]["world_attack"][0]["right"] += 1
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 1)
        first = report["checks"][0]["strict_first_difference"]
        self.assertEqual((1, "/fighter_boxes/helper:59/world_attack/0/right"), (first["tick"], first["field"]))

    def test_hit_check_projects_scaled_rotated_partner_box_from_reference_coordinates(self):
        reference, candidate = self.fighter_box_traces()
        box = candidate["observations"][1]["values"]["partners"][0]["sample"]["world_attack"][0]
        box["right"] += 0.00005
        self.capture("reference", reference)
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 0)
        self.assertEqual(report["checks"][0]["measurements"][0]["fighter_boxes"]["absolute_precision"], 0.0001)

        box["right"] += 0.001
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 1)
        difference = report["checks"][0]["strict_first_difference"]
        self.assertEqual((difference["tick"], difference["field"]), (1, "/fighter_boxes/4/world_attack/0/right"))
        self.assertAlmostEqual(difference["reference"], 13)
        self.assertEqual(difference["candidate"], box["right"])

    def test_hit_check_requires_complete_box_evidence_from_both_engines(self):
        reference, candidate = self.fighter_box_traces()
        for trace in (reference, candidate):
            trace["observations"].pop(1)
        self.capture("reference", reference)
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("missing observation tick in battle/hit-check", report["checks"][0]["reason"])

        reference, candidate = self.fighter_box_traces()
        del candidate["observations"][1]["values"]["partners"][0]["sample"]["world_attack"][0]["right"]
        self.capture("reference", reference)
        self.capture("candidate", candidate)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("candidate.hit-check.slot[4].world_attack[0]", report["checks"][0]["reason"])

    def test_cancel_boolean_cannot_equal_the_number_one(self):
        self.trace["observations"][1]["values"]["cancel"] = 1
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["field"], "/cancel")

    def test_last_frame_cancel_flip_is_not_forgiven_by_timing_window(self):
        self.trace["observations"][1]["values"]["cancel"] = False
        self.capture("candidate", self.trace)
        self.plan["checks"][0]["events"] = [
            {"domain": "battle", "phase": "end", "first": 0, "last": 2, "tolerance": {"impact": 2}},
        ]
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["reference"], True)

    def compare_event_offset(self, offset, *, exact=False):
        self.scenario["limits"]["battle"] = 5
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.trace["observations"].extend({**self.trace["observations"][-1], "tick": tick} for tick in (3, 4))
        self.trace["events"] = [{"domain": "battle", "phase": "end", "tick": 1, "key": "impact",
                                 "values": {"target": 2, "damage": 45}}]
        self.capture("reference", self.trace)
        self.trace["events"][0]["tick"] += offset
        self.capture("candidate", self.trace)
        self.plan["checks"][0]["windows"][0]["last"] = 4
        self.plan["checks"][0]["events"] = [
            {"domain": "battle", "phase": "end", "first": 0, "last": 4, "required": ["impact"],
             "tolerance": {} if exact else {"impact": 2}},
        ]
        self.plan["checks"][0]["exact"] = exact
        return self.compare()

    def test_declared_two_tick_offset_reports_both_values_and_strict_difference(self):
        code, report = self.compare_event_offset(2)
        self.assertEqual(code, 0)
        check, = report["checks"]
        self.assertEqual(check["verdict"], "pass-with-timing-difference")
        self.assertEqual(check["strict_first_difference"]["reference"], 1)
        self.assertEqual(check["strict_first_difference"]["candidate"], 3)
        self.assertEqual(check["timing_differences"][0]["delta"], 2)

    def test_three_tick_offset_is_behavior_difference(self):
        code, report = self.compare_event_offset(3)
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["verdict"], "behavior-difference")

    def test_frozen_exact_regression_fails_with_one_tick_offset(self):
        code, report = self.compare_event_offset(1, exact=True)
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["candidate"], 2)

    def test_missing_late_event_does_not_hide_first_sound_delay_or_its_sampled_inputs(self):
        self.scenario["limits"]["battle"] = 4
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.trace["observations"].append({**self.trace["observations"][-1], "tick": 3})
        self.trace["observations"].append({"domain": "battle", "phase": "input", "tick": 1,
                                           "values": {"input": [128, 16]}})
        self.trace["events"] = [
            {"domain": "battle", "phase": "end", "tick": tick, "key": key, "values": {"channel": 2}}
            for tick, key in ((1, "impact-sound"), (3, "finish"))
        ]
        check = self.plan["checks"][0]
        check.update(assertion="T66-A03", case="one-tick-sound", exact=True,
                     events=[{"domain": "battle", "phase": "end", "first": 0, "last": 3,
                              "required": ["impact-sound", "finish"]}])
        self.capture("reference", self.trace)
        changed = deepcopy(self.trace)
        changed["events"][0]["tick"] = 2
        changed["events"].pop()
        changed["observations"][-1]["values"]["input"] = [64, 32]
        self.capture("candidate", changed)
        code, report = self.compare()
        self.assertEqual(code, 1)
        first = report["checks"][0]["strict_first_difference"]
        self.assertEqual((first["tick"], first["field"], first["candidate"]), (1, "event impact-sound tick", 2))
        inputs = first["sampled_inputs"]
        self.assertEqual(inputs["reference"], {"phase": "input", "tick": 1, "input": [128, 16]})
        self.assertEqual(inputs["candidate"], {"phase": "input", "tick": 1, "input": [64, 32]})
        self.capture("candidate", self.trace)
        self.assertEqual(self.compare()[0], 0)

    def test_first_bad_portrait_palette_reports_real_input_without_inventing_the_other(self):
        for row in self.trace["observations"]:
            row["values"]["portrait"] = {"sprite": [9000, 1], "palette": 3}
        self.trace["observations"][1]["values"]["input"] = [16, 2]
        self.capture("reference", self.trace)
        changed = deepcopy(self.trace)
        changed["observations"][1]["values"]["portrait"]["palette"] = 4
        del changed["observations"][1]["values"]["input"]
        self.capture("candidate", changed)
        check = self.plan["checks"][0]
        check.update(assertion="T66-A03", case="portrait-palette")
        check["windows"][0]["fields"] = ["/portrait/sprite", "/portrait/palette"]
        code, report = self.compare()
        self.assertEqual(code, 1)
        first = report["checks"][0]["strict_first_difference"]
        self.assertEqual((first["tick"], first["field"]), (1, "/portrait/palette"))
        self.assertEqual(first["sampled_inputs"]["reference"], {"phase": "end", "tick": 1, "input": [16, 2]})
        self.assertIsNone(first["sampled_inputs"]["candidate"])
        self.capture("candidate", self.trace)
        self.assertEqual(self.compare()[0], 0)

    def test_missing_independent_member_names_the_asset_and_can_be_restored(self):
        member = "chars/controlled/portrait.sff"
        for role in ("reference", "candidate"):
            self.capture(role, self.trace, artifacts={member: self.write(role + ".sff", {"entry": [9000, 1]})})
        check = self.plan["checks"][0]
        check.update(assertion="T66-A03", case="missing-resource",
                     artifacts=[{"name": member, "mode": "sha256", "independent": True}])
        self.assertEqual(self.compare()[0], 0)
        (self.root / "candidate.sff").unlink()
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn(member, report["checks"][0]["reason"])
        self.write("candidate.sff", {"entry": [9000, 1]})
        self.assertEqual(self.compare()[0], 0)

    def test_rejects_wrong_platform_capture_and_tampered_trace(self):
        self.capture("candidate", self.trace, identity_change={"platform": "macos-arm64"})
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("identity", report["checks"][0]["reason"])
        self.capture("candidate", self.trace)
        self.write("candidate-trace.json", {"schema": 1})
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("SHA-256 mismatch", report["checks"][0]["reason"])

    def test_artifact_and_frame_assertions_reuse_same_raw_capture(self):
        for role in ("reference", "candidate"):
            self.capture(role, self.trace, artifacts={"audio": self.write(f"{role}-audio.json", {"samples": [0, 1], "rate": 48000})})
        self.plan["checks"].append({"assertion": "T67-A04", "case": "audio",
                                    "artifacts": [{"name": "audio", "mode": "json", "fields": ["/rate", "/samples"]}]})
        code, report = self.compare()
        self.assertEqual(code, 0)
        self.assertEqual([item["verdict"] for item in report["checks"]], ["pass", "pass"])

    def png(self, name, *, size=(3, 2), changed=False, note=None, mode="RGB"):
        from PIL import Image, PngImagePlugin
        color = (12, 23, 34, 255) if mode == "RGBA" else (12, 23, 34)
        image = Image.new(mode, size, color)
        if changed:
            image.putpixel((1, 1), (12, 23, 35))
        metadata = PngImagePlugin.PngInfo()
        if note:
            metadata.add_text("renderer", note)
        path = self.root / name
        image.save(path, pnginfo=metadata)
        return {"path": name, "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}

    def png_plan(self, reference, candidate):
        self.capture("reference", self.trace, artifacts={"frame": reference})
        self.capture("candidate", self.trace, artifacts={"frame": candidate})
        self.plan["checks"][0]["artifacts"] = [{"name": "frame", "mode": "png-pixels"}]

    @unittest.skipUnless(find_spec("PIL"), "Pillow required for PNG pixel comparisons")
    def test_png_exact_samples_ignore_container_metadata_and_opaque_alpha(self):
        before = self.png("reference.png", note="opengl")
        after = self.png("candidate.png", note="godot", mode="RGBA")
        self.assertNotEqual(before["sha256"], after["sha256"])
        self.png_plan(before, after)
        code, report = self.compare()
        self.assertEqual(code, 0)
        checks = report["checks"][0]["measurements"][-1]
        self.assertTrue(checks["independent"])
        self.assertEqual(checks["measurements"]["reference"]["size"], [3, 2])
        self.assertEqual(checks["measurements"]["reference"], checks["measurements"]["candidate"])

    @unittest.skipUnless(find_spec("PIL"), "Pillow required for PNG pixel comparisons")
    def test_png_reports_the_first_changed_pixel_and_dimensions(self):
        before = self.png("reference.png")
        self.png_plan(before, self.png("candidate.png", changed=True))
        code, report = self.compare()
        self.assertEqual(code, 1)
        diff = report["checks"][0]["strict_first_difference"]
        self.assertEqual(diff["field"], "/pixels/1/1")
        self.assertEqual(diff["reference"], [12, 23, 34, 255])
        self.assertEqual(diff["candidate"], [12, 23, 35, 255])
        self.png_plan(before, self.png("candidate.png", size=(4, 2)))
        code, report = self.compare()
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["strict_first_difference"]["field"], "/size")

    @unittest.skipUnless(find_spec("PIL"), "Pillow required for PNG pixel comparisons")
    def test_png_rejects_aliased_or_corrupt_capture(self):
        before = self.png("reference.png")
        self.png_plan(before, before)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("independent reference and candidate files", report["checks"][0]["reason"])
        path = self.root / "candidate.png"
        raw = (self.root / "reference.png").read_bytes()[:-5]
        path.write_bytes(raw)
        self.png_plan(before, {"path": path.name, "sha256": hashlib.sha256(raw).hexdigest()})
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("candidate", report["checks"][0]["reason"])
        self.assertIn("PNG", report["checks"][0]["reason"])

    def test_interval_requires_independent_physical_observations(self):
        physical = self.write("original-probe.json", {"ms": [12, 13]})
        for role in ("reference", "candidate"):
            self.capture(role, self.trace, artifacts={"delay": physical})
        self.plan["checks"][0]["artifacts"] = [
            {"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}
        ]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("independent reference and candidate files", report["checks"][0]["reason"])

    def test_independent_artifact_rejects_a_shared_hard_link_but_allows_equal_bytes(self):
        reference = self.write("reference-cue.json", {"pcm": [1, 2]})
        try:
            os.link(self.root / "reference-cue.json", self.root / "candidate-cue.json")
        except OSError:
            self.skipTest("hard links unavailable on the evidence filesystem")
        candidate = {**reference, "path": "candidate-cue.json"}
        self.capture("reference", self.trace, artifacts={"pcm": reference})
        self.capture("candidate", self.trace, artifacts={"pcm": candidate})
        self.plan["checks"][0]["artifacts"] = [{"name": "pcm", "mode": "sha256", "independent": True}]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("independent reference and candidate files", report["checks"][0]["reason"])
        (self.root / "candidate-cue.json").unlink()
        self.write("candidate-cue.json", {"pcm": [1, 2]})
        code, report = self.compare()
        self.assertEqual(code, 0)
        self.assertTrue(report["checks"][0]["measurements"][-1]["independent"])

    def test_shared_assets_are_not_claimed_as_independent_capture(self):
        material = self.write("shared-asset.json", {"sha256-of-contents": "sample"})
        for role in ("reference", "candidate"):
            self.capture(role, self.trace, artifacts={"asset": material})
        self.plan["checks"][0]["artifacts"] = [{"name": "asset", "mode": "sha256"}]
        code, report = self.compare()
        self.assertEqual(code, 0)
        self.assertFalse(report["checks"][0]["measurements"][-1]["independent"])

    def test_missing_physical_delay_preserves_completed_logic_and_blocks_release(self):
        self.capture("reference", self.trace, artifacts={"delay": self.write("reference-delay.json", {"ms": [12, 13]})})
        # Both trace captures are present, but only the reference has a physical timing measurement.
        self.capture("candidate", self.trace)
        case = "parity-missing-physical-delay"
        self.plan["checks"].append({
            "assertion": "T67-A04", "case": case,
            "artifacts": [{"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}],
        })
        code, comparison = self.compare()
        self.assertEqual(code, 2)
        verdicts = {x["case"]: x for x in comparison["checks"]}
        self.assertEqual(verdicts["strike"]["verdict"], "pass")
        self.assertEqual(verdicts[case]["verdict"], "unverifiable")
        self.assertIn("artifact delay (candidate)", verdicts[case]["reason"])
        frozen = {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": self.plan["candidate"]["identity"],
            "requirements": [{"assertion": "T67-A02", "cases": ["strike"]},
                             {"assertion": "T67-A04", "cases": [case]}],
            "comparisons": [self.write("registered-comparison.json", self.plan)],
        }
        for options in ((), ("--windows-release",)):
            code, report = self.execute("summarize", "summary.json", frozen, *options)
            self.assertEqual(code, 2)
            if options:
                self.assertFalse(report["windows_release_ready"])
            rows = {x["assertion"]: x for x in report["checks"]}
            self.assertEqual(rows["T67-A02"]["cases"]["strike"]["verdict"], "pass")
            self.assertEqual(rows["T67-A04"]["cases"][case]["verdict"], "unverifiable")
            self.assertIn("artifact delay (candidate)", rows["T67-A04"]["cases"][case]["reason"])

    def test_device_measurement_crossing_threshold_stays_unverifiable(self):
        for role, bounds in (("reference", [10, 12]), ("candidate", [12, 15])):
            self.capture(role, self.trace, artifacts={"delay": self.write(f"{role}-delay.json", {"ms": bounds})})
        self.plan["checks"][0]["artifacts"] = [
            {"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}
        ]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("crosses the allowed threshold", report["checks"][0]["reason"])

    def test_device_measurement_rejects_numbers_that_overflow_float_conversion(self):
        for role, bounds in (("reference", [10, 12]), ("candidate", [10 ** 400, 10 ** 401])):
            self.capture(role, self.trace, artifacts={"delay": self.write(f"{role}-delay.json", {"ms": bounds})})
        artifact = {"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}
        self.plan["checks"][0]["artifacts"] = [artifact]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("expected finite ordered measurement bounds", report["checks"][0]["reason"])
        artifact["max_difference"] = 10 ** 400
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("expected a nonnegative finite interval threshold", report["checks"][0]["reason"])

    def test_device_measurement_rejects_nonfinite_difference_from_finite_bounds(self):
        for role, bounds in (("reference", [-1e308, -1e308]), ("candidate", [1e308, 1e308])):
            self.capture(role, self.trace, artifacts={"delay": self.write(f"{role}-delay.json", {"ms": bounds})})
        self.plan["checks"][0]["artifacts"] = [
            {"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}
        ]
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("measurement difference exceeds the finite numeric range", report["checks"][0]["reason"])

    def test_device_measurement_reports_observed_intervals(self):
        for role, bounds in (("reference", [12, 13]), ("candidate", [13, 14])):
            self.capture(role, self.trace, artifacts={"delay": self.write(f"{role}-delay.json", {"ms": bounds})})
        self.plan["checks"][0]["artifacts"] = [
            {"name": "delay", "mode": "interval", "field": "/ms", "max_difference": 3}
        ]
        code, report = self.compare()
        self.assertEqual(code, 0)
        observed = report["checks"][0]["measurements"][-1]["measurements"]
        self.assertEqual(observed["difference_interval"], [0, 2])
        self.assertEqual(observed["candidate"], [13, 14])

    def test_record_references_real_files_and_exact_command(self):
        capture_path = self.root / "new-capture.json"
        result = subprocess.run([
            sys.executable, "-B", str(SCRIPT), "record", str(self.root / "scenario.json"),
            "--role", "candidate", "--platform", "windows-x64", "--build", "candidate",
            "--installation", str(self.root / "candidate-installation.json"),
            "--trace", str(self.root / "candidate-trace.json"), "--output", str(capture_path),
            "--command", "example-adapter.exe", "--godot", "--", "--input=some tape.json",
        ], capture_output=True, text=True, check=False)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        run = json.loads(capture_path.read_bytes())
        self.assertEqual(run["command"], ["example-adapter.exe", "--godot", "--", "--input=some tape.json"])
        self.plan["candidate"]["capture"] = self.write("verified-capture.json", run)
        self.assertEqual(self.compare()[0], 0)

    def test_linux_record_and_compare_do_not_qualify_for_windows_release(self):
        linux = {"platform": "linux-x64", "architecture": "x64"}
        for role in ("reference", "candidate"):
            capture_path = self.root / f"{role}-linux.json"
            result = subprocess.run([
                sys.executable, "-B", str(SCRIPT), "record", str(self.root / "scenario.json"),
                "--role", role, "--platform", "linux-x64", "--build", role,
                "--installation", str(self.root / f"{role}-installation.json"),
                "--trace", str(self.root / f"{role}-trace.json"), "--output", str(capture_path),
                "--command", "./test-adapter", role,
            ], capture_output=True, text=True, check=False)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            capture = json.loads(capture_path.read_bytes())
            self.assertEqual(capture["identity"], self.plan[role]["identity"] | linux)
            self.plan[role] = {"identity": capture["identity"], "capture": self.write(capture_path.name, capture)}

        code, report = self.compare()
        self.assertEqual(code, 0, report["checks"])
        self.assertEqual(report["checks"][0]["verdict"], "pass")
        comparison = self.write("linux-comparison.json", self.plan)
        code, report = self.execute("summarize", "linux-summary.json", {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": self.plan["candidate"]["identity"],
            "requirements": [{"assertion": "T67-A02", "cases": ["strike"]}],
            "comparisons": [comparison],
        }, "--windows-release")
        self.assertEqual(code, 2)
        self.assertIn("requires native Windows x64", report["checks"][0]["reason"])
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("target platform or architecture differs", report["checks"][0]["reason"])

    def test_original_and_candidate_cannot_reuse_one_trace_file(self):
        original = json.loads((self.root / "reference.json").read_bytes())
        candidate = json.loads((self.root / "candidate.json").read_bytes())
        candidate["trace"] = original["trace"]
        self.plan["candidate"]["capture"] = self.write("candidate.json", candidate)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("independent trace files", report["checks"][0]["reason"])

    def test_partial_capture_cannot_pass_a_prefix(self):
        self.scenario.update(entry="game", stop={"domain": "battle", "event": "match-complete"})
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["checks"][0]["events"] = [{"domain": "battle", "phase": "end", "first": 0, "last": 2,
                                            "required": ["battle-start", "match-complete"]}]
        opening = {"domain": "battle", "phase": "end", "tick": 0, "key": "battle-start", "values": {}}
        settlement = {**opening, "tick": 2, "key": "match-complete"}
        self.capture("reference", {**self.trace, "events": [opening, settlement]})
        self.trace["completion"] = "timeout"
        self.trace["events"] = [{**opening, "tick": 1}]
        self.trace["observations"].pop()
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        check, = report["checks"]
        self.assertEqual(check["verdict"], "unverifiable")
        self.assertIn("timeout", check["reason"])
        self.assertEqual(report["capture_completion"], {"reference": "complete", "candidate": "timeout"})
        observations, = check["observed_events"]
        self.assertEqual(observations["reference"], [opening, settlement])
        self.assertEqual(observations["candidate"], self.trace["events"])

    def test_game_stop_requires_observed_terminal_event(self):
        self.scenario["entry"] = "game"
        self.scenario["stop"] = {"domain": "battle", "event": "match-complete"}
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("completion event 'match-complete' is missing", report["checks"][0]["reason"])

    def test_game_can_freeze_postmatch_input_on_an_independent_clock(self):
        self.scenario["entry"] = "game"
        self.scenario["limits"].update(ui=2, postmatch=2)
        self.scenario["input"].append({"domain": "postmatch", "tick": 1, "players": [1024, 0]})
        self.scenario["stop"] = {"domain": "postmatch", "event": "continue-open"}
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        self.plan["checks"][0]["windows"].append({"domain": "postmatch", "phase": "input", "first": 0,
                                                  "last": 1, "fields": ["/stage", "/input"]})
        self.trace["observations"] += [
            {"domain": "postmatch", "phase": "input", "tick": tick,
             "values": {"stage": stage, "input": buttons}}
            for tick, (stage, buttons) in enumerate((("victory", [0, 0]), ("continue", [1024, 0])))
        ]
        self.trace["events"] = [{"domain": "postmatch", "phase": "input", "tick": 1, "key": "continue-open",
                                 "values": {"stage": "continue"}}]
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        self.assertEqual(self.compare()[0], 0)

        self.trace["observations"][-1]["values"]["input"] = [0, 0]
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 1)
        first = report["checks"][0]["strict_first_difference"]
        self.assertEqual((first["domain"], first["tick"], first["field"]), ("postmatch", 1, "/input"))

    def test_fixed_game_window_requires_the_declared_terminal_sample(self):
        self.scenario.update(entry="game", stop={"domain": "battle", "tick": 2})
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        self.assertEqual(self.compare()[0], 0)

        self.trace["observations"].pop(1)
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("terminal observation window", report["checks"][0]["reason"])

    def test_startup_ui_stop_requires_the_refresh_even_when_both_input_tapes_are_complete(self):
        self.scenario.update(entry="game", ui_from_startup=True, stop={"domain": "ui", "tick": 1})
        self.scenario["limits"]["ui"] = 2
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        for tick in range(2):
            for phase in ("input", "end"):
                self.trace["observations"].append({"domain": "ui", "phase": phase, "tick": tick,
                                                   "values": {"input": [0, 0]}})
        for role in ("reference", "candidate"):
            self.capture(role, self.trace)
        self.assertEqual(self.compare()[0], 0)
        self.trace["observations"].pop()
        self.capture("candidate", self.trace)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("ui/end through tick 1", report["checks"][0]["reason"])

    def test_windows_release_rejects_a_green_single_case(self):
        if not SCRIPT.resolve().parents[1].joinpath(".scratch", "ikemen-godot-port", "issues").is_dir():
            self.skipTest("release check needs the repository ticket scope")
        self.plan["checks"][0]["case"] = "trace-only-control"
        comparison = self.write("comparison.json", self.plan)
        code, report = self.execute("summarize", "summary.json", {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": self.plan["candidate"]["identity"],
            "requirements": [{"assertion": "T67-A02", "cases": ["trace-only-control"]}],
            "comparisons": [comparison],
        }, "--windows-release")
        self.assertEqual(code, 2)
        self.assertFalse(report["windows_release_ready"])
        reported = {item["assertion"]: item for item in report["checks"]}
        self.assertEqual(reported["T67-A02"]["verdict"], "unverifiable")
        self.assertEqual(reported["T67-A02"]["cases"]["trace-only-control"]["verdict"], "pass")
        self.assertEqual(reported["T67-A02"]["cases"]["parity-known-good"]["verdict"], "unverifiable")
        self.assertEqual(reported["T67-A02"]["cases"]["parity-missing-tick-both-sides"]["verdict"], "unverifiable")
        self.assertEqual(reported["T68-A02"]["cases"]["reference-headless-stock-arcade-full"]["verdict"], "unverifiable")
        self.assertEqual(reported["T60-A06"]["verdict"], "unverifiable")
        self.assertNotIn("T32-A01", reported)
        self.assertRegex(report["windows_release_case_map_sha256"], r"^[0-9a-f]{64}$")

    def summary(self, cases, *, frozen_candidate=None):
        comparison = self.write("comparison.json", self.plan)
        return self.execute("summarize", "summary.json", {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": frozen_candidate or self.plan["candidate"]["identity"],
            "requirements": [{"assertion": "T67-A02", "cases": cases}],
            "comparisons": [comparison],
        })

    def test_summary_deduplicates_assertions_and_recomputes_old_capture(self):
        self.plan["checks"].append({**self.plan["checks"][0], "case": "blocked"})
        code, report = self.summary(["strike", "blocked"])
        self.assertEqual(code, 0)
        self.assertEqual(report["checks"][0]["verdict"], "pass")
        self.assertEqual(len(report["checks"]), 1)
        self.write("candidate-trace.json", {"schema": 1})
        code, report = self.summary(["strike", "blocked"])
        self.assertEqual(code, 2)
        self.assertEqual(report["checks"][0]["verdict"], "unverifiable")

    def test_summary_reports_missing_branch_and_rejects_another_installation(self):
        code, report = self.summary(["strike", "blocked"])
        self.assertEqual(code, 2)
        self.assertEqual(report["checks"][0]["cases"]["blocked"]["verdict"], "unverifiable")
        frozen = {**self.plan["candidate"]["identity"], "installation_sha256": "0" * 64}
        code, report = self.summary(["strike"], frozen_candidate=frozen)
        self.assertEqual(code, 2)
        self.assertIn("candidate", report["checks"][0]["cases"]["strike"]["reason"])

    def set_public_arguments(self, public, reference, candidate):
        self.scenario["arguments"] = public
        self.plan["scenario"] = self.write("scenario.json", self.scenario)
        for role, command in (("reference", reference), ("candidate", candidate)):
            self.capture(role, self.trace)
            capture = json.loads((self.root / f"{role}.json").read_bytes())
            capture["command"] = command
            self.plan[role]["capture"] = self.write(f"{role}.json", capture)

    def test_scenario_public_argument_order_is_checked_after_launcher_options(self):
        self.set_public_arguments(
            ["-windowed", "-config", "reference/config.ini"],
            ["original.exe", "-windowed", "-config", "reference/config.ini"],
            ["Ikemen.exe", "--godot", "--headless", "--", "-config", "reference/config.ini", "-windowed"],
        )
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("candidate.command", report["checks"][0]["reason"])

    def test_scenario_public_arguments_allow_launcher_and_content_options(self):
        self.set_public_arguments(
            ["-windowed", "-config", "reference/config.ini"],
            ["original.exe", "-windowed", "-config", "reference/config.ini", "-log", "match.log"],
            ["Ikemen.exe", "--godot", "--headless", "--", "-windowed", "-config", "reference/config.ini", "-p1", "authors/fixture.def"],
        )
        self.assertEqual(self.compare()[0], 0)

    def test_record_rejects_combat_parameters_even_with_default_adapter(self):
        options = ["--role", "candidate", "--platform", "windows-x64", "--build", "candidate",
                   "--installation", str(self.root / "candidate-installation.json"),
                   "--trace", str(self.root / "candidate-trace.json")]
        command = ["dotnet", "MatchTrace.dll", "--scenario", "scenario.json"]
        for adapter in ([], ["--adapter", "matchtrace"]):
            with self.subTest(adapter=adapter):
                def record(extra):
                    return self.execute("record", "scenario.json", self.scenario, *options, *adapter,
                                        "--command", *command, *extra)
                self.assertEqual(record([])[0], 0)
                code, result = record(["--combat-parameters", "local.json"])
                self.assertEqual(code, 2)
                self.assertIn("candidate.command: --combat-parameters", result["checks"][0]["reason"])

    def test_recompute_rejects_tuned_capture_for_either_role(self):
        for role, adapter, command in (
            ("candidate", "matchtrace", ["dotnet", "MatchTrace.dll", "--scenario", "scenario.json"]),
            ("candidate", None, ["MatchTrace.exe", "--scenario", "scenario.json"]),
            ("reference", "native", ["game.exe", "--", "-nojoy"]),
        ):
            with self.subTest(role=role, adapter=adapter):
                self.capture(role, self.trace)
                path = self.root / f"{role}.json"
                capture = json.loads(path.read_bytes())
                if adapter:
                    capture["adapter"] = adapter
                for injected in (["--combat-parameters", "local.json"], ["--combat-parameters=local.json"], []):
                    capture["command"] = command[:1] + injected + command[1:] if "--" in command else command + injected
                    self.plan[role]["capture"] = self.write(path.name, capture)
                    code, report = self.compare()
                    self.assertEqual(code, 2 if injected else 0)
                    if injected:
                        self.assertEqual(report["checks"][0]["verdict"], "unverifiable")
                        self.assertIn(f"{role}.command: --combat-parameters", report["checks"][0]["reason"])
                    code, summary = self.summary(["strike"])
                    self.assertEqual(code, 2 if injected else 0)
                    self.assertEqual(summary["checks"][0]["cases"]["strike"]["verdict"],
                                     "unverifiable" if injected else "pass")

    def test_matchtrace_adapter_checks_translated_configs(self):
        self.set_public_arguments(
            ["-windowed", "-nojoy", "-config", "reference/config.ini"],
            ["original.exe", "-windowed", "-nojoy", "-config", "reference/config.ini"],
            ["dotnet.exe", "MatchTrace.dll", "--scenario", "scene.json", "--config", "reference/config.ini"],
        )
        path = self.root / "candidate.json"
        capture = json.loads(path.read_bytes())
        capture["adapter"] = "matchtrace"
        self.plan["candidate"]["capture"] = self.write(path.name, capture)
        self.assertEqual(self.compare()[0], 0)
        capture["command"][-1] = "other/config.ini"
        self.plan["candidate"]["capture"] = self.write(path.name, capture)
        code, report = self.compare()
        self.assertEqual(code, 2)
        self.assertIn("missing ordered scenario arguments", report["checks"][0]["reason"])

    def test_windows_release_matchtrace_requires_the_installed_core_and_same_trace(self):
        self.plan["checks"][0]["case"] = "trace-only-control"
        candidate_path = self.root / "candidate.json"
        candidate = json.loads(candidate_path.read_bytes())
        core_sha = "1" * 64
        candidate["installation"] = self.write("candidate-installation.json", [
            {"path": "data_game_windows_x86_64/Ikemen.Core.dll", "sha256": core_sha, "bytes": 10},
        ])
        candidate["identity"]["installation_sha256"] = candidate["installation"]["sha256"]
        candidate["adapter"] = "matchtrace"
        candidate["command"] = ["dotnet.exe", "MatchTrace.dll", "--scenario", "scene.json"]
        self.plan["candidate"]["identity"] = candidate["identity"]
        baseline = {
            "assembly": r"E:\acceptance\adapter\Ikemen.Core.dll",
            "sha256": core_sha,
            "trace_sha256": candidate["trace"]["sha256"],
        }
        for name, binding, verdict in (
            ("missing", None, "unverifiable"),
            ("wrong assembly", {**baseline, "sha256": "2" * 64}, "unverifiable"),
            ("wrong trace", {**baseline, "trace_sha256": "3" * 64}, "unverifiable"),
            ("frozen core", baseline, "pass"),
        ):
            with self.subTest(name=name):
                candidate["artifacts"] = {} if binding is None else {
                    "loaded_core": self.write("loaded-core.json", binding)
                }
                self.plan["candidate"]["capture"] = self.write(candidate_path.name, candidate)
                _, report = self.execute("summarize", "summary.json", {
                    "schema": 1, "reference": self.plan["reference"]["identity"],
                    "candidate": candidate["identity"], "requirements": [{"assertion": "T67-A02", "cases": ["trace-only-control"]}],
                    "comparisons": [self.write("comparison.json", self.plan)],
                }, "--windows-release")
                check = next(row for row in report["checks"] if row["assertion"] == "T67-A02")
                case = check["cases"]["trace-only-control"]
                self.assertEqual(case["verdict"], verdict)
                if verdict == "unverifiable":
                    self.assertIn("candidate loaded_core", case["reason"])

    def test_release_summary_preserves_pass_failure_gap_and_evidenced_exclusion(self):
        if not SCRIPT.resolve().parents[1].joinpath(".scratch", "ikemen-godot-port", "issues").is_dir():
            self.skipTest("release check needs the repository ticket scope")
        # All results are ratios of actual recomputed controlled inputs, not
        # hand-written verdict fields in the release definition.
        candidate = deepcopy(self.trace)
        candidate["observations"][-1]["values"]["cancel"] = True
        self.capture("candidate", candidate)
        window = self.plan["checks"][0]["windows"][0]
        self.plan["checks"] = [
            {"assertion": "T67-A01", "case": "controlled-match", "windows": [{**window, "fields": ["/p1/box"]}]},
            {"assertion": "T67-A02", "case": "controlled-last-cancel", "windows": [{**window, "fields": ["/cancel"]}]},
        ]
        comparison = self.write("comparison.json", self.plan)
        exclusion = self.write("exclusion.json", {"fixture": "not in this controlled scope"})
        frozen = {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": self.plan["candidate"]["identity"],
            "requirements": [
                {"assertion": "T67-A01", "cases": ["controlled-match"]},
                {"assertion": "T67-A02", "cases": ["controlled-last-cancel"]},
                {"assertion": "T67-A04", "cases": ["not-recorded"]},
                {"assertion": "T39-A03", "excluded": {"reason": "controlled case has no physical device",
                                                      "evidence": exclusion}},
            ],
            "comparisons": [comparison],
        }
        _, scoped = self.execute("summarize", "summary.json", frozen)
        checks = {row["assertion"]: row for row in scoped["checks"]}
        self.assertEqual({key: row["verdict"] for key, row in checks.items()}, {
            "T67-A01": "pass", "T67-A02": "behavior-difference", "T67-A04": "unverifiable",
            "T39-A03": "not-applicable",
        })
        self.assertEqual(checks["T67-A01"]["cases"]["controlled-match"]["comparison"], comparison)
        self.assertEqual(checks["T67-A02"]["cases"]["controlled-last-cancel"]["strict_first_difference"]["tick"], 2)
        self.assertEqual(checks["T39-A03"]["exclusion"]["evidence"], exclusion)

        _, publication = self.execute("summarize", "release.json", frozen, "--windows-release")
        listed = {row["assertion"]: row for row in publication["checks"]}
        self.assertFalse(publication["windows_release_ready"])
        self.assertEqual(listed["T67-A01"]["cases"]["controlled-match"]["verdict"], "pass")
        self.assertEqual(listed["T67-A01"]["cases"]["parity-five-level-engine-and-game-scenarios"]["verdict"],
                         "unverifiable")
        self.assertEqual(listed["T67-A02"]["verdict"], "behavior-difference")

    def test_summary_cannot_exclude_a_supplied_behavior_failure(self):
        self.trace["observations"][1]["values"]["cancel"] = False
        self.capture("candidate", self.trace)
        comparison = self.write("comparison.json", self.plan)
        evidence = self.write("evidence.json", {"reason": "not supported by reference"})
        code, report = self.execute("summarize", "summary.json", {
            "schema": 1, "reference": self.plan["reference"]["identity"],
            "candidate": self.plan["candidate"]["identity"],
            "requirements": [{"assertion": "T67-A02",
                              "excluded": {"reason": "not listed", "evidence": evidence}}],
            "comparisons": [comparison],
        })
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["verdict"], "behavior-difference")

    def test_summary_cannot_hide_a_supplied_failing_branch(self):
        self.trace["observations"][1]["values"]["cancel"] = False
        self.capture("candidate", self.trace)
        self.plan["checks"][0]["case"] = "undeclared-guard"
        self.plan["checks"].append({"assertion": "T67-A02", "case": "strike",
                                    "windows": [{**self.plan["checks"][0]["windows"][0], "fields": ["/p1/box"]}]})
        code, report = self.summary(["strike"])
        self.assertEqual(code, 1)
        self.assertEqual(report["checks"][0]["verdict"], "behavior-difference")
        self.assertEqual(report["checks"][0]["supplied_failures"][0]["case"], "undeclared-guard")

    def test_reports_matching_trace_with_recomputable_provenance(self):
        code, report = self.compare()
        self.assertEqual(code, 0)
        check, = report["checks"]
        self.assertEqual(check["verdict"], "pass")
        self.assertEqual(check["assertion"], "T67-A02")
        self.assertEqual(check["case"], "strike")
        self.assertEqual(report["scenario"]["sha256"], self.plan["scenario"]["sha256"])
        self.assertEqual(report["candidate"]["identity"]["installation_sha256"],
                         self.plan["candidate"]["identity"]["installation_sha256"])
        self.assertEqual(report["candidate"]["trace"]["path"], "candidate-trace.json")


if __name__ == "__main__":
    unittest.main()
