"""Run the original -storyboard command through the normal desktop game."""
import argparse
import os
import struct
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_screenpack_backdrop import truecolor_archive

SAMPLE = Path(__file__).resolve().parents[1]
STORYBOARD = """[Scene 0]
clearcolor = 20,40,60
end.time = 35
[Scene 1]
clearcolor = 70,90,110
end.time = 20
"""

VIDEO_STORYBOARD = """[Scene 0]
clearcolor = 20,40,60
bg.name = Clip
end.time = 270
[Scene 1]
clearcolor = 70,90,110
bg.name = Repeat
end.time = 550
[Clip]
type = video
path = ik_logo.webm
scalemode = stretch
[Repeat]
type = video
path = ik_logo.webm
scalemode = stretch
loop = 1
"""

BACKGROUND_STORYBOARD = """[Info]
localcoord = 320,240
[SceneDef]
spr = storyboard.sff
[Scene 0]
end.time = 180
clearcolor = 20,40,60
bg.name = Dock
layer0.anim = 20
layer0.offset = 50,30
layer0.layerno = 1
[Scene 1]
end.time = 180
clearcolor = 70,90,110
bg.name = Pier
[Scene 2]
end.time = 180
clearcolor = 62,81,99
bg.name = Broken
layer0.spr = 7,2
layer0.offset = 72,30
[Scene 3]
end.time = 600
clearcolor = 35,50,75
bg.name = Dock
jump = 0
[DockDef]
bgclearcolor = 240,240,240
startlayer = 1
[Dock Foundation]
type = normal
spriteno = 7,0
start = -120,30
[Dock Foreground]
type = anim
actionno = 10
start = -108,30
layerno = 1
[Dock Marker]
type = normal
spriteno = 7,3
start = -40,60
velocity = 1,0
[Pier]
type = normal
spriteno = 7,2
start = -90,30
[Broken Still]
type = normal
spriteno = 7,0
start = -120,30
[Broken Missing]
type = anim
actionno = 999
[Begin Action 10]
7,1,0,0,3
7,3,0,0,3
[Begin Action 20]
7,2,0,0,-1
"""

CLEAR_STORYBOARD = """[Info]
localcoord = 320,240
[SceneDef]
spr = storyboard.sff
[Scene 0]
end.time = 600
clearcolor = 200,20,40
clearalpha = 128,64
clearlayerno = 1
layer0.anim = 10
layer0.offset = 40,30
layer0.layerno = 0
layer1.anim = 11
layer1.offset = 64,30
layer1.layerno = 1
layer2.anim = 11
layer2.offset = 88,30
layer2.layerno = 3
[Scene 1]
end.time = 600
layer0.anim = 10
layer0.offset = 40,30
layer0.layerno = 0
[Scene 2]
end.time = 600
clearcolor = -1,200,47
layer0.anim = 10
layer0.offset = 40,30
layer0.layerno = 0
[Scene 3]
end.time = 600
clearcolor = 200,20,40
clearlayerno = 3
layer0.anim = 10
layer0.offset = 40,30
layer0.layerno = 0
[Scene 4]
end.time = 600
layer0.anim = 10
layer0.offset = 40,30
layer0.layerno = 0
[en.Scene 0]
clearcolor = 180,40,60
[en.Scene 4]
clearlayerno = 1
[Begin Action 10]
7,0,0,0,-1
[Begin Action 11]
7,1,0,0,-1
"""


GEOMETRY_STORYBOARD = """[Info]
localcoord = 320,240
[SceneDef]
spr = geometry.sff
[Scene 0]
end.time = 600
clearcolor = 20,40,60
layer0.anim = 30
layer0.offset = 80,80
layer1.anim = 31
layer1.offset = 160,80
layer1.facing = -1
layer1.angle = 90
layer2.anim = 32
layer2.offset = 240,80
layer2.facing = -1
layer2.angle = 45
layer3.anim = 33
layer3.offset = 80,160
layer4.anim = 34
layer4.offset = 160,160
layer4.xangle = 60
layer5.anim = 34
layer5.offset = 240,160
layer5.yangle = 60
[Begin Action 30]
7,0,4,6,-1,HV,,2,1,0
[Begin Action 31]
7,0,0,0,-1,,,1,1,90
[Begin Action 32]
7,0,2,-3,-1,,,2,1,-45
[Begin Action 33]
7,0,0,0,4,,,1,1,0
Interpolate Offset
Interpolate Scale
Interpolate Angle
7,0,8,0,4,,,3,1,180
[Begin Action 34]
7,0,0,0,-1,,,2,2,0
"""


def prepare_geometry(game):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    definition = reference / "actor-geometry.def"
    definition.write_text(GEOMETRY_STORYBOARD)
    atlas = bytearray(truecolor_archive([(230, 70, 95, 255)]))
    struct.pack_into("<hh", atlas, 512 + 8, 3, 5)
    (reference / "geometry.sff").write_bytes(atlas)
    return definition


def prepare_clear(game):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    definition = reference / "clear-story.def"
    definition.write_text(CLEAR_STORYBOARD)
    (reference / "storyboard.sff").write_bytes(truecolor_archive([(20, 160, 80, 255), (42, 83, 127, 255)]))
    return definition


