"""Continue only the KFM720 and KFM ZSS 3000 tails for 160 neutral ticks."""
import json
from r09_dense import make_tape as original, plan

GROUPS = ("special",)


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    return ("kfm720-p1-special", "kfm_zss-p1-special")


def make_tape(name):
    if name not in cases("special"):
        raise ValueError(name)
    tape = original(name)
    tape["input"].extend(dict(tick=t, domain="battle", players=[0,0]) for t in range(2400,2560))
    tape["stop"]["tick"] = 2559
    tape["limits"]["battle"] = 2600
    return tape


def build_tapes(templates):
    for name in cases("special"):
        yield name, (json.dumps(make_tape(name),separators=(",",":")) + "\n").encode()
