"""T39.2–3: signed-slot expectations for two independent, headless keyboard sessions."""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

SAMPLE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SAMPLE))
from prepare_duel import prepare

A, B = 16, 32
NORMAL = ["LCTRL", "EQUALS", "RCTRL", "KP_EQUALS"]
SWAPPED = ["RCTRL", "KP_EQUALS", "LCTRL", "EQUALS"]
BOTH = ["RCTRL", "EQUALS", "RCTRL", "KP_EQUALS"]
UNBOUND = ["Not used", "LCTRL", "RCTRL", "KP_EQUALS"]


def scenarios():
    """Independent table, not generated from the candidate's input handlers."""
    tape, expected = [], []

    def add(op, held=(0, 0), *, key="", side="Unspecified", keys=NORMAL, player=0,
            action="a", conflict=False, edge=(0, 0)):
        tick = len(tape)
        tape.append(dict(Op=op, Key=key, Side=side, Player=player, Action=action))
        expected.append(dict(tick=tick, menuTick=tick, edge=list(edge), battle=list(held),
                             menu=list(held), keys=list(keys), conflict=[conflict, conflict]))

    def exercise(keys):
        left, right = ((A, 0), (0, A)) if keys == NORMAL else ((0, A), (A, 0))
        equals = (B, 0) if keys == NORMAL else (0, B)
        add("idle", keys=keys)
        add("press", equals, key="Equal", keys=keys, edge=equals)
        add("idle", equals, keys=keys)
        add("release", key="Equal", keys=keys)
        add("idle", keys=keys)
        for first, second, one, two in [("Left", "Right", left, right), ("Right", "Left", right, left)]:
            add("press", one, key="Ctrl", side=first, keys=keys, edge=one)
            add("idle", one, keys=keys)
            add("press", (A, A), key="Ctrl", side=second, keys=keys, edge=two)
            add("release", two, key="Ctrl", side=first, keys=keys)
            add("idle", two, keys=keys)
            add("release", key="Ctrl", side=second, keys=keys)
        add("press", left, key="Ctrl", side="Left", keys=keys, edge=left)
        add("press", (A, A), key="Ctrl", side="Right", keys=keys, edge=right)
        add("focus-loss", keys=keys)
        add("idle", keys=keys)
        add("release", key="Ctrl", side="Left", keys=keys)
        add("release", key="Ctrl", side="Right", keys=keys)

    exercise(NORMAL)
    add("assign", player=1, key="RCTRL", keys=BOTH, conflict=True)
    add("press", (A, A), key="Ctrl", side="Right", keys=BOTH, edge=(A, A), conflict=True)
    add("cancel", (0, A), player=1)
    add("release", key="Ctrl", side="Right")
    add("assign", player=1, action="b", key="LCTRL", keys=UNBOUND)
    add("press", (B, 0), key="Ctrl", side="Left", keys=UNBOUND, edge=(B, 0))
    add("cancel-all", (A, 0))
    add("release", key="Ctrl", side="Left")
    add("unbind", player=1, keys=["Not used", *NORMAL[1:]])
    add("press", key="Ctrl", side="Left", keys=["Not used", *NORMAL[1:]])
    add("cancel", (A, 0), player=1)
    add("release", key="Ctrl", side="Left")
    add("assign", player=1, key="RCTRL", keys=BOTH, conflict=True)
    add("assign", player=2, key="LCTRL", keys=["RCTRL", "EQUALS", "LCTRL", "KP_EQUALS"])
    add("assign", player=1, action="b", key="KP_EQUALS", keys=["RCTRL", "KP_EQUALS", "LCTRL", "KP_EQUALS"],
        conflict=True)
    add("assign", player=2, action="b", key="EQUALS", keys=SWAPPED)
    add("save", keys=SWAPPED)
    exercise(SWAPPED)
    yield "remap", list(tape), list(expected)
    tape.clear()
    expected.clear()
    exercise(SWAPPED)
    yield "restart", tape, expected


