"""Check stock Arcade roster exit, restored title input and the whole first VS interval."""

import argparse
import json
from pathlib import Path


# Independent one-frame candidate controls. None has a corresponding original capture.
PULSES = {"confirm-340": (340, 16), "confirm-341": (341, 16),
          "confirm-342": (342, 16), "right-341": (341, 8)}


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def samples(doc, domain, phase):
    rows = [r for r in doc["observations"] if (r["domain"], r["phase"]) == (domain, phase)]
    stream = {r["tick"]: r["values"] for r in rows}
    require(len(stream) == len(rows), f"Duplicate {domain}/{phase} tick")
    return stream


def events(doc, key):
    return [r["tick"] for r in doc["events"] if r["domain"] == "ui" and r["key"] == key]


def compare_versus(reference, candidate, keys):
    """A matching first refresh can still hide an extra advance on an interrupted intro."""
    result = {}
    for phase in ("input", "end"):
        left, right = (samples(doc, "ui", phase) for doc in (reference, candidate))
        windows = [[t for t, row in rows.items() if row.get("stage") == "versus"] for rows in (left, right)]
        require(all(windows), f"Missing VS {phase}")
        first = min(w[0] for w in windows)
        last = max(w[-1] for w in windows)
        for tick in range(first, last + 1):
            for side, rows in (("Go", left), ("candidate", right)):
                row = rows.get(tick, {})
                require(row.get("stage") == "versus", f"{side} missing VS {phase} at UI {tick}")
                require(row.get("input") == keys.get(tick, [0, 0]),
                        f"{side} VS {phase} wrong press or release at UI {tick}")
        result[phase] = [first, last]
    return result


def check_return(trace, pulse=None):
    """Read the actual refresh, including the release after a pulse and the later re-entry."""
    require(trace["completion"] == "complete", "Incomplete return")
    ui = samples(trace, "ui", "input")
    end = samples(trace, "ui", "end")
    keys = {330: 8192, 380: 16}
    if pulse is not None:
        tick, button = PULSES[pulse]
        keys[tick] = button
    for t in range(329, 393):
        expect = [keys.get(t, 0), 0]
        require(ui[t]["input"] == end[t]["input"] == expect, f"Wrong press or release at {t}")
        if t <= 340 or t >= 391:
            require(ui[t].get("stage") == end[t].get("stage") == "select", f"Expected selection at {t}")
        elif t <= 380:
            require(ui[t].get("stage") == end[t].get("stage") == "title" and
                    ui[t].get("selected") == "arcade", f"Expected title focus on Arcade at {t}")
    require(events(trace, "selection-open") == [296, 391], "Wrong opening or duplicate confirmation")
    require([t for t in events(trace, "title") if t >= 330] == [341], "Wrong title handoff")
    changes = [(r["tick"], r["values"]["mode"]) for r in trace["events"]
               if r["domain"] == "ui" and r["key"] == "mode_changed" and 330 <= r["tick"] <= 392]
    require(changes == [(341, ""), (381, "arcade")], f"Unexpected return or mode activation {changes}")
    return {"pulse": pulse, "mode_changes": changes, "opens": events(trace, "selection-open"),
            "input_window": {t: ui[t] for t in (330, 339, 340, 341, 342, 343, 380, 381, 391, 392)}}


def compare_member_setup(reference, candidate, openings):
    """Keep layout coordinates and prebuilt hover separate from the first active Lua member."""
    first = []
    inactive = []
    raw = []
    errors = []
    previous = None
    for t in sorted(reference.keys() | candidate.keys()):
        a, b = reference.get(t, {}), candidate.get(t, {})
        if not a or not b or "cell" not in a or "member_initialized" not in b:
            errors.append([t, "missing setup fields", a, b])
            continue
        initialized = a["cell"] != -1
        if not initialized:
            first.append(t)
        if b["member_initialized"] is False:
            inactive.append(t)
        if initialized is not b["member_initialized"]:
            errors.append([t, "member initialization", initialized, b["member_initialized"]])
        for key, peer in (("selX", "sel_x"), ("selY", "sel_y")):
            if key not in a or a[key] != b.get(peer):
                errors.append([t, key, a.get(key), b.get(peer)])
        if not initialized:
            raw.append(dict(tick=t, go=a, candidate=b, previous_selection_tick=previous))
            # f_selectReset empties t_selTemp and sets cell=-1 but leaves the
            # cursor's selRef untouched until the next f_selectMenu step.
            last = reference.get(previous, {})
            for key in ("selRef", "char_ref", "def"):
                if (key in a) != (key in last) or a.get(key) != last.get(key):
                    errors.append([t, "unexpected retained hover", key, previous, last.get(key), a.get(key)])
            if ("temp_ref" in a or "temp_cell" in a or "picked_ref" in a or "picked_pal" in a
                    or a.get("selectState") != 0 or a.get("selEnd") is not False
                    or any(b.get(k) is not None for k in ("candidate_ref", "palette_phase", "picked_ref", "picked_pal"))):
                errors.append([t, "premature confirmation", a, b])
        else:
            previous = t
            if a["cell"] != b.get("cell"):
                errors.append([t, "active cell", a["cell"], b.get("cell")])
    if first != openings or inactive != openings:
        errors.append(["opening ticks", openings, first, inactive])
    return dict(original_inactive=first, candidate_inactive=inactive, opening_samples=raw, failures=errors)


