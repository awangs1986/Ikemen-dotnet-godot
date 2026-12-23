"""Bind the normal Replay Select trace's consumed battle inputs to an Ikemen v2 public file."""
import argparse
import hashlib
import json
from pathlib import Path
import struct

SYNC = b"IKRPLSYN"
FRAME_WIDTH = 64
SLOT = struct.Struct("<h6b")


def parse_file(data):
    if len(data) < 14 or data[:10] != b"IKRPLCFG\x02\x00":
        raise ValueError("expected a complete Ikemen public replay v2 header")
    cursor = 14 + struct.unpack_from("<I", data, 10)[0]
    if data[cursor:cursor + 8] != SYNC:
        raise ValueError("the replay config must be followed by its first synchronization marker")
    boundaries, markers = set(), []
    while cursor < len(data):
        if data[cursor:cursor + 8] == SYNC:
            if cursor + 16 > len(data):
                raise ValueError(f"truncated synchronization marker at {cursor}")
            seed, time = struct.unpack_from("<ii", data, cursor + 8)
            markers.append({"offset": cursor, "seed": seed, "preMatchTime": time})
            cursor += 16
        else:
            if cursor + FRAME_WIDTH > len(data):
                raise ValueError(f"truncated input frame at {cursor}")
            boundaries.add(cursor)
            cursor += FRAME_WIDTH
    return boundaries, markers


def check_return_guard(path, trace, start):
    """One recording plus Back; Down is pressed on return, released, and pressed again."""
    samples = [row for row in trace["observations"]
               if row["domain"] == "ui" and row["phase"] == "input" and start <= row["tick"] <= start + 3]
    if [row["tick"] for row in samples] != list(range(start, start + 4)):
        raise ValueError(f"{path.name}: missing, duplicate or reordered Replay Select input")
    rows = [row["values"] for row in samples]
    recording = rows[0].get("selected")
    if not recording or recording == "back":
        raise ValueError(f"{path.name}: expected the recording selected on return")
    for index, row in enumerate(rows):
        expected = recording if index < 3 else "back"
        if (row.get("stage") != "replay-select" or row.get("selected") != expected
                or row.get("input") != [2 if index % 2 == 0 else 0, 0]):
            raise ValueError(f"{path.name}: first replay-return guard difference at UI tick {start + index}: {row}")
    return {"firstDownIgnored": start, "nextDownApplied": start + 2, "selectedAfter": "back"}


def bind(path, data, boundaries, *, return_guard=False):
    trace = json.loads(path.read_text(encoding="utf-8"))
    if trace["completion"] != "complete":
        raise ValueError(f"{path.name}: replay capture did not complete")
    returns = [r for r in trace["events"] if r["key"] == "replay-return"]
    if len(returns) != 1 or returns[0]["domain"] != "ui":
        raise ValueError(f"{path.name}: normal Replay Select return was not witnessed exactly once")
    resolution = [r for r in trace["events"] if r["key"] == "match-resolved"]
    if len(resolution) != 1:
        raise ValueError(f"{path.name}: expected one resolved match")
    inputs = {}
    for row in trace["observations"]:
        if (row["domain"], row["phase"]) != ("battle", "input"):
            continue
        if row["tick"] in inputs:
            raise ValueError(f"{path.name}: duplicate digital sample at {row['tick']}")
        inputs[row["tick"]] = row["values"]["input"]
    bound, ticks, synthetic = {}, set(), 0
    for row in trace["observations"]:
        if (row["domain"], row["phase"]) != ("battle", "analog-input"):
            continue
        tick, value = row["tick"], row["values"]
        if tick in ticks:
            raise ValueError(f"{path.name}: duplicate analog sample at {tick}")
        ticks.add(tick)
        offset = value["replay_frame_offset"]
        if offset is None:
            synthetic += 1
            continue
        if offset not in boundaries or offset in bound:
            raise ValueError(f"{path.name}: invalid or repeated consumed offset {offset} for {tick}")
        slots = [SLOT.unpack_from(data, offset + i * SLOT.size) for i in range(2)]
        digital, analog = [s[0] for s in slots], [list(s[1:]) for s in slots]
        if inputs.get(tick) != digital or value["players"] != analog:
            raise ValueError(f"{path.name}: first wire difference at tick {tick}, public offset {offset}")
        bound[offset] = tick
    if not bound or ticks != inputs.keys():
        raise ValueError(f"{path.name}: incomplete or missing public battle samples")
    summary = {"boundBattleInputs": len(bound), "syntheticUnbound": synthetic, "firstOffset": min(bound),
               "lastOffset": max(bound), "result": resolution[0]["values"], "returnTick": returns[0]["tick"],
               "traceSha256": hashlib.sha256(path.read_bytes()).hexdigest()}
    if return_guard:
        summary["returnGuard"] = check_return_guard(path, trace, returns[0]["tick"])
    return bound, summary


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("replay", type=Path)
    p.add_argument("candidate_trace", type=Path)
    p.add_argument("output", type=Path)
    p.add_argument("--original-trace", type=Path)
    p.add_argument("--check-return-guard", action="store_true",
                   help="Require one recording and the Down/neutral/Down/neutral probe immediately after EOF")
    args = p.parse_args()
    data = args.replay.read_bytes()
    boundaries, markers = parse_file(data)
    port, candidate = bind(args.candidate_trace, data, boundaries, return_guard=args.check_return_guard)
    report = {"scope": "Public byte offsets, the two lead slots' digital/analog samples, result and return; not full combat state.",
              "fileSha256": hashlib.sha256(data).hexdigest(), "syncMarkers": markers, "candidate": candidate}
    if args.original_trace:
        go, original = bind(args.original_trace, data, boundaries, return_guard=args.check_return_guard)
        common = sorted(go.keys() & port.keys())
        if not common or original["result"] != candidate["result"]:
            raise ValueError("missing shared wire observations or different match result")
        report.update(original=original, sharedWireOffsets=len(common),
                      onlyOriginal=len(go) - len(common), onlyCandidate=len(port) - len(common),
                      firstSharedOffset=common[0], lastSharedOffset=common[-1])
    with args.output.open("x", encoding="utf-8") as output:
        json.dump(report, output, indent=2)
        output.write("\n")


if __name__ == "__main__":
    main()
