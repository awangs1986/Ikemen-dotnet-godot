"""Compare both slots at the end-of-tick match boundary with the pinned movement recorder."""
import json
from pathlib import Path
import sys

REFERENCE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REFERENCE))
from reference import NumberToken, binary32, first_change

FLOAT_FIELDS = ("position", "velocity", "size_box", "screen_limits")


def numbers(text):
    return json.loads(text, parse_int=lambda n: NumberToken(n) if n == "-0" else int(n),
                      parse_float=NumberToken)


def original(path):
    cases = {}
    for line in path.read_bytes().splitlines():
        row = numbers(line)
        name = row.pop("case")
        if "frame" in row:
            cases[name].append(row)
        else:
            cases[name] = []
    return cases


def normalized(row):
    result = dict(row)
    result["players"] = []
    for slot in row["players"]:
        fighter = dict(slot)
        for name in FLOAT_FIELDS:
            fighter[name] = [binary32(n) for n in fighter[name]]
        fighter["local_scale"] = binary32(fighter["local_scale"])
        fighter["facing"] = binary32(fighter["facing"])
        result["players"].append(fighter)
    return result


def compare(expected, trace, details):
    recorded = numbers(trace.read_bytes())["frames"]
    debug = numbers(details.read_bytes())
    if len(expected) != len(recorded) or len(expected) != len(debug):
        return {"field": "frame count", "reference": len(expected), "trace": len(recorded), "details": len(debug)}
    for row, reference, detail in zip(recorded, expected, debug):
        for slot, player in enumerate(row["players"], 1):
            observed = detail[f"player{slot}"]
            player.update(velocity=[observed["velocity"][axis] for axis in ("x", "y", "z")],
                          size_box=[observed["size_box"][side] for side in ("left", "top", "right", "bottom")],
                          screen_limits=[observed["screen_left"], observed["screen_right"]],
                          local_scale=observed["local_scale"], holdfwd="holdfwd" in observed["commands"])
        change = first_change(normalized(reference), normalized(row), "")
        if change:
            return {"frame": reference["frame"], **change}
    return None
