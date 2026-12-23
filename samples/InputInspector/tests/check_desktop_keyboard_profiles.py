"""Run the normal desktop entry with original and custom keyboard settings."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile

SAMPLE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SAMPLE))
from prepare_duel import prepare


MENU = """
[Title Info]
menu.itemname.placeholder = Initial
menu.itemname.options = Workshop
menu.itemname.exit = Exit

[Option Info]
menu.valuename.nokey = Unbound
keymenu.itemname.w =
keymenu.itemname.rumble = Vibration

[Demo Mode]
enabled = 0
"""

REMAP = """
[Keys_P1]
up = KP_8
down = KP_2
left = QUOTE
right = SEMICOLON
a = v
b = Not used
c =
x = V
y = BACKQUOTE
z = KP_PLUS
start = LSHIFT
d = KP_ENTER
w = BACKSLASH

[Keys_P2]
up = F13
down = Not used
left = J
right = F24
a = n
start = Not used
d = Not used

[Keys_P3]
a = u

[Keys_P4]
a = o

[Joystick_P3]
Joystick = 4
right = LS_X+

[Joystick_P4]
Joystick = 6
a = Y
y = Not used

[Input]
ControllerStickSensitivity = 0.65

[Joystick_P1]
Joystick = 3
a = B
RumbleOn = 1
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="desktop-keyboard-") as temporary:
        default = Path(temporary) / "original"
        custom = Path(temporary) / "remapped"
        for game in (default, custom):
            prepare(game, sample_keys=False)
            motif = game / "reference" / "system.def"
            motif.write_text(motif.read_text() + MENU, encoding="utf-8")
        config = custom / "save" / "config.ini"
        config.write_text(config.read_text() + REMAP, encoding="utf-8")
        for game, peer, flags in ((default, custom, []), (custom, default, ["--remapped"])):
            subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                            "res://tests/DesktopKeyboardProfileCheck.tscn", "--", "--ikemen-root", str(game),
                            "--peer", str(peer), *flags], check=True, timeout=30)


if __name__ == "__main__":
    main()
