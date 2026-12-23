"""Isolate the X edge just before and just after contact in the airguard baseline."""
import json
from r09_cases import make_tape as original

GROUPS = ("buffer",)


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    for fighter in ("kfm_zss", "kfm_zaxis"):
        for slot in (1, 2):
            for tick in (288, 289):
                yield f"{fighter}-p{slot}-airguard-b{tick}"


def probe(name):
    if name not in cases("buffer"):
        raise ValueError(name)
    base, window = name.rsplit("-", 1)
    return dict(base=base, tick=int(window[1:]), command="x", slot=int(base.split("-")[1][1]), bit=128, target=200)


def make_tape(name):
    p = probe(name)
    tape = original(p["base"])
    tape.update(id="r09-"+name, observe_command=p["command"])
    row = tape["input"][p["tick"]-207]
    if row["tick"] != p["tick"] or row["players"][p["slot"]-1] != 0:
        raise ValueError("Non-neutral attacker")
    row["players"][p["slot"]-1] = p["bit"]
    return tape


def build_tapes(templates):
    for name in cases("buffer"):
        yield name, (json.dumps(make_tape(name), separators=(",", ":")) + "\n").encode()
