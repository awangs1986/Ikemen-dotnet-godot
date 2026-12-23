"""Trace the author's standing-punch trigger, including controls that must not take it."""
from copy import deepcopy
from command_routes import make_tape, PUNCH


def sample(name, trace):
    actor, who, arm = name.split("-")
    slot = int(who[1]) - 1
    tape = make_tape(name)
    samples = {}
    required = ("input", "end", "script-start")
    for phase in required:
        rows = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == phase]
        if [r["tick"] for r in rows] != list(range(tape["stop"]["tick"] + 1)):
            raise ValueError("Missing or repeated " + phase)
        samples[phase] = [r["values"] for r in rows]
    gaps = []
    for row in tape["input"]:
        if samples["input"][row["tick"]]["input"] != row["players"]:
            gaps.append(["input", row["tick"]])
            break
    # The original publishes only the requested command, while the C# host
    # also publishes other buttons. Compare "x" on both actors before the
    # script and the actual state after it, including the recovery window.
    edges, commits = [], []
    for t in range(PUNCH - 13, PUNCH + 45):
        players = samples["script-start"][t]["players"]
        if len(players) != 2 or not all(players):
            raise ValueError("Missing subject at " + str(t))
        reads = [[key, "x" in p["commands"], "x" in p["completed_commands"], p["state"], p["state_time"]]
                 for key, p in enumerate(players)]
        end = samples["end"][t]["players"][slot]
        edges.append([t, reads[slot], reads[1-slot]])
        commits.append([t, end["state"], end["state_time"], end["action"], end["air_element"], end["life"]])
    active = [t for t, p, _ in edges if p[1]]
    completed = [t for t, p, _ in edges if p[2]]
    if any(p[1] or p[2] for t, _, p in edges):
        gaps.append("other actor received the command")
    enters = [t for t, state, *_ in commits if state == 200]
    if arm == "absent":
        if active or completed or enters:
            gaps.append("neutral input selected an attack")
    elif not active or not completed or min(active + completed) < PUNCH:
        gaps.append("missing or early command")
    if arm == "stand":
        if not enters or enters[0] != PUNCH:
            gaps.append("standing punch did not enter 200 on the observed edge")
    elif enters:
        gaps.append("standing punch bypassed its guard")
    # Both authors exclude a held Down from their standing punch. Their own
    # crouch states differ. Assert the source-observed branch, not just "not 200".
    if arm == "down" and commits[13][1] != {"kfm_zss": 400, "judsa": 431}[actor]:
        gaps.append("missing authored crouch branch")
    return dict(actor=actor, slot=slot+1, branch=arm, active=active, completed=completed,
                entered=enters[:1], scripts=edges, commits=commits, gaps=gaps)


def controls(record, compare):
    faults = {}
    for key, column in (("scripts", 1), ("commits", 1)):
        broken = deepcopy(record)
        row = broken[key][13]
        if key == "scripts":
            row[column][2] = not row[column][2]
        else:
            row[column] += 1
        faults[key] = compare(record, broken)
    lost = deepcopy(record)
    lost["scripts"].pop(13)
    faults["missing"] = compare(record, lost)
    return faults
