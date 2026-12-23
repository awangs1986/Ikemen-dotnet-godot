"""Prepare a playable, Lua-free desktop game from the shared two-sprite reference content."""
import argparse
from pathlib import Path
from zipfile import ZipFile


SAMPLE_KEYS = """
[Keys_P1]
up = w
down = s
left = a
right = d
a = f
b = g
c = h
x = r
y = t
z = y
start = TAB
d = q
w = e
menu = SPACE

[Keys_P2]
up = UP
down = DOWN
left = LEFT
right = RIGHT
a = j
b = k
c = l
x = u
y = i
z = o
start = RETURN
d = n
w = m
menu = SLASH
"""


def prepare(destination, *, sample_keys=True):
    destination.mkdir(parents=True, exist_ok=True)
    if any(destination.iterdir()):
        raise ValueError(f"Select an empty content directory: {destination}")
    source = Path(__file__).resolve().parents[1] / "SpriteDuel/content/duel.zip"
    with ZipFile(source) as archive:
        for name in archive.namelist():
            if name.endswith((".lua", ".luac")):
                continue
            target = destination / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(archive.read(name))

    reference = destination / "reference"
    motif = reference / "system.def"
    motif.write_text(motif.read_text(encoding="utf-8") + "\n[Title Info]\nfadein.time = 0\nfadeout.time = 0\n", encoding="utf-8")
    # The sample's pixel checks start as soon as the fighters enter the viewport.
    fight = reference / "fight.def"
    fight.write_text(fight.read_text(encoding="utf-8").replace("[Round]\n", "[Round]\nfadein.time = 0\n", 1),
                     encoding="utf-8")
    save = destination / "save"
    save.mkdir()
    config = (reference / "config.ini").read_text(encoding="utf-8")
    config = config.replace("System = reference/match.lua", "System = external/script/main.lua")
    if sample_keys:
        config += SAMPLE_KEYS
    (save / "config.ini").write_text(config + "\n[Debug]\nStartStage = stages/robot-duel.def\n", encoding="utf-8")
    (reference / "select.def").write_text(
        "[Characters]\nhit-confirm/robot.def, stages/robot-duel.def\n"
        "hit-confirm/fighter.def, stages/hit-confirm.def\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    prepare(parser.parse_args().directory)
