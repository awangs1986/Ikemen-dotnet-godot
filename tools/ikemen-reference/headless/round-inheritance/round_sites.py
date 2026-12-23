"""Read the round and continuous clock directly from the frozen callback streams."""
from collections import defaultdict

from inherit_witness import markers
from phase_pair import by_pass, need
from phases import inspect_consumption


GO_ORDER = ("input", "action-end", "collision-begin", "collision", "pre-push", "hit-check",
            "collision-end", "commit", "speed")
GD_ORDER = ("input", "roots-action-end", "collision-begin", "collision", "pre-push", "hit-check",
            "collision-end", "commit", "speed", "frame")


def round_at(visited, game_time):
    if len(visited) != 2 or [row[3] for row in visited] != [1, 2] or any(row[2] != game_time for row in visited):
        return None
    a, b = (row[5] for row in visited)
    return int(a) if a == b and a.isdecimal() and int(a) > 0 else None


def round_visits(go_markers, raw_print, gd_rows):
    original, candidate = defaultdict(list), defaultdict(list)
    for marker, event in zip(go_markers, raw_print, strict=True):
        if marker[1] == "begin":
            original[event["session_clock"]].append(marker)
    for row in gd_rows:
        if row["phase"] == "frame":
            delta = row["sample"].get("console_delta")
            if delta:
                candidate[row["session_clock"]].extend(m for m in markers(delta["append"]) if m[1] == "begin")
    return original, candidate


def group_sites(rows, visits):
    inputs = defaultdict(list)
    for row in rows:
        if row["phase"] == "input":
            session = row["session_clock"]
            inputs[session].append(row)
    rounds = {}
    for session, found in inputs.items():
        if len(found) == 1:
            rounds[session] = round_at(visits.get(session, []), found[0]["game_time"])
    sites = defaultdict(list)
    for row in rows:
        session = row["session_clock"]
        sites[rounds.get(session), session].append(row)
    return inputs, rounds, sites


def commits_at(sites, key):
    if key[0] is None:
        return []
    return [row for row in sites.get(key, []) if row["phase"] == "commit"]


def commit_controls(rows, visits, rounds, grouped, site, candidate):
    def engine(row):
        return row["sample"]["engine_tick"] if candidate else row["engine_tick"]
    commits = [row for row in rows if row["phase"] == "commit"]
    same_engine = defaultdict(list)
    for row in commits:
        clock = row["session_clock"]
        round_no = rounds.get(clock)
        if round_no is not None and len(commits_at(grouped, (round_no, clock))) == 1:
            same_engine[engine(row)].append((round_no, row))
    pair = next(((a, b) for items in same_engine.values() for a in items for b in items if a[0] < b[0]), None)
    if pair is None:
        return dict(missing="No independently observed same-engine-tick commits from two rounds")
    (_, earlier), (round_no, later) = pair
    key = (round_no, later["session_clock"])
    cases = {"cross-round": [earlier], "missing-commit": [], "repeated-commit": [later, later]}
    result = {}
    for name, replacement in cases.items():
        mutated = [sample for row in rows for sample in (replacement if row is later else [row])]
        _, _, changed = group_sites(mutated, visits)
        found = commits_at(changed, key)
        expect = 2 if name == "repeated-commit" else 0
        need(len(found) == expect, "Commit mutation survived at the round/session boundary: " + name)
        result[name] = dict(key=key, required=1, found=len(found), reference=site(later, candidate),
                            observed=[site(row, candidate) for row in found],
                            substitution=site(earlier, candidate) if name == "cross-round" else None)
    return result


def capture_recheck(rows, rounds, grouped, original, clock_sites, expected_inputs):
    issues = {}
    capture = "reference" if original else "candidate"
    order = GO_ORDER if original else GD_ORDER
    def check(ok, tag, where):
        if not ok:
            issues.setdefault(tag, where)
    previous = None
    for row in rows:
        if row["phase"] != "input":
            continue
        session = row["session_clock"]
        rnd = rounds.get(session)
        engine = row["engine_tick"] if original else row["sample"]["engine_tick"]
        cursor = dict(round=rnd, session_clock=session, engine_tick=engine,
                      game_time=row["game_time"], match_time=row["match_time"])
        check(rnd in (1, 2), "round-marker", cursor)
        if previous is None:
            check(rnd == 1 and engine == 0, "clock-progression", dict(after=cursor))
        else:
            step = previous["engine_tick"]+1 if previous["round"] == rnd else 0
            round_ok = previous["round"] is not None and rnd in (previous["round"], previous["round"]+1)
            check(round_ok and engine == step and all(cursor[k] == previous[k]+1 for k in
                  ("session_clock", "game_time", "match_time")), "clock-progression", dict(before=previous, after=cursor))
        previous = cursor
        phases = [site["phase"] for site in grouped[rnd, session] if site["phase"] in order]
        check(phases == list(order), "phase-order", dict(key=(rnd, session), expected=order, observed=phases))
    for row in clock_sites:
        tick = row["tick"]
        side = row[f"{capture}_input"]
        check(len(side) == 1, "input-anchor", dict(tick=tick, observed=side))
        if len(side) != 1:
            continue
        clocks = side[0]
        key = (clocks["round"], clocks["session_clock"])
        read = next((site for site in grouped[key] if site["phase"] == "input"), None)
        check(read is not None, "input-anchor", dict(tick=tick, key=key))
        if read is None:
            continue
        buttons = read.get("input") if original else [read["sample"]["input1"], read["sample"]["input2"]]
        expected = expected_inputs.get(tick, [0, 0])
        check(buttons == expected and row[f"{capture}_game_time"] == clocks["game_time"] and
              row[f"{capture}_engine_tick"] == clocks["engine_tick"], "input-readback",
              dict(tick=tick, key=key, expected=expected, observed=buttons, raw_clock=clocks))
        check(len(commits_at(grouped, key)) == 1, "commit-anchor", dict(tick=tick, key=key))
    if not original:
        consumption = inspect_consumption(by_pass(rows), check)
    else:
        consumption = None
    return dict(issues=issues, consumption=consumption)
