"""Read the stock Simul/Tag turn and identify a failed handedness change before random divergence."""
from pathlib import Path
import argparse
import hashlib
import json
from copy import deepcopy
from team_results import readback, require
from team_grid import make_tape

CASE="m13n32-s783-p0"


def witness(trace,original):
    result=[]
    for tick in (319,320,321):
        def values(phase):
            hits=[r["values"] for r in trace["observations"]
                  if r["domain"]=="battle" and r["phase"]==phase and r["tick"]==tick]
            require(len(hits)==1,f"Missing or duplicate {tick}/{phase}")
            return hits[0]
        def actor(phase):
            rows=[p["sample"] for p in values(phase)["partners"] if p["slot"]==5]
            require(len(rows)==1,f"Missing third Simul member at {tick}/{phase}")
            return rows[0]
        end=actor("end")
        left=[]
        for phase in ("collision","hit-check"):
            sample=actor(phase)
            if original:
                require(sample["angle"]==0 and sample["scale"]==[1,1],"Unexpected stock transform")
                box=sample["hurt"][0]
                edge=box[0] if sample["facing"]>0 else -box[2]
                left.append(sample["origin"][0]+edge)
            else:
                left.append(sample["world_hurt"][0]["left"])
        result.append(dict(tick=tick,state=end["state"],time=end["state_time"],action=end["action"],
                           facing=end["facing"],position=end["position"],rng=values("end")["rng_state"],
                           collision=left[0],checked=left[1]))
    return result


def compare(reference,candidate):
    for first,second in zip(reference,candidate,strict=True):
        for field in ("tick","state","time","action","position","facing","collision","checked","rng"):
            a,b=first[field],second[field]
            if (abs(a-b)>.0001 if field in ("collision","checked") else a!=b):
                return dict(tick=first["tick"],field=field,original=a,candidate=b)


def verify(go,gd):
    left,right=witness(go,True),witness(gd,False)
    require([(r["state"],r["facing"]) for r in left]==[(440,1),(120,-1),(140,-1)],"Wrong reference window")
    require(left[0]["position"]==left[1]["position"] and abs(left[1]["collision"]-77.66577)<.0001,
            "Wrong reference pose")
    bad=deepcopy(left)
    bad[1]["facing"]=1
    changed=compare(left,bad)
    require(changed and changed["field"]=="facing" and changed["tick"]==320,"Missed facing mutation")
    return dict(reference=left,candidate=right,first=compare(left,right),control=changed)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("original","candidate","output"):
        parser.add_argument("--"+key,type=Path,required=True)
    for key in ("original-sha256","candidate-sha256"):
        parser.add_argument("--"+key,required=True)
    args=parser.parse_args()
    a,b=args.original.resolve(strict=True),args.candidate.resolve(strict=True)
    details=readback(a,b,args.original_sha256,args.candidate_sha256,CASE)
    def load(folder,pin):
        def raw(path,sha):
            data=path.read_bytes()
            require(path.resolve(strict=True)==path and hashlib.sha256(data).hexdigest()==sha,str(path))
            return json.loads(data)
        r=raw(folder/"summary.json",pin)["cases"][CASE]
        require(raw(folder/CASE/"scenario.json",r["scenario_sha256"])==make_tape(CASE),"Wrong lineup")
        return raw(folder/CASE/"trace.json",r["trace_sha256"])
    data=verify(load(a,args.original_sha256),load(b,args.candidate_sha256))
    data["schedule"]=details["schedule"]
    data["ticks"]=details["ticks"]
    with args.output.open("x",encoding="utf8") as out:json.dump(data,out,indent=2)
    return int(data["first"] is not None or details["verdict"]!="pass")


if __name__=="__main__":
    raise SystemExit(main())
