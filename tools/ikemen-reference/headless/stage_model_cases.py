"""Use the installed two-dimensional fighting host with the stock stage model scenes.

This guard inspects the scene tree, never pixels. A model turned off and a
normal flat stage both need two textured fighters and no model viewport.
"""
import json

# tag, DEF file, Video.EnableModel, expect a model viewport
CASES = (
    ("ordinary", "stage3d", True, True),
    ("outline", "stage3d_outline", True, True),
    ("ordinary-off", "stage3d", False, False),
    ("outline-off", "stage3d_outline", False, False),
    ("depth", "stageZ", True, False),
    ("flat", "kfm", True, False),
)


def content(root):
    game = root / "game"
    inputs = game / "stage-check"
    inputs.mkdir()
    for mode in (0, 1):
        with (inputs / f"model-{mode}.ini").open("xb") as stream:
            stream.write(("[Config]\nFirstRun = 0\nLanguage = en\nBootLoadingMode = 0\n"
                          "[Video]\nVSync = 0\nFramerate = 60\nEnableModel = " + str(mode) +
                          "\n[Netplay]\nRollback.DesyncTestFrames = 0\n").encode())
    with (inputs / "neutral.json").open("x", encoding="utf8") as stream:
        json.dump(dict(schema=1, seed=783, inputs=[[0, 0]] * 600), stream)
    return sorted(inputs.iterdir())


def command(root, case):
    if case not in CASES:
        raise ValueError("Unknown offline scene")
    name, stage, enabled, visible = case
    return [root / "host/Godot_v4.7.2-stable_mono_win64.exe",
            "--headless", "--audio-driver", "Dummy", "--disable-render-loop", "--single-threaded-scene",
            "--fixed-fps", "60", "--verbose", "--log-file", root / "evidence" / name / "godot.log", "--path", root / "project",
            "res://tests/StageModelAnimationCheck.tscn", "--", "--ikemen-root", root / "game",
            "-nojoy", "-nosound", "-nomusic", "-config", f"stage-check/model-{int(enabled)}.ini",
            "-p1", "kfm_zss", "-p2", "kfm_zss", "-s", f"stages/{stage}.def", "-rounds", "1",
            "-ikemen-input", "stage-check/neutral.json", *([] if visible else ["--stage-model-hidden"])]


def check_output(case, log):
    if case not in CASES:
        raise ValueError("Unknown scene")
    expected = ("PASS nine stage meshes and six moving clip targets (" if case[-1] else
                "PASS model-disabled stage renders both fighters without a model viewport")
    lines = log.splitlines()
    passed = [s for s in lines if s.startswith("PASS ")]
    errors = [s for s in lines if "ERROR:" in s or "Exception:" in s]
    if errors or len(passed) != 1 or not passed[0].startswith(expected):
        raise ValueError(f"Scene readback failed for {case[0]}: {errors[:3]}, {passed}")
    return passed[0]
