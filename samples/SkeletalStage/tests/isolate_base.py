"""Compile and run a two-sprite match from a checkout containing only the 2D libraries."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

REPO = Path(__file__).resolve().parents[3]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot"))
    parser.add_argument("--dotnet", default=os.environ.get("DOTNET", "dotnet"))
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    out = args.output.resolve()
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="ikemen-2d-consumer-") as fresh:
        root = Path(fresh)
        for name in ["src/Ikemen.Core", "src/Ikemen.Godot", "samples/WalkingMatch", "samples/Shared",
                     "tools/ikemen-reference/fixture"]:
            shutil.copytree(REPO / name, root / name, ignore=shutil.ignore_patterns("bin", "obj", ".godot", "__pycache__"))
        movement = Path("tools/ikemen-reference/movement")
        (root / movement).mkdir()
        for name in ("jump.air", "jump.cns"):
            shutil.copyfile(REPO / movement / name, root / movement / name)
        sample = root / "samples/WalkingMatch"
        fixture = root / "tools/ikemen-reference/fixture"
        shutil.copytree(REPO / "tests/Ikemen.Skeletal3D.Tests/base-consumer", sample, dirs_exist_ok=True)
        if (root / "extensions").exists() or list(root.rglob("*.glb")):
            raise ValueError("Isolated source unexpectedly contains an optional model or extension")
        env = dict(os.environ, IKEMEN_PURE_SPRITE_ROOT=str(fixture))
        project = [args.godot, "--path", str(sample), "--audio-driver", "Dummy", "--rendering-method", "gl_compatibility"]
        for label, cmd in [
            ("build", [args.dotnet, "build", str(sample / "WalkingMatch.csproj")]),
            ("import", project + ["--headless", "--editor", "--import"]),
            ("match", project + ["--fixed-fps", "60", "res://SpriteMatchCheck.tscn", "--", "--root", str(fixture),
                                 "--input", str(REPO / "tools/ikemen-reference/cases/walk.json"),
                                 "--trace", str(out / "trace.json")]),
        ]:
            with (out / (label + ".log")).open("w") as log:
                result = subprocess.run(cmd, cwd=root, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
            text = (out / (label + ".log")).read_text(errors="replace")
            if result.returncode or "ERROR:" in text:
                raise RuntimeError(f"{label}: {text[-2000:]}")
        if "PASS 18 real sprite-only match frames" not in text or list(root.rglob("Ikemen.Skeletal3D.dll")):
            raise ValueError("The isolated game did not finish with only its two sprites")
        diff = subprocess.run([sys.executable, str(REPO / "tools/ikemen-reference/reference.py"), "compare",
                               str(REPO / "tools/ikemen-reference/evidence/walk.json"), str(out / "trace.json")],
                              capture_output=True, text=True, check=True)
        (out / "compare.json").write_text(diff.stdout)
        print("PASS separate 2D checkout: two 4×6 sprites, 18 original frames, no 3D model or assembly")


if __name__ == "__main__":
    main()