def compare_first_selection(reference, candidate, tape):
    """Use the first intro presentation to distinguish a consumed press from a moved cursor."""
    require(reference["completion"] == candidate["completion"] == "complete", "Incomplete opening")
    keys = {r["tick"]: r["players"] for r in tape["input"] if r["domain"] == "ui"}
    reopen = keys.get(330) == [8192, 0]
    opening = 391 if reopen else 296
    pulse = opening if opening in keys else opening + 1
    require(keys.get(pulse) in ([16, 0], [24, 0]), "Expected A or right+A on the opening or next refresh")
    require(tape["stop"] == {"domain": "ui", "tick": 560}, "Wrong observation window")
    result = {}
    for side, doc in (("go", reference), ("candidate", candidate)):
        require(events(doc, "selection-open") == ([296, 391] if reopen else [296]), f"{side} opening")
        for phase in ("input", "end"):
            rows = samples(doc, "ui", phase)
            require(list(rows) == list(range(561)), f"{side} incomplete {phase}")
            for t, row in rows.items():
                require(row["input"] == keys.get(t, [0, 0]), f"{side} {phase} press or release at UI {t}")
            if phase == "end":
                result[side] = next((t for t, row in rows.items() if row.get("stage") == "intro"), None)
    expected = None if reopen else 478 if pulse == opening else 396
    require(result["go"] == expected, f"Original first intro moved: {result}")
    require(result["candidate"] == result["go"], f"First intro differs for UI {pulse}: {result}")
    return result


def compare_handoff(reference, candidate, tape):
    """Report only the paired control assertions. The full comparison owns eligibility and field gaps."""
    require(reference["completion"] == candidate["completion"] == "complete", "Incomplete capture")
    result = {}
    keys = {r["tick"]: r["players"] for r in tape["input"] if r["domain"] == "ui"}
    if keys.get(330) == [8192, 0]:
        result["return"] = [check_return(doc) for doc in (reference, candidate)]
    else:
        require(events(reference, "selection-open") == events(candidate, "selection-open") == [296],
                "Unexpected return on confirmation path")
    for phase in ("input", "end"):
        a, b = (samples(doc, "ui", phase) for doc in (reference, candidate))
        for tick, buttons in keys.items():
            if tick >= 600:
                continue
            for t in (tick, tick + 1):
                require(a[t]["input"] == b[t]["input"] == keys.get(t, [0, 0]),
                        f"Control mismatch at {phase} {t}")
                require(a[t].get("stage") == b[t].get("stage"), f"Wrong stage at {phase} {t}")
    result["direction_and_confirm"] = {t: bits for t, bits in keys.items() if 330 <= t <= 530}
    for stage in ("intro", "versus"):
        def transitions(doc):
            return [e["tick"] for e in doc["events"] if e["domain"] == "ui" and e["key"] == "ui-stage"
                    and e["values"].get("stage") == stage]
        left, right = transitions(reference), transitions(candidate)
        require(left == right, f"Wrong {stage} refresh {left} / {right}")
        result[stage] = left
    result["versus_window"] = compare_versus(reference, candidate, keys)
    for t in (2254, 2255, 2256, 2317, 2345, 2367, 2417):
        for phase in ("input", "end"):
            values = [samples(d, "ui", phase).get(t) for d in (reference, candidate)]
            require((values[0] is None) == (values[1] is None) and
                    (values[0] is None or all(values[0].get(k) == values[1].get(k) for k in ("input", "stage"))),
                    f"Different follow-up at {phase} {t}")
    a, b = (samples(doc, "battle", "match-lineup") for doc in (reference, candidate))
    require(len(a) == 1 and a == b, "Different lineup, palette, stage or sampling tick")
    result["lineup"] = a
    clocks = [samples(d, "battle", "input")[0]["game_time"] for d in (reference, candidate)]
    require(clocks[0] == clocks[1], f"Different battle handoff clock {clocks}")
    result["game_time"] = clocks[0]
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("scenario", type=Path)
    paths = parser.parse_args()
    ref, candidate, tape = (json.loads(p.read_bytes()) for p in (paths.reference, paths.candidate, paths.scenario))
    check = compare_first_selection if tape["id"].startswith("arcade-open-") else compare_handoff
    print(json.dumps(check(ref, candidate, tape), indent=2))
