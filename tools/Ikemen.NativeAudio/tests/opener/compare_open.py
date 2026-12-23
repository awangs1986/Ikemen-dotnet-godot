"""Pair ordered, method-level Bgm.Open rows with Godot's published readback.

A muted probe can decode a source even though it cannot play it. Track admission
and script readback are separate observations. The capture never opens a speaker.
"""
from copy import deepcopy
from verify_cpu_bgm_open import script

MODES = ("normal", "low", "cd", "missing", "damaged", "empty")
READS = ("length", "position", "loop_start", "loop_end", "wraps", "start", "loop", "volume")


def deltas(source, row):
    path, muted = source["path"], source["muted"]
    changes = {}

    def field(name, expected, actual):
        if type(expected) is not type(actual) or expected != actual:
            changes[name] = [expected, actual]

    field("input", path, row["path"])
    field("muted", muted, row["muted"])
    field("accepted", source["opened"] and not muted, row["accepted"])
    field("previous.filename", "tone.wav", row["previous"]["FileName"])
    field("actual.filename", path, row["actual"]["FileName"])
    for phase in ("previous", "actual"):
        for key, a, b in zip(READS, source[phase], script(row[phase]), strict=True):
            field(phase + "." + key, a, b)
    field("command", row["actual"] if muted else None, row["command"])
    return changes


def compare(source, result, paths):
    if not result["native"]:
        raise ValueError("Missing native decoder")
    keys = [(muted, path) for muted in (True, False) for path in paths]
    if len(set(keys)) != len(keys):
        raise ValueError("Duplicate source name")
    rows, gaps, faults, closures = [], [], [], []
    for index, (key, go, gd) in enumerate(zip(keys, source, result["rows"], strict=True)):
        if (go["muted"], go["path"]) != key or go.get("panic"):
            raise ValueError("Invalid source at " + str(key))
        if not go["closed"] or not go.get("prior_closed", True):
            closures.append([index, *key, go["format"], go["closed"], go.get("prior_closed")])
        if go["opened"] != (not go["diagnostics"]) or go["opened"] and not go["has_source"]:
            raise ValueError("Unresolved source decision " + str(key))
        diff = deltas(go, gd)
        rows.append(dict(index=index, muted=key[0], path=key[1], opened=go["opened"],
                         retained=go["retained"], has_source=go["has_source"], actual=go["actual"],
                         observed=script(gd["actual"]), delta=diff))
        if diff:
            gaps.append(rows[-1])
            continue
        # Mutate the candidate only. All indexed fields must be observable even
        # on the zero, unsupported extension and source-cleared paths.
        for phase in ("previous", "actual"):
            for family, names in (("Transport", ("Length", "Position", "LoopStart", "LoopEnd", "RemainingWraps")),
                                  (None, ("StartPosition", "Loop", "Volume"))):
                for i, name in enumerate(names):
                    bad = deepcopy(gd)
                    part = bad[phase][family] if family else bad[phase]
                    if part is None:
                        raise ValueError("Seed transport lost")
                    part[name] += 1
                    expected = phase + "." + READS[i if family else i + 5]
                    if expected not in deltas(go, bad):
                        raise ValueError("Blind readback " + expected)
                    faults.append([index, expected])
        for label, replacement in (("accepted", not gd["accepted"]), ("muted", not gd["muted"]),
                                   ("command", None if gd["command"] else gd["actual"]), ("input", "alternate.wav")):
            bad = dict(gd)
            bad["path" if label == "input" else label] = replacement
            if label not in deltas(go, bad):
                raise ValueError("Blind field " + label)
            faults.append([index, label])
    return dict(count=len(rows), passed=len(rows)-len(gaps), first=gaps[0] if gaps else None,
                differences=gaps, close_observations=closures, mutations=len(faults), rows=rows)
