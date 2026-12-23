"""Check scripts at the command edge, keeping each occurrence and type."""
from copy import deepcopy
from command_scope_matrix import ARMS, KEYS, TICKS
from numeric_witness import history


def markers(lines):
    rows = []
    for raw in lines:
        if "[r22keys]" not in raw:
            continue
        fields = raw.partition("[r22keys]")[2].split()
        if len(fields) != 8:
            raise ValueError("Malformed command row " + raw)
        rows.append([*map(int, fields[:4]), *fields[4:]])
    return rows


def sample(name, trace, lines):
    _, version, case = ARMS[name]
    alias = case.startswith("alias")
    rows = markers(lines)
    gaps = []
    expected = list(range(6 if alias else 8, 12))
    if [r[0] for r in rows] != expected:
        gaps.append(["missing or repeated call", expected])
    visits = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "input"]
    timeline = [[r["tick"], r["values"]["game_time"], r["values"]["input"]] for r in visits]
    if len(timeline) != TICKS or trace["completion"] != "complete":
        gaps.append(["partial", len(timeline)])
    for index, (t, gt, controls) in enumerate(timeline):
        button = KEYS[case][t-3] if t in (3, 4) else 0
        if t != index or gt != t + 4 or controls != [0, button]:
            gaps.append(["wrong input", index, t, gt, controls])
    # These checks ensure the comparison cannot pass merely because both
    # scripts took the same inactive branch. The full traces are paired too.
    ordinary = case in (("borrow-b", "alias-x") if version == "ikemen" else ("borrow-z", "self-z", "alias-y"))
    for row in rows:
        gt, subject, state, age = row[:4]
        if (subject, state, age) != ((56, 0, gt) if alias else (57, 7498, gt-8)):
            gaps.append(["subject/state", row])
        active = (ordinary or case == "self-z") and gt == 8
        other = (not ordinary if alias else ordinary) and gt == 8
        values = [f"int32={int(v)}" for v in (active, not active, active, other)]
        if row[4:] != values:
            gaps.append(["author lookup", row, values])
    warnings = [x for x in lines if "WARNING:" in x]
    return dict(ticks=len(timeline), timeline=timeline, order=expected, script=rows, gaps=gaps, warnings=warnings)


def negative_controls(witness, diff):
    controls = {}
    for label, i in (("clock", 0), ("subject", 1), ("state", 2), ("age", 3), ("type", 4), ("repeat", 6)):
        bad = deepcopy(witness)
        first = bad["script"][0]
        first[i] = first[i] + 1 if i < 4 else "changed:" + first[i]
        controls[label] = diff(witness, bad)
    return controls
