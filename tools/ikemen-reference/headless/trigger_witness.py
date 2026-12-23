"""Read the current engine's T41 markers. No historical value is used as an oracle."""
from copy import deepcopy
from trigger_matrix import expressions, TICKS


def markers(lines):
    result = []
    for line in lines:
        if "[r22reads]" not in line:
            continue
        fields = line.partition("[r22reads]")[2].strip().split(maxsplit=5)
        if len(fields) != 6 or "=" not in fields[5]:
            raise ValueError("Invalid typed reading: " + line[:140])
        kind, _, value = fields[5].partition("=")
        result.append([*map(int, fields[:5]), kind, value])
    return result


def sample(name, trace, lines):
    readings = markers(lines)
    expected = list(expressions(name))
    gaps = []
    if trace["completion"] != "complete":
        raise ValueError("Incomplete battle")
    if [r[0] for r in readings] != expected:
        gaps.append("Missing, repeated or reordered expression")
    if any(row[1:4] != [12, 56, 57] or not row[5] for row in readings):
        gaps.append("Wrong script time, identity or type")
    ends = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
    if [r["tick"] for r in ends] != list(range(TICKS)):
        gaps.append("Missing or reordered post-state")
    timeline = []
    for row in ends:
        end = row["values"]
        p1 = end["players"][0]
        timeline.append([end["engine_tick"], p1["state"], p1["state_time"]])
    return dict(ticks=len(ends), gaps=gaps, script=readings, timeline=timeline)


def negative_controls(witness, compare):
    def fault(edit):
        changed = deepcopy(witness)
        edit(changed)
        return compare(witness, changed)
    rows = witness["script"]
    if len(rows) < 2:
        return {}
    return {
        "missing": fault(lambda w: w["script"].pop()),
        "sequence": fault(lambda w: w["script"].reverse()),
        "identity": fault(lambda w: w["script"][0].__setitem__(2, rows[0][3])),
        "type": fault(lambda w: w["script"][0].__setitem__(5, "missing")),
        "value": fault(lambda w: w["script"][0].__setitem__(6, rows[0][6] + "!")),
        "clock": fault(lambda w: w["script"][0].__setitem__(1, rows[0][1] + 1)),
    }
