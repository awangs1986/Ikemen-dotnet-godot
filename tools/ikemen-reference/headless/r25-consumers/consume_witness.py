"""Compare the live pause consumers in chronological order, including repeated game times."""
from collections import defaultdict
from copy import deepcopy
import math
import re

from consume_matrix import CASES, CUTS

MARKER = re.compile(r"\[consume\] (before|after) (\d+) (.+)$")
OUTPUT_START = 5
PULSE = 14


def need(condition, message):
    if not condition:
        raise ValueError(message)


def marker(text):
    match = MARKER.search(text)
    if match is None:
        return None
    values = [float(field) for field in match[3].split()]
    need(len(values) == 7 and all(math.isfinite(value) for value in values), "Invalid script marker")
    return match[1], int(match[2]), values


def attach(result, row, view):
    phase, game, values = row
    need(phase == "before" or (result and result[-1]["game"] == game and "after" not in result[-1]),
         "Unbound script phase")
    if phase == "before":
        need(not result or "after" in result[-1], "Missing previous after marker")
        result.append(dict(game=game, before=values))
    else:
        result[-1].update(after=values, hud=view)


def original_rows(sidecar):
    per_pass = defaultdict(dict)
    for row in sidecar["auxiliary"]:
        if row["event"] == "action-queue" and row["stage"] == "after":
            passing = per_pass[row["pass"]]
            need(row["side"] not in passing, "Duplicate HUD side")
            passing[row["side"]] = [
                [item["text"], item["age"] - 1]
                for item in row["messages"]
                if not item["deleted"] and (item["rest"] > 0 or item["offset"] != item["start"] * 2)
            ]
    rows = sidecar["rows"]
    frames = []
    checkpoints = []
    for row in sidecar["auxiliary"]:
        if row["event"] in ("save-state", "load-state"):
            checkpoints.append([row["event"], row["game_time"], row["rng_state"]])
        if row["event"] != "script-print":
            continue
        read = marker(row["text"])
        if read is None:
            continue
        need(read[1] == row["game_time"], "Original script clock")
        use = per_pass[rows[row["preceding_rows"] - 1]["pass"]]
        need(set(use) == {1, 2}, "Missing original HUD sides")
        attach(frames, read, [use[1], use[2]])
    return frames, checkpoints


def candidate_rows(rows):
    frames = []
    for row in rows:
        if row["phase"] != "frame":
            continue
        sample = row["sample"]
        console = sample.get("console_delta")
        if not console:
            continue
        markers = [marked for text in console["append"] if (marked := marker(text))]
        if not markers:
            continue
        output = sample["controller_output"]
        count = output["action_count"]
        entries = output.get("actions", [] if count == 0 else None)
        need(isinstance(entries, list) and len(entries) == count and len(entries) <= 32, "Missing or clipped candidate HUD")
        view = [[[entry["caption"], entry["animation_tick"]] for entry in entries if entry["team"] == team]
                for team in (1, 2)]
        for marked in markers:
            need(marked[1] == sample["script_game_time"], "Candidate script clock")
            attach(frames, marked, view)
    return frames


def first_difference(a, b):
    for index, (left, right) in enumerate(zip(a, b)):
        if left != right:
            return dict(index=index, original=left, candidate=right)
    return dict(original_count=len(a), candidate_count=len(b)) if len(a) != len(b) else None


def phase_first_difference(a, b, fields):
    return first_difference([{key: row[key] for key in fields} for row in a],
                            [{key: row[key] for key in fields} for row in b])


def game_sequence(frames):
    need(bool(frames) and all({"after", "hud"} <= row.keys() for row in frames), "Incomplete script visits")
    return [row["game"] for row in frames]


def cases_parity(name, reference, candidate, checkpoints):
    for source in (reference, candidate):
        games = game_sequence(source)
        need(games[0] == OUTPUT_START and len(games) == 21, "Truncated battle visits")
        rewinds = [(a, b) for a, b in zip(games, games[1:]) if b != a + 1]
        want = [(PULSE, CUTS[name] + 1)] if name in CUTS else []
        need(rewinds == want, f"Wrong ordered suffix boundary {rewinds!r}, expected {want!r}")
    if name in CUTS:
        need([row[:2] for row in checkpoints] == [["save-state", CUTS[name] + 1], ["load-state", CUTS[name] + 1]],
             f"Original checkpoint callbacks {checkpoints!r}")
    else:
        need(not checkpoints, "Unexpected checkpoint callbacks")
    return phase_first_difference(reference, candidate, ("game", "before", "after", "hud"))


