"""Exercise the live Dizzy/Guard Break menu and render authored point bars in an Arcade fight."""

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from check_arcade_flow import SAMPLE, prepare
from check_selection_graphics import archive, solid

OPTIONS = """
[Option Info]
menu.itemname.menugame = Game Settings
menu.itemname.menugame.dizzy = Dizzy
menu.itemname.menugame.guardbreak = Guard Break
menu.itemname.menugame.back = Back
menu.itemname.return = Return Without Saving
menu.done.key = a
menu.add.key = R
menu.subtract.key = L
"""

POINT_BARS = """[Guardbar]
p1.pos = 8,100
p1.range.y = 19,0
p1.bg0.spr = 6100,0
p1.front.spr = 6100,1
p1.mid.spr = 6100,2"""
STUN_BAR = """[Stunbar]
p1.pos = 30,90
p1.range.x = 0,19
p1.bg0.spr = 6100,3
p1.front.spr = 6100,4
p2.pos = 270,90
p2.range.x = 19,0
p2.invertfill = 1
p2.bg0.spr = 6100,3
p2.front.spr = 6100,4"""

CONTROLLERS = """
if RoundState = 2 {
    var(59) := var(59) + 1;
}
if var(59) >= 8 {
    GuardPointsSet { value: 50 }
    DizzyPointsSet { value: 75 }
}
if var(59) >= 23 && var(59) <= 35 {
    if TeamSide = 1 {
        AssertSpecial { flag: NoGuardBarDisplay }
    } else {
        AssertSpecial { flag: NoStunBarDisplay }
    }
}
if var(59) >= 39 && var(59) <= 49 && TeamSide = 1 {
    AssertSpecial { flag: NoBarDisplay }
}
"""

# A short-lived sprite identifies the logical checkpoint independently of the bars under test.
CHECKPOINTS = (
    (10, (204, 35, 119)),
    (25, (83, 219, 240)),
    (42, (222, 139, 63)),
    (50, (109, 231, 89)),
)


def prepare_game(game):
    prepare(game, loss=False)
    theme = game / "reference/system.def"
    text = re.sub(r"(?m)^menu\.itemname\.camp.*\n", "", theme.read_text())
    title = "menu.itemname.options = Options\nmenu.itemname.arcade = Arcade\nmenu.itemname.exit = Exit"
    theme.write_text(text.replace("menu.itemname.exit = Exit", title) + OPTIONS)
    fight = game / "reference/fight.def"
    actions = "".join(f"\n[Begin Action {8300 + index}]\n6101,{index},0,0,-1\n"
                      for index, _ in enumerate(CHECKPOINTS))
    (fight.parent / "point-checkpoints.air").write_text(actions, encoding="utf-8")
    fight.write_text(fight.read_text().replace("spr =", "sff = point-bars.sff")
                     .replace("[Files]\n", "[Files]\nfightfx.air = point-checkpoints.air\nfightfx.sff = point-bars.sff\n", 1)
                     .replace("[Guardbar]", POINT_BARS).replace("[Stunbar]", STUN_BAR))
    (fight.parent / "point-bars.sff").write_bytes(archive([
        solid(6100, 0, 6, 20, (74, 96, 138)),
        solid(6100, 1, 6, 20, (71, 209, 148)),
        solid(6100, 2, 6, 20, (225, 158, 41)),
        solid(6100, 3, 20, 6, (74, 96, 138)),
        solid(6100, 4, 20, 6, (71, 209, 148)),
        *(solid(6101, index, 4, 4, rgb) for index, (_, rgb) in enumerate(CHECKPOINTS)),
    ]))
    with (game / "save/config.ini").open("a", encoding="utf-8") as config:
        config.write("\n[Options]\nDizzy = 0\nGuardBreak = 0\n")
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace("time=1", "time=4", 1))
    body = game / "chars/hit-confirm/body.cns"
    body.write_text(body.read_text().replace("[Data]", "[Data]\ndizzypoints = 300\nguardpoints = 200"))
    command = body.with_name("arcade-mode.zss")
    states = command.read_text(encoding="utf-8")
    tick_state = "[StateDef -2]\n"
    if states.count(tick_state) != 1:
        raise ValueError("The Arcade fixture must have one StateDef -2 for the point-bar controllers.")
    checkpoints = "".join(f"""
if TeamSide = 1 && RoundState = 2 && var(59) = {tick} {{
    Explod {{ anim: F{8300 + index}; space: screen; postype: left; pos: 8,76; removetime: 3 }}
}}
""" for index, (tick, _) in enumerate(CHECKPOINTS))
    command.write_text(states.replace(tick_state, tick_state + CONTROLLERS + checkpoints, 1), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="arcade-point-bars-") as folder:
        for name, flags in (("off", []), ("guard", ["--guard-bar"]), ("stun", ["--stun-bar"]),
                            ("both", ["--guard-bar", "--stun-bar"])):
            game = Path(folder) / name
            prepare_game(game)
            try:
                subprocess.run([args.godot, "--path", str(SAMPLE), "--rendering-method", "gl_compatibility",
                    "--audio-driver", "Dummy", "--fixed-fps", "60", "res://tests/ArcadeGameSettingsCheck.tscn", "--",
                    "--ikemen-root", str(game), "-ikemen-seed", "783", "--point-bars", *flags], check=True, timeout=40)
            finally:
                if args.evidence:
                    target = args.evidence / name
                    target.mkdir(parents=True, exist_ok=True)
                    for image in game.glob("*.png"):
                        shutil.copy2(image, target / image.name)


if __name__ == "__main__":
    main()
