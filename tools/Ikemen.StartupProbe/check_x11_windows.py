"""Compare observed SDL and Godot desktop window behavior in an isolated X11 session."""

import argparse
import ctypes
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time


CASES = [
    ("normal-center", 413, 303, 1, 0, 0, []),
    ("normal-no-center", 413, 303, 0, 0, 0, []),
    ("borderless-center", 413, 303, 1, 1, 0, []),
    ("borderless-no-center", 413, 303, 0, 1, 0, []),
    ("fallback-both-zero", 0, 0, 1, 0, 0, ["-width", "801", "-height", "601"]),
    ("fallback-both-negative", -3, -5, 1, 0, 0, []),
    ("zero-window-width", 0, 303, 1, 0, 0, []),
    ("zero-window-height", 413, 0, 1, 0, 0, []),
    ("negative-window-width", -3, 303, 1, 0, 0, []),
    ("invalid-cli-fixed-window", 413, 303, 1, 0, 0, ["-width", "abc"]),
    ("invalid-cli-fallback-window", 0, 0, 1, 0, 0, ["-width", "abc"]),
    ("negative-cli-fallback-window", 0, 0, 1, 0, 0, ["-width", "-3"]),
    ("force-windowed", 413, 303, 1, 0, 1, ["-windowed"]),
    ("fullscreen", 413, 303, 1, 0, 1, []),
    ("fullscreen-borderless", 413, 303, 1, 1, 1, []),
    ("fullscreen-zero-window-width", 0, 303, 1, 0, 1, []),
]

PROBE_DIR = Path(__file__).resolve().parent
PROJECT_DIR = PROBE_DIR.parent.parent / "samples/InputInspector"
CONFIG_PATH = "probe37/config.ini"


class X11:
    def __init__(self):
        lib = ctypes.CDLL("libX11.so.6")
        lib.XOpenDisplay.argtypes = [ctypes.c_char_p]
        lib.XOpenDisplay.restype = ctypes.c_void_p
        self.display = lib.XOpenDisplay(None)
        if not self.display:
            raise RuntimeError("Start the probe in an isolated X11 session.")
        lib.XResizeWindow.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_uint, ctypes.c_uint]
        lib.XSync.argtypes = [ctypes.c_void_p, ctypes.c_int]
        self.lib = lib

    def resize(self, window, width, height):
        self.lib.XResizeWindow(self.display, int(window, 16), width, height)
        self.lib.XSync(self.display, 0)


def run_x11(*command):
    return subprocess.run(command, text=True, capture_output=True, check=False).stdout


def find_window(process, title):
    deadline = time.monotonic() + 8
    while time.monotonic() < deadline and process.poll() is None:
        tree = run_x11("xwininfo", "-root", "-tree")
        match = re.search(r'(0x[0-9a-f]+) "' + re.escape(title) + r'(?: \(DEBUG\))?"', tree)
        if match:
            window = match.group(1)
            info = run_x11("xwininfo", "-id", window)
            if "Map State: IsViewable" in info:
                return window
        time.sleep(0.05)
    return None


def read_geometry(window):
    info = run_x11("xwininfo", "-id", window)
    return [
        int(re.search(rf"^\s*{key}:\s*(-?[0-9]+)\s*$", info, re.MULTILINE).group(1))
        for key in ("Absolute upper-left X", "Absolute upper-left Y", "Width", "Height")
    ]


def prepare_content(root, reference_dir, case):
    name, width, height, center, borderless, fullscreen, _ = case
    title = f"Ikemen window probe {name}"
    shutil.copytree(PROBE_DIR / "fixture", root)
    for content in ("data", "external", "font"):
        shutil.copytree(reference_dir / content, root / content, dirs_exist_ok=True)
    script = root / "probe37/read.lua"
    with script.open("a") as file:
        file.write("\nwhile true do refresh() end\n")
    config = root / CONFIG_PATH
    config.write_text(
        config.read_text().replace("[Config]\n", f"[Config]\nWindowTitle = {title}\n")
        .replace("WindowWidth = 320", f"WindowWidth = {width}")
        .replace("WindowHeight = 240", f"WindowHeight = {height}")
        + f"\nWindowCentered = {center}\nBorderless = {borderless}\nFullscreen = {fullscreen}\n"
    )
    return title


