"""Observe the selected character sound channel in the pinned engine's real CNS interpreter."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
REFERENCE = HERE.parent
BLIP = REFERENCE / "independent/third-party/FightersParadise/assets/trainingdummy/trainingdummy.snd"
OBSERVATION = """
[State -2, original channel readback]
type = PrintToConsole
trigger1 = RoundState = 2
text = "SND16 %d %d %d %d %d %d %d %f"
params = GameTime, TeamSide, Time, SoundVar(1,isplaying), SoundVar(1,group), SoundVar(1,number), SoundVar(1,length), SoundVar(1,volumescale)
"""


def prepare(game, case, observe=False):
    shutil.copytree(REFERENCE / "fixture", game)
    fighter = game / "chars/reference-walker"
    # Reuse the exact waveform distributed by the MIT-licensed independent test character.
    original = BLIP.read_bytes()
    original_offset = struct.unpack_from("<I", original, 20)[0]
    size = struct.unpack_from("<I", original, original_offset + 4)[0]
    wave = original[original_offset + 16:original_offset + 16 + size]
    header = b"ElecbyteSnd\0" + struct.pack("<HHII", 4, 0, 2, 24)
    second = len(header) + 16 + len(wave)
    bank = (header + struct.pack("<IIii", second, len(wave), 3, 0) + wave
            + struct.pack("<IIii", 0, len(wave), 3, 1) + wave)
    (fighter / "reference-blips.snd").write_bytes(bank)
    definition = fighter / "reference-walker.def"
    definition.write_text(definition.read_text().replace("anim = walker.air", "anim = walker.air\nsound = reference-blips.snd"))
    states = (HERE / "channel.cns").read_text()
    if case == "changed":
        states = states.replace("Time = 6", "Time = 7").replace("value = 3,0", "value = 3,1", 1)
    if observe:
        states += OBSERVATION
    with (fighter / "walker.cmd").open("a") as target:
        target.write("\n" + states + "\n")
    return {"snd_sha256": hashlib.sha256(bank).hexdigest(), "wave_sha256": hashlib.sha256(wave).hexdigest()}


def capture(build):
    output = {"build": json.loads((build / "build.json").read_bytes()), "cases": {}}
    for case in ("original", "changed"):
        with tempfile.TemporaryDirectory(prefix="ikemen-snd-") as temp:
            run = Path(temp)
            identity = prepare(run / "game", case, observe=True)
            tape = run / "input.json"
            tape.write_text(json.dumps({"schema": 1, "seed": 174, "inputs": [[0, 0]] * 12}))
            child = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build", str(build),
                                    "--input", str(tape), "--fixture", str(run / "game"), "--output", str(run / "trace.json")],
                                   capture_output=True, text=True, timeout=60)
            if child.returncode:
                raise RuntimeError((child.stdout + child.stderr)[-2000:])
            readings = []
            for line in child.stdout.splitlines():
                if line.startswith("SND16 "):
                    tick, slot, state_time, playing, group, number, length, volume = line.split()[1:]
                    readings.append({"tick": int(tick), "slot": int(slot), "state_time": int(state_time),
                                     "playing": bool(int(playing)), "group": int(group), "number": int(number),
                                     "samples": int(length), "volume_scale": float(volume)})
            if len(readings) != 24:
                raise ValueError(f"{case}: expected both real character channels over 12 playable ticks")
            output["cases"][case] = {**identity, "channels": readings}
    return output


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--build", type=Path)
    mode.add_argument("--prepare", type=Path, help="Create a playable sound fixture in a new directory")
    parser.add_argument("--case", choices=("original", "changed"), default="original")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.prepare:
        print(json.dumps(prepare(args.prepare, args.case), indent=2))
    elif args.output:
        args.output.write_text(json.dumps(capture(args.build.resolve()), indent=2) + "\n")
    else:
        parser.error("--build requires --output")