def prepare_background(game):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    definition = reference / "backdrop-story.def"
    definition.write_text(BACKGROUND_STORYBOARD)
    (reference / "storyboard.sff").write_bytes(truecolor_archive([
        (164, 30, 36, 255), (18, 142, 50, 255), (40, 90, 180, 255), (230, 140, 40, 255),
    ]))
    return definition


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--video-logo", type=Path, help="Check EOF using the original v1.0.0 video/ik_logo.webm.")
    parser.add_argument("--ending-root", type=Path, help="Check fractional SFF sampling using a local v1.0.0 installation.")
    parser.add_argument("--background", action="store_true", help="Check rendered sprite backgrounds and scene transitions.")
    parser.add_argument("--clear", action="store_true", help="Check the scene clear placement, blend and carry-over.")
    parser.add_argument("--geometry", action="store_true", help="Check authored storyboard AIR geometry.")
    args = parser.parse_args()

    if args.ending_root is not None:
        with tempfile.TemporaryDirectory(prefix="ikemen-ending-") as directory:
            config = Path(directory) / "check.ini"
            config.write_text("[Config]\nLanguage = en\n[Video]\nGameWidth = 640\nGameHeight = 360\n")
            run = subprocess.run([
                args.godot, "--path", str(SAMPLE), "--fixed-fps", "60", "--audio-driver", "Dummy",
                "res://tests/ScreenpackTextCheck.tscn", "--", "--ikemen-root", str(args.ending_root.resolve()),
                "-config", str(config), "-width", "640", "-height", "360", "-windowed", "-nojoy",
                "-storyboard", "chars/kfm_zss/ending.def", "--check-storyboard-sampling",
            ], capture_output=True, text=True, timeout=30)
        print(run.stdout, end="")
        print(run.stderr, end="", file=sys.stderr)
        run.check_returncode()
        assert "PASS fractional storyboard illustration and caption" in run.stdout
        return

    with tempfile.TemporaryDirectory(prefix="ikemen-storyboard-") as directory:
        game = Path(directory)
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        config = game / "save/config.ini"
        config.write_text(config.read_text().replace("reference/match.lua", "external/script/main.lua")
                          .replace("[Config]\n", "[Config]\nLanguage = en\n", 1))
        if args.video_logo is not None:
            storyboard = game / "reference/video-story.def"
            storyboard.write_text(VIDEO_STORYBOARD)
            shutil.copyfile(args.video_logo, storyboard.with_name("ik_logo.webm"))
            run = subprocess.run([
                args.godot, "--path", str(SAMPLE), "--fixed-fps", "60", "--audio-driver", "Dummy",
                "res://tests/ScreenpackTextCheck.tscn", "--", "--ikemen-root", str(game),
                "-width", "320", "-height", "240", "-windowed", "-nojoy", "-storyboard",
                str(storyboard), "--check-storyboard-video-eof",
            ], capture_output=True, text=True, timeout=60)
            print(run.stdout, end="")
            print(run.stderr, end="", file=sys.stderr)
            run.check_returncode()
            assert "PASS storyboard WebM last interval, EOF and looping" in run.stdout
            return
        if args.background or args.clear or args.geometry:
            if args.background:
                check, storyboard = "background", prepare_background(game)
            elif args.clear:
                check, storyboard = "clear", prepare_clear(game)
            else:
                check, storyboard = "geometry", prepare_geometry(game)
            run = subprocess.run([
                args.godot, "--path", str(SAMPLE), "--fixed-fps", "60", "--audio-driver", "Dummy",
                "res://tests/ScreenpackBackdropCheck.tscn", "--", "--ikemen-root", str(game),
                "-width", "320", "-height", "240", "-windowed", "-nojoy", "-storyboard",
                str(storyboard), f"--check-storyboard-{check}",
            ], capture_output=True, text=True, check=False, timeout=30)
            print(run.stdout, end="")
            print(run.stderr, end="", file=sys.stderr)
            run.check_returncode()
            if args.background:
                assert "PASS storyboard background layers and scene clocks" in run.stdout
                assert "backdrop-story.def:" in run.stderr and "background action 999 was not found" in run.stderr
            elif args.clear:
                assert "PASS storyboard clear layering, blend and carry-over" in run.stdout
            else:
                assert "PASS storyboard AIR geometry" in run.stdout
            return
        storyboard = game / "reference/opening.def"
        storyboard.write_text(STORYBOARD)
        with ZipFile(game / "stories.zip", "x") as archive:
            archive.writestr("stories/opening.def", STORYBOARD)

        command = [
            args.godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
            "--", "--ikemen-root", str(game), "-nojoy", "-storyboard",
        ]
        for path in ("reference/opening.def", str(storyboard), "stories.zip/stories/opening.def", ""):
            run = subprocess.run([*command, path], capture_output=True, text=True, timeout=15)
            if run.returncode != 0 or "ERROR:" in run.stderr:
                raise RuntimeError(f"Storyboard {path!r}: {run.returncode}\n{run.stdout}\n{run.stderr}")
        missing = subprocess.run([*command, "missing.def"], capture_output=True, text=True, timeout=15)
        if missing.returncode != 0 or "Warning:" not in missing.stdout or "missing.def" not in missing.stdout:
            raise RuntimeError(f"Missing storyboard: {missing.returncode}\n{missing.stdout}\n{missing.stderr}")

    print("PASS the desktop -storyboard command loads relative, absolute and ZIP paths, then exits cleanly")


if __name__ == "__main__":
    main()
