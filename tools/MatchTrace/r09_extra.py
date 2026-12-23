"""Stock digital completion probes for remaining EX tiers and defensive commands."""
import json
from r09_cases import FIGHTERS, make_tape as mirror
from r09_dense import MOVES

GROUPS = ("ex", "noex", "block", "noblock")


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    return tuple(fighter+"-p1-"+group for fighter in FIGHTERS)


def plan(name):
    fighter, _, group = name.split("-")
    if name not in cases(group):
        raise ValueError(name)
    axis = fighter == "kfm_zaxis"
    jump, low = (512,64) if axis else (1,2)
    windows = []
    def add(start, target, bits, offset, kind):
        windows.append(dict(start=start,target=target,bits=list(bits),tick=start+offset,kind=kind))
    if group in ("ex","noex"):
        for i,target in enumerate((1020,1120,1420,1070)):
            start = 225+i*512
            for j in range(6):
                add(start+j*56,1210,[2,6,4,260],3,"charge")
            motion, buttons = MOVES[target]
            add(start+336,target,[*motion,motion[-1] | (buttons if group=="ex" else 0)],3,group)
    else:
        x = 128 if group=="block" else 0
        # Actual command definitions: $F,x. Maintain a directional down input
        # or the Z Axis crouch button until the defensive command is dispatched.
        add(225,1300,[8,x],1,group)
        add(305,1320,[low]*4+[low|8,low|x]+[low]*5,5,group)
        add(395,1340,[jump]+[0]*10+[8,x],12,group)
        add(607,1300,[8,x],1,group)
    return windows


def make_tape(name):
    fighter, _, group = name.split("-")
    blocking = group in ("block","noblock")
    stop = 729 if blocking else 2289
    tape = mirror(fighter+"-p1-whiff")
    rows = [[0,0] for _ in range(stop+1)]
    if blocking:
        for t in range(530,599):
            rows[t][1] = 4
        rows[606][1] = 128
    for w in plan(name):
        for t,mask in enumerate(w["bits"],w["start"]):
            if rows[t][0]:
                raise ValueError("Overlapping input")
            rows[t][0] = mask
        if w["kind"] in ("ex","noex"):
            for t in range(w["tick"]+94,w["tick"]+150):
                rows[t][0] = 4
    tape.update(id="r09-"+name,observe_command="blocking" if blocking else "y",
                input=[dict(domain="battle",tick=t,players=rows[t]) for t in range(207,stop+1)])
    tape["limits"]["battle"] = 2400
    tape["stop"]["tick"] = stop
    return tape


def build_tapes(templates):
    for group in GROUPS:
        for name in cases(group):
            yield name,(json.dumps(make_tape(name),separators=(",",":"))+"\n").encode()