def observe(x11, command, root, title, fullscreen, environment):
    log = root / "window-probe.log"
    with log.open("w") as output, subprocess.Popen(
        command, cwd=root, env=environment, stdin=subprocess.DEVNULL, stdout=output, stderr=output
    ) as process:
        result = {}
        try:
            window = find_window(process, title)
            if window is None:
                return {"natural_exit_code": process.poll(), "log": log.read_text(errors="replace").splitlines()[-15:]}
            # Allow the window manager to finish processing the move and fullscreen requests.
            time.sleep(0.5)
            result["geometry"] = read_geometry(window)
            properties = run_x11("xprop", "-id", window, "_NET_WM_STATE", "_NET_FRAME_EXTENTS")
            result["fullscreen"] = "_NET_WM_STATE_FULLSCREEN" in properties
            frame = re.search(r"^_NET_FRAME_EXTENTS.* = ([0-9, ]+)$", properties, re.MULTILINE)
            result["frame_extents"] = [int(part) for part in frame.group(1).split(",")] if frame else None
            if not fullscreen:
                x11.resize(window, 427, 307)
                time.sleep(0.3)
                result["resized_geometry"] = read_geometry(window)
            result["natural_exit_code"] = process.poll()
            return result
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=3)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reference", type=Path, required=True, help="Built SDL reference executable")
    parser.add_argument("--reference-lib", type=Path, help="Directory for SDL reference shared libraries")
    parser.add_argument("--godot", type=Path, required=True, help="Godot 4.7.2-stable .NET executable")
    parser.add_argument("--case", choices=[case[0] for case in CASES], action="append")
    args = parser.parse_args()

    if "window id #" not in run_x11("xprop", "-root", "_NET_SUPPORTING_WM_CHECK"):
        parser.error("Run with an X11 window manager for fullscreen and decoration observations.")

    godot = args.godot.resolve()
    version = subprocess.check_output([godot, "--version"], text=True).strip()
    if not version.startswith("4.7.2.stable.mono."):
        parser.error(f"Expected Godot 4.7.2-stable .NET, got {version}")
    x11 = X11()
    shared_env = {**os.environ, "LIBGL_ALWAYS_SOFTWARE": "1"}
    ref_env = {**shared_env, "SDL_VIDEODRIVER": "x11", "SDL_AUDIODRIVER": "dummy"}
    if args.reference_lib is not None:
        ref_env["LD_LIBRARY_PATH"] = str(args.reference_lib.resolve())
    reference = args.reference.resolve()
    passed = True
    with tempfile.TemporaryDirectory(prefix="ikemen-window-check-") as temp:
        for case in CASES:
            name, width, height, center, borderless, fullscreen, cli = case
            if args.case and name not in args.case:
                continue
            ref_root = Path(temp) / f"{name}-ref"
            godot_root = Path(temp) / f"{name}-godot"
            title = prepare_content(ref_root, reference.parent, case)
            prepare_content(godot_root, reference.parent, case)
            user_args = ["-config", CONFIG_PATH, *cli]
            expected_fullscreen = fullscreen and "-windowed" not in cli
            go = observe(x11, [reference, *user_args], ref_root, title, expected_fullscreen, ref_env)
            port = observe(x11, [
                godot, "--path", PROJECT_DIR, "--audio-driver", "Dummy", "--display-driver", "x11",
                "--rendering-method", "gl_compatibility", "--", "--ikemen-root", godot_root, *user_args,
            ], godot_root, title, expected_fullscreen, shared_env)
            match = (
                "geometry" in go and "geometry" in port
                and go["natural_exit_code"] is None and go["frame_extents"] is not None
                and go["fullscreen"] == bool(expected_fullscreen) and go == port
            )
            passed &= match
            print(json.dumps({
                "case": name,
                "ini": {"WindowWidth": width, "WindowHeight": height, "WindowCentered": center,
                        "Borderless": borderless, "Fullscreen": fullscreen},
                "arguments": cli, "upstream": go, "godot": port, "match": match,
            }), flush=True)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
