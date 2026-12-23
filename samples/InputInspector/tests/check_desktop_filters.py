"""Capture a static storyboard through the desktop's original post-process option."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_screenpack_backdrop import truecolor_archive

SAMPLE = Path(__file__).resolve().parents[1]
STORYBOARD = """[Info]
localcoord = 320,240
[SceneDef]
spr = filters.sff
[Scene 0]
end.time = 600
clearcolor = 37,65,141
layer0.spr = 7,0
layer0.offset = 41,61
layer1.spr = 7,1
layer1.offset = 119,70
layer2.spr = 7,2
layer2.offset = 199,135
"""
FILTERS = ("HQ2x", "HQ4x", "Scanline")

# Uncompressed RGB probes in the frozen Go OpenGL output at the indicated client resolution.
CASES = (
    ((), "unfiltered", 320, 240, False, ((0, 0, 37, 65, 141), (41, 62, 231, 105, 81))),
    (("HQ2x",), "hq2x", 320, 240, True, ((40, 62, 46, 66, 139), (41, 62, 217, 102, 84), (119, 72, 203, 8, 108))),
    (("HQ4x",), "hq4x", 320, 240, True, ((40, 62, 48, 66, 139), (41, 62, 219, 102, 84), (119, 72, 207, 6, 106))),
    (("Scanline",), "scanline", 320, 240, False, ((0, 0, 40, 72, 155), (4, 4, 32, 56, 82), (4, 5, 32, 56, 82))),
    (("HQ4x", "Scanline"), "hq4x-scanline", 640, 480, False, ((1, 1, 40, 70, 155), (9, 9, 32, 54, 82), (239, 145, 243, 0, 114))),
    (("Scanline", "HQ4x"), "scanline-hq4x", 640, 480, False, ((1, 1, 40, 72, 155), (9, 9, 32, 56, 82), (239, 145, 243, 0, 116))),
    (("HQ4x", "Scanline"), "hq4x-scanline-smooth", 640, 480, True, ((1, 1, 38, 66, 137), (9, 9, 32, 54, 82), (9, 11, 34, 58, 100))),
    (("Scanline", "HQ4x"), "scanline-hq4x-smooth", 640, 480, True, ((1, 1, 38, 68, 135), (9, 9, 32, 56, 86), (397, 275, 30, 86, 126))),
)


def prepare(game, stock):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    storyboard = reference / "filters.def"
    storyboard.write_text(STORYBOARD, encoding="utf-8")
    (reference / "filters.sff").write_bytes(truecolor_archive([
        (231, 105, 81, 255),
        bytes(channel for x in range(16) for channel in (220 - x * 14, x * 16, 105, 255)),
        (17, 205, 242, 255),
    ]))
    with ZipFile(stock) as bundle:
        for name in FILTERS:
            for extension in (".vert", ".frag"):
                entry = f"external/shaders/{name}{extension}"
                shader = game / entry
                shader.parent.mkdir(parents=True, exist_ok=True)
                shader.write_bytes(bundle.read(entry))
    return storyboard


def configuration(names, linear=False, width=320, height=240):
    shaders = ",".join(f"external/shaders/{name}" for name in names)
    return ("[Config]\nFirstRun = 0\nLanguage = en\nSystem = external/script/main.lua\n"
            "[Video]\nGameWidth = 320\nGameHeight = 240\nKeepAspect = 0\n"
            f"WindowWidth = {width}\nWindowHeight = {height}\nWindowScaleMode = {int(linear)}\nExternalShaders = {shaders}\n")


def check_headless(godot, game, storyboard):
    config = game / "filters.ini"
    config.write_text(configuration(FILTERS), encoding="utf-8")
    run = subprocess.run([
        godot, "--headless", "--path", str(SAMPLE), "--quit-after", "5", "--audio-driver", "Dummy",
        "--", "--ikemen-root", str(game), "-config", str(config), "-r", "reference/system.def",
        "-windowed", "-nojoy", "-storyboard", str(storyboard),
    ], capture_output=True, text=True, timeout=20)
    run.check_returncode()
    if "ERROR:" in run.stdout or "ERROR:" in run.stderr:
        raise RuntimeError(f"Headless startup with HQ2x, HQ4x and Scanline:\n{run.stdout}{run.stderr}")
    print("PASS headless desktop startup with all three stock filters")


def capture(godot, game, storyboard, destination, names, width, height, linear, probes=()):
    config = game / "filters.ini"
    config.write_text(configuration(names, linear, width, height), encoding="utf-8")
    command = [
        godot, "--path", str(SAMPLE), "--fixed-fps", "60", "--audio-driver", "Dummy",
        "res://tests/ScreenpackBackdropCheck.tscn", "--", "--ikemen-root", str(game),
        "-config", str(config), "-r", "reference/system.def", "-windowed", "-nojoy",
        "-storyboard", str(storyboard), "--capture-desktop-filter", str(destination),
    ]
    if probes:
        command += ["--check-desktop-filter", ";".join(",".join(map(str, point)) for point in probes)]
    run = subprocess.run(command, capture_output=True, text=True, timeout=20)
    print(run.stdout, end="")
    print(run.stderr, end="", file=sys.stderr)
    run.check_returncode()
    if not destination.is_file():
        raise RuntimeError(f"Desktop did not draw the filtered frame: {destination}")
    return run.stderr


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--stock", required=True, type=Path)
    parser.add_argument("--output", type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--capture-only", action="store_true", help="Save frames for a separate GPU comparison.")
    mode.add_argument("--headless-only", action="store_true", help="Check shader startup without a graphical session.")
    args = parser.parse_args()
    if not args.headless_only and args.output is None:
        parser.error("--output is required for graphical checks")
    with tempfile.TemporaryDirectory(prefix="ikemen-desktop-filters-") as temp:
        game = Path(temp)
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        storyboard = prepare(game, args.stock)
        if not args.capture_only:
            check_headless(args.godot, game, storyboard)
        if args.headless_only:
            return

        args.output.mkdir(parents=True, exist_ok=True)
        for names, key, width, height, linear, probes in CASES:
            capture(args.godot, game, storyboard, args.output.resolve() / f"{key}.png",
                    names, width, height, linear, () if args.capture_only else probes)
        if args.capture_only:
            return

        directory = game / "external/shaders"
        for extension in (".vert", ".frag"):
            (directory / f"Renamed{extension}").write_bytes((directory / f"HQ2x{extension}").read_bytes())
        capture(args.godot, game, storyboard, args.output.resolve() / "renamed.png",
                ("Renamed",), 320, 240, True, CASES[1][-1])
        with (directory / "HQ2x.frag").open("ab") as source:
            source.write(b"\n// Replaced fixture shader source.\n")
        warning = capture(args.godot, game, storyboard, args.output.resolve() / "unrecognized.png",
                          ("HQ2x",), 320, 240, False, CASES[0][-1])
        if "'external/shaders/HQ2x' does not match a supported" not in warning:
            raise RuntimeError("The altered shader should be diagnosed by its configured path.")
    print("PASS installed desktop filters, pass order, window scaling, and F12 input")


if __name__ == "__main__":
    main()
