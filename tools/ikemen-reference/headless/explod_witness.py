"""Compare owner-scoped script queries in their actual execution order, including overlapping objects."""
import re
import sys
from pathlib import Path
from explod_matrix import CASES
if (Path(__file__).parent / "boxes.py").is_file():  # Frozen extract in the Windows comparison kit
    from boxes import fighter_box_samples
else:
    sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
    from parity_acceptance import fighter_box_samples


def markers(lines):
    rows = []
    for line in lines:
        if "[r20]" not in line:
            continue
        fields = line.partition("[r20]")[2].split()
        if len(fields) < 14:
            raise ValueError("Incomplete marker: "+line)
        rows.append([int(v) for v in fields[:8]]+[float(v) for v in fields[8:14]])
    return rows


def sample(name, trace, reference, lines):
    if name not in CASES or trace["completion"] != "complete":
        raise ValueError("Wrong fixture")
    script = markers(lines)
    gaps = []
    def check(ok, reason):
        if not ok:
            gaps.append(reason)
    def phase(p):
        return [r for r in trace["observations"] if r["domain"]=="battle" and r["phase"]==p]
    contacts = [[r["tick"]+4,c["attacker"],c["target"],c["projectile_id"],c["guarded"]]
                for r in phase("object-contacts") for c in r["values"]["contacts"]]
    check(len(contacts)==1 and contacts[0][3:]==[90,False],"KO projectile")
    check(phase("end")[-1]["values"]["players"][1]["life"]==0,"KO")
    primary = [v for v in script if v[1]==1 and v[3]==0 and 7<=v[0]<=18]
    check([v[0] for v in primary]==list(range(7,19)),"GT7-18")
    for t in (7,9,13,14):
        current=[v for v in script if v[0]==t]
        if name in ("replace","siblings"):
            for side in (1,2):
                pair=[v for v in current if v[1]==side]
                expected=[3,4] if name=="replace" and side==1 and t>=14 else [2,3]
                if name=="replace" and side==1 and t==13:
                    expected=[3,4]
                    check(len(pair)==2 and pair[1][5]==0 and pair[0][5]>0, "recreated age")
                check([v[3] for v in pair]==[0,1] and [v[6] for v in pair]==expected
                      and all(v[4]==2 for v in pair),f"index/order/{side}/{t}")
            if t==7:
                check(len({v[2] for v in current})==2,"owner separation")
                check(len({tuple(v[8:11]) for v in current if v[1]==1})==1,"coincident control")
        else:
            check(len(current)==1 and current[0][3:5]==[0,1],"singleton/"+str(t))
    return dict(ticks=len(phase("end")),contacts=contacts,script=script,gaps=gaps,
                reads=[[v[0],v[5],*v[8:11],v[13],v[8]+v[13]] for v in primary])


def geometry_differences(reference, candidate, tolerance=.0001):
    """Keep every mismatch with the local pose that generated it. Never realign ticks."""
    roots = ("1", "2")
    report = {}
    for phase in ("collision", "hit-check"):
        left, right = ([r for r in doc["observations"] if r["domain"] == "battle" and r["phase"] == phase]
                       for doc in (reference, candidate))
        changes = []
        checked = 0
        for a,b in zip(left, right, strict=True):
            t = a["tick"]
            if t != b["tick"]:
                raise ValueError("Unpaired " + phase)
            poses = fighter_box_samples(a["values"], True)
            other = (fighter_box_samples(b["values"], False) if phase == "hit-check" else
                     dict(zip(roots, b["values"]["players"], strict=True)))
            raw = dict(zip(roots, a["values"]["players"], strict=True))
            raw.update({"helper:" + str(h["id"]): h["sample"] for h in a["values"].get("helpers", [])})
            for role in sorted(poses.keys() | other.keys()):
                source, target = poses.get(role), other.get(role)
                def mismatch(field, actual, expected):
                    changes.append(dict(tick=t, role=role, field=field, go=expected, gd=actual, local=raw.get(role)))
                if source is None or target is None:
                    mismatch("pose", target, source)
                    continue
                for key in ("world_hurt", "world_attack"):
                    if len(source[key]) != len(target[key]):
                        mismatch(key + ".count", len(target[key]), len(source[key]))
                    for i,(go,gd) in enumerate(zip(source[key],target[key])):
                        for edge in ("left","top","right","bottom"):
                            checked += 1
                            if abs(go[edge]-gd[edge]) > tolerance:
                                mismatch(f"{key}[{i}].{edge}", gd[edge], go[edge])
        report[phase] = dict(ticks=len(left), compared_edges=checked, differences=changes)
    return report
