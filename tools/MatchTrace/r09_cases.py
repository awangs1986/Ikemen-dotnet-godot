"""Frozen digital inputs for the official QuickVS mirrors. No engine or device access."""
import json

FIGHTERS = ("kfm720", "kfm_zss", "kfm_zaxis")
GROUPS = {
    "air": ("airguard", "jumphit", "standguard", "standhit"),
    "low": ("neutral", "crouchguard", "highlow", "follow", "early"),
    "counter": ("counter315", "counter316", "counter317"),
    "throw": ("throwfront", "throwback", "nothrow", "far"),
    "motion": ("step", "jump", "reverse", "whiff"),
    "depth": ("up", "down", "idle"),
}


def cases(group):
    for fighter in FIGHTERS:
        if group == "depth" and fighter != "kfm_zaxis":
            continue
        for slot in (1, 2):
            for branch in GROUPS[group]:
                yield f"{fighter}-p{slot}-{branch}"


def make_tape(name):
    fighter, player, branch = name.split("-")
    slot = int(player[1])
    if fighter not in FIGHTERS or player not in ("p1", "p2"):
        raise ValueError(name)
    group, = (g for g, branches in GROUPS.items() if branch in branches)
    if group == "depth" and fighter != "kfm_zaxis":
        raise ValueError(name)
    forward, back = (8, 4) if slot == 1 else (4, 8)
    jump, crouch = (512, 64) if fighter == "kfm_zaxis" else (1, 2)
    fighter_path = f"chars/{fighter}/{fighter}.def"
    stage = "stages/stageZ.def" if group == "depth" else "stages/kfm.def"
    args = ["-nojoy", "-nosound", "-p1", fighter_path, "-p2", fighter_path,
            "-s", stage, "-rounds", "1", "-time", "99", "-draws", "0", "-p1.pal", "2", "-p2.pal", "1"]
    stop = 506 if group in ("throw", "depth") else 421
    rows = []
    for t in range(207, stop + 1):
        attack = defend = 0
        if group == "depth":
            if 209 <= t <= 234:
                attack = {"up": 1, "down": 2, "idle": 0}[branch]
        elif group == "motion":
            if branch == "step" and t == 209:
                attack = forward
            if branch == "jump" and t == 281:
                attack = jump
            if branch == "reverse" and 209 <= t <= 277:
                attack = back
            if branch in ("reverse", "whiff") and t == 285:
                attack = 128
        elif branch != "far" and 209 <= t <= 277:
            attack = forward
        elif group == "air":
            if t == 285:
                attack = 128
            if branch in ("airguard", "jumphit") and t == 281:
                defend = jump
            if (branch == "airguard" and 282 <= t <= 305) or (branch == "standguard" and 281 <= t <= 305):
                defend = forward  # The defender faces the opposite direction.
        elif group in ("low", "counter"):
            if 278 <= t <= 282:
                attack = crouch | (32 if t == 281 else 0)
            if branch in ("follow", "early"):
                start = 335 if branch == "follow" else 314
                if start <= t <= start + 3:
                    attack = crouch | (16 if t == start + 2 else 0)
            if 281 <= t <= 338:
                if branch == "highlow":
                    defend = forward
                elif branch == "crouchguard" or group == "counter":
                    defend = forward | crouch
                    if branch == f"counter{t}":
                        defend |= 128
        elif group == "throw" and t == 278:
            attack = (back if branch == "throwback" else forward) | (0 if branch == "nothrow" else 256)
        rows.append(dict(domain="battle", tick=t, players=[attack, defend] if slot == 1 else [defend, attack]))
    return dict(schema=1, id=("t62-" if branch == "neutral" else "r09-") + name, entry="game",
                seed=783, arguments=args, ui_from_startup=True, prevent_frame_skip=True, observe_damage=True,
                observe_match_lineup=True, input=rows, limits=dict(ui=1200, battle=600),
                stop=dict(domain="battle", tick=stop))


def build_tapes(templates):
    for group in GROUPS:
        for name in cases(group):
            tape = make_tape(name)
            if name.endswith("-neutral"):
                raw = (templates / (name + ".json")).read_bytes()
                if json.loads(raw) != tape:
                    raise ValueError("Existing neutral template differs: " + name)
            else:
                raw = (json.dumps(tape, separators=(",", ":")) + "\n").encode()
            yield name, raw
