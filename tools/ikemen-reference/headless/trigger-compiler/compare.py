"""Compare completed compiler decisions. Keep forced strict diagnostics separate."""
from collections import Counter
from hashlib import sha256
from parser_cases import jobs, CASES


def compare(reference, actual, policy):
    if set(reference) != set(CASES) or set(actual) != {job["Name"] for job in jobs()}:
        raise ValueError("Incomplete trigger compiler receipts")
    rows, defects, changes = {}, {}, {"default": [], "strict": []}
    line_diffs = []
    counts = Counter()
    for job in jobs():
        name, arm, case = job["Name"], job["Arm"], job["Case"]
        default = job["Mode"] == "default"
        folder = "chars/reference-walker/"
        file = "probe-" + arm + "." + job["Lang"]
        assets = policy[case]["assets"]
        go = reference[case]["parser"][arm]
        gd = actual[name]
        if (reference[case]["status"] != "captured" or go["arm"] != arm or not go["initial"] or
                go["effective"] != default or gd["Definition"] != assets[folder+"probe-"+arm+".def"] or
                gd["Script"] != assets[folder+file] or gd["Script"] != sha256(job["Script"].encode()).hexdigest()):
            raise ValueError("Different inputs or tolerance " + name)
        if gd != actual[name.replace("-strict-", "-default-")]:
            raise ValueError("Candidate changed under a reference-only control")
        if gd["Failure"]:
            defects[name] = gd["Failure"]
        elif not gd["Compiled"] and (gd["State"] != -4 or gd["Controller"].lower() != "printtoconsole" or
                                    gd["Field"].lower() != "params" or gd["Source"] != file or
                                    gd["SourceLine"] != (6 if job["Lang"] == "cns" else 4) or not gd["Message"]):
            defects[name] = "Candidate diagnostic does not name the probe field"
        if not go["compiled"] and file not in go["message"]:
            defects[name] = "Original diagnostic does not name the probe"
        if arm in ("positive", "sentinel") and not go["compiled"]:
            defects[name] = "Reference cannot compile the positive control"
        if not go["compiled"] and not gd["Compiled"] and file + ":" + str(gd["ReportedLine"]) not in go["message"]:
            line_diffs.append(name)
        same = go["compiled"] == gd["Compiled"] and not gd["Failure"]
        if not same:
            changes[job["Mode"]].append(name)
        counts[f"{job['Mode']}-{'compiled' if go['compiled'] else 'rejected'}"] += 1
        rows[name] = dict(input=job["Expression"], original=go, candidate=gd, equal=same)
    return dict(counts=dict(counts), differences=changes, diagnostics=defects, line_differences=line_diffs), rows
