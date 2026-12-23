"""Exercise LifebarAction sound operands against real Fight DEF SND resources."""
import io
import struct
import wave

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("default", "screen-alias", "common", "invalid-redirect", "missing-index", "refresh")


def write_bank(path, samples):
    chunks = []
    offset = 24
    for index in range(2):
        data = io.BytesIO()
        with wave.open(data, "wb") as pcm:
            pcm.setparams((1, 2, 8000, 0, "NONE", "not compressed"))
            pcm.writeframes(struct.pack("<h", 1800 + index * 600) * (samples + index * 100))
        payload = data.getvalue()
        next_offset = offset + 16 + len(payload) if index == 0 else 0
        chunks.append(struct.pack("<IIII", next_offset, len(payload), 81, index) + payload)
        offset = next_offset
    path.write_bytes(b"ElecbyteSnd\0" + struct.pack("<HHII", 4, 0, 2, 24) + b"".join(chunks))


def stage(base, _stock):
    reference = base / "reference"
    write_bank(reference / "probe-screen.snd", 800)
    write_bank(reference / "probe-common.snd", 1600)
    fight = reference / "fight.def"
    fight.write_text(fight.read_text().replace("snd =\n", "snd = probe-screen.snd\ncommon.snd = probe-common.snd\n", 1)
                    + "\n[Action]\nteam1.pos = 120,44\n")


def fixture(case):
    group = "s" if case == "screen-alias" else "f" if case == "common" else ""
    field = f"snd: {group}(Var(47) := 81)"
    if case not in ("screen-alias", "missing-index"):
        field += ",(Var(48) := 1)"
    elif case == "missing-index":
        field += ",(Var(48) := 4)"
    flags = "redirectid: (Var(46) := 9009);" if case == "invalid-redirect" else ""
    if case == "refresh":
        flags += " spr: 0,0; refreshtype: 2;"
    condition = "(GameTime = 8 || GameTime = 9)" if case == "refresh" else "GameTime = 8"
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && {condition} {{
    LifebarAction {{ {flags} {field}; time: 12; }}
    PrintToConsole {{
        text: "lifebar-sound tick=%d redirect=%d group=%d number=%d";
        params: GameTime, Var(46), Var(47), Var(48);
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("lifebar-sound ")]
    redirect = 9009 if case == "invalid-redirect" else 0
    group = 0 if redirect else 81
    number = 0 if redirect or case == "screen-alias" else 4 if case == "missing-index" else 1
    expected = [f"lifebar-sound tick={tick} redirect={redirect} group={group} number={number}"
                for tick in ((8, 9) if case == "refresh" else (8,))]
    if rows != expected:
        raise ValueError(f"{case}/{engine}: wrong sound evaluation/redirect: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, setup_base=stage))
