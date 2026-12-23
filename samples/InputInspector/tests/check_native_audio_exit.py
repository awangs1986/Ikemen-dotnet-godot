"""Verify that the desktop entry retires the native SFX clock on normal exit."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile

SAMPLE = Path(__file__).resolve().parents[1]

LAUNCH_PROBE = """extends SceneTree

func _initialize():
    launch.call_deferred()

func launch():
    var game = load("res://DesktopGame.tscn").instantiate()
    root.add_child(game)
    if game.get_node_or_null("SoundMixerClock") == null:
        push_error("The test requires a staged native desktop SFX mixer.")
        quit(1)
        return

    var args = OS.get_cmdline_user_args()
    if "--test-menu-exit" not in args and "--test-window-close" not in args:
        return
    # Let the title enter its normal input loop before the exit request.
    for frame in range(5):
        await process_frame
    if "--test-window-close" in args:
        root.close_requested.emit()
    else:
        var key = InputEventKey.new()
        key.keycode = KEY_ESCAPE
        key.physical_keycode = KEY_ESCAPE
        key.pressed = true
        Input.parse_input_event(key)
        Input.flush_buffered_events()
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = parser.parse_args()

    with tempfile.TemporaryDirectory(prefix="ikemen-native-audio-exit-") as scratch:
        root = Path(scratch)
        game = root / "game"
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        (game / "reference/silent.def").write_text("[Scene 0]\nclearcolor = 30,40,50\nend.time = 30\n")
        script = root / "launch.gd"
        script.write_text(LAUNCH_PROBE)
        launch = [
            args.godot, "--headless", "--audio-driver", "Dummy", "--fixed-fps", "60", "--verbose",
            "--path", str(SAMPLE), "--script", str(script), "--", "--ikemen-launch-root", str(game), "-nojoy",
        ]
        cases = {
            "storyboard": ["-storyboard", "reference/silent.def"],
            "quick match": [
                "-p1", "hit-confirm/fighter.def", "-p2", "hit-confirm/robot.def", "-s", "stages/hit-confirm.def",
                "-rounds", "1", "-time", "2", "-log", "quick-match.log",
            ],
            "title Escape": ["--test-menu-exit"],
            "window close": ["--test-window-close"],
        }
        for name, flags in cases.items():
            run = subprocess.run(launch + flags, capture_output=True, text=True, timeout=20)
            output = run.stdout + run.stderr
            if run.returncode or any(fragment in output for fragment in ("ERROR:", "Leaked instance:", "instances were leaked")):
                raise RuntimeError(f"{name} exited {run.returncode}:\n{output}")
            print(f"PASS {name} retires the native SFX clock on exit")
        if not (game / "quick-match.log").is_file():
            raise AssertionError("The quick match exited before writing its result.")


if __name__ == "__main__":
    main()
