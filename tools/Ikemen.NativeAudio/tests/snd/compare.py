"""Compare the actual selectable cues, source data, decoded PCM and independent following cue."""
from collections import Counter
from copy import deepcopy
from hashlib import sha256
from pathlib import Path
import json


def compare(source, candidate, pins):
    def index(rows):
        result = {row["Path"]: row for row in rows}
        if set(result) != {prefix + n for n in pins for prefix in ("", "banks.zip/")} or len(result) != len(rows):
            raise ValueError("Incomplete bank set")
        return result

    def first(x, y):
        if bool(x["Failure"]) != bool(y["Failure"]):
            return "load"
        if x["Cues"] != y["Cues"]:
            for i in range(min(len(x["Cues"]), len(y["Cues"]))):
                a, b = x["Cues"][i], y["Cues"][i]
                for field in a:
                    if a[field] != b[field]:
                        return f"cues/{i}/{field}"
            return "cues/count"
        if x["Selection"] != y["Selection"]:
            return "filtered-selection"

    go, gd = index(source), index(candidate)
    # Original Snd.table contains nil entries. Compare that state independently
    # from playable samples, as a missing key may admit a later duplicate.
    for path, original in go.items():
        disabled = [v for v in original["Cues"] if v["Trouble"] == "disabled"]
        if any(v["Read"] or v["Samples"] or v["Wave"] for v in disabled):
            raise ValueError("Disabled key contains playable data " + path)
        if [[v["Group"], v["Number"]] for v in disabled] != gd[path].get("Disabled", []):
            raise ValueError("Wrong disabled keys " + path)
        go[path] = dict(original, Cues=[v for v in original["Cues"] if v["Trouble"] != "disabled"])
    mismatches, diagnostic_counts = {}, {}
    controls = Counter()
    stock = Counter()
    for path, a in go.items():
        b = gd[path]
        name = path.removeprefix("banks.zip/")
        if a["Digest"] != pins[name] or b["Digest"] != pins[name]:
            raise ValueError("SND identity " + path)
        for origin in (go, gd):
            if first(origin[path], origin[name]):
                raise ValueError("ZIP changed playback " + path)
        if first(a, b):
            mismatches[path] = dict(first=first(a, b), source=a, candidate=b)
        if name.startswith(("test/align-", "test/short.", "test/odd.", "test/dup-odd.")) and not b["Warnings"]:
            raise ValueError("Missing malformed layout diagnostic: " + path)
        if len(a["Warnings"]) != len(b["Warnings"]):
            diagnostic_counts[path] = [len(a["Warnings"]), len(b["Warnings"])]
        if name.startswith("stock/"):
            stock["banks"] += 1
            stock["cues"] += len(a["Cues"])
            stock["frames"] += sum(c["Read"] for c in a["Cues"])
        if name.endswith("-rest.snd"):
            key = path.removesuffix("-rest.snd") + ".snd"
            for results in (go, gd):
                base, other = results[key]["Cues"][0], results[path]["Cues"][0]
                if base["Wave"] == other["Wave"] or base["Samples"] != other["Samples"]:
                    raise ValueError("Additional channels entered the downmix: " + path)
                controls["extra-channel"] += 1
        if name.startswith("test/") and any((c["Group"], c["Number"]) == (7, 11) for c in a["Cues"]):
            if [c for c in a["Cues"] if c["Number"] == 11] != [c for c in b["Cues"] if c["Number"] == 11]:
                raise ValueError("Lost unaffected following entry " + path)
            controls["following"] += 1
        if a["Cues"] and not first(a, b):
            for k in ("Group", "Rate", "Read", "Samples"):
                changed = deepcopy(b)
                v = changed["Cues"][0][k]
                changed["Cues"][0][k] = v + ("!" if isinstance(v, str) else 1)
                if first(a, changed) != "cues/0/" + k:
                    raise ValueError("Mutation undetected")
                controls[k] += 1
    if stock != {"banks": 18, "cues": 204, "frames": 6067246} or controls["extra-channel"] != 96:
        raise ValueError("Coverage drift")
    return dict(checked=len(go), matched=len(go)-len(mismatches), differences=mismatches,
                diagnostic_counts=diagnostic_counts, stock=dict(stock), controls=dict(controls))


if __name__ == "__main__":
    here = Path(__file__).resolve().parent
    out = here.parent / "evidence"
    origin = here.parent.parent / "r38sndgo01"
    approved = json.loads((here / "approved.json").read_bytes())
    def raw(path, expected):
        data = path.read_bytes()
        if path.resolve(strict=True) != path or sha256(data).hexdigest() != expected:
            raise ValueError("Input drift " + str(path))
        return json.loads(data)
    base = raw(origin/"evidence/summary.json", approved["summary"])
    pins = raw(origin/"banks.json", base["banks"])
    source = raw(origin/"evidence/original.json", base["go"])
    data = (out/"candidate.json").read_bytes()
    current = json.loads(data)
    result = compare(source, current, pins)
    if "previous" in approved:
        before = here.parent.parent / "r38sndgd01" / "evidence"
        summary = raw(before/"summary.json", approved["previous"])
        if summary["original"] != base["go"] or summary["checked"] != result["checked"]:
            raise ValueError("Earlier capture used another source")
        old = raw(before/"candidate.json", summary["candidate"])
        prior = {r["Path"]: r for r in old}
        names = {r["Path"] for r in current}
        failed = set(summary["differences"])
        if set(prior) != names or len(prior) != len(old) or not failed <= names:
            raise ValueError("Different bank coverage")
        unchanged, changed, warning_changes = [], [], []
        for item in current:
            path = item["Path"]
            earlier = prior[path]
            if earlier["Warnings"] != item["Warnings"]:
                warning_changes.append(path)
            if any(earlier[k] != item[k] for k in ("Digest", "Cues", "Selection", "Failure")) or item["Disabled"]:
                changed.append(path)
            else:
                unchanged.append(path)
        if set(changed) - failed or len(names - failed) != summary["matched"]:
            raise ValueError("Regression outside previous differences")
        result["previous"] = dict(unchanged=len(unchanged), changed=changed, warning_changes=warning_changes,
                                  cleared=sorted(failed - set(result["differences"])))
    result.update(inputs=approved, original=base["go"], candidate=sha256(data).hexdigest(),
                  verdict="snd-projection-pass" if not result["differences"] else "difference",
                  scope="SND bank and finite PCM, no device, effects, or playback clock.")
    with (out/"summary.json").open("x", encoding="utf8", newline="\n") as f:
        json.dump(result, f, indent=2)
    print(result["verdict"], result["matched"], result["checked"])
    raise SystemExit(int(bool(result["differences"])))
