"""Preserve script order, clipboard ownership, live actions and submitted sprite identities."""
import re

LABEL = re.compile(r"\[r23state\] (\w+) (.+)$")


def need(condition, detail):
    if not condition:
        raise ValueError(detail)


def marker(line):
    match = LABEL.search(line)
    if match is None:
        return None
    data = match[2].split()
    need(len(data) == 13, f"Wrong marker {line!r}")
    try:
        return dict(label=match[1], game=int(data[0]), player=int(data[1]), actor=int(data[2]),
                    state=int(data[3]), owner=int(data[4]), facing=int(data[5]), action=int(data[6]),
                    element=int(data[7]), hitpause=int(data[8]), variables=list(map(int, data[9:])))
    except ValueError as exc:
        raise ValueError(f"Invalid marker {line!r}") from exc


def battle_projection(trace):
    sprites, poses, contacts = {}, {}, {}
    for row in trace["observations"]:
        if row["domain"] != "battle":
            continue
        tick = row["tick"] + 4
        values = row["values"]
        if row["phase"] == "sprite-selection":
            sprites[tick] = [player.get("sprite") for player in values["players"]]
        if row["phase"] == "end":
            poses[tick] = [[player["state"], player["action"], player["facing"], player["hit_pause_time"]] for player in values["players"]]
        if row["phase"] == "object-contacts":
            contacts[tick] = [[hit["attacker_id"], hit["target_id"]] for hit in values["contacts"]]
    need(sorted(sprites) == sorted(poses) == sorted(contacts) == list(range(4, 20)), "Incomplete battle output")
    return dict(sprites=sprites, poses=poses, contacts=contacts)


def original_capture(trace, phase):
    art = battle_projection(trace)
    reads, console = [], []
    clipboard = {}
    for auxiliary in phase["auxiliary"]:
        if auxiliary["event"] == "script-print" and auxiliary["game_time"] >= 5:
            console.append([auxiliary["game_time"], auxiliary["text"]])
            if read := marker(auxiliary["text"]):
                need(read["game"] == auxiliary["game_time"], "Original actor clock")
                reads.append(read)
        if auxiliary["event"] == "clipboard":
            if auxiliary["tick"] < 5:
                continue
            sides = clipboard.setdefault(auxiliary["tick"], {})
            need(auxiliary["slot"] != 0 and auxiliary["slot"] not in sides, "Duplicate clipboard side")
            sides[auxiliary["slot"]] = [line for line in auxiliary["lines"] if line]
    need(all(set(sides) == {1, 2} for sides in clipboard.values()), "Missing original clipboard side")
    return dict(markers=reads, console=console,
                clipboard={tick:[sides[1], sides[2]] for tick,sides in clipboard.items()}, **art)


def candidate_capture(trace, rows):
    art = battle_projection(trace)
    reads, console = [], []
    clipboard = {}
    for row in rows:
        if row["phase"] != "frame":
            continue
        frame = row["sample"]
        if frame["script_game_time"] < 5:
            continue
        tick = frame["script_game_time"]
        delta = frame.get("console_delta") or {}
        lines = delta.get("append", [])
        console.extend([tick, line] for line in lines)
        read = [item for line in lines if (item := marker(line))]
        need(all(item["game"] == tick for item in read), "Candidate actor clock")
        reads.extend(read)
        script_output = frame.get("script_output") or {}
        need(tick not in clipboard, "Duplicate candidate clipboard frame")
        clipboard[tick] = [[line for line in (script_output.get(side) or []) if line]
                           for side in ("player1", "player2")]
    return dict(markers=reads, console=console, clipboard=clipboard, **art)


def compare_records(original, candidate):
    errors = {}
    for key, expected in original.items():
        actual = candidate[key]
        if isinstance(expected, list):
            a, b = enumerate(expected), actual
        else:
            a, b = expected.items(), actual
        for index, entry in a:
            seen = b[index] if isinstance(b, list) and index < len(b) else b.get(index) if isinstance(b, dict) else None
            if entry != seen:
                errors[key] = dict(index=index, original=entry, candidate=seen)
                break
        if key not in errors and len(actual) != len(expected):
            errors[key] = dict(original_count=len(expected), candidate_count=len(actual))
    return errors


