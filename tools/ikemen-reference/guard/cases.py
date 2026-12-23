"""The 18 standing strike with standing common hit/guard reactions and a harmless follow-up."""
import importlib.util
from pathlib import Path

HERE = Path(__file__).resolve().parent
HITS = HERE.parent / "hits"
spec = importlib.util.spec_from_file_location("standing_strike", HITS / "cases.py")
strike = importlib.util.module_from_spec(spec)
spec.loader.exec_module(strike)
FIGHTER = strike.FIGHTER
CASES = ("hit", "guard", "whiff", "long-guard", "early-control", "mirror-guard", "low-only",
         "legacy-default", "ikemen-default", "distance-edge")
PROBE_CASES = ("hit", "guard", "whiff", "long-guard", "early-control")
PROBE_STATE = 210
PROBE_BUTTON = 32
FIRST_ACTIVE = 5


def prepare(game, name):
    mode = "outside" if name == "whiff" else "mirror" if name == "mirror-guard" else "near"
    tape = strike.prepare(game, mode)
    fighter = game / "chars/reference-walker"
    cmd = fighter / "walker.cmd"
    source = (HERE / "fighter/guard.cmd").read_text() + "\n" + cmd.read_text()
    source += """
[State -1, neutral follow-up]
type = ChangeState
trigger1 = Ctrl && Command = "neutral_followup"
value = 210
"""
    cmd.write_bytes(source.encode())
    cns = fighter / "walker.cns"
    source = cns.read_text().split("[Statedef 5000]")[0] + (HERE / "fighter/guard.cns").read_text()
    guard_time = 11 if name == "long-guard" else 6
    source = source.replace("damage = 45,0", f"damage = 45,7\nguard.pausetime = 2,3\nguard.hittime = {guard_time}\nguard.velocity = -2")
    if name == "early-control":
        source = source.replace("guard.hittime = 6", "guard.hittime = 6\nguard.ctrltime = 1")
    if name == "low-only":
        source = source.replace("guardflag = MA", "guardflag = L")
    if name in ("legacy-default", "ikemen-default"):
        source = source.replace("guard.hittime = 6\n", "").replace("ground.slidetime = 0", "ground.slidetime = 2")
    if name == "ikemen-default":
        definition = game / FIGHTER
        definition.write_bytes(definition.read_text().replace("mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0").encode())
    if name == "distance-edge":
        source = source.replace("[Size]", "[Size]\nattack.dist.width = 36,0")
    cns.write_bytes(source.encode())
    air = fighter / "walker.air"
    source = air.read_text()
    for action, duration in ((120, 1), (130, -1), (140, 2), (150, -1), (5001, -1), (210, -1)):
        source += f"\n[Begin Action {action}]\nClsn2Default: 1\nClsn2[0] = -10,-22,10,0\n0,0,0,0,{duration}\n"
    air.write_bytes(source.encode())
    tape["inputs"] += [[0, 0] for _ in range(14)]
    if name not in ("hit", "whiff"):
        # P2 is facing left except in the mirrored fixture. Release after contact.
        for i in (4, 5):
            tape["inputs"][i][1] = 4 if name == "mirror-guard" else 8
    return tape


if __name__ == "__main__":
    import argparse
    import json

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=CASES)
    parser.add_argument("game", type=Path)
    parser.add_argument("input", type=Path)
    args = parser.parse_args()
    args.input.write_bytes((json.dumps(prepare(args.game, args.case)) + "\n").encode())
