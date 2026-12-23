"""Official Windows QuickVS teams. Distinct palettes, no scripted states, no assigned life or power."""
import json

# Historical T46 team-ai.json scenario names. Only the shape and two seeds
# are public. Never infer private per-slot baselines from first action codes.
FORMATIONS = ("m00n11", "m10n21", "m01n12", "m11n22", "m33n22", "m13n32",
              "m31n23", "m20n21", "m02n12", "m22n22", "m11n44")
DIMENSIONS = tuple(f"{form}-s{seed}-p{side}" for form in FORMATIONS
                   for seed in (783, 6129) for side in (0, 1, 2))

# Public reconstruction with own explicit levels. T46's archived Robot scripts
# and directed outcome flags are not applied to the stock QuickVS participants.
CASES = DIMENSIONS


def make_tape(name):
    if name not in CASES:
        raise ValueError(name)
    shape, seed, changed = name.split("-")
    args = ["-nojoy", "-nosound"]
    for slot in range(1,9):
        side = 1 if slot%2 else 2
        if (slot+1)//2 > int(shape[3+side]):
            continue
        fighter = "kfm720" if (slot-1)//2%2 else "kfm_zss"
        p = f"-p{slot}"
        level = 8 if slot == int(changed[1]) else 4
        args += [p,f"chars/{fighter}/{fighter}.def",p+".pal",str(slot),p+".ai",str(level)]
    args += ["-tmode1",shape[1],"-tmode2",shape[2],"-s","stages/kfm.def",
             "-rounds","1","-time","3","-draws","0","-log","quick-match.log"]
    return dict(schema=1,id="r21-"+name,entry="game",seed=int(seed[1:]),arguments=args,input=[],
                ui_from_startup=True,prevent_frame_skip=True,observe_damage=True,observe_match_lineup=True,
                limits=dict(ui=1200,battle=3800))


def build_tapes(templates):
    for name in CASES:
        yield name,(json.dumps(make_tape(name),separators=(",",":"))+"\n").encode()
