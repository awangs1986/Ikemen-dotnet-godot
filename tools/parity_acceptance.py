#!/usr/bin/env python3
"""Recompute behavioral acceptance from pinned scenario and capture artifacts."""

import argparse
from bisect import bisect_left
from collections import defaultdict
import hashlib
from io import BytesIO
import json
import math
from pathlib import Path, PurePosixPath, PureWindowsPath
import re
import sys

from upstream_evidence import ARCHITECTURE, read_evidence, require_fields


# Capture support is broader than the release package inventory.
CAPTURE_ARCHITECTURE = {**ARCHITECTURE, "linux-x64": "x64"}

SCHEMA = 1
RULES_VERSION = 6
SUMMARY_RULES_VERSION = 14
TICKETS = Path(__file__).resolve().parents[1] / ".scratch" / "ikemen-godot-port" / "issues"
DOMAINS = ("battle", "ui", "postmatch", "pause")
BOX_EDGES = ("left", "top", "right", "bottom")
WORLD_BOX_PRECISION = 0.0001
PASS, TOLERATED, DIFFERENT, UNKNOWN = (
    "pass", "pass-with-timing-difference", "behavior-difference", "unverifiable"
)
EXCLUDED = "not-applicable"


def mapping(value, label):
    if not isinstance(value, dict):
        raise ValueError(f"{label}: expected a JSON object")
    return value


def items(value, label):
    if not isinstance(value, list):
        raise ValueError(f"{label}: expected a JSON array")
    return value


def nonempty(value, label):
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{label}: expected a nonempty string")
    return value


def integer(value, label, minimum=0):
    if type(value) is not int or value < minimum:
        raise ValueError(f"{label}: expected an integer >= {minimum}")
    return value