def effect(frames, case):
    by_game = {row["game"]: row for row in frames}
    need(all(tick in by_game for tick in range(6, 16)), "Missing pause evidence")
    before = lambda tick: by_game[tick]["before"]
    after = lambda tick: by_game[tick]["after"]
    hud = lambda tick: by_game[tick]["hud"][0]
    stage_disabled = case.startswith("stage-")
    hud_disabled = case.startswith("hud-")
    cancel_disabled = case.startswith("cancel-")
    violations = {}

    def check(key, actual, expected):
        if actual != expected:
            violations[key] = dict(actual=actual, expected=expected)

    check("freeze-time", [before(tick)[0] for tick in range(8, 12)], [before(8)[0]] * 4)
    check("first-resumed-actor", before(12)[0], before(11)[0] + 1)
    check("stage-write", [before(8)[4], after(8)[4], after(11)[4]], [0, 0 if stage_disabled else 71, 0 if stage_disabled else 71])
    check("stage-during-freeze", [before(tick)[1:4] for tick in range(8, 12)], [before(8)[1:4]] * 4)
    expected_velocity = 2 if stage_disabled else 4.5
    check("stage-first-step", [before(12)[2] - before(11)[2], before(12)[3]], [expected_velocity, expected_velocity])
    check("hud-write", [before(8)[5], after(8)[5]], [0, 0 if hud_disabled else 15])
    check("hud-first-visible", hud(8), [] if hud_disabled else [["TRY", 0]])
    check("hud-next-visible", [hud(9), hud(10)], [[], []] if hud_disabled else [[["TRY", 1]], [["TRY", 2]]])
    check("hud-cancel-write", [before(11)[6], after(11)[6]], [0, 0 if cancel_disabled else 5])
    check("hud-cancel-first-visible", hud(11), ([["TRY", 3]] if cancel_disabled and not hud_disabled else [])
          if cancel_disabled else [["END", 0]])
    check("hud-first-resumed", hud(12), ([["TRY", 4]] if not hud_disabled else [])
          if cancel_disabled else [["END", 1]])
    check("hud-no-opponent", [row["game"] for row in frames if row["hud"][1]], [])
    return violations


def suffix_difference(frames, baseline, cut):
    rebound = next(index for index in range(1, len(frames)) if frames[index]["game"] < frames[index - 1]["game"])
    wanted = {row["game"]: row for row in baseline}
    replayed = frames[rebound:]
    # The load occurs after GT14. Check through its original visit, using the same inputs after the cut.
    final = min(PULSE, replayed[-1]["game"])
    need(final == PULSE, "Short recovered suffix")
    replayed = [row for row in replayed if row["game"] <= final]
    expected = [deepcopy(wanted[tick]) for tick in range(CUTS[cut] + 1, final + 1)]
    # Go shares the action queue with local checkpoints. The live END expires
    # on the load step. Only later script writes can add fresh messages.
    for row in expected:
        if (cut == "inside" and row["game"] < 11) or cut == "resume":
            row["hud"] = [[], []]
    return dict(visits=len(replayed), first_difference=first_difference(expected, replayed))


def assessment(data):
    need(set(data) == set(CASES), "Missing case data")
    results = {}
    for side in ("original", "candidate"):
        baseline = data["active"][side]
        cases = {name: data[name][side] for name in CASES if name not in CUTS}
        checks = {name: effect(rows, name) for name, rows in cases.items()}
        controls = {}
        for feature, field, tick in (("stage", 3, 12), ("hud", "hud", 8), ("cancel", "hud", 11)):
            muted, deleted = [cases[feature + "-" + arm] for arm in ("false", "deleted")]
            active_row, muted_row = [next(row for row in rows if row["game"] == tick) for rows in (baseline, muted)]
            if field == "hud":
                active_value, muted_value = active_row["hud"], muted_row["hud"]
            else:
                active_value, muted_value = active_row["before"][field], muted_row["before"][field]
            corrupted = deepcopy(baseline)
            drop = next(row for row in corrupted if row["game"] == tick)
            if field == "hud":
                drop["hud"] = muted_row["hud"]
            else:
                drop["before"][field] = muted_value
            controls[feature] = dict(tick=tick, active=active_value, muted=muted_value,
                                     first_control_difference=first_difference(muted, deleted),
                                     suppressed_consumer_rejected=bool(effect(corrupted, "active")))
        results[side] = dict(effects=checks, controls=controls,
                             replay={cut: suffix_difference(data[cut][side], baseline, cut) for cut in CUTS})
    return results
