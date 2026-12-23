"""Check independent VS skip on the actual local and remapped Quick Match menus."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile

from check_freebattle import SAMPLE, prepare as prepare_quick
from check_local_versus_rematch import prepare as prepare_local


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-vs-skip-") as scratch:
        for quick in (False, True):
            for controller in (1, 2):
                root = Path(scratch) / f"{quick}-{controller}"
                (prepare_quick if quick else prepare_local)(root)
                path = root / "reference/system.def"
                motif = path.read_text(encoding="utf-8")
                old = "[VS Screen]\ntime = " + ("50" if quick else "12") + "\nfadein.time = 0"
                if motif.count(old) != 1:
                    raise ValueError("Single VS fixture has changed")
                background = not quick and controller == 2
                new = "[VS Screen]\ntime = 600\ndone.key = a\nskip.key = x\nfadein.time = " + ("240" if background else "0")
                path.write_text(motif.replace(old, new), encoding="utf-8")
                if background:
                    config = root / "save/config.ini"
                    text = config.read_text(encoding="utf-8")
                    if "[Config]" not in text:
                        raise ValueError("Missing Config fixture")
                    config.write_text(text.replace("[Config]", "[Config]\nVsScreenLoading = 1", 1), encoding="utf-8")
                cadence = [] if background else ["--fixed-fps", "60"]
                flags = [] if quick else ["--local-versus-rematch"]
                if controller == 2:
                    flags.append("--controller-two")
                result = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), *cadence,
                    "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root),
                    "--single-versus-skip", *flags], capture_output=True, text=True, timeout=45)
                print(result.stdout, end="")
                print(result.stderr, end="", file=sys.stderr)
                result.check_returncode()
                expected = f"PASS single VS skip controller={controller} freeBattle={quick}"
                if expected not in result.stdout.splitlines() or "ERROR:" in result.stderr:
                    raise ValueError(f"Did not verify {expected}")


if __name__ == "__main__":
    main()
