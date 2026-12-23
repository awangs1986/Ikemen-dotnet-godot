"""Validate the closed replay's selection and server return after a settled draw."""

import hashlib
import json

from check_public_replay_checkpoints import scenario
from check_replay_victory_eof import combat_rows, edited_tape, outcomes


TAPE_SHA256 = "a2cdd4bbacd77dfd88094876eb59a01c0abd138c36f6a2b26426ce1d2493fff4"


def fixture():
    wire = bytearray(edited_tape(1, "confirm"))
    for tick in range(100, 104):
        # Slot 3 cancels the first synchronized team selection.
        offset = 4010 + 64 * tick + 16
        if wire[offset:offset + 8] != bytes(8):
            raise ValueError(f"expected a neutral controller record at offset {offset}")
        wire[offset:offset + 2] = (8192).to_bytes(2, "little")
    if hashlib.sha256(wire).hexdigest() != TAPE_SHA256:
        raise ValueError("stage reentry tape differs from the frozen Go run")
    spec = scenario()
    spec.update(id="stock-versus-team-slot-3-cancel", stop={"domain": "ui", "tick": 1080})
    return bytes(wire), spec


def return_stages(trace):
    return [(row["tick"], row["values"]["stage"]) for row in trace["events"]
            if row["domain"] == "ui" and row["key"] == "ui-stage" and row["tick"] >= 1008]


def verify(candidate, reference):
    if candidate["completion"] != "complete" or reference["completion"] != "complete":
        raise ValueError("stage reentry trace incomplete")
    if len(combat_rows(reference)) != 733:
        raise ValueError("unexpected frozen Go battle length")
    for original, port in zip(combat_rows(reference), combat_rows(candidate), strict=True):
        if original != port:
            raise ValueError(f"first battle difference: {json.dumps([original, port], ensure_ascii=False)}")
    if outcomes(candidate) != outcomes(reference):
        raise ValueError(f"stage reentry lifecycle differs: {outcomes(candidate)}")
    expected = [(1008, "select"), (1019, "title"), (1021, "replay-select")]
    if return_stages(candidate) != expected or return_stages(reference) != expected:
        raise ValueError(f"stage reentry UI stages differ: {return_stages(candidate)}")

    expected_inputs = [(tick, "select" if tick < 1019 else "title" if tick < 1021 else "replay-select")
                       for tick in range(1008, 1081)]
    for trace in (reference, candidate):
        return_inputs = [(row["tick"], row["values"].get("stage")) for row in trace["observations"]
                         if (row["domain"], row["phase"]) == ("ui", "input") and row["tick"] >= 1008]
        if return_inputs != expected_inputs:
            raise ValueError(f"stage reentry actual return inputs differ: {return_inputs}")
