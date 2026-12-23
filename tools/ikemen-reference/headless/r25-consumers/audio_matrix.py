"""A live character WAV stays on the same channel through combat pause and resume."""
from io import BytesIO
from pathlib import Path
from struct import pack
import sys
import wave

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import timing_matrix

ARGUMENTS = ["-nojoy", "-config", "reference/config.ini"]
CASES = ("active", "false", "deleted")
SAMPLES = 48_000


def candidate_arguments(_case):
    return [*ARGUMENTS, "-p2", "receiver/reference-walker.def", "-s", "stages/reference-flat.def",
            "-fight", "reference/fight.def", "-rounds", "1"]


def script(case):
    out = ["[Statedef -4]"]

    def p1(guard, command):
        out.append(f"if !IsHelper && PlayerNo = 1 && {guard} {{ {command} }}")

    def read(phase):
        p1("GameTime >= 5",
           f'PrintToConsole {{ text: "[consume-audio] {phase} %d %v %v %v %v %v %v"; '
           "params: GameTime, Time, SoundVar(1,isplaying), SoundVar(1,group), "
           "SoundVar(1,freqmul), SoundVar(1,position), SoundVar(1,length); }")

    read("before")
    p1("GameTime = 6", "PlaySnd { value: S3,0; channel: 1; loop: 1; }")
    p1("GameTime = 7", "Pause { time: 3; movetime: 0; pausebg: 1; }")
    p1("GameTime = 8", "ModifySnd { channel: 1; freqmul: 0; position: 4096; }")
    if case != "deleted":
        p1("GameTime = 11" + (" && 0" if case == "false" else ""), "ModifySnd { channel: 1; freqmul: 1; }")
    p1("GameTime = 15", "StopSnd { channel: 1; }")
    read("after")
    return "\n".join(out) + "\n"


def scene(case):
    tape = timing_matrix.scene("loop-active")
    tape.update(id="r25consumeaudio-" + case, arguments=ARGUMENTS)
    return tape


def waveform():
    output = BytesIO()
    with wave.open(output, "wb") as sound:
        sound.setparams((1, 2, 48000, SAMPLES, "NONE", ""))
        sound.writeframes(pack("<96h", *(4000 - 2 * abs(4000 - 167 * n) for n in range(96))) * (SAMPLES // 96))
    return output.getvalue()


def prepare(game, case, bundle):
    if case not in CASES:
        raise ValueError(case)
    timing_matrix.prepare(game, "loop-active", bundle)
    sample = waveform()
    for actor in ("reference-walker", "receiver"):
        folder = game / "chars" / actor
        definition = folder / "reference-walker.def"
        definition.write_bytes(definition.read_bytes().replace(b"sprite = walker.sff", b"sprite = walker.sff\nsound = witness.snd"))
        (folder / "subjects.zss").write_bytes(script(case).encode())
        (folder / "witness.snd").write_bytes(b"ElecbyteSnd\x00" + pack("<7I", 0, 1, 24, 0, len(sample), 3, 0) + sample)
    return scene(case)