def decode(data, label):
    def unique_keys(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError(f"{label}: duplicate property {key}")
            result[key] = value
        return result

    def invalid(token):
        raise ValueError(f"{label}: non-JSON number {token}")

    try:
        result = json.loads(data, object_pairs_hook=unique_keys, parse_constant=invalid)
        # Reject non-finite values resulting from out-of-range JSON exponents.
        json.dumps(result, allow_nan=False)
    except (UnicodeError, ValueError, RecursionError) as error:
        raise ValueError(f"{label}: invalid JSON: {error}") from error
    return mapping(result, label)


def load(reference, root, label):
    return decode(read_evidence(reference, root, label), label)


def require_schema(document, label):
    if type(document.get("schema")) is not int or document["schema"] != SCHEMA:
        raise ValueError(f"{label}: expected schema {SCHEMA}")


def sha256(raw):
    return hashlib.sha256(raw).hexdigest()


def identity(value, label):
    value = mapping(value, label)
    nonempty(value.get("build"), f"{label}.build")
    digest = value.get("installation_sha256")
    if not isinstance(digest, str) or re.fullmatch(r"[0-9a-f]{64}", digest) is None:
        raise ValueError(f"{label}.installation_sha256: expected SHA-256")
    platform = nonempty(value.get("platform"), f"{label}.platform")
    if platform not in CAPTURE_ARCHITECTURE or value.get("architecture") != CAPTURE_ARCHITECTURE[platform]:
        raise ValueError(f"{label}: invalid platform or architecture")
    return value


def read_scenario(reference, root):
    scenario = load(reference, root, "scenario")
    require_schema(scenario, "scenario")
    nonempty(scenario.get("id"), "scenario.id")
    if scenario.get("entry") not in ("engine", "game"):
        raise ValueError("scenario.entry: expected engine or game")
    if "seed" in scenario:
        integer(scenario["seed"], "scenario.seed")
    for argument in items(scenario.get("arguments", []), "scenario.arguments"):
        nonempty(argument, "scenario argument")
    limits = mapping(scenario.get("limits"), "scenario.limits")
    if not {"battle", "ui"} <= limits.keys() <= set(DOMAINS):
        raise ValueError("scenario.limits: expected battle and ui counts with optional postmatch and pause counts")
    for value in limits.values():
        integer(value, "scenario limit")
    if not any(limits.values()):
        raise ValueError("scenario.limits: expected at least one active clock")
    ui_from_startup = scenario.get("ui_from_startup", False)
    if type(ui_from_startup) is not bool or ui_from_startup and (scenario["entry"] != "game" or not limits["ui"]):
        raise ValueError("scenario.ui_from_startup: expected a boolean for a game with an active UI clock")
    prevent_frame_skip = scenario.get("prevent_frame_skip", False)
    if type(prevent_frame_skip) is not bool or prevent_frame_skip and (
            not limits["battle"] or any(scenario.get(key) is not None for key in ("delay_input", "rollback_input"))):
        raise ValueError("scenario.prevent_frame_skip: expected a boolean for offline battle capture")
    for option in ("observe_helpers", "observe_damage", "observe_analog_input", "observe_camera"):
        enabled = scenario.get(option, False)
        if type(enabled) is not bool or enabled and not limits["battle"]:
            raise ValueError(f"scenario.{option}: expected a boolean for battle capture")
    observe_continue_credits = scenario.get("observe_continue_credits", False)
    if type(observe_continue_credits) is not bool or observe_continue_credits and (
            scenario["entry"] != "game" or limits.get("postmatch", 0) <= 0):
        raise ValueError("scenario.observe_continue_credits: expected a boolean for a game with an active postmatch clock")
    if limits.get("postmatch") and scenario["entry"] != "game":
        raise ValueError("scenario.limits.postmatch: requires a game scenario")
    if limits.get("pause") and (scenario["entry"] != "game" or not limits["battle"] or
                               any(scenario.get(key) is not None for key in ("delay_input", "rollback_input"))):
        raise ValueError("scenario.limits.pause: requires a local game with an active battle clock")
    seen = set()
    for frame in items(scenario.get("input"), "scenario.input"):
        frame = mapping(frame, "scenario input")
        domain = frame.get("domain")
        tick = integer(frame.get("tick"), "scenario input tick")
        if domain not in DOMAINS or tick >= limits.get(domain, 0) or (domain, tick) in seen:
            raise ValueError("scenario.input: invalid or repeated domain tick")
        seen.add((domain, tick))
        players = items(frame.get("players"), "scenario input players")
        if len(players) != 2 or any(integer(mask, "input mask") > 16383 for mask in players):
            raise ValueError("scenario.input: expected two 14-bit masks")
    for kind in ("delay_input", "rollback_input"):
        if scenario.get(kind) is None:
            continue
        label = f"scenario.{kind}"
        if scenario["entry"] != "game":
            raise ValueError(f"{label}: requires a game scenario")
        network_frames = set()
        for frame in items(scenario[kind], label):
            frame = mapping(frame, label)
            key = (integer(frame.get("phase"), f"{label} phase"), integer(frame.get("tick"), f"{label} tick"))
            players = items(frame.get("players"), f"{label} players")
            if key in network_frames or len(players) != 2 or any(integer(mask, f"{label} mask") > 16383 for mask in players):
                raise ValueError(f"{label}: expected unique phase ticks and two 14-bit masks")
            network_frames.add(key)
    if "stop" in scenario:
        stop = mapping(scenario["stop"], "scenario.stop")
        if stop.get("domain") not in DOMAINS or not limits.get(stop["domain"]):
            raise ValueError("scenario.stop: expected an active clock domain")
        if "tick" in stop:
            if "event" in stop or integer(stop["tick"], "scenario.stop.tick") >= limits[stop["domain"]]:
                raise ValueError("scenario.stop: expected one event or a tick within the active clock")
        else:
            nonempty(stop.get("event"), "scenario.stop.event")
    return scenario


def validate_raw(trace, scenario, label, *, reference=False):
    require_schema(trace, label)
    if "diagnostic_startup_clock_sha256" in trace:
        raise ValueError(f"{label}: diagnostic startup clock traces cannot serve as ordinary acceptance evidence")
    completion = trace.get("completion")
    if completion not in ("complete", "timeout", "early-exit"):
        raise ValueError(f"{label}: invalid capture completion ({completion!r})")
    observations = {}
    events = {}
    for field, store in (("observations", observations), ("events", events)):
        for raw in items(trace.get(field), f"{label}.{field}"):
            row = mapping(raw, f"{label}.{field} item")
            domain = row.get("domain")
            tick = integer(row.get("tick"), f"{label}.{field} tick")
            if domain not in DOMAINS or tick >= scenario["limits"].get(domain, 0):
                raise ValueError(f"{label}.{field}: invalid tick {tick} in domain {domain!r}")
            phase = nonempty(row.get("phase"), f"{label}.{field} phase")
            mapping(row.get("values"), f"{label}.{field} values")
            stream = store.setdefault((domain, phase), [])
            if field == "events":
                nonempty(row.get("key"), f"{label}.events key")
            if stream and (tick < stream[-1]["tick"] or field == "observations" and tick == stream[-1]["tick"]):
                raise ValueError(f"{label}.{field}: repeated or out-of-order tick {tick} in {domain}/{phase}")
            stream.append(row)
    if reference and scenario.get("prevent_frame_skip"):
        ticks = [row["tick"] for row in observations.get(("battle", "end"), [])]
        for phase in ("input", "collision"):
            rows = observations.get(("battle", phase), [])
            if not ticks or [row["tick"] for row in rows] != ticks or any(
                    row["values"].get("frame_skipped") is not False for row in rows):
                raise ValueError(f"{label}: battle/{phase} lacks a continuous record without frame skips")
    if scenario.get("observe_analog_input"):
        analog_rows = observations.get(("battle", "analog-input"), [])
        input_rows = observations.get(("battle", "input"), [])
        if [row["tick"] for row in analog_rows] != [row["tick"] for row in input_rows]:
            raise ValueError(f"{label}: battle/analog-input ticks differ from battle/input")
        for analog, digital in zip(analog_rows, input_rows, strict=True):
            values = analog["values"]
            players = items(values.get("players"), f"{label}.analog-input.players")
            offset = values.get("replay_frame_offset")
            if values.get("engine_tick") != digital["values"].get("engine_tick") or len(players) != 2:
                raise ValueError(f"{label}: battle/analog-input needs the same engine tick and two slots")
            if offset is not None and (type(offset) is not int or offset < 0):
                raise ValueError(f"{label}: invalid public replay frame offset")
            if any(slot is not None and (not isinstance(slot, list) or len(slot) != 6 or any(
                    type(axis) is not int or axis < -128 or axis > 127 for axis in slot)) for slot in players):
                raise ValueError(f"{label}: invalid signed six-axis slot")
    if scenario.get("observe_helpers"):
        validate_helper_samples(observations, label, reference)
    if scenario.get("observe_damage"):
        validate_damage_samples(observations, label, scenario, completion)
    if scenario.get("observe_camera"):
        validate_camera_samples(observations, label)
    stop = scenario.get("stop")
    if completion == "complete" and stop:
        domain = stop["domain"]
        if "tick" in stop:
            phases = ("end",) if domain == "battle" else ("input",)
            if domain == "ui" and scenario.get("ui_from_startup"):
                phases = ("input", "end")
            for phase in phases:
                stream = observations.get((domain, phase), [])
                if len(stream) != stop["tick"] + 1 or any(row["tick"] != tick for tick, row in enumerate(stream)):
                    raise ValueError(f"{label}: incomplete terminal observation window for {domain}/{phase} through tick {stop['tick']}")
        elif not any(event["key"] == stop["event"] for (clock, _), stream in events.items() if clock == domain
                     for event in stream):
            raise ValueError(f"{label}: completion event {stop['event']!r} is missing")
    return observations, events


def validate_camera_samples(observations, label):
    """Bind every camera read to the same committed engine tick, including round resets."""
    committed = observations.get(("battle", "end"), [])
    cameras = observations.get(("battle", "camera"), [])
    if not committed or len(committed) != len(cameras):
        raise ValueError(f"{label}: battle/camera needs one sample per committed frame")
    for frame, sample in zip(committed, cameras, strict=True):
        v = sample["values"]
        clock = integer(v.get("engine_tick"), f"{label}.camera.engine_tick")
        if frame["tick"] != sample["tick"] or clock != integer(frame["values"].get("engine_tick"), f"{label}.end.engine_tick"):
            raise ValueError(f"{label}: battle/camera tick mismatch at {sample['tick']}")
        for field, size in (("center", 2), ("viewport", 2), ("offset", 2), ("draw", 3),
                            ("scale", 1), ("base_scale", 1), ("anchor_y", 1)):
            values = [v.get(field)] if size == 1 else items(v.get(field), f"{label}.camera.{field}")
            if len(values) != size or any(type(x) not in (float, int) or not math.isfinite(x) for x in values):
                raise ValueError(f"{label}: invalid camera.{field} at {sample['tick']}")
        if min(v["scale"], v["base_scale"], v["draw"][2]) <= 0 or v["viewport"][0] >= v["viewport"][1]:
            raise ValueError(f"{label}: invalid camera projection at {sample['tick']}")


def validate_damage_samples(observations, label, scenario, completion):
    ends = observations.get(("battle", "end"), [])
    rows = observations.get(("battle", "damage"), [])
    count = len(ends)
    if completion == "complete" and scenario["entry"] == "engine" and not scenario.get("stop"):
        count = scenario["limits"]["battle"]
    ticks = list(range(count))
    if not ticks or [r["tick"] for r in ends] != ticks or [r["tick"] for r in rows] != ticks:
        raise ValueError(f"{label}: expected a damage sample for each battle tick")
    for row, end in zip(rows, ends):
        context = f"{label}: battle/damage at tick {row['tick']}"
        def validate_player(sample, fighter):
            mapping(sample, context)
            if (any(type(sample.get(k)) is not int for k in ("life", "pending_damage", "hit_damage", "guard_damage"))
                    or any(type(sample.get(k)) is not bool for k in ("guarded", "kill", "guard_ko", "alive"))):
                raise ValueError(f"{context}: missing or invalid fighter damage data")
            if (sample["life"], sample["guarded"]) != (fighter.get("life"), fighter.get("guarded")):
                raise ValueError(f"{context}: life or guard state differs from battle/end")
        roster = row["values"]
        players = items(roster.get("players"), context)
        end_players = items(end["values"].get("players"), context)
        if len(players) != 2 or len(end_players) != 2:
            raise ValueError(f"{context}: expected two primary slots")
        for sample, fighter in zip(players, end_players):
            validate_player(sample, mapping(fighter, context))
        partners = items(roster.get("partners"), context)
        end_partners = items(end["values"].get("partners"), context)
        slots = [integer(mapping(p, context).get("slot"), context, 3) for p in partners]
        if slots != sorted(set(slots)) or slots != [mapping(p, context).get("slot") for p in end_partners]:
            raise ValueError(f"{context}: partner slots differ from battle/end")
        for sample, fighter in zip(partners, end_partners):
            validate_player(sample.get("sample"), mapping(fighter.get("sample"), context))


def validate_helper_samples(observations, label, reference):
    ticks = [row["tick"] for row in observations.get(("battle", "end"), [])]
    if not ticks or ticks != list(range(len(ticks))):
        raise ValueError(f"{label}: expected continuous battle/end ticks for helper capture")
    streams = {}
    for phase in ("collision", "hit-check", "object-contacts", "helpers"):
        rows = observations.get(("battle", phase), [])
        if [row["tick"] for row in rows] != ticks:
            raise ValueError(f"{label}: missing continuous battle/{phase} for helper capture")
        streams[phase] = rows
    for tick in ticks:
        checked = streams["hit-check"][tick]["values"]
        helper_box_samples(checked.get("helpers"), reference, f"{label}.hit-check at tick {tick}")
        objects = items(streams["helpers"][tick]["values"].get("helpers"), f"{label}.helpers at {tick}")
        ids = set()
        for row in objects:
            helper = mapping(row, f"{label}.helper at {tick}")
            instance = integer(helper.get("id"), "helper.id")
            if instance in ids:
                raise ValueError(f"{label}: duplicate helper instance {instance} at tick {tick}")
            ids.add(instance)
            integer(helper.get("root_id"), "helper.root_id")
            integer(helper.get("parent_id"), "helper.parent_id", -1)
            integer(helper.get("slot"), "helper.slot", 1)
            integer(helper.get("helper_id"), "helper.helper_id")
            if integer(helper.get("helper_type"), "helper.helper_type", 1) > 3:
                raise ValueError(f"{label}: invalid helper type at tick {tick}")
            for field in ("state", "state_time", "action", "facing", "life", "power", "hit_pause_time", "binder_id", "bind_time"):
                if type(helper.get(field)) is not int:
                    raise ValueError(f"{label}: expected integer helper.{field} at tick {tick}")
            for field, length in (("position", 3), ("velocity", 3), ("size_box", 4)):
                field_label = f"{label}.helper.{field} at tick {tick}"
                collision_numbers(items(helper.get(field), field_label), length, field_label)
            for target in items(helper.get("target_ids"), "helper.target_ids"):
                integer(target, "helper target ID")
            integer(helper.get("team_side"), "helper.team_side")
            for flag in ("target_bound", "clsn_proxy", "own_clsn_scale"):
                if type(helper.get(flag)) is not bool:
                    raise ValueError(f"{label}: expected boolean helper.{flag} at tick {tick}")
        contacts = items(streams["object-contacts"][tick]["values"].get("contacts"), f"{label}.object contacts at {tick}")
        resolved = items(streams["collision"][tick]["values"].get("resolved_contacts"), f"{label}.resolved contacts at {tick}")
        if len(contacts) != len(resolved):
            raise ValueError(f"{label}: inconsistent contact count at tick {tick}")
        for raw_contact, original in zip(contacts, resolved):
            contact = mapping(raw_contact, f"{label}.contact at {tick}")
            integer(contact.get("attacker_id"), "contact.attacker_id")
            integer(contact.get("target_id"), "contact.target_id")
            for key in ("attacker", "target"):
                integer(contact.get(key), f"contact.{key}", 1)
            if "projectile_id" not in contact or any(type(contact.get(k)) is not bool for k in ("guarded", "reversed")):
                raise ValueError(f"{label}: missing contact outcome at tick {tick}")
            if contact["projectile_id"] is not None:
                integer(contact["projectile_id"], "contact.projectile_id")
            if not same({k: v for k, v in contact.items() if k not in ("attacker_id", "target_id")}, original):
                raise ValueError(f"{label}: inconsistent contact order or outcome at tick {tick}")


def verify_command(command, scenario, adapter, label):
    # Check the recorded invocation before trusting its adapter or slicing launcher options.
    if any(arg.partition("=")[0] == "--combat-parameters" for arg in command):
        raise ValueError(f"{label}.command: --combat-parameters is not permitted in acceptance captures")
    required = scenario.get("arguments", [])
    if adapter == "matchtrace":
        if scenario["entry"] != "engine":
            raise ValueError(f"{label}.command: MatchTrace requires an engine scenario")
        executable_index = next((index for index, part in enumerate(command[:2])
                                 if PureWindowsPath(part).name.lower() in ("matchtrace.dll", "matchtrace.exe")), None)
        if executable_index is None or "--scenario" not in command[executable_index + 1:]:
            raise ValueError(f"{label}.command: expected a MatchTrace --scenario invocation")
        args = command[executable_index + 1:]
        translated = []
        index = 0
        while index < len(required):
            flag = required[index]
            index += 1
            if flag in ("-windowed", "-nojoy"):
                continue
            if flag != "-config" or index >= len(required):
                raise ValueError(f"{label}.command: no MatchTrace mapping for required argument {flag}")
            translated.extend(("--config", required[index]))
            index += 1
        required = translated
    elif adapter == "native":
        args = command[command.index("--") + 1:] if "--" in command else command[1:]
    else:
        raise ValueError(f"{label}.adapter: expected native or matchtrace")
    if not required:
        return
    stop = len(args) - len(required) + 1
    if not any(args[index:index + len(required)] == required for index in range(stop)):
        raise ValueError(f"{label}.command: missing ordered scenario arguments {required!r}")
    for flag in {part for part in required if part.startswith("-")}:
        if args.count(flag) != required.count(flag):
            raise ValueError(f"{label}.command: scenario argument {flag} is duplicated outside the declared block")


def verify_loaded_core(run, installation, artifacts, root):
    label = "candidate loaded_core"
    binding = load(artifacts.get("loaded_core"), root, label)
    path_type = PureWindowsPath if run["identity"]["platform"].startswith("windows") else PurePosixPath
    assembly = path_type(nonempty(binding.get("assembly"), f"{label}.assembly"))
    if not assembly.is_absolute() or assembly.name.lower() != "ikemen.core.dll":
        raise ValueError(f"{label}.assembly: expected the absolute path of the loaded combat assembly")
    files = items(json.loads(installation), "candidate installation file list")
    cores = [entry for entry in files if PureWindowsPath(
        nonempty(mapping(entry, "installation file").get("path"), "installation file path")
    ).name.lower() == "ikemen.core.dll"]
    if len(cores) != 1:
        raise ValueError("candidate installation: expected exactly one Ikemen.Core.dll")
    digest = cores[0].get("sha256")
    if not isinstance(digest, str) or re.fullmatch(r"[0-9a-f]{64}", digest) is None:
        raise ValueError("candidate installation: missing combat assembly SHA-256")
    require_fields(binding, {"sha256": digest, "trace_sha256": run["trace"]["sha256"]}, label)


def capture(spec, role, scenario, scenario_digest, expected_inputs, root, *, windows_release=False):
    spec = mapping(spec, role)
    expected = identity(spec.get("identity"), role)
    run = load(spec.get("capture"), root, f"{role}.capture")
    require_schema(run, f"{role}.capture")
    require_fields(run, {"role": role, "identity": expected, "scenario_sha256": scenario_digest}, role)
    inputs = mapping(run.get("inputs", {}), f"{role}.inputs")
    if inputs != expected_inputs:
        raise ValueError(f"{role}.inputs: content, configuration or initial state differs")
    command = items(run.get("command"), f"{role}.command")
    if not command:
        raise ValueError(f"{role}.command: expected the actual invocation")
    for arg in command:
        nonempty(arg, f"{role}.command argument")
    adapter = run.get("adapter", "native")
    verify_command(command, scenario, adapter, role)
    installation = mapping(run.get("installation"), f"{role}.installation")
    if installation.get("sha256") != expected["installation_sha256"]:
        raise ValueError(f"{role}.installation: does not match the frozen build identity")
    installed = read_evidence(installation, root, f"{role}.installation")
    trace = load(run.get("trace"), root, f"{role}.trace")
    artifacts = mapping(run.get("artifacts", {}), f"{role}.artifacts")
    if role == "candidate" and adapter == "matchtrace" and (windows_release or "loaded_core" in artifacts):
        verify_loaded_core(run, installed, artifacts, root)
    observations, events = validate_raw(trace, scenario, f"{role}.trace",
                                        reference=role == "reference" and adapter == "native")
    order = {}
    for index, row in enumerate(trace["observations"]):
        order[row["domain"], row["phase"], row["tick"]] = index
        order.setdefault((row["domain"], None, row["tick"]), index)
    evidence = (observations, events, artifacts, order)
    return {**run, "capture": spec["capture"]}, evidence, trace["completion"]


def pointer(obj, path):
    if not isinstance(path, str) or not path.startswith("/") or re.search(r"~(?![01])", path):
        raise ValueError(f"invalid JSON pointer {path!r}")
    for token in path[1:].split("/"):
        token = token.replace("~1", "/").replace("~0", "~")
        if isinstance(obj, dict) and token in obj:
            obj = obj[token]
        elif isinstance(obj, list) and re.fullmatch(r"0|[1-9][0-9]*", token) and int(token) < len(obj):
            obj = obj[int(token)]
        else:
            raise ValueError(f"required field {path} is missing")
    return obj


def same(left, right):
    # JSON booleans are not numbers, even though Python equates True and 1.
    if type(left) is not type(right):
        return type(left) in (int, float) and type(right) in (int, float) and left == right
    if isinstance(left, dict):
        return left.keys() == right.keys() and all(same(left[key], right[key]) for key in left)
    if isinstance(left, list):
        return len(left) == len(right) and all(same(a, b) for a, b in zip(left, right))
    return left == right


def window(spec, scenario):
    spec = mapping(spec, "check window")
    domain = spec.get("domain")
    phase = nonempty(spec.get("phase"), "window.phase")
    first = integer(spec.get("first"), "window.first")
    last = integer(spec.get("last"), "window.last", first)
    if domain not in DOMAINS or last >= scenario["limits"].get(domain, 0):
        raise ValueError("window: range exceeds an active scenario domain")
    return (domain, phase), first, last


def difference(key, tick, field, left, right):
    return {"domain": key[0], "phase": key[1], "tick": tick, "field": field,
            "reference": left, "candidate": right}


def window_observations(trace, key, first, last):
    stream = [row for row in trace[0].get(key, []) if first <= row["tick"] <= last]
    if len(stream) != last - first + 1 or any(row["tick"] != first + offset for offset, row in enumerate(stream)):
        raise ValueError(f"missing observation tick in {key[0]}/{key[1]} [{first}, {last}]")
    return stream


def window_anchor(trace, domain, spec, role):
    anchor = mapping(spec, "window.after_event")
    phase = nonempty(anchor.get("phase"), "window.after_event.phase")
    key = nonempty(anchor.get("key"), "window.after_event.key")
    index = integer(anchor.get("occurrence", 1), "window.after_event.occurrence", 1)
    matches = [row for row in trace[1].get((domain, phase), []) if row["key"] == key]
    if index > len(matches):
        raise ValueError(f"{role}: missing occurrence {index} of {domain}/{phase} event {key!r}")
    return matches[index - 1]


def collision_numbers(values, size, label):
    # Both engines sample positions, local edges and transforms as float32.
    if len(values) != size or any(type(value) not in (int, float) or
                                  not -3.4028235e38 <= value <= 3.4028235e38 for value in values):
        raise ValueError(f"{label}: expected {size} finite collision coordinates")
    return values


def reference_box_transform(pose, origin, label):
    sx, sy = collision_numbers(items(pose.get("scale"), f"{label}.scale"), 2, f"{label}.scale")
    angle, facing = collision_numbers([pose.get("angle"), pose.get("facing")], 2, label)
    if facing not in (-1, 1):
        raise ValueError(f"{label}.facing: expected -1 or 1")
    x, y = origin
    radians = -math.radians(angle * facing)
    sine, cosine = math.sin(radians), math.cos(radians)
    return sx, sy, x, y, (sx < 0) != (facing < 0), sine, cosine


def reference_world_box(box, transform, label):
    left, top, right, bottom = collision_numbers(items(box, label), 4, label)
    sx, sy, x, y, mirror, sine, cosine = transform
    if mirror:
        left, right = -right, -left
    left, top, right, bottom = left * abs(sx), top * sy, right * abs(sx), bottom * sy
    if sine == 0 and cosine == 1:
        return [left + x, top + y, right + x, bottom + y]
    # Rotate the corners about the collision origin in the reference engine's coordinate system.
    points = [(u * cosine - v * sine + x, u * sine + v * cosine + y)
              for u, v in ((left, top), (right, top), (right, bottom), (left, bottom))]
    xs, ys = zip(*points)
    return [min(xs), min(ys), max(xs), max(ys)]


def fighter_box_pose(pose, reference, label):
    if pose is None:
        return None
    pose = mapping(pose, label)
    origin = collision_numbers(items(pose.get("origin"), f"{label}.origin"), 2, f"{label}.origin")
    result = {"origin": origin}
    transform = reference_box_transform(pose, origin, label) if reference else None
    for kind in ("attack", "hurt"):
        key = kind if reference else f"world_{kind}"
        raw = pose[key]
        boxes = [] if reference and raw is None else items(raw, f"{label}.{key}")
        world = []
        for index, box in enumerate(boxes):
            box_label = f"{label}.{key}[{index}]"
            if reference:
                edges = reference_world_box(box, transform, box_label)
            else:
                box = mapping(box, box_label)
                edges = collision_numbers([box.get(edge) for edge in BOX_EDGES], 4, box_label)
            world.append(dict(zip(BOX_EDGES, edges)))
        result[f"world_{kind}"] = world
    return result


def helper_box_samples(value, reference, label):
    helpers = {}
    for entry in items(value, f"{label}.helpers"):
        row = mapping(entry, f"{label}.helper")
        instance = integer(row.get("id"), f"{label}.helper.id")
        key = f"helper:{instance}"
        if key in helpers or row.get("sample") is None:
            raise ValueError(f"{label}: missing or duplicate helper box sample for {instance}")
        helpers[key] = fighter_box_pose(row["sample"], reference, f"{label}.{key}")
    return helpers


def fighter_box_samples(values, reference):
    players = items(values.get("players"), "hit-check.players")
    if len(players) != 2:
        raise ValueError("hit-check.players: expected exactly two primary slots")
    roster = dict(enumerate(players, 1))
    last_slot = 2
    for partner in items(values.get("partners"), "hit-check.partners"):
        partner = mapping(partner, "hit-check partner")
        slot = integer(partner.get("slot"), "hit-check partner slot", 3)
        if slot <= last_slot:
            raise ValueError("hit-check.partners: expected unique slots in ascending order")
        roster[slot] = partner["sample"]
        last_slot = slot
    role = "reference" if reference else "candidate"
    poses = {str(slot): fighter_box_pose(pose, reference, f"{role}.hit-check.slot[{slot}]")
             for slot, pose in roster.items()}
    if "helpers" in values:
        poses.update(helper_box_samples(values["helpers"], reference, f"{role}.hit-check"))
    return poses


def fighter_box_difference(left, right, path="/fighter_boxes"):
    if isinstance(left, dict) and isinstance(right, dict) and left.keys() == right.keys():
        pairs = ((key, left[key], right[key]) for key in left)
    elif isinstance(left, list) and isinstance(right, list) and len(left) == len(right):
        pairs = ((index, a, b) for index, (a, b) in enumerate(zip(left, right)))
    elif left is None or right is None or isinstance(left, (list, dict)) or isinstance(right, (list, dict)):
        return None if left is right else (path, left, right)
    else:
        return None if math.isclose(left, right, rel_tol=0, abs_tol=WORLD_BOX_PRECISION) else (path, left, right)
    for key, a, b in pairs:
        mismatch = fighter_box_difference(a, b, f"{path}/{key}")
        if mismatch:
            return mismatch
    return None


def compare_window(spec, original, migrated, scenario):
    key, first, last = window(spec, scenario)
    fields = items(spec.get("fields", []), "window.fields")
    fighter_boxes = spec.get("fighter_boxes", False)
    if type(fighter_boxes) is not bool or fighter_boxes and key != ("battle", "hit-check"):
        raise ValueError("window.fighter_boxes: requires a boolean and the battle/hit-check phase when enabled")
    if not fields and not fighter_boxes:
        raise ValueError("window.fields: expected required fields")
    first_difference = None
    samples = {"domain": key[0], "phase": key[1], "first": first, "last": last, "fields": fields,
               "reference": [], "candidate": []}
    traces = (original, migrated)
    roles = ("reference", "candidate")
    starts = (0, 0)
    if "after_event" in spec:
        anchors = [window_anchor(trace, key[0], spec["after_event"], role)
                   for trace, role in zip(traces, roles)]
        starts = tuple(event["tick"] + 1 for event in anchors)
        if any(start + last >= scenario["limits"][key[0]] for start in starts):
            raise ValueError("window.after_event: range exceeds an active scenario domain")
        samples["anchors"] = dict(zip(roles, anchors))
        a, b = anchors
        if not same(a["values"], b["values"]):
            first_difference = difference((key[0], a["phase"]), a["tick"], f"event {a['key']} values",
                                          a["values"], b["values"])
    sides = [window_observations(trace, key, start + first, start + last)
             for trace, start in zip(traces, starts)]
    if fighter_boxes:
        samples["fighter_boxes"] = {"absolute_precision": WORLD_BOX_PRECISION}
    for a, b in zip(*sides):
        measures = [{field: pointer(row["values"], field) for field in fields} for row in (a, b)]
        if fighter_boxes:
            for row, measure, reference in zip((a, b), measures, (True, False)):
                measure["fighter_boxes"] = fighter_box_samples(row["values"], reference)
        samples["reference"].append(measures[0])
        samples["candidate"].append(measures[1])
        for field in fields:
            if first_difference is None and not same(measures[0][field], measures[1][field]):
                first_difference = difference(key, a["tick"], field, measures[0][field], measures[1][field])
        if fighter_boxes and first_difference is None:
            mismatch = fighter_box_difference(measures[0]["fighter_boxes"], measures[1]["fighter_boxes"])
            if mismatch:
                first_difference = difference(key, a["tick"], *mismatch)
    if first_difference and "after_event" in spec:
        first_difference["candidate_tick"] = first_difference["tick"] + starts[1] - starts[0]
    # The original streams stay in trace artifacts. Fingerprint equal projections instead of duplicating them per assertion.
    for role in ("reference", "candidate"):
        values = samples[role]
        samples[role] = {"first": values[0], "last": values[-1],
                         "sha256": sha256(json.dumps(values, sort_keys=True, separators=(",", ":")).encode())}
    return first_difference, samples


def compare_events(spec, original, migrated, scenario, exact):
    key, first, last = window(spec, scenario)
    clock_phase = nonempty(spec.get("clock_phase", key[1]), "event clock_phase")
    for trace in (original, migrated):
        window_observations(trace, (key[0], clock_phase), first, last)
    tolerance = mapping(spec.get("tolerance", {}), "event tolerance")
    for name, maximum in tolerance.items():
        nonempty(name, "event key")
        integer(maximum, "event tolerance")
        if maximum > 2 or maximum and (key[0] != "battle" or exact):
            raise ValueError("event tolerance: only declared battle events may differ by at most two ticks")
    required = [nonempty(name, "required event") for name in items(spec.get("required", []), "required events")]
    before, after = ([row for row in trace[1].get(key, []) if first <= row["tick"] <= last]
                     for trace in (original, migrated))
    actual_keys = [row["key"] for row in before]
    missing = [name for name in required if name not in actual_keys]
    if missing:
        raise ValueError(f"reference lacks required events: {', '.join(missing)}")
    measurements = {"domain": key[0], "phase": key[1], "first": first, "last": last,
                    "reference": before, "candidate": after}
    # Compare each pair completely before examining the next event. A missing
    # later sound must not hide an earlier timing or payload discrepancy.
    offset = []
    for index in range(max(len(before), len(after))):
        a = before[index] if index < len(before) else None
        b = after[index] if index < len(after) else None
        if a is None or b is None or a["key"] != b["key"]:
            tick = min(available["tick"] for available in (a, b) if available is not None)
            return difference(key, tick, "event sequence", a, b), offset, measurements
        tick = min(a["tick"], b["tick"])
        if not same(a["values"], b["values"]):
            return difference(key, tick, f"event {a['key']} values", a["values"], b["values"]), offset, measurements
        delta = b["tick"] - a["tick"]
        previous = index - 1
        if index and ((a["tick"] == before[previous]["tick"]) != (b["tick"] == after[previous]["tick"])):
            return difference(key, tick, f"event {a['key']} simultaneous order",
                              [before[previous]["tick"], a["tick"]], [after[previous]["tick"], b["tick"]]), offset, measurements
        if abs(delta) > tolerance.get(a["key"], 0):
            return difference(key, tick, f"event {a['key']} tick", a["tick"], b["tick"]), offset, measurements
        if delta:
            offset.append({**difference(key, tick, f"event {a['key']} tick", a["tick"], b["tick"]), "delta": delta})
    return None, offset, measurements


def compare_artifact(spec, original, migrated, root):
    spec = mapping(spec, "artifact assertion")
    name = nonempty(spec.get("name"), "artifact name")
    mode = spec.get("mode")
    if mode not in ("sha256", "json", "interval", "png-pixels"):
        raise ValueError(f"artifact {name}: expected sha256, json, interval or png-pixels mode")
    independent = spec.get("independent", False)
    if type(independent) is not bool:
        raise ValueError(f"artifact {name}: independent must be boolean")
    # Physical intervals and desktop frames require distinct files, unlike a shared asset.
    independent = independent or mode in ("interval", "png-pixels")
    refs = [trace[2].get(name) for trace in (original, migrated)]
    contents = [read_evidence(ref, root, f"artifact {name} ({role})")
                for role, ref in zip(("reference", "candidate"), refs)]
    if independent:
        first, second = (root / ref["path"] for ref in refs)
        try:
            aliases = first.samefile(second)
        except OSError as error:
            raise ValueError(f"artifact {name}: cannot identify independent source files: {error.strerror}") from error
        if aliases:
            raise ValueError(f"artifact {name}: expected independent reference and candidate files")
    result = {"type": "artifact", "name": name, "mode": mode,
              "reference": refs[0], "candidate": refs[1], "independent": independent}
    if mode == "sha256":
        measurements = [ref["sha256"] for ref in refs]
    elif mode == "interval":
        return compare_intervals(spec, name, contents, result)
    elif mode == "png-pixels":
        return compare_png_pixels(name, contents, result)
    else:
        fields = items(spec.get("fields"), f"artifact {name} fields")
        if not fields:
            raise ValueError(f"artifact {name}: expected required fields")
        values = [decode(raw, f"artifact {name}") for raw in contents]
        measurements = [{field: pointer(value, field) for field in fields} for value in values]
    result["measurements"] = {"reference": measurements[0], "candidate": measurements[1]}
    if same(*measurements):
        return None, result
    return difference(("artifact", name), 0, name, *measurements), result


def decode_png_samples(raw, label):
    # Scope this mode to single-frame, 8-bit desktop captures. Never silently
    # quantize a 16-bit image or select the first frame of an animated capture.
    if (len(raw) < 45 or len(raw) > 96 * 1024 * 1024 or
            raw[:16] != b"\x89PNG\r\n\x1a\n\x00\x00\x00\x0dIHDR" or
            raw[-12:] != b"\x00\x00\x00\x00IEND\xae\x42\x60\x82"):
        raise ValueError(f"{label}: incomplete or invalid PNG capture")
    width, height = int.from_bytes(raw[16:20]), int.from_bytes(raw[20:24])
    if not (1 <= width <= 4096 and 1 <= height <= 4096 and raw[24] == 8 and raw[25] in (2, 6)):
        raise ValueError(f"{label}: expected 8-bit RGB/RGBA PNG up to 4096 × 4096")
    try:
        from PIL import Image
    except ImportError as error:
        raise ValueError(f"{label}: PNG pixel comparison requires Pillow") from error
    try:
        with Image.open(BytesIO(raw), formats=["PNG"]) as image:
            if getattr(image, "is_animated", False) or image.get_format_mimetype() == "image/apng":
                raise ValueError("PNG must contain exactly one frame")
            image.verify()
        with Image.open(BytesIO(raw), formats=["PNG"]) as image:
            image.load()
            if image.size != (width, height) or image.mode not in ("RGB", "RGBA"):
                raise ValueError("PNG dimensions or color type do not match its header")
            with image.convert("RGBA") as rgba:
                return (width, height), rgba.tobytes()
    except (OSError, SyntaxError, ValueError, Image.DecompressionBombError) as error:
        raise ValueError(f"{label}: invalid PNG capture: {error}") from error


def compare_png_pixels(name, contents, result):
    decoded = [decode_png_samples(raw, f"artifact {name} ({role})")
               for role, raw in zip(("reference", "candidate"), contents)]
    result["measurements"] = {
        role: {"size": list(size), "rgba_sha256": hashlib.sha256(pixels).hexdigest()}
        for role, (size, pixels) in zip(("reference", "candidate"), decoded)
    }
    key = ("artifact", name)
    (size, left), (candidate_size, right) = decoded
    if size != candidate_size:
        return difference(key, 0, "/size", list(size), list(candidate_size)), result
    if left == right:
        return None, result
    row_bytes = size[0] * 4
    for y in range(size[1]):
        row = y * row_bytes
        if left[row:row + row_bytes] == right[row:row + row_bytes]:
            continue
        for x in range(size[0]):
            offset = row + x * 4
            a, b = left[offset:offset + 4], right[offset:offset + 4]
            if a != b:
                return difference(key, 0, f"/pixels/{x}/{y}", list(a), list(b)), result
    raise AssertionError("different PNG byte arrays have no different RGBA pixel")


def finite_measurement_number(number):
    if type(number) not in (int, float):
        return False
    # Python's JSON parser accepts integers outside the float range.
    try:
        return math.isfinite(number)
    except OverflowError:
        return False


def compare_intervals(spec, name, contents, result):
    path = spec.get("field")
    tolerance = spec.get("max_difference")
    if not finite_measurement_number(tolerance) or tolerance < 0:
        raise ValueError(f"artifact {name}: expected a nonnegative finite interval threshold")
    measurements = [pointer(decode(raw, f"artifact {name}"), path) for raw in contents]
    for bounds in measurements:
        if (not isinstance(bounds, list) or len(bounds) != 2
                or not all(finite_measurement_number(value) for value in bounds)
                or bounds[0] > bounds[1]):
            raise ValueError(f"artifact {name}: expected finite ordered measurement bounds")
    left, right = measurements
    delta = [right[0] - left[1], right[1] - left[0]]
    if not all(finite_measurement_number(value) for value in delta):
        raise ValueError(f"artifact {name}: measurement difference exceeds the finite numeric range")
    result["measurements"] = {"reference": left, "candidate": right, "difference_interval": delta,
                              "max_difference": tolerance, "field": path}
    if -tolerance <= delta[0] and delta[1] <= tolerance:
        return None, result
    if delta[0] > tolerance or delta[1] < -tolerance:
        return difference(("artifact", name), 0, path, left, right), result
    raise ValueError(f"artifact {name}: measurement difference interval {delta} crosses the allowed threshold")


def check_identifier(check):
    check = mapping(check, "check")
    assertion = nonempty(check.get("assertion"), "check.assertion")
    case = nonempty(check.get("case"), "check.case")
    if not re.fullmatch(r"T\d{2,}-A\d{2,}", assertion):
        raise ValueError(f"invalid assertion ID: {assertion}")
    return assertion, case


def compared_reference_ticks(original, measurements, phase, field):
    # Measurements contain fingerprints. Read the verified raw rows, restricted
    # to fields and ticks actually compared against the candidate.
    ticks = {}
    for sample in measurements:
        if sample.get("domain") != "battle" or sample.get("phase") != phase or field not in sample["fields"]:
            continue
        offset = sample["anchors"]["reference"]["tick"] + 1 if "anchors" in sample else 0
        rows = window_observations(original, ("battle", phase), offset + sample["first"], offset + sample["last"])
        ticks.update((row["tick"], pointer(row["values"], field)) for row in rows)
    return ticks


def same_slot_sibling_hits(original, measurements):
    rosters = compared_reference_ticks(original, measurements, "helpers", "/helpers")
    contacts = compared_reference_ticks(original, measurements, "object-contacts", "/contacts")
    first_hits = defaultdict(dict)
    for tick in sorted(rosters.keys() & contacts.keys()):
        helpers = {h["id"]: h for h in rosters[tick]}
        for contact in contacts[tick]:
            if contact["guarded"] or contact["reversed"] or contact["projectile_id"] is not None:
                continue
            target = helpers.get(contact["target_id"])
            if target is None or target["parent_id"] < 0 or target["slot"] != contact["target"]:
                continue
            key = (contact["attacker_id"], target["root_id"], target["parent_id"], target["slot"])
            seen = first_hits[key]
            for sibling_id, first_tick in seen.items():
                if sibling_id != target["id"] and first_tick < tick:
                    return {"type": "same-slot-sibling-hits", "attacker_id": key[0], "target_slot": key[3],
                            "hits": [{"tick": first_tick, "target_id": sibling_id}, {"tick": tick, "target_id": target["id"]}]}
            seen.setdefault(target["id"], tick)
    raise ValueError("same-slot siblings: compared reference samples must show one attacker contacting two distinct siblings")


def damage_contact(original, measurements, spec, duration):
    spec = mapping(spec, "damage_contact")
    slot = integer(spec.get("target"), "damage_contact.target", 1)
    count = integer(spec.get("count"), "damage_contact.count", 1)
    if slot > 2:
        raise ValueError("damage_contact.target: expected a primary slot")
    before = mapping(spec.get("at_contact"), "damage_contact.at_contact")
    after = mapping(spec.get("after_contact"), "damage_contact.after_contact")
    if not before or not after:
        raise ValueError("damage_contact requires both the collision and the following tick")
    players = compared_reference_ticks(original, measurements, "damage", "/players")
    contacts = compared_reference_ticks(original, measurements, "collision", "/resolved_contacts")
    if players.keys() != set(range(duration)) or contacts.keys() != players.keys():
        raise ValueError("damage_contact requires both compared windows across the entire battle")
    hits = [(tick, batch) for tick, entries in contacts.items() if (batch := items(entries, "resolved contacts"))]
    if len(hits) != 1:
        raise ValueError("damage_contact: the reference must show one tick with contacts")
    tick, batch = hits[0]
    if (len(batch) != count or tick + 1 not in players or
            any(mapping(hit, "damage contact").get("target") != slot for hit in batch)):
        raise ValueError("damage_contact: unexpected reference targets, contact count or commit tick")
    if count > 1:
        objects = compared_reference_ticks(original, measurements, "object-contacts", "/contacts").get(tick, [])
        if (len(objects) != count or len({hit["attacker_id"] for hit in objects}) != count or
                len({hit["target_id"] for hit in objects}) != 1):
            raise ValueError("damage_contact: expected distinct attacking instances and one target")
    for at, required in ((tick, before), (tick + 1, after)):
        for field, wanted in required.items():
            if not same(players[at][slot - 1].get(field), wanted) or field not in players[at][slot - 1]:
                raise ValueError(f"damage_contact: reference P{slot} {field} at tick {at} differs from {wanted!r}")
    return {"type": "damage-contact", "target": slot, "contacts": count, "tick": tick, "commit_tick": tick + 1}


def sampled_input(trace, domain, tick):
    # Report what the engine actually sampled. The scenario does not describe
    # generated CPU, replay or delayed inputs, and absent evidence is not neutral.
    for phase in ("input", "end"):
        stream = trace[0].get((domain, phase), ())
        index = bisect_left(stream, tick, key=lambda row: row["tick"])
        if index < len(stream) and stream[index]["tick"] == tick:
            values = stream[index]["values"]
            if "input" in values:
                return {"phase": phase, "tick": tick, "input": values["input"]}
    return None


def result_for(check, scenario, original, migrated, root):
    assertion, case = check_identifier(check)
    result = {"assertion": assertion, "case": case}
    differences, timings, measurements = [], [], []
    try:
        windows = items(check.get("windows", []), "check.windows")
        events = items(check.get("events", []), "check.events")
        artifacts = items(check.get("artifacts", []), "check.artifacts")
        if not windows and not events and not artifacts:
            raise ValueError("check: no declared observations, events or artifacts")
        exact = check.get("exact", False)
        if type(exact) is not bool:
            raise ValueError("check.exact: expected a boolean")
        if not windows and any(spec.get("tolerance") for spec in events if isinstance(spec, dict)):
            raise ValueError("timing tolerance requires exact observations of protected results")
        for spec in windows:
            first_difference, samples = compare_window(spec, original, migrated, scenario)
            measurements.append({"type": "observations", **samples})
            if first_difference:
                differences.append(first_difference)
        if (assertion, case) == ("T44-A01", "helper-same-slot-siblings"):
            if not scenario.get("observe_helpers"):
                raise ValueError("same-slot siblings: requires helper instance capture")
            measurements.append(same_slot_sibling_hits(original, measurements))
        if "damage_contact" in check:
            if not scenario.get("observe_damage"):
                raise ValueError("damage_contact requires native damage observations")
            measurements.append(damage_contact(original, measurements, check["damage_contact"], scenario["limits"]["battle"]))
        for spec in events:
            first_difference, offsets, samples = compare_events(spec, original, migrated, scenario, exact)
            measurements.append({"type": "events", **samples})
            timings.extend(offsets)
            if first_difference:
                differences.append(first_difference)
        for spec in artifacts:
            first_difference, samples = compare_artifact(spec, original, migrated, root)
            measurements.append(samples)
            if first_difference:
                differences.append(first_difference)
    except (ValueError, KeyError) as error:
        return {**result, "verdict": UNKNOWN, "reason": str(error)}
    verdict = DIFFERENT if differences else TOLERATED if timings else PASS

    def order(row):
        reference_tick = row["tick"]
        candidate_tick = row.get("candidate_tick", reference_tick)
        domain, phase = row["domain"], row["phase"]
        return min(trace[3].get((domain, phase, tick), trace[3].get((domain, None, tick), math.inf))
                   for trace, tick in ((original, reference_tick), (migrated, candidate_tick)))

    first = min([*differences, *timings], key=order, default=None)
    if first and first["domain"] in DOMAINS:
        # Compare both sides at the first divergent tick, or at their own
        # absolute ticks for a deliberately event-anchored window.
        first = {**first, "sampled_inputs": {
            "reference": sampled_input(original, first["domain"], first["tick"]),
            "candidate": sampled_input(migrated, first["domain"], first.get("candidate_tick", first["tick"])),
        }}
    return {**result, "verdict": verdict, "differences": differences, "strict_first_difference": first,
            "timing_differences": timings, "measurements": measurements}


def observed_required_events(check, scenario, traces):
    groups = []
    for spec in items(check.get("events", []), "check.events"):
        (domain, phase), first, last = window(spec, scenario)
        required = items(spec.get("required", []), "required events")
        if not required:
            continue
        group = {"domain": domain, "phase": phase, "first": first, "last": last}
        for role, evidence, _ in traces:
            group[role["role"]] = [row for row in evidence[1].get((domain, phase), [])
                                   if row["key"] in required and first <= row["tick"] <= last]
        groups.append(group)
    return groups


def capture_scenarios(document, reference, scenario, root):
    roles = ("reference", "candidate")
    if "network_scenarios" not in document:
        return {role: (reference, scenario) for role in roles}
    refs = mapping(document["network_scenarios"], "comparison.network_scenarios")
    if set(refs) != set(roles) or refs["reference"] != reference:
        raise ValueError("network scenarios: name both captures and use the reference's scenario as the comparison scenario")
    if scenario["entry"] != "game" or not any(scenario.get(key) is not None for key in ("delay_input", "rollback_input")):
        raise ValueError("network scenarios: a game scenario with a shared network input tape is required")
    candidate = read_scenario(refs["candidate"], root)

    def shared_input(scene):
        shared = {key: value for key, value in scene.items() if key not in ("id", "input", "stop")}
        shared["input"] = [row for row in scene["input"] if row["domain"] != "ui"]
        stop = scene.get("stop")
        if stop and stop["domain"] != "ui":
            shared["stop"] = stop
        return shared

    if not same(shared_input(scenario), shared_input(candidate)):
        raise ValueError("network scenarios: shared inputs, settings or non-UI termination differ")
    return {role: (refs[role], scene) for role, scene in zip(roles, (scenario, candidate))}


def compare(document, root, *, windows_release=False):
    require_schema(document, "comparison")
    reference = document.get("scenario")
    scenario = read_scenario(reference, root)
    checks = items(document.get("checks"), "checks")
    keys = [check_identifier(check) for check in checks]
    if not keys or len(set(keys)) != len(keys):
        raise ValueError("checks: expected distinct, nonempty assertion and case pairs")
    report = {"schema": SCHEMA, "rules_version": RULES_VERSION, "scenario": {**reference, "id": scenario["id"]}}
    try:
        report["expected_identities"] = {
            role: identity(mapping(document.get(role), role).get("identity"), role)
            for role in ("reference", "candidate")
        }

        setup = mapping(document.get("inputs", {}), "comparison.inputs")
        expected_inputs = {}
        for name, ref in setup.items():
            read_evidence(ref, root, f"comparison.inputs.{name}")
            expected_inputs[name] = ref["sha256"]
        report["inputs"] = setup
        scenarios = capture_scenarios(document, reference, scenario, root)
        if "network_scenarios" in document:
            report["network_scenarios"] = document["network_scenarios"]
        refs = [capture(document.get(role), role, scene, ref["sha256"], expected_inputs, root,
                        windows_release=windows_release)
                for role, (ref, scene) in scenarios.items()]
        original, migrated = (value[0]["identity"] for value in refs)
        if (original["platform"], original["architecture"]) != (migrated["platform"], migrated["architecture"]):
            raise ValueError("captures: target platform or architecture differs")
        if (root / refs[0][0]["trace"]["path"]).resolve() == (root / refs[1][0]["trace"]["path"]).resolve():
            raise ValueError("reference and candidate must supply independent trace files")
        report["reference"], report["candidate"] = (value[0] for value in refs)
    except (ValueError, KeyError) as error:
        report["checks"] = [{"assertion": assertion, "case": case, "verdict": UNKNOWN, "reason": str(error)}
                            for assertion, case in keys]
        return report
    incomplete = [f"{run['role']}.trace: capture did not complete ({status!r})"
                  for run, _, status in refs if status != "complete"]
    if incomplete:
        report["capture_completion"] = {run["role"]: status for run, _, status in refs}
        report["checks"] = []
        for check, (assertion, case) in zip(checks, keys):
            result = {"assertion": assertion, "case": case, "verdict": UNKNOWN, "reason": "; ".join(incomplete)}
            try:
                result["observed_events"] = observed_required_events(check, scenario, refs)
            except ValueError as error:
                result["diagnostic_error"] = str(error)
            report["checks"].append(result)
        return report
    report["checks"] = [result_for(check, scenario, refs[0][1], refs[1][1], root) for check in checks]
    return report


def acceptable(check):
    return check["verdict"] in (PASS, TOLERATED, EXCLUDED)


def windows_release_assertions():
    dependencies, assertions = {}, {}
    for ticket in sorted(TICKETS.glob("[0-9][0-9]-*.md")):
        number = int(ticket.name[:2])
        body = ticket.read_text(encoding="utf-8").partition("\n## Comments")[0]
        if "**Status:** superseded" in body:
            continue
        line = next((line for line in body.splitlines() if line.startswith("**Blocked by:**")), None)
        if line is None or number in dependencies:
            raise ValueError(f"ticket {number}: invalid dependency record")
        dependencies[number] = set(map(int, re.findall(r"\]\((\d+)-", line)))
        assertions[number] = set(re.findall(r"^- \[[ x]\] `(T\d+-A\d+)`", body, re.M))
        if not assertions[number]:
            raise ValueError(f"ticket {number}: no acceptance assertions")
    if not {60, 67, 68} <= dependencies.keys():
        raise ValueError("Windows release: ticket scope is missing")
    followups = {number for number, required in dependencies.items() if 60 in required}
    while True:
        downstream = {number for number, required in dependencies.items() if required & followups}
        if downstream <= followups:
            break
        followups |= downstream
    if 60 in followups:
        raise ValueError("Windows release: ticket 60 dependency cycle")
    return set().union(*(ids for number, ids in assertions.items() if number not in followups))


def mandatory_cases(value, label):
    cases = [nonempty(case, label) for case in items(value, label)]
    if not cases or len(set(cases)) != len(cases):
        raise ValueError(f"{label}: expected distinct, mandatory cases")
    return cases


def windows_release_requirements():
    path = TICKETS.parent / "windows-release-cases.json"
    raw = path.read_bytes()
    requirements = decode(raw, "Windows release case map")
    assertions = windows_release_assertions()
    missing = sorted(assertions - requirements.keys())
    extra = sorted(requirements.keys() - assertions)
    if missing or extra:
        raise ValueError(f"Windows release case map differs from ticket scope: missing {missing}, extra {extra}")
    return {assertion: mandatory_cases(cases, assertion) for assertion, cases in requirements.items()}, sha256(raw)


NATIVE_MODE_KIND = "windows-formal-native-system"
NATIVE_MODE_CASES = {
    ("T61-A02", "formal-entry-data-and-native-modules-only"),
    ("T61-A02", "formal-entry-alternate-registered-mode"),
    ("T61-A02", "formal-entry-missing-module-exit"),
}
CONSUMER_MODE_KIND = "windows-native-consumer-witness"
CONSUMER_MODE_CASES = {
    ("T61-A03", "formal-entry-consumer-mode-registration"),
    ("T61-A03", "formal-entry-base-binaries-and-old-modes-stable"),
    ("T61-A03", "formal-entry-simultaneous-game-isolation"),
}
INSPECTOR_KIND = "windows-formal-debug-input-panel"
INSPECTOR_CASE = ("T61-A01", "formal-entry-debug-input-panel")
# The legacy collector did not record its source digest. The reviewed pairing
# of that source with the original Windows receipt supplies the trust anchor.
INSPECTOR_CAPTURE_SOURCES = {
    "ca59f2cce0f9de20568cdf9be79e3e9cc2b1afa9a47a76900873523ab9ab9517":
        "bbf9c43688b9435405265f131278f0006f9ed505994d653f0f605b7b12d363f2",
}
INSPECTOR_APPROVALS = Path(__file__).with_name("inspector_capture_approvals.json")


def inspector_capture_source(receipt_digest):
    known = INSPECTOR_CAPTURE_SOURCES.get(receipt_digest)
    if known is not None:
        return known
    if not INSPECTOR_APPROVALS.is_file():
        return None
    approved = decode(INSPECTOR_APPROVALS.read_bytes(), "inspector capture approvals")
    return approved.get(receipt_digest)


INSPECTOR_SCENE = re.compile(
    r"^Completed load for: 'res://InputInspector\.tscn' remapped "
    r"'res://\.godot/exported/[^/'\r\n]+/[^/'\r\n]+-InputInspector\.scn' at thread -?\d+$",
    re.MULTILINE,
)
DESKTOP_SCENE = re.compile(r"^Completed load for: 'res://DesktopGame\.tscn' remapped ", re.MULTILINE)
INSPECTOR_CALLBACKS = {"_Ready": "()", "_PhysicsProcess": "(double)"}
INSPECTOR_ERROR = re.compile(r"^\s*(?:(?:SCRIPT )?ERROR:|Unhandled exception\b)", re.IGNORECASE)


def matching_original(reference, original, root, label):
    raw = read_evidence(reference, root, label)
    original = mapping(original, label + " original")
    require_fields(original, {"sha256": reference["sha256"], "bytes": len(raw)}, label + " original")
    return raw


def inspector_installation(artifacts, receipt, pin, candidate, root):
    label = "inspector installation"
    require_fields(candidate, {"build": pin.get("core"), "installation_sha256": pin.get("installation"),
                               "platform": "windows-x64", "architecture": "x64"}, label + " candidate")
    manifest = read_evidence(artifacts.get("installation"), root, label)
    if sha256(manifest) != candidate["installation_sha256"]:
        raise ValueError(f"{label}: manifest does not match frozen candidate")
    entries = items(json.loads(manifest), label)
    files = {}
    for entry in entries:
        entry = mapping(entry, label + " file")
        path = PureWindowsPath(nonempty(entry.get("path"), label + " path"))
        if path.drive or path.root or ".." in path.parts or path in files:
            raise ValueError(f"{label}: invalid or duplicate file path {path}")
        files[path] = entry
    require_fields(receipt, {"verified_install_files_before": len(files),
                             "verified_install_files_after": len(files)}, label + " launch receipt")
    launcher = PureWindowsPath(nonempty(mapping(receipt.get("launcher"), label).get("path"), label))
    if not launcher.is_absolute():
        raise ValueError(f"{label}: launcher must have an absolute Windows path")
    for name, filename in (("launcher", "Ikemen.exe"), ("game", "IkemenGame.exe"), ("core", "Ikemen.Core.dll")):
        recorded = mapping(receipt.get(name), label + " " + name)
        path = PureWindowsPath(nonempty(recorded.get("path"), label + " " + name))
        if not path.is_relative_to(launcher.parent) or path.name.lower() != filename.lower():
            raise ValueError(f"{label}: unexpected recorded path for {name}")
        installed = mapping(files.get(path.relative_to(launcher.parent)), label + " " + name)
        require_fields(installed, {"sha256": pin.get(name), "bytes": recorded.get("bytes")}, label + " " + name)
        require_fields(recorded, {"sha256": installed["sha256"]}, label + " launch receipt " + name)
    return launcher


def inspector_launch(run, raw_refs, label, launcher, root, *, enabled):
    run = mapping(run, label)
    raw_refs = mapping(raw_refs, label + " artifacts")
    godot_ref = mapping(run.get("godot_log"), label + " Godot log")
    godot_path = PureWindowsPath(nonempty(godot_ref.get("path"), label + " Godot log path"))
    folder = godot_path.parent
    jit_path = folder / "inspector-jit.log"
    command = [str(launcher), "--godot", "--headless", "--verbose", "--fixed-fps", "60",
               "--quit-after", "120", "--log-file", str(godot_path), "--"]
    if enabled:
        command.append("-ikemen-inspector")
    require_fields(run, {"command": command, "working_directory": str(folder / "cwd"),
                         "process_environment": {"COMPlus_JitDisasm": "InputInspector:*",
                                                 "COMPlus_JitStdOutFile": str(jit_path),
                                                 "COMPlus_ReadyToRun": "0"}}, label)
    if not godot_path.is_absolute() or godot_path.name != "godot.log" or folder.name != label:
        raise ValueError(f"{label}: unexpected Godot log path")
    if PureWindowsPath(nonempty(mapping(run.get("console"), label).get("path"), label)) != folder / "console.log":
        raise ValueError(f"{label}: unexpected console log path")
    if run.get("limit") is not None:
        raise ValueError(f"{label}: capture did not finish within its execution bounds")
    exit_status = integer(run.get("exit"), label + " exit")
    godot = matching_original(raw_refs.get("godot_log"), godot_ref, root, label + " Godot log").decode("utf-8")
    console = matching_original(raw_refs.get("console"), run["console"], root, label + " console").decode("utf-8")
    jit = ""
    if run.get("jit_log") is not None:
        if PureWindowsPath(nonempty(mapping(run["jit_log"], label).get("path"), label)) != jit_path:
            raise ValueError(f"{label}: unexpected CLR log path")
        jit = matching_original(raw_refs.get("jit_log"), run["jit_log"], root, label + " CLR log").decode("utf-8")
    elif enabled or "jit_log" in raw_refs:
        raise ValueError(f"{label}: missing original CLR log reference")
    godot = godot.replace("\r\n", "\n")
    console = console.replace("\r\n", "\n")
    if not godot.startswith("Godot Engine ") or "Godot Engine " not in console:
        raise ValueError(f"{label}: missing Godot startup log")
    callbacks = {
        name: any(re.fullmatch(r"; Assembly listing for method InputInspector:"
                               + re.escape(name + args) + r":this(?:\s.*)?", line) for line in jit.splitlines())
        for name, args in INSPECTOR_CALLBACKS.items()
    }
    scene_completed = bool(INSPECTOR_SCENE.search(godot))
    # A negative launch can fail on any observed panel load, even one whose
    # remapping differs from the expected exported scene.
    panel_mentioned = "InputInspector.tscn" in godot or "InputInspector.scn" in godot or (
        "InputInspector.tscn" in console or "InputInspector.scn" in console)
    return {"exit": exit_status, "desktop_scene_loaded": bool(DESKTOP_SCENE.search(godot)),
            "inspector_exported_scene_loaded": scene_completed, "inspector_scene_seen": panel_mentioned,
            "jit_callback_listings": callbacks, "jit_log_created": run.get("jit_log") is not None,
            "reported_errors": [line for line in (godot + "\n" + console).splitlines() if INSPECTOR_ERROR.match(line)]}


def inspector_proof(proof, root, candidate):
    require_schema(proof, "inspector proof")
    require_fields(proof, {"kind": INSPECTOR_KIND, "assertion": INSPECTOR_CASE[0],
                           "case": INSPECTOR_CASE[1]}, "inspector proof")
    artifacts = mapping(proof.get("artifacts"), "inspector artifacts")
    launch_ref = mapping(artifacts.get("launch_receipt"), "inspector launch receipt")
    receipt = load(launch_ref, root, "inspector launch receipt")
    require_schema(receipt, "inspector launch receipt")
    require_fields(receipt, {"assertion": INSPECTOR_CASE[0], "case": INSPECTOR_CASE[1]},
                   "inspector launch receipt")
    collector = read_evidence(artifacts.get("collector"), root, "inspector collector")
    if inspector_capture_source(launch_ref["sha256"]) != sha256(collector):
        raise ValueError("inspector proof: launch receipt and source are not an audited collector pairing")
    job = load(artifacts.get("job_stdout"), root, "inspector job stdout")
    require_fields(mapping(job.get("receipt"), "inspector job stdout receipt"),
                   {"sha256": launch_ref["sha256"]}, "inspector job stdout receipt")
    pin = decode(matching_original(artifacts.get("candidate_pin"), receipt.get("candidate_pin"),
                                   root, "inspector candidate pin"), "inspector candidate pin")
    freeze = decode(matching_original(artifacts.get("freeze_receipt"), receipt.get("freeze_receipt"),
                                      root, "inspector freeze receipt"), "inspector freeze receipt")
    require_fields(freeze, {"commit": pin.get("commit"), "candidate_pin": receipt["candidate_pin"]},
                   "inspector freeze receipt")
    build = decode(matching_original(artifacts.get("build_receipt"), freeze.get("build"),
                                     root, "inspector build receipt"), "inspector build receipt")
    require_fields(build, {"candidate_commit": pin.get("commit"), "source_sha256": pin.get("source"),
                           "core_sha256": pin.get("core"), "game_sha256": pin.get("game"),
                           "launcher_sha256": pin.get("launcher"), "installation_sha256": pin.get("installation")},
                   "inspector build receipt")
    require_fields(freeze["build"], {"sha256": pin.get("build_receipt")}, "inspector freeze receipt build")
    launcher = inspector_installation(artifacts, receipt, pin, candidate, root)
    observations = {}
    failures = []
    for label, enabled in (("flag_on", True), ("flag_off", False)):
        observed = inspector_launch(receipt.get(label), artifacts.get(label), label.replace("_", "-"),
                                    launcher, root, enabled=enabled)
        observations[label] = observed
        expected = {"exit": 0, "desktop_scene_loaded": True, "inspector_exported_scene_loaded": enabled,
                    "inspector_scene_seen": enabled, "jit_log_created": enabled, "reported_errors": [],
                    "jit_callback_listings": dict.fromkeys(INSPECTOR_CALLBACKS, enabled)}
        failures.extend({"launch": label, "field": field, "expected": value, "observed": observed[field]}
                        for field, value in expected.items() if observed[field] != value)
    result = {"verdict": DIFFERENT if failures else PASS,
              "scope": "Windows headless launcher, exported scene load and CLR callback compilation",
              "observations": observations}
    if failures:
        result["strict_first_difference"] = failures[0]
    return result


def summarize(document, root, windows_release=False):
    require_schema(document, "summary")
    candidate = identity(document.get("candidate"), "summary.candidate")
    source_identities = document.get("references", [document.get("reference")])
    references = [identity(item, "summary.reference") for item in items(source_identities, "summary.references")]
    if not references:
        raise ValueError("summary.references: expected at least one frozen reference")
    if windows_release and (candidate["platform"] != "windows-x64"
                            or any(ref["platform"] != "windows-x64" for ref in references)):
        raise ValueError("Windows release requires native Windows x64 identities")
    requirements = [mapping(row, "summary requirement")
                    for row in items(document.get("requirements"), "summary.requirements")]
    release_scope = {}
    if windows_release:
        release_cases, release_digest = windows_release_requirements()
        release_scope["windows_release_case_map_sha256"] = release_digest
        declared = {check_identifier({**row, "case": "summary"})[0] for row in requirements}
        requirements.extend({"assertion": assertion, "cases": cases}
                            for assertion, cases in release_cases.items() if assertion not in declared)
    cases, errors = defaultdict(list), []
    supplied_failures = defaultdict(list)
    engineering_errors = []
    proofs = items(document.get("engineering_proofs", []), "summary.engineering_proofs")
    import core_snapshot_evidence
    import core_sff_evidence
    import core_workflow_evidence
    import native_baseline_evidence
    import round_recovery_evidence
    import native_input_evidence
    import native_verifier_evidence
    import headless_engine_evidence

    engineering_cases = {
        **core_workflow_evidence.CASES,
        core_snapshot_evidence.KIND: core_snapshot_evidence.CASES,
        core_sff_evidence.KIND: core_sff_evidence.CASES,
        **native_baseline_evidence.CASES,
        headless_engine_evidence.KIND: headless_engine_evidence.CASES,
        round_recovery_evidence.KIND: round_recovery_evidence.CASES,
        native_input_evidence.KIND: native_input_evidence.CASES,
        native_verifier_evidence.KIND: native_verifier_evidence.CASES,
        INSPECTOR_KIND: {INSPECTOR_CASE},
        NATIVE_MODE_KIND: NATIVE_MODE_CASES,
        CONSUMER_MODE_KIND: CONSUMER_MODE_CASES,
    }
    reserved_cases = set().union(*engineering_cases.values()) if windows_release else set()
    for ref in proofs:
        evidence = {"engineering_proof": ref}
        targets = set()
        try:
            proof = load(ref, root, "engineering proof")
            kind = proof.get("kind")
            if not isinstance(kind, str) or kind not in engineering_cases:
                raise ValueError("engineering proof: unknown proof kind")
            targets = engineering_cases[kind]
            reserved_cases.update(targets)
            if kind == INSPECTOR_KIND:
                result = {INSPECTOR_CASE[1]: inspector_proof(proof, root, candidate)}
            elif kind == NATIVE_MODE_KIND:
                import native_mode_evidence

                result = native_mode_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == CONSUMER_MODE_KIND:
                import consumer_mode_evidence

                result = consumer_mode_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == core_snapshot_evidence.KIND:
                result = core_snapshot_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == core_sff_evidence.KIND:
                result = core_sff_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == native_input_evidence.KIND:
                result = native_input_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == native_verifier_evidence.KIND:
                result = native_verifier_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind in native_baseline_evidence.CASES:
                result = native_baseline_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == round_recovery_evidence.KIND:
                result = round_recovery_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            elif kind == headless_engine_evidence.KIND:
                result = headless_engine_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            else:
                result = core_workflow_evidence.proof_results(proof, (root / ref["path"]).resolve().parent, candidate)
            for assertion, case in sorted(targets):
                case_result = {**evidence, **result[case]}
                cases[assertion, case].append(case_result)
                if case_result["verdict"] == DIFFERENT:
                    supplied_failures[assertion].append({"case": case, **case_result})
        except (OSError, ValueError, TypeError, KeyError) as error:
            reason = str(error)
            engineering_errors.append({**evidence, "reason": reason})
            for target in targets:
                cases[target].append({**evidence, "verdict": UNKNOWN, "reason": reason})
    for ref in items(document.get("comparisons"), "summary.comparisons"):
        try:
            comp = load(ref, root, "comparison manifest")
            result = compare(comp, (root / ref["path"]).resolve().parent, windows_release=windows_release)
            claims = result.get("expected_identities", {})
            if claims.get("candidate") != candidate:
                raise ValueError("candidate capture does not match the frozen installation")
            if claims.get("reference") not in references:
                raise ValueError("reference capture does not match a frozen identity")
            for check in result["checks"]:
                if (check["assertion"], check["case"]) in reserved_cases:
                    errors.append({"comparison": ref, "reason": "case requires its typed engineering proof"})
                    continue
                case_result = {
                    "verdict": check["verdict"], "comparison": ref,
                    "reason": check.get("reason"), "strict_first_difference": check.get("strict_first_difference")
                }
                cases[check["assertion"], check["case"]].append(case_result)
                if check["verdict"] == DIFFERENT:
                    supplied_failures[check["assertion"]].append({"case": check["case"], **case_result})
        except (ValueError, KeyError) as error:
            errors.append({"comparison": ref, "reason": str(error)})
    engineering_assertions = {assertion for assertion, _ in reserved_cases}
    checks, listed = [], set()
    for row in requirements:
        assertion, _ = check_identifier({**row, "case": "summary"})
        if assertion in listed:
            raise ValueError(f"summary: duplicate assertion {assertion}")
        listed.add(assertion)
        failures = supplied_failures.get(assertion, [])
        if "excluded" in row:
            if failures:
                checks.append({"assertion": assertion, "verdict": DIFFERENT, "supplied_failures": failures})
                continue
            if (windows_release and assertion.startswith(("T60-", "T67-", "T68-"))) or (
                    assertion in engineering_assertions):
                checks.append({"assertion": assertion, "verdict": UNKNOWN,
                               "reason": "required Windows acceptance gate cannot be excluded"})
                continue
            excluded = mapping(row["excluded"], f"{assertion} exclusion")
            nonempty(excluded.get("reason"), f"{assertion} exclusion reason")
            read_evidence(excluded.get("evidence"), root, f"{assertion} exclusion evidence")
            if "cases" in row:
                raise ValueError(f"{assertion}: exclusion cannot also require cases")
            checks.append({"assertion": assertion, "verdict": EXCLUDED, "exclusion": excluded})
            continue
        required = mandatory_cases(row.get("cases"), f"{assertion} cases")
        if windows_release:
            required = list(dict.fromkeys([*release_cases.get(assertion, ()), *required]))
        results = {}
        for case in required:
            found = cases.get((assertion, case), [])
            if len(found) == 1:
                results[case] = found[0]
            elif len(found) > 1:
                duplicate = ("ambiguous duplicate engineering proof for one case"
                             if (assertion, case) in reserved_cases
                             else "ambiguous duplicate comparison for one case")
                results[case] = next((result for result in found if result["verdict"] == DIFFERENT),
                                     {"verdict": UNKNOWN, "reason": duplicate})
            else:
                if (assertion, case) in reserved_cases:
                    reason = "no engineering proof covers the required case"
                else:
                    reason = errors[0]["reason"] if errors else "no comparison covers the required case"
                results[case] = {"verdict": UNKNOWN, "reason": reason}
        code = exit_code(results.values())
        verdict = DIFFERENT if failures else UNKNOWN if code == 2 else (
            TOLERATED if any(case["verdict"] == TOLERATED for case in results.values()) else PASS)
        checks.append({"assertion": assertion, "verdict": verdict, "cases": results,
                       "supplied_failures": failures})
    for assertion in sorted(supplied_failures.keys() - listed):
        checks.append({"assertion": assertion, "verdict": DIFFERENT,
                       "supplied_failures": supplied_failures[assertion]})
    if windows_release:
        for assertion in sorted(listed - release_cases.keys()):
            checks.append({"assertion": assertion, "verdict": UNKNOWN, "reason": "outside the Windows release ticket scope"})
    return {"schema": SCHEMA, "rules_version": SUMMARY_RULES_VERSION, "candidate": candidate, "references": references,
            "checks": checks, "invalid_comparisons": errors, **release_scope,
            **({"invalid_engineering_proofs": engineering_errors} if "engineering_proofs" in document else {}),
            "windows_release_ready": bool(windows_release and checks and not errors and not engineering_errors
                                          and all(map(acceptable, checks)))}


def make_reference(path, root):
    path = path.resolve(strict=True)
    if not path.is_relative_to(root) or not path.is_file():
        raise ValueError(f"{path}: expected file inside the capture directory")
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    return {"path": path.relative_to(root).as_posix(), "sha256": digest}


def key_paths(inputs):
    for entry in inputs:
        name, separator, path = entry.partition("=")
        if not separator or not name or not path:
            raise ValueError(f"{entry}: expected name=path")
        yield name, Path(path)


def record(args):
    root = args.output.parent.resolve() if args.output else args.document.parent.resolve()
    scenario_ref = make_reference(args.document, root)
    scenario = read_scenario(scenario_ref, root)
    verify_command(args.command, scenario, args.adapter, args.role)
    trace = make_reference(args.trace, root)
    # Partial capture is valid evidence of a timeout; compare will keep its checks pending.
    require_schema(load(trace, root, "trace"), "trace")
    installation = make_reference(args.installation, root)
    build = identity({"build": args.build, "installation_sha256": installation["sha256"],
                      "platform": args.platform, "architecture": CAPTURE_ARCHITECTURE[args.platform]}, "capture")
    return {"schema": SCHEMA, "role": args.role, "identity": build, "scenario_sha256": scenario_ref["sha256"],
            "adapter": args.adapter,
            "command": args.command, "trace": trace, "installation": installation,
            "inputs": {name: make_reference(path, root)["sha256"] for name, path in key_paths(args.input)},
            "artifacts": {name: make_reference(path, root) for name, path in key_paths(args.artifact)}}


def exit_code(checks):
    return max((2 if check["verdict"] == UNKNOWN else 1 if check["verdict"] == DIFFERENT else 0
                for check in checks), default=2)


def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    command = []
    if argv[:1] == ["record"] and "--command" in argv:
        separator = argv.index("--command")
        command = argv[separator + 1:]
        argv = argv[:separator]
    parser = argparse.ArgumentParser(description=__doc__)
    operations = parser.add_subparsers(dest="operation", required=True)
    for name in ("compare", "summarize", "record"):
        sub = operations.add_parser(name)
        sub.add_argument("document", type=Path)
        sub.add_argument("--output", type=Path)
        if name == "summarize":
            sub.add_argument("--windows-release", action="store_true")
        if name == "record":
            sub.add_argument("--role", choices=("reference", "candidate"), required=True)
            sub.add_argument("--platform", choices=CAPTURE_ARCHITECTURE, required=True)
            sub.add_argument("--adapter", choices=("native", "matchtrace"), default="native")
            sub.add_argument("--build", required=True)
            sub.add_argument("--installation", type=Path, required=True)
            sub.add_argument("--trace", type=Path, required=True)
            sub.add_argument("--input", action="append", default=[], metavar="NAME=PATH")
            sub.add_argument("--artifact", action="append", default=[], metavar="NAME=PATH")
            sub.add_argument("--command", nargs=argparse.REMAINDER, help="the actual invocation, including launcher delimiters")
    args = parser.parse_args(argv)
    try:
        if args.operation == "record":
            args.command = command
            if not args.command:
                raise ValueError("capture.command: expected the actual invocation")
            result = record(args)
        else:
            document = decode(args.document.read_bytes(), args.operation)
            root = args.document.parent.resolve()
            result = (compare(document, root) if args.operation == "compare"
                      else summarize(document, root, args.windows_release))
        output = json.dumps(result, ensure_ascii=True, indent=2) + "\n"
        if args.output:
            with args.output.open("x", encoding="utf-8") as stream:
                stream.write(output)
        else:
            sys.stdout.write(output)
        if "checks" not in result:
            return 0
        invalid = result.get("invalid_comparisons") or result.get("invalid_engineering_proofs")
        return max(exit_code(result["checks"]), 2 if invalid else 0)
    except (ValueError, OSError, KeyError) as error:
        rules_version = SUMMARY_RULES_VERSION if args.operation == "summarize" else RULES_VERSION
        result = {"schema": SCHEMA, "rules_version": rules_version,
                  "checks": [{"verdict": UNKNOWN, "reason": str(error)}]}
        sys.stdout.write(json.dumps(result, ensure_ascii=True, indent=2) + "\n")
        return 2


if __name__ == "__main__":
    sys.exit(main())
