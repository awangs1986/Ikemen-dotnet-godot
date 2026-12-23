"""Official Windows QuickVS teams. Distinct palettes, no scripted states, no assigned life or power."""
import json

# Historical T46 team-ai.json scenario names. Only the shape and two seeds
# are public. Never infer private per-slot baselines from first action codes.
FORMATIONS = ("m00n11", "m10n21", "m01n12", "m11n22", "m33n22", "m13n32",
              "m31n23", "m20n21", "m02n12", "m22n22", "m11n44")
DIMENSIONS = tuple(f"{form}-s{seed}-p{side}" for form in FORMATIONS
                   for seed in (783, 6129) for side in (0, 1, 2))

# Each controls arm changes only P1 AI or which of the two P1 roster entries leads.
PILOT = {
    "simul": ("m11n22", 8, False),
    "tag": ("m33n22", 8, False),
    "mixed": ("m13n22", 8, False),
    "mixed-reverse": ("m13n22", 8, True),
    "mixed-level1": ("m13n22", 1, False),
    "mixed-level4": ("m13n22", 4, False),
    "turns": ("m22n22", 8, False),
    "turns-single": ("m20n21", 8, False),
}
CASES = tuple(PILOT)


def make_tape(name):
    shape, ai, reverse = PILOT[name]
    args = ["-nojoy", "-nosound"]
    palettes = [2, 1, 3, 4]
    if reverse:
        palettes[0], palettes[2] = palettes[2], palettes[0]
    for slot in range(1, 5):
        if slot == 4 and shape == "m20n21":
            continue
        p = f"-p{slot}"
        # P1's partner plays an independently identifiable stock character.
        first = slot == (3 if reverse else 1)
        fighter = "kfm720" if slot % 2 and not first else "kfm_zss"
        args += [p, f"chars/{fighter}/{fighter}.def", p+".pal", str(palettes[slot-1]),
                 p+".ai", str(ai if slot == 1 else 8)]
    args += ["-tmode1", shape[1], "-tmode2", shape[2], "-s", "stages/kfm.def",
             "-rounds", "1", "-time", "3", "-draws", "0", "-log", "quick-match.log"]
    return dict(schema=1, id="r21-"+name, entry="game", seed=1729, arguments=args, input=[],
                ui_from_startup=True, prevent_frame_skip=True, observe_damage=True, observe_match_lineup=True,
                limits=dict(ui=1200, battle=3800))


def build_tapes(templates):
    for name in CASES:
        yield name, (json.dumps(make_tape(name), separators=(",",":"))+"\n").encode()
