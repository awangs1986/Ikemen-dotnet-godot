"""Inspect the R34 camera readout without reconstructing the native scene from video."""
import math
import struct
from camera_matrix import CASES, TICKS


def f32(value):
    return struct.unpack("<f", struct.pack("<f", value))[0]


def markers(lines):
    result = []
    for line in lines:
        if "[r34]" not in line:
            continue
        fields = line.partition("[r34]")[2].split()
        if len(fields) != 12:
            raise ValueError(f"Invalid camera marker {line[:220]}")
        clock, side, freeze = map(int, fields[:3])
        values = list(map(float, fields[3:]))
        if side not in (1, 2) or freeze not in (0, 1) or not all(map(math.isfinite, values)):
            raise ValueError(f"Invalid camera reading {line[:220]}")
        result.append([clock, side, freeze, *values])
    return result


def sample(name, trace, lines):
    if name not in CASES or trace["completion"] != "complete":
        raise ValueError("Unexpected camera scene or incomplete trace")
    rows = markers(lines)
    camera = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "camera"]
    committed = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
    if [r["tick"] for r in camera] != list(range(TICKS)) or len(committed) != TICKS:
        raise ValueError("Missing camera or end sample")
    frames = [c["values"] for c in camera]
    gaps = []
    for i, (c, end) in enumerate(zip(frames, committed, strict=True)):
        if end["tick"] != i or c["engine_tick"] != end["values"]["engine_tick"]:
            raise ValueError(f"Camera sample from a different frame at {i}")
    # The script reads the camera before the action commits. Its clock must
    # remain independent of the zero-based battle tape and the refresh count.
    for side in (1, 2):
        ticks = [t for t, player, *_ in rows if player == side]
        if ticks != sorted(set(ticks)) or not set(range(5, 32)).issubset(ticks):
            gaps.append(f"Missing or repeated live script clock for P{side}")
    expected = {"hold-one": [9], "hold-four": [9, 10, 11, 12]}.get(name, [])
    if [t for t, player, freeze, *_ in rows if player == 1 and freeze] != expected:
        gaps.append("P1 CameraFreeze timeline")
    if name == "views" and not any(c["center"][0] == -101.25 for c in frames):
        gaps.append("Free view not reached")
    if len({c["scale"] for c in frames}) < 2:
        gaps.append("No change to physical zoom")
    if name in ("flat-z", "depth"):
        depth = {row[0]: row[-2] for row in rows if row[1] == 2}
        if depth.get(9) != 43 or depth.get(10) != (43 if name == "depth" else 0):
            gaps.append("P2 Z not observed before and after stage bounds")
    if name == "fixed" and any(c["center"][0] * 4 != round(c["center"][0] * 4) for c in frames):
        gaps.append("Inactive zoom must round the centre after tracking")
    if not any(c["draw"][0] != c["center"][0] for c in frames):
        gaps.append("Scripted draw zoom not observed")
    lost = []
    for i, c in enumerate(frames):
        left, right = map(f32, c["viewport"])
        midpoint = f32(f32(left + right) / 2)
        source = f32(c["center"][0])
        if midpoint != source:
            lost.append([i, source, midpoint])
    return dict(ticks=len(frames), script=rows, camera=frames, gaps=gaps, midpoint_loss=lost)


def controls(witness, compare):
    """Mutate copies only. A one-bit centre error and a moved viewport are distinct failures."""
    from copy import deepcopy
    faults = {}
    for label, field, column in (("viewport-only", "viewport", 0), ("draw-only", "draw", 1)):
        changed = deepcopy(witness["camera"])
        changed[8][field][column] += 1
        faults[label] = compare(witness["camera"], changed)
    changed = deepcopy(witness["script"])
    if changed:
        index = next(i for i, row in enumerate(changed) if row[:2] == [9, 1])
        changed[index][2] ^= 1
        faults["freeze-one-tick"] = compare(witness["script"], changed)
    if witness["midpoint_loss"]:
        tick, _, midpoint = witness["midpoint_loss"][0]
        changed = deepcopy(witness["camera"])
        changed[tick]["center"][0] = midpoint
        faults["rounded-center"] = compare(witness["camera"], changed)
    return faults
