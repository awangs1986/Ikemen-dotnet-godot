"""Reconstruct each actual dispatch including disabled and paused passes."""
from collections import defaultdict
from copy import deepcopy

ORDER = "start wrong off1 held1 off2 both on1 only1 on2 both-live absent3 absent4 absent5 absent6 absent7 absent8 absent9 pause paused-off2 one paused-on2 resume finish".split()


def need(ok, label):
    if not ok:
        raise ValueError(label)


def actors(rows):
    fields = ("slot", "id", "helper", "state", "time", "disabled")
    result = [{k.lower(): v for k, v in row.items()} for row in rows]
    need(all(set(r) == set(fields) for r in result), "Actor identity")
    return sorted(result, key=lambda r: (r["slot"], r["helper"], r["id"]))


def original(phases):
    passes = defaultdict(list)
    for seq, row in enumerate(phases["rows"]):
        current = passes[row["pass"]]
        need(seq == row["seq"] and len(current) == row["ordinal"], "Trace order")
        current.append(row)
    need(list(passes) == list(range(len(passes))) and len(passes) > len(ORDER) + 5, "Trace length")
    commands = phases["hotkeys"]
    need([r["label"] for r in commands] == ORDER, "Hotkey order")
    prints = defaultdict(list)
    for item in phases["auxiliary"]:
        if item["event"] == "script-print" and item["text"].startswith("[r26slot] "):
            index = item["preceding_rows"] - 1
            need(0 <= index < len(phases["rows"]), "Print before pass")
            prints[phases["rows"][index]["pass"]].append(item["text"])
    rows = []
    for i, cmd in enumerate(commands, 5):
        before = cmd["before"]
        after = cmd["after"]
        seq = passes[i]
        need(seq[0]["phase"] == "refresh" and seq[-1]["phase"] == "present", "Incomplete dispatch")
        need(seq[0]["game_time"] == before["gt"] and after["gt"] == before["gt"], "Wrong pass")
        need((seq[-1]["game_time"] - before["gt"]) == int(not cmd["frozen"]), "Paused logic")
        need((not cmd["frozen"]) or not prints[i], "Paused script ran")
        left, right = seq[-1]["root_input_callbacks"]
        rows.append(dict(label=cmd["label"], accepted=bool(cmd["activated"]), before=before["gt"],
                         tick=before["tick"], session=before["frame"], seed=before["rng"],
                         actors=actors(before["actors"]), p1=left, p2=right, prints=prints[i],
                         after=seq[-1]["game_time"]))
    need(len(rows[2]["actors"]) == 4, "Missing helper")
    return rows


def compare(old, new):
    need([r["label"] for r in new] == ORDER, "Candidate schedule")
    result = []
    for cmd, current in zip(old, new, strict=True):
        for key, expected in cmd.items():
            actual = actors(current[key]) if key == "actors" else current.get(key)
            if expected != actual or type(expected) != type(actual):
                result.append(dict(event=cmd["label"], field=key, source=expected, candidate=actual))
    return result


def controls(old, new):
    rejected = []
    for index, key in ((2, "accepted"), (3, "actors"), (4, "prints"), (5, "p2"), (9, "tick"),
                       (16, "actors"), (18, "session"), (20, "after")):
        changed = deepcopy(new)
        row = changed[index]
        if key == "accepted":
            row[key] = not row[key]
        elif key == "actors":
            row[key][-1]["Disabled"] = not row[key][-1]["Disabled"]
        elif key == "prints":
            row[key].append("spurious write")
        else:
            row[key] += 1
        diff, = compare(old, changed)
        need((diff["field"], diff["event"]) == (key, row["label"]), "Missed change")
        rejected.append([index, key])
    return rejected