def compare(original, candidate, case):
    if case.startswith(("borrow-", "print-")):
        return compare_records(original, candidate)
    # The other controls assert state, animation and value behavior.
    # They can produce distinct engine diagnostics such as invalid AIR warnings.
    return compare_records({k:v for k,v in original.items() if k != "console"},
                           {k:v for k,v in candidate.items() if k != "console"})


def check_effect(case, data):
    family, arm = case.split("-")
    marks = data["markers"]
    found = {}
    errors = {}

    def check(label, actual, expected):
        if actual != expected:
            errors[label] = dict(actual=actual, expected=expected)

    def script(label, tick, player=1):
        rows = [row for row in marks if (row["label"], row["game"], row["player"]) == (label, tick, player)]
        need(len(rows) == 1, f"Wrong slot or script invocation count for {label} GT{tick}: {rows!r}")
        return rows[0]

    check("script-before-both-sides", sorted((m["game"], m["player"]) for m in marks if m["label"] == "before"),
          [(tick, side) for tick in range(5, 20) for side in (1, 2)])
    if family in ("cns", "zss"):
        crossed = arm in ("active", "write") or (family == "cns" and arm == "short")
        number = 100 if arm == "write" else 0
        actual = script("after", 9)["variables"]
        found["at_gt9"] = actual
        expected = [int(crossed), number, 7, number if family == "cns" else 0]
        check("null-and-next-write", actual, expected)
        check("other-actor", script("after", 9, 2)["variables"], [0, 0, 0, 0])
    elif family == "turn":
        start = script("preturn", 8)
        after = script("before", 9)
        found["entry"] = dict(before=start, after=after)
        check("pretransition-facing", start["facing"], -1)
        check("pretransition-state", start["state"], 4879)
        check("received-state", after["state"], 4879 if arm == "deleted" else 4881)
        if arm == "deleted":
            check("skipped-parameters", after["variables"][:3], [0, 0, 0])
        else:
            expected = 1 if arm == "legacy" else -1
            check("parameters-face", after["variables"][:3], [-1] * 3)
            check("animation", after["action"], 0)
            check("immediate-facing", data["poses"][8][0][2], expected)
    elif family in ("borrow", "print"):
        observed = [m for m in marks if m["label"] in ("donor", "home", "caller")]
        returned = family == "print" or arm == "active"
        # Returning rebases the donor instruction's literal index to the home
        # table. This fixture has no literal at that index in the home table.
        printed = family == "borrow" and not returned
        found["ordered"] = observed
        check("borrowprint-sequence", [m["label"] for m in observed],
              ["donor"] + (["home"] if returned else []) + (["caller"] if printed else []))
        check("borrowed-author", [(m["state"],m["owner"]) for m in observed if m["label"] == "donor"], [(4880, 57)])
        check("home-author", [(m["state"],m["owner"]) for m in observed if m["label"] == "home"],
              [(4881, 56)] if returned else [])
        check("caller-continued", script("before", 10)["variables"][2:], [77 if returned else 0, 53])
        check("clipboard-independent", [data["clipboard"][tick] for tick in range(7, 12)],
              [[["CLIP-1"], ["CLIP-2"]]] * 5)
    elif family == "anim":
        timeline = [[tick, data["poses"][tick][0], data["sprites"][tick][0]] for tick in range(6, 13)]
        found["live_and_presented"] = timeline
        if arm in ("hitpause", "blocked"):
            check("real-hit", data["contacts"][7], [[56, 57]])
            check("active-hitpause", script("before", 8)["hitpause"], 3)
            check("hitpause-live-action", script("after", 8)["action"], 70 if arm == "hitpause" else 1831)
        else:
            check("fightfx-live-actions", [script("after", tick)["action"] for tick in (7, 8, 11)],
                  [0, 0, 0] if arm == "deleted" else [40, 70, 0])
            check("fightfx-draw-banks", [data["sprites"][tick][0] for tick in (7, 8, 11)],
                  [[0, 0]] * 3 if arm == "deleted" else [[0, 0], [0, 1], [0, 0]])
            if arm in ("missing", "element"):
                check("missing-fightfx-action-keeps-live", script("after", 9)["action"], 70)
                expected_sprite = [0, 0] if arm == "element" else [0, 1]
                check("missing-fightfx-current-element", script("after", 9)["element"], 2 if arm == "element" else 1)
                check("missing-fightfx-draw", data["sprites"][9][0], expected_sprite)
    return dict(errors=errors, reads=found)
