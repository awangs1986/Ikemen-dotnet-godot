"""Compare local title menu transitions against an observed Windows run."""

import argparse
import json
from pathlib import Path


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def observations(doc, tape):
    require(doc.get("completion") == "complete" and "diagnostic_startup_clock_sha256" not in doc,
            "Expected complete natural capture")
    keys = {r["tick"]: r["players"] for r in tape["input"] if r["domain"] == "ui"}
    require(len(keys) == len(tape["input"]) and tape["limits"]["battle"] == 0, "Expected UI pulses only")
    result = {}
    for phase in ("input", "end"):
        rows = [r for r in doc["observations"] if r["domain"] == "ui" and r["phase"] == phase]
        require([r["tick"] for r in rows] == list(range(tape["stop"]["tick"] + 1)), f"{phase} coverage")
        result[phase] = [r["values"] for r in rows]
        for t, row in enumerate(result[phase]):
            require(row["input"] == keys.get(t, [0, 0]), f"{phase} pulse or release at UI {t}")
    return result


def compare_transition(reference, candidate, tape):
    a, b = observations(reference, tape), observations(candidate, tape)
    confirm = max(r["tick"] for r in tape["input"] if r["players"] == [16, 0])
    cancels = [r["tick"] for r in tape["input"] if r["players"] == [8192, 0]]
    require(len(cancels) == 1 and cancels[0] > confirm, "Expected one cancel after activation")
    focus = a["input"][confirm]["selected"]
    mode = {"menupractice": "training", "teamarcade": "arcade", "teamversus": "versus"}.get(focus)
    if focus in ("arcade", "teamcoop", "versus", "versuscoop", "freebattle", "watch",
                 "survival", "survivalcoop", "timeattack"):
        mode = focus
    require(mode and a["end"][confirm + 1]["mode"] == mode, "Missing original mode dispatch")
    selection = [t for t, row in enumerate(a["input"]) if row.get("stage") == "select"]
    require(selection and selection == list(range(selection[0], selection[-1] + 1)), "Original selection interval")
    restored = selection[-1] + 1
    for label, rows in (("original", a), ("candidate", b)):
        require(rows["input"][restored].get("selected") == focus, f"{label} return focus at UI {restored}")
        for t in range(confirm, len(a["input"])):
            for phase, fields in (("input", ("stage", "selected")), ("end", ("stage", "group", "mode"))):
                for key in fields:
                    left, right = a[phase][t], rows[phase][t]
                    require((key in left) == (key in right) and left.get(key) == right.get(key),
                            f"{label} {phase}.{key} at UI {t}: {left.get(key)!r} / {right.get(key)!r}")
    return dict(mode=mode, confirm=confirm, cancel=cancels[0], first_selection=selection[0], restored=restored)


def compare_loop(reference, candidate, tape):
    """Verify each activation and its own return before reusing the cursor."""
    pages = {
        "menuarcade": ("arcade", "teamarcade", "teamcoop"),
        "menuversus": ("versus", "teamversus", "versuscoop", "freebattle"),
        "menumission": ("survival", "survivalcoop", "timeattack"),
        "menuwatch": ("watch",),
    }
    a, b = observations(reference, tape), observations(candidate, tape)
    confirms = [r["tick"] for r in tape["input"] if r["players"] == [16, 0]]
    cancels = [r["tick"] for r in tape["input"] if r["players"] == [8192, 0]]
    parent = a["input"][confirms[0]].get("selected")
    require(parent in pages and len(pages[parent]) == len(cancels) == len(confirms) - 2, "Wrong parent loop")
    for tick in range(confirms[0], len(a["input"])):
        for phase, fields in (("input", ("stage", "selected")), ("end", ("stage", "group", "mode"))):
            for field in fields:
                x, y = a[phase][tick], b[phase][tick]
                require((field in x) == (field in y) and x.get(field) == y.get(field),
                        f"{parent} UI{tick} {phase}.{field}: {x.get(field)!r} / {y.get(field)!r}")
    result = []
    for item, press, cancel, limit in zip(pages[parent], confirms[1:-1], cancels, confirms[2:], strict=True):
        mode = {"teamarcade": "arcade", "teamversus": "versus"}.get(item, item)
        selected = [t for t in range(press, limit) if a["input"][t].get("stage") == "select"]
        require(a["input"][press].get("selected") == item and selected and cancel in selected and
                selected == list(range(selected[0], selected[-1] + 1)), f"{item} UI{press} selection")
        back = selected[-1] + 1
        require(back < limit and a["input"][back].get("selected") == item and
                a["input"][back].get("stage") == "title" and a["end"][back].get("mode") == "",
                f"{item} UI{back} restore")
        for t in range(press + 1, back):
            require(a["end"][t].get("mode") == mode and a["end"][t].get("group") == "title_info",
                    f"{item} UI{t} committed mode")
        result.append(dict(item=item, mode=mode, press=press, opened=selected[0], cancel=cancel, returned=back))
    close = confirms[-1]
    require(a["input"][close].get("selected") == "back" and
            a["input"][close + 1].get("selected") == parent, f"{parent} UI{close} Back")
    return dict(parent=parent, actions=result, close=close)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--loop", action="store_true")
    for arg in ("reference", "candidate", "scenario"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    check = compare_loop if args.loop else compare_transition
    print(json.dumps(check(*(json.loads(p.read_bytes()) for p in
                             (args.reference, args.candidate, args.scenario))), indent=2))
