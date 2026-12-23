"""Distinguish replay bytes read by the screen from axes consumed by primary fighters."""
import struct


def check_axes(values, wire, offset, enabled):
    players = [list(struct.unpack_from("6b", wire, offset + slot * 8 + 2)) if active else None
               for slot, active in enumerate(enabled)]
    if values["players"] != players or values["replay_frame_offset"] != (offset if any(enabled) else None):
        raise ValueError((offset, enabled, players, values))


def check_victory_axes(trace, wire, enabled=(False, False)):
    # The locked Simul recording has one settlement sample after the deciding tick.
    if wire[36586:36594] != b"IKRPLSYN" or len(wire) != 36602 + 2039 * 64:
        raise ValueError("Unexpected Simul recording boundary")
    samples = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "analog-input"]
    if [r["tick"] for r in samples] != list(range(2039)):
        raise ValueError("Missing analog observation")
    for tick, sample in enumerate(samples):
        check_axes(sample["values"], wire, 36602 + tick * 64, (True, True) if tick <= 1685 else enabled)


def negative_controls():
    wire = bytes(64) + struct.pack("2x6b2x6b", -128, 5, 0, 0, 0, 127, *([0] * 6))
    first, second = [-128, 5, 0, 0, 0, 127], [0] * 6
    rejected = 0
    for slots in ((first, second), (None, second), (first, None), (None, None)):
        mask = tuple(slot is not None for slot in slots)
        values = dict(players=list(slots), replay_frame_offset=64 if any(mask) else None)
        check_axes(values, wire, 64, mask)
        for field in (0, 1, "offset"):
            changed = dict(values, players=list(slots))
            if field == "offset":
                changed["replay_frame_offset"] = None if any(mask) else 64
            else:
                changed["players"][field] = None if mask[field] else [0] * 6
            try:
                check_axes(changed, wire, 64, mask)
            except ValueError:
                rejected += 1
            else:
                raise ValueError("Missed disabled slot or cursor mutation")
    return rejected
