"""Single-frame response probes anchored to the r09go01 commits, plus longer follow-up windows."""
import json
from r09_cases import cases as mirrors, make_tape as original

# Attacker was in 200 with control off through 304, returned to 0 with control at 305.
# X can cancel 200. Test a jump separately. Cancellation probes bracket the command
# predicates time > 6 or animElemTime(3) > 0 after the original's hit stop.
EDGES = {
    "kfm720": dict(airguard=302, jumphit=313, standguard=302, standhit=308),
    "kfm_zss": dict(airguard=302, jumphit=313, standguard=302, standhit=309),
    "kfm_zaxis": dict(airguard=309, jumphit=313, standguard=309, standhit=309),
}
GROUPS = ("airguard", "standguard", "jumphit", "standhit", "cancel", "long", "crouchguard")


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    for base in mirrors("air"):
        if group == "crouchguard" and base.endswith("-airguard"):
            for tick in {"kfm720": (), "kfm_zss": (312, 313, 314), "kfm_zaxis": (320, 321, 322, 323)}[base.split("-")[0]]:
                yield base.replace("-airguard", f"-crouchguard-x{tick}")
        if group == "cancel" and base.endswith("-airguard"):
            for offset in (-1, 0, 1):
                yield f"{base}-c{offset+1}"
        elif group == "long" and base.endswith("-airguard"):
            yield base.replace("-airguard", "-follow-long")
        elif base.endswith("-" + group):
            for role in ("d0", "d1", "a0", "a1"):
                yield f"{base}-{role}"


def probe(name):
    fighter, slot, branch, role = name.split("-")
    base = name.rsplit("-", 1)[0]
    attacker = int(slot[1])
    if role.startswith("x"):
        return dict(base=base, tick=int(role[1:]), command="x", slot=3-attacker, bit=128, target=400)
    if role == "long":
        return dict(base=base, tick=422, command=None, slot=None, bit=0, target=None)
    if role.startswith("c"):
        tick = (300 if fighter == "kfm720" else 297) + int(role[1]) - 1
        return dict(base=base, tick=tick, command="x", slot=attacker, bit=128, target=200)
    if role.startswith("a"):
        depth = fighter == "kfm_zaxis"
        return dict(base=base, tick=305 + int(role[1]), command="z" if depth else "holdup",
                    slot=attacker, bit=512 if depth else 1, target=40)
    return dict(base=base, tick=EDGES[fighter][branch] + int(role[1]), command="x",
                slot=3-attacker, bit=128, target=600 if branch in ("airguard", "jumphit") else 200)


def make_tape(name):
    p = probe(name)
    tape = original(p["base"])
    tape["id"] = "r09-" + name
    if p["command"] is None:
        tape["stop"]["tick"] = 506
        tape["input"].extend(dict(domain="battle", tick=t, players=[0, 0]) for t in range(422, 507))
    else:
        tape["observe_command"] = p["command"]
        row = tape["input"][p["tick"] - 207]
        if row["tick"] != p["tick"] or row["players"][p["slot"]-1] & p["bit"]:
            raise ValueError("Cannot isolate " + name)
        row["players"][p["slot"]-1] |= p["bit"]
    return tape


def build_tapes(templates):
    for group in GROUPS:
        for name in cases(group):
            yield name, (json.dumps(make_tape(name), separators=(",", ":")) + "\n").encode()
