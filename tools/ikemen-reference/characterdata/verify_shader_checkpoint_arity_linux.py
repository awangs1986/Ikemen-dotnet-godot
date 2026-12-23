"""Check the last ShaderSet group through real SaveState, LoadState and Gob roundtrips."""
from verify_checkpoint_helper_linux import fixture as checkpoint_fixture, main, witness

CASES = ("checkpoint-shader-wide-last", "checkpoint-shader-narrow-last")


def fixture(case):
    script, tape, _ = checkpoint_fixture("checkpoint-restore")
    wide_last = case == CASES[0]
    params = " ".join(f"shaderparam.p{i}: {i + 1};" for i in range(12))
    tail = "" if wide_last else "shadertex1.anim: 0;"
    # SaveState queues a checkpoint for the loop boundary. ShaderSet still runs in this tick;
    # a texture selector after the wide group keeps capacity warm but shrinks saved length.
    script = script.replace("SaveState {}", f'SaveState {{}}\n        ShaderSet {{ {params} shader: ""; {tail} }}')
    warm = {"known_": 0, "known_bonus": 21}
    cold = {"exact_only": 7, "known_bonus": 21}
    return script, tape, {"first.gob": warm, "second.gob": warm if wide_last else cold}


def checkpoint_witness(_, console, engine):
    return witness("checkpoint-restore", console, engine)


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, checkpoint_witness))
