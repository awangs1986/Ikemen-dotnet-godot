"""T41.5 paired runtime values, dispatch order, execution context and warning channel.

Only system.printBytecodeError has a Go warning tap in this experiment.
Warnings from Char.helperTrigger use a different call site. Retain the complete
candidate queue separately and compare the absent helper's typed value instead.
"""
from copy import deepcopy
import re
from numeric_matrix import ARMS, TICKS, expressions, inputs


MATH_WARNING = re.compile(r"^(\d+): WARNING: (.+) \((\d+)\) in state (-?\d+): "
                          r"(Division by 0|Modulus by 0|Invalid logarithm|Invalid exponentiation)$")


def history(rows):
    lines = []
    for row in rows:
        if row["phase"] != "frame":
            continue
        change = row["sample"].get("console_delta")
        if change is None:
            continue
        keep = change["keep_last"]
        if (not 0 <= keep <= len(lines) or change["tick"] != row["sample"]["tick"] or
                change["script_game_time"] != row["sample"]["script_game_time"]):
            raise ValueError("Console history crossed a frame or queue boundary")
        # These fixtures are short and have 512 slots. A dropped earlier
        # entry is evidence of a reset, even if the printed tail still matches.
        if keep != len(lines):
            raise ValueError("Incomplete or reset numeric history")
        lines.extend(change["append"])
        if len(lines) != change["count"] or len(lines) >= 512:
            raise ValueError("Unbounded or truncated numeric queue")
    return lines


def markers(lines):
    result = []
    for line in lines:
        if "[r22math]" not in line:
            continue
        data = line.partition("[r22math]")[2].strip().split(maxsplit=5)
        if len(data) != 6 or "=" not in data[5]:
            raise ValueError("Malformed numeric output " + line[:180])
        kind, _, value = data[5].partition("=")
        result.append([data[0], *map(int, data[1:5]), kind, value])
    return result


def sample(name, trace, lines):
    if trace["completion"] != "complete":
        raise ValueError("No sealed battle")
    _, author, executor, _ = inputs(name)
    rowset = markers(lines)
    phases = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
    timeline = []
    gaps = []
    if len(phases) != TICKS or any(r["tick"] != i for i, r in enumerate(phases)):
        raise ValueError("Missing or misordered battle state")
    for r in phases:
        sample = r["values"]
        subject = sample["players"][executor - 1]
        # The standard end row identifies a root by slot. IDs come from the
        # actual subject and Enemy triggers above, not from a synthetic mapping.
        timeline.append([sample["engine_tick"], executor, subject["state"], subject["state_time"]])
    if [row[0] for row in rowset] != [*expressions(name), "landed"]:
        gaps.append("All typed readings and one landing required")
    expected = "64" if ARMS[name][1] == "win" else "32"
    for row in rowset:
        tag, gt, actor, enemy, state, kind, value = row
        if (actor, enemy) != (55 + executor, 58 - executor):
            gaps.append(f"{tag} wrong executor or enemy")
        if tag == "landed":
            if gt != 6 or state != (9111 if expected == "64" else 9110) or value != "0" or not any(
                    x[2] == state for x in timeline):
                gaps.append("Missing actual state change")
        elif state != (0 if author == executor else 7160):
            gaps.append(f"{tag} wrong state owner")
        if tag in ("positive", "dynamic") and (kind != "int32" or value != expected):
            gaps.append(f"{tag} exponent evaluated with the wrong author version")
        if not kind or not value or not 4 <= gt <= 9:
            gaps.append(f"{tag} empty or mis-timed value")
    ordered = []
    warnings = []
    for line in lines:
        match = MATH_WARNING.fullmatch(line)
        if match:
            tick, character, identifier, number, warning = match.groups()
            warnings.append([int(tick), character, int(identifier), int(number), warning])
            ordered.append(["warning", len(warnings)-1])
        elif "[r22math]" in line:
            ordered.append(["print", line.partition("[r22math]")[2].split()[0]])
    if len(warnings) != 16:
        gaps.append("Incomplete live arithmetic diagnostics")
    return dict(ticks=len(phases), script=rowset, warnings=warnings, order=ordered, timeline=timeline,
                gaps=gaps, author_version_power=expected)


def negative_controls(original, compare):
    faults = {}
    def probe(label, change):
        copy = deepcopy(original)
        change(copy)
        faults[label] = compare(original, copy)
    rows = original["script"]
    if rows:
        probe("wrong-owner", lambda w: w["script"][0].__setitem__(2, rows[0][3]))
        probe("wrong-type", lambda w: w["script"][0].__setitem__(5, "wrong"))
        probe("dropped-print", lambda w: w["script"].pop())
    if original["warnings"]:
        probe("lost-warning", lambda w: w["warnings"].pop())
    if len(original["order"]) >= 2:
        probe("wrong-order", lambda w: w["order"].insert(0, w["order"].pop()))
    for i, point in enumerate(original["timeline"]):
        if point[2] in (9110, 9111):
            probe("late-landing", lambda w: w["timeline"][i].__setitem__(2, 0))
            break
    return faults
