"""Observe the same pause, stage, and HUD sequence with and without local restores."""
from pathlib import Path
import sys

# Reuse the Walker, background controller, and theme from the accepted R23 fixture.
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import timing_matrix

ARGUMENTS = ["-nojoy", "-nosound", "-config", "reference/config.ini"]
CUTS = {"before": 6, "inside": 8, "resume": 11}
CASES = ("active", "stage-false", "stage-deleted", "hud-false", "hud-deleted",
         "cancel-false", "cancel-deleted", *CUTS)


def candidate_arguments(_case):
    return [*ARGUMENTS, "-p2", "receiver/reference-walker.def", "-s", "stages/reference-flat.def",
            "-fight", "reference/fight.def", "-rounds", "1"]


def script(case):
    out = ["[Statedef -4]"]

    def p1(guard, command):
        out.append(f"if !IsHelper && PlayerNo = 1 && {guard} {{ {command} }}")

    def once(name, tick, command):
        if case != name + "-deleted":
            guard = f"GameTime = {tick}" + (" && 0" if case == name + "-false" else "")
            p1(guard, command)

    def read(phase):
        p1("GameTime >= 5",
           f'PrintToConsole {{ text: "[consume] {phase} %d %v %v %v %v %v %v %v"; '
           "params: GameTime, Time, StageTime, StageBGVar(66,0,pos.x), "
           "StageBGVar(66,0,velocity.x), Var(31), Var(32), Var(33); }")

    read("before")
    p1("GameTime = 7", "Pause { time: 3; movetime: 0; pausebg: 1; }")
    once("stage", 8, "ModifyBGCtrl { id: (Var(31) := 71); x: 4.5; }")
    once("hud", 8, 'LifebarAction { time: (Var(32) := 15); text: "TRY"; }')
    once("cancel", 11, 'LifebarAction { time: (Var(33) := 5); text: "END"; }')
    if case in CUTS:
        p1("InputTime(a) = 1", "SaveState {}")
        out.append("if !IsHelper && PlayerNo = 2 && InputTime(a) = 1 { LoadState {} }")
    read("after")
    return "\n".join(out) + "\n"


def scene(case):
    tape = timing_matrix.scene("loop-active")
    tape.update(id="r25consume-" + case, limits=dict(battle=22, ui=0))
    if case in CUTS:
        # Absolute visits of the input reader continue growing after a script rewind.
        tape["input"] = [dict(domain="battle", tick=CUTS[case] - 4, players=[16, 0]),
                         dict(domain="battle", tick=10, players=[0, 16])]
    return tape


def prepare(game, case, bundle):
    if case not in CASES:
        raise ValueError(case)
    timing_matrix.prepare(game, "loop-active", bundle)
    for actor in ("reference-walker", "receiver"):
        (game / "chars" / actor / "subjects.zss").write_bytes(script(case).encode())
    fight = game / "reference/fight.def"
    raw = fight.read_bytes()
    marker = b"[Action]\n"
    if raw.count(marker) != 1:
        raise ValueError("Missing or duplicate action layout")
    action = marker + b"team1.max = 1\nteam1.start.x = 0\nteam1.showspeed = 1\nteam1.hidespeed = 1\n"
    fight.write_bytes(raw.replace(marker, action))
    return scene(case)
