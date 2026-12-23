"""Read the active LifeAdd caller and its exact successful native write."""
import re

from state_witness import compare_records, need

LINE = re.compile(r"\[r23life\] (\w+) (.+)$")


def marker(text):
    match = LINE.search(text)
    if match is None:
        return None
    values = [int(item) for item in match[2].split()]
    need(len(values) == 8, f"Wrong LifeAdd marker {text!r}")
    return dict(label=match[1], game=values[0], player=values[1], actor=values[2], state=values[3],
                owner=values[4], life=values[5], alive=values[6], evaluated=values[7])


def original_capture(_trace, phase):
    markers, console = [], []
    for row in phase["auxiliary"]:
        if row["event"] == "script-print" and row["game_time"] >= 5:
            console.append([row["game_time"], row["text"]])
            if parsed := marker(row["text"]):
                need(parsed["game"] == row["game_time"], "Original LifeAdd clock")
                markers.append(parsed)
    return dict(markers=markers, console=console)


def candidate_capture(_trace, rows):
    markers, console = [], []
    for row in rows:
        if row["phase"] != "frame" or row["sample"]["script_game_time"] < 5:
            continue
        sample = row["sample"]
        delta = sample.get("console_delta") or {}
        for text in delta.get("append", []):
            console.append([sample["script_game_time"], text])
            if parsed := marker(text):
                need(parsed["game"] == sample["script_game_time"], "Candidate LifeAdd clock")
                markers.append(parsed)
    return dict(markers=markers, console=console)


def check_effect(case, document):
    version, branch = case.split("-")
    marks = document["markers"]
    expected_ticks = [(tick, side) for tick in range(5, 20) for side in (1, 2)]
    observed_ticks = sorted((m["game"], m["player"]) for m in marks if m["label"] == "before")
    need(observed_ticks == expected_ticks, "Incomplete LifeAdd script inputs")
    before, = [m for m in marks if m["label"] == "borrowed" and m["game"] == 8]
    after, = [m for m in marks if m["label"] == "before" and m["player"] == 1 and m["game"] == 9]
    # The donor's post-write text index can be absent in the new owner's bank.
    # The next actor visit reads the committed values from its own definition.
    immediate = [m for m in marks if m["label"] == "applied"]
    need(len(immediate) <= 1, "Repeated LifeAdd diagnostic")
    fields = ("actor", "state", "owner", "life", "alive", "evaluated")
    if immediate:
        need(immediate[0]["game"] == 8 and all(immediate[0][k] == after[k] for k in fields),
             "LifeAdd commit disagrees with the next actor visit")
    is_legacy = (version == "legacy") != (branch == "stay")
    initial = 7 if branch == "killzero" else 500
    amount = 1 if branch == "killzero" else 520 if branch == "absolute" or is_legacy else 510
    wanted = ((56, 4880, 57, initial, 1, 0),
              (56, 4880 if branch == "stay" else 4881, 57 if branch == "stay" else 56, amount, 1, 1))
    actual = [tuple(row[key] for key in fields) for row in (before, after)]
    errors = {} if tuple(actual) == wanted else dict(life=dict(expected=wanted, actual=actual))
    if any(mark["life"] != 1000 for mark in marks if mark["player"] == 2):
        errors["wrong-recipient"] = True
    if any(row["evaluated"] != 1 for row in marks if row["label"] == "before" and row["player"] == 1 and row["game"] >= 9):
        errors["repeated-or-missing-evaluation"] = True
    return dict(errors=errors, reads=[before, after], donor_post_write_text=immediate)


def compare(original, candidate, _case):
    return compare_records(original, candidate)
