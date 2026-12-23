"""Exercise interrupt and carry-over semantics on the public Quick Match menu."""

import argparse
from pathlib import Path
import subprocess
import tempfile
import wave

from check_freebattle import SAMPLE, prepare


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-vs-music-") as scratch:
        for variant, versus in (("missing", None), ("same", "select"), ("different", "versus"), ("no-select", None)):
            root = Path(scratch) / variant
            prepare(root)
            theme = root / "reference"
            with (theme / "system.def").open("a", encoding="utf-8") as motif:
                motif.write("\n[Music]\ntitle.bgm = title.wav\n")
                if variant != "no-select":
                    motif.write("select.bgm = select.wav\n")
                if versus:
                    motif.write(f"vs.bgm = {versus}.wav\n")
            for name, rate in (("title", 16000), ("select", 22050), ("versus", 32000)):
                with wave.open(str(theme / f"{name}.wav"), "wb") as stream:
                    stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
                    stream.writeframes(bytes([128, 160, 128, 96]) * rate)
            result = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                                     "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root),
                                     "--versus-music=" + variant], text=True, stdout=subprocess.PIPE, timeout=45)
            print(result.stdout, end="")
            result.check_returncode()
            if f"PASS VS music {variant}" not in result.stdout.splitlines():
                raise ValueError(f"Missing VS music observations for {variant}")


if __name__ == "__main__":
    main()