def vocabulary(go_sdl):
    """For every normalized key exercise both slots, conflict, unbind, release and a wrong-side control."""
    from check_desktop_binding_vocabulary import expected as pinned

    keyboard, _ = pinned(go_sdl)
    if len(keyboard) != 116 or len({x["Name"] for x in keyboard}) != 116:
        raise ValueError("Pinned key set changed; review exclusions before accepting results")
    tape, expected, keys = [], [], list(SWAPPED)

    def add(op, held=(0, 0), *, edge=(0, 0), conflict=False, **fields):
        tick = len(tape)
        tape.append({"Op": op, **fields})
        expected.append(dict(tick=tick, menuTick=tick, edge=list(edge), battle=list(held),
                             menu=list(held), keys=list(keys), conflict=[conflict, conflict]))

    for slot, role in [(1, "a"), (1, "b"), (2, "a"), (2, "b")]:
        keys[(slot-1)*2 + int(role == "b")] = "Not used"
        add("unbind", Player=slot, Action=role)
    for binding in keyboard:
        name = binding["Name"]
        key = dict(Key=binding["Control"], Side=binding["Location"])
        keys[0] = name
        add("assign", Player=1, Key=name)
        if key["Side"] != "Unspecified":
            wrong = dict(Key=key["Key"], Side="Left" if key["Side"] == "Right" else "Right")
            add("press", **wrong)
            add("release", **wrong)
        add("press", (A, 0), edge=(A, 0), **key)
        add("idle", (A, 0))
        keys[2] = name
        add("assign", (A, A), Player=2, Key=name, conflict=True)
        add("release", conflict=True, **key)
        add("press", (A, A), edge=(A, A), conflict=True, **key)
        keys[0] = "Not used"
        add("unbind", (0, A), Player=1)
        add("release", **key)
        keys[2] = "Not used"
        add("unbind", Player=2)
        add("press", **key)
        add("release", **key)
    yield "vocabulary", tape, expected


def compare(label, reference, observed):
    if len(reference) != len(observed):
        raise ValueError(f"{label}: rows expected={len(reference)} actual={len(observed)}")
    for pos, (ref, got) in enumerate(zip(reference, observed, strict=True)):
        if set(ref) != set(got):
            raise ValueError(f"{label} tick={pos} unexpected fields: {set(ref) ^ set(got)}")
        for field, want in ref.items():
            if json.dumps(want) != json.dumps(got[field]):
                raise ValueError(f"{label} tick={pos} {field} expected={want!r} actual={got[field]!r}")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--go-sdl", type=Path, required=True)
    args = parser.parse_args()
    root = args.output.resolve()
    root.mkdir(parents=True, exist_ok=False)
    game = root / "game"
    prepare(game, sample_keys=False)
    config = game / "save" / "config.ini"
    with config.open("a", encoding="utf-8") as f:
        f.write("\n[Config]\nPlayers = 2\nFirstRun = 0\n")
        for n, device in [(1, "-01"), (2, "-1")]:
            f.write(f"\n[Keys_P{n}]\nJoystick = {device}\na = {NORMAL[2*n-2]}\nb = {NORMAL[2*n-1]}\n")
            for field in ("up", "down", "left", "right", "c", "x", "y", "z", "d", "w", "menu", "start"):
                f.write(f"{field} = Not used\n")
    summary = {"scope": "Godot normalized keys; no native KP_EQUALS, device, display or audio verdict.",
               "runner": sha(args.godot), "initialConfig": sha(config), "sessions": []}
    env = {k: v for k, v in os.environ.items() if k not in ("DISPLAY", "WAYLAND_DISPLAY")}
    env.update(SDL_VIDEODRIVER="dummy", SDL_AUDIODRIVER="dummy", XDG_DATA_HOME=str(root / "profile"))
    for name, tape, expected in (*scenarios(), *vocabulary(args.go_sdl)):
        tape_path, actual_path = root / f"{name}.input.json", root / f"{name}.actual.jsonl"
        tape_path.write_text(json.dumps(tape, indent=1) + "\n", encoding="utf-8")
        (root / f"{name}.expected.json").write_text(json.dumps(expected, indent=1) + "\n", encoding="utf-8")
        before = sha(config)
        cmd = [args.godot.resolve(), "--headless", "--audio-driver", "Dummy", "--disable-render-loop",
               "--path", SAMPLE, "res://tests/DesktopKeyTransitionCheck.tscn", "--", "-nojoy",
               game, tape_path, actual_path]
        with (root / f"{name}.log").open("wb") as log:
            subprocess.run(cmd, stdout=log, stderr=subprocess.STDOUT, check=True, timeout=45, env=env)
        observed = [json.loads(line) for line in actual_path.read_text(encoding="utf-8-sig").splitlines()]
        compare(name, expected, observed)
        if name == "remap" and before == sha(config):
            raise ValueError("Saved configuration is unchanged")
        if name in ("restart", "vocabulary") and (before != summary["sessions"][0]["after"] or sha(config) != before):
            raise ValueError("Changed configuration during read-only session")
        shutil.copyfile(config, root / f"{name}.ini")
        summary["sessions"].append(dict(name=name, ticks=len(tape), before=before, after=sha(config),
                                        input=sha(tape_path), actual=sha(actual_path), exit=0))
    (root / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary, sort_keys=True))


if __name__ == "__main__":
    main()
