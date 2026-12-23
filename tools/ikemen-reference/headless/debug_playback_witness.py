"""Pair playback shortcuts by dispatch order. Revisited engine ticks are intentional."""
from collections import defaultdict
from copy import deepcopy

LABELS = ("start wrong-modifier empty step-running pause held one still save-paused two three "
          "resume running restore-paused restored repeat-step resume-again save-live more "
          "pause-again restore-live after").split()
ACTIVE = "refresh input action-end collision-begin collision pre-push hit-check collision-end commit speed sound clock present".split()
PAUSED = "refresh sound clock present".split()


def need(ok, label):
    if not ok:
        raise ValueError(label)


def original(phases):
    need(phases["enabled"] and phases["completion"] == "complete", "Missing callback stream")
    passes = defaultdict(list)
    for i, row in enumerate(phases["rows"]):
        need(row["seq"] == i and row["ordinal"] == len(passes[row["pass"]]), "Broken trace sequence")
        passes[row["pass"]].append(row)
    need(list(passes) == list(range(53)), "Refreshes")
    commands = phases["hotkeys"]
    need([r["label"] for r in commands] == LABELS, "Expected 22 requests")
    scripts = [r for r in phases["auxiliary"] if r["event"] == "script-print" and "[r26play]" in r["text"]]
    seen = 0
    rows = []
    for i, seq in passes.items():
        cmd = commands[i-5] if 5 <= i < 5+len(commands) else None
        frozen = cmd is not None and cmd["frozen"]
        order = PAUSED if frozen else ACTIVE
        need([r["phase"] for r in seq] == (order[:-1] if i == 52 else order), "Phases " + str(i))
        # The four initialization passes run the entrance script before input is polled.
        polls = 0 if frozen or i < 4 else 1
        need(seq[-1]["root_input_callbacks"] == [polls, polls], "Input count on pass " + str(i))
        if not frozen:
            marker = scripts[seen]
            need(marker["preceding_rows"] == seq[1]["seq"] + 1 and marker["game_time"] == seq[0]["game_time"],
                 "Script was not read on the observed pass")
            seen += 1
        if cmd is None:
            continue
        before, after, shown = cmd["before"], cmd["after"], seq[-1]
        need(after["gt"] == seq[0]["game_time"] and after["tick"] == seq[0]["engine_tick"] and
             after["frame"] == seq[0]["session_clock"] and after["frame"] + 1 == shown["session_clock"], "Dispatch boundary")
        need(shown["game_time"] - after["gt"] == int(not frozen), "Step or pause")
        row = dict(label=cmd["label"], accepted=bool(cmd["activated"]), before=before["gt"],
                   tickBefore=before["tick"], after=shown["game_time"], Tick=shown["engine_tick"],
                   AccumulatedTicks=shown["tick_count_f"], NextStep=shown["next_add_time"],
                   matchTime=shown["match_time"], sessionBefore=before["frame"], sessionAfter=shown["session_clock"],
                   script=None if frozen else marker["text"].split()[-3:])
        rows.append(row)
    need(seen == len(scripts), "Unexpected script execution")
    return rows


def diff(expected, captured, session):
    need([r["label"] for r in captured] == LABELS, "Wrong candidate schedule")
    errors = []
    for i, (go, gd) in enumerate(zip(expected, captured, strict=True)):
        for key in go:
            if not session and key in ("sessionBefore", "sessionAfter"):
                continue
            if key == "script":
                # A frozen pass retains console history. A new write must be seen on every other pass.
                if go[key] is None:
                    continue
                value = (gd.get("row") or "").split()[-3:]
            else:
                value = gd.get(key)
            if go[key] != value or (isinstance(go[key], bool) != isinstance(value, bool)):
                errors.append(dict(index=i, command=go["label"], field=key, reference=go[key], candidate=value))
        if session:
            # The original callback stream has one command per root and one print
            # per active pass. The physical cursor must not roll back on a load.
            active = int(go["script"] is not None)
            for key in ("p1", "p2", "writes", "inputs", "randomDraws", "RngState"):
                expected_value = {"randomDraws": 0, "RngState": 783}.get(key, active)
                if gd.get(key) != expected_value or type(gd.get(key)) is not int:
                    errors.append(dict(index=i, command=go["label"], field=key,
                                       reference=expected_value, candidate=gd.get(key)))
    return errors


def controls(expected, captured):
    faults = []
    for i, key in ((1,"accepted"), (4,"after"), (6,"Tick"), (13,"matchTime"), (20,"sessionAfter"),
                   (21,"row"), (5,"writes"), (13,"inputs"), (15,"p1"), (19,"randomDraws")):
        bad = deepcopy(captured)
        value = bad[i][key]
        bad[i][key] = (not value if isinstance(value, bool) else "invalid script" if key == "row" else value + 1)
        first, = diff(expected, bad, True)
        need(first["index"] == i and first["field"] == ("script" if key == "row" else key), "Missed mutation")
        faults.append(first)
    return faults
