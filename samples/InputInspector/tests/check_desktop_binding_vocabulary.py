"""Exercise pinned SDL binding names through an actual Godot desktop input profile."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

SAMPLE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SAMPLE))
from prepare_duel import prepare

SHA = "0f05c43afb91a7375dec02ce17ca5a5f69dab6325e8be21c263a2a1b3791ceaa"
RENAME = {"RETURN": "Enter", "QUOTE": "Apostrophe", "EQUALS": "Equal",
          "LBRACKET": "Bracketleft", "RBRACKET": "Bracketright", "BACKQUOTE": "Quoteleft",
          "PRINTSCREEN": "Print", "NUMLOCKCLEAR": "Numlock", "KP_DIVIDE": "KpDivide",
          "KP_MULTIPLY": "KpMultiply", "KP_MINUS": "KpSubtract", "KP_PLUS": "KpAdd",
          "KP_ENTER": "KpEnter", "KP_PERIOD": "KpPeriod"}
SIDED = {"CTRL": "Ctrl", "SHIFT": "Shift", "ALT": "Alt", "GUI": "Meta"}
BUTTONS = {"A": "A", "B": "B", "X": "X", "Y": "Y", "BACK": "Back", "HOME": "Guide",
           "START": "Start", "LS": "LeftStick", "RS": "RightStick", "LB": "LeftShoulder",
           "RB": "RightShoulder", "DP_U": "DpadUp", "DP_D": "DpadDown",
           "DP_L": "DpadLeft", "DP_R": "DpadRight"}
AXES = {"LS_X": "LeftX", "LS_Y": "LeftY", "RS_X": "RightX", "RS_Y": "RightY",
        "LT": "TriggerLeft", "RT": "TriggerRight"}


def keyboard(token):
    if token.startswith("KP_") and token[-1].isdigit():
        return "Kp" + token[-1], "Unspecified", 0
    if len(token) == 1 and token.isdigit():
        return "Key" + token, "Unspecified", 0
    if token[0] in "LR" and token[1:] in SIDED:
        return SIDED[token[1:]], "Left" if token[0] == "L" else "Right", 0
    return RENAME.get(token, token.capitalize()), "Unspecified", 0


def controller(token):
    if token in BUTTONS:
        return BUTTONS[token], "Unspecified", 0
    name = token.rstrip("+-")
    return AXES[name], "Unspecified", -1 if token.endswith("-") else 1


def expected(go_sdl):
    raw = go_sdl.read_bytes()
    assert hashlib.sha256(raw).hexdigest() == SHA, "Use the fixed GO v1.0.0 input_sdl.go"
    source = raw.decode()
    keys = re.findall(r'sdl.K_\w+:\s+"([^"]+)"', source.split("buttonOrder =")[0])
    start = source.split('ButtonToStringLUT = map[int]string{', 1)[1].split("}", 1)[0]
    pads = re.findall(r':\s+"([^"]+)"', start)
    assert "KP_EQUALS" in keys and "Not used" in pads
    def rows(tokens, mapping, skipped):
        assert len(tokens) == len(set(tokens))
        return [dict(zip(("Name", "Control", "Location", "Sign"), (n, *mapping(n)), strict=True))
                for n in tokens if n != skipped]
    return [rows(keys, keyboard, "KP_EQUALS"), rows(pads, controller, "Not used")]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot"))
    parser.add_argument("--go-sdl", type=Path, required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="t39-binding-vocabulary-") as temporary:
        tmp = Path(temporary)
        game = tmp / "game"
        prepare(game, sample_keys=False)
        matrix = expected(args.go_sdl)
        listing = tmp / "bindings.json"
        listing.write_text(json.dumps(matrix), encoding="utf-8")
        print(f"Pinned SDL controls: {len(matrix[0])} mapped keys, one explicit engine limitation; {len(matrix[1])} controller inputs", flush=True)
        subprocess.run([args.godot, "--headless", "--path", str(SAMPLE),
                        "res://tests/DesktopBindingVocabularyCheck.tscn", "--", str(game), str(listing)],
                       check=True, timeout=45)


if __name__ == "__main__":
    main()
