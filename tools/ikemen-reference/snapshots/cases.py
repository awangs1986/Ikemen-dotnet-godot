"""Two real input tapes with a shared prefix; the saved point is named by its first future input."""
from copy import deepcopy
from dataclasses import dataclass
import importlib.util
import json
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
REF = HERE.parent


def module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    obj = importlib.util.module_from_spec(spec)
    sys.modules[name] = obj
    spec.loader.exec_module(obj)
    return obj


cancel = module("snapshot_cancel", REF / "cancels/cases.py")
shared = module("snapshot_rng", REF / "matches/cases.py")
rounds = module("snapshot_rounds", REF / "rounds/cases.py")
movement = module("snapshot_movement", REF / "movement/movement_cases.py")
sound = module("snapshot_sound", REF / "sound/capture.py")


@dataclass(frozen=True)
class Case:
    name: str
    next_input: int
    kind: str
    # Changes to the physical two-player input on branch B, after the common prefix.
    changes: tuple[tuple[int, int, int], ...]


CASES = [
    Case("opening", 0, "hit-8", ((4, 0, 8), (5, 0, 8))),
    Case("before-hit", 5, "hit-8", ((5, 0, 8),)),
    Case("contact-and-pending-damage", 6, "hit-8", ((8, 8, 0),)),
    Case("unfinished-command", 8, "hit-8", ((8, 8, 0),)),
    Case("buffered-cancel-first", 9, "hit-8", ((27, 0, 32),)),
    Case("cancel-last", 10, "hit-10", ((10, 8, 0),)),
    Case("second-player-command", 8, "second-player", ((9, 0, 4),)),
    Case("crossing-and-turn", 20, "cross", ((20, 0, 8),)),
    Case("moving-camera", 22, "scroll", ((22, 0, 0),)),
    Case("shared-rng", 3, "shared-rng", ((3, 16, 0), (5, 0, 16))),
    Case("persistent-controller", 4, "persistent", ((4, 16, 0),)),
    Case("knockdown-and-recovery", 25, "fall", ((25, 0, 32), (29, 0, 16))),
    Case("winning-pose", 26, "ko-reset", ((65, 0, 32),)),
    Case("round-transition", 54, "ko-reset", ((63, 0, 32),)),
    Case("second-round", 61, "two-kos", ((61, 0, 0),)),
    Case("time-decision", 23, "time", ((24, 0, 32),)),
    Case("cut-future-voices", 2, "sound", ((7, 8, 0),)),
    Case("keep-live-voices", 3, "short-sound", ((3, 8, 0),)),
    Case("already-stopped-voices", 3, "sound", ((8, 8, 0),)),
]


def prepare(game, case):
    fighter, stage = cancel.FIGHTER, cancel.STAGE
    extra = []
    if case.kind in ("shared-rng", "persistent"):
        shared.prepare(game, "shared-rng")
        seed, inputs = shared.CASES["shared-rng"]
        tape = {"schema": 1, "seed": seed, "inputs": deepcopy(inputs)}
        fighter, stage = shared.FIGHTER, "stages/reference-flat.def"
        if case.kind == "persistent":
            cns = game / "chars/reference-walker/walker.cns"
            cns.write_text(cns.read_text().replace("[State 200, recover]", """[State 200, once before recovery]
type = VelSet
persistent = 0
trigger1 = 1
x = random % 9

[State 200, recover]"""))
    elif case.kind in ("fall", "ko-reset", "two-kos", "time"):
        tape, limit = rounds.prepare(game, case.kind)
        # Keep the sweep audible to both real mixers, with a fixed script-owned end.
        # The native Go speaker consumes one-shot PCM on the device's wall clock.
        cns = game / "chars/hit-confirm/round.cns"
        data = cns.read_text()
        marker = "channel = 1\n\n[State 230, sweep]"
        assert data.count(marker) == 1
        cns.write_text(data.replace(marker, "channel = 1\nloop = 1\n\n[State 230, end swing]\n"
                                    "type = StopSnd\ntrigger1 = Time = 1\nchannel = 1\n\n[State 230, sweep]"))
        extra = ["--wins","2"]
        if limit is not None: extra += ["--round-ticks",str(limit)]
    elif case.kind in ("cross", "scroll"):
        path = game.parent / "movement-input.json"
        movement.prepare(game, path, case.kind)
        tape = json.loads(path.read_bytes())
        fighter, stage = movement.FIGHTER, "stages/reference-flat.def"
    elif case.kind in ("sound", "short-sound"):
        sound.prepare(game, "original")
        count = 4 if case.kind == "short-sound" else 12
        tape = {"schema": 1, "seed": 174, "inputs": [[0, 0] for _ in range(count)]}
        fighter, stage = shared.FIGHTER, "stages/reference-flat.def"
    else:
        tape = cancel.prepare(game, cancel.BY_NAME[case.kind])
    other = deepcopy(tape)
    for frame, first, second in case.changes:
        assert frame >= case.next_input
        other["inputs"][frame] = [first, second]
    return tape, other, ["--p1", fighter, "--p2", fighter, "--stage", stage, "--fight", "reference/fight.def",
                          "--config", "reference/config.ini", *extra]
