"""Read QuickMatchLog tables using the fixed grammar in tools/verify_cpu_team_journal.py."""
from collections import Counter
from itertools import zip_longest
from pathlib import Path
import argparse
import hashlib
import json
import re


def require(ok, why):
    if not ok:
        raise ValueError(why)


def parse(text):
    """Parse only the fixed QuickMatchLog Lua-table dump; no Lua evaluation."""
    lines=iter(text.strip().splitlines())
    def value(s):
        if not s.startswith('table:'):
            return json.loads(s)
        require(re.fullmatch(r'table: 0x[\da-f]+ \{',s), s)
        out={}
        for raw in lines:
            line=raw.strip()
            if line=='}':
                if out and isinstance(next(iter(out)),int):
                    require(list(out)==list(range(1,len(out)+1)), 'index/order')
                    return list(out.values())
                return out
            m=re.fullmatch(r'\[(\d+|"[A-Za-z]+")\] => (.+)', line)
            require(m is not None, line)
            key=json.loads(m[1])
            if isinstance(key,str):
                key=key.lower()
            require(key not in out, 'duplicate field')
            out[key]=value(m[2])
        raise ValueError('unterminated dump')
    data=value(next(lines))
    require(not list(lines),'trailing lines')
    return data

def flat(obj,prefix=''):
    if isinstance(obj,list):
        for idx,v in enumerate(obj):
            yield from flat(v,f'{prefix}[{idx+1}]')
    elif isinstance(obj,dict):
        for k,v in obj.items():
            yield from flat(v,f'{prefix}.{k.lower()}')
    else:
        yield prefix,obj


def logs(a,b):
    left,right=[dict(flat(parse(value))) for value in (a,b)]
    errors=[dict(field=k,go=left.get(k),gd=right.get(k),missing=k not in left or k not in right)
            for k in sorted(left.keys() | right.keys()) if k not in left or k not in right or
            type(left[k]) is not type(right[k]) or left[k]!=right[k]]
    require(left and right and any(key.endswith(".winside") for key in left),"Result not present")
    key=next(k for k in left if k.endswith(".winside"))
    return dict(leaves=[len(left),len(right)],first=errors[:8],changes=len(errors),
                winner=[left[key],right.get(key)],go=left,gd=right)


def schedule(reference, candidate):
    """Match each actual occurrence in sequence, never collapsing repeated per-round ticks."""
    sites=("input","action-end","collision-begin","collision","pre-push","hit-check","collision-end","commit","speed")
    first={}
    counts=Counter()
    def compare(label,a,b,where):
        counts[label]+=1
        if a!=b:
            first.setdefault(label,dict(**where,go=a,gd=b))
    def timing(gd):
        return "action-end" if gd["phase"]=="roots-action-end" else gd["phase"]
    left=[r for r in reference if r["phase"] in sites]
    right=[r for r in candidate if timing(r) in sites]
    t=-1
    for i,(x,y) in enumerate(zip_longest(left,right)):
        if not x or not y:
            first.setdefault("length",dict(go=len(left),gd=len(right),index=i))
            break
        if x["phase"]=="input":t+=1
        where=dict(index=i,round=x["round"],absolute=t,tick=x["tick"],site=x["phase"],seq=[x["seq"],y["seq"]])
        compare("site",x["phase"],timing(y),where)
        if x["phase"]!=timing(y):continue
        s=y["sample"]
        for k in ("engine_tick","game_time","match_time","rng_state"):
            if x.get(k) is None or s.get(k) is None:
                first.setdefault(k,dict(**where,go=x.get(k),gd=s.get(k),
                                        missing=[side for side,v in (("go",x),("gd",s)) if v.get(k) is None],
                                        keys=[sorted(x),sorted(s)]))
            else:
                compare(k,x[k],s[k],where)
        compare("rng_draws",x["rng_draws"]-left[0]["rng_draws"],
                y["consumption"]["random_draws"]-right[0]["consumption"]["random_draws"],where)
        compare("session_clock",x["session_clock"],y["session_clock"],where)
        for slot,player in enumerate(x["players"],1):
            if player is None:
                first.setdefault("missing-slot",dict(**where,slot=slot))
                continue
            for key in ("id","state","state_time","action","life","control","hit_pause_time","guarded","pending_damage"):
                compare(f"p{slot}."+key,player[key],s["player"+str(slot)][key],where)
    return dict(counts=dict(counts),first=first,base_draws=[left[0]["rng_draws"],right[0]["consumption"]["random_draws"]])


def readback(go_root, gd_root, go_hash, gd_hash, name):
    """Use only the two independently pinned capture summaries and cold-run files."""
    def load(path, expected):
        require(path.is_file() and path.resolve(strict=True)==path, "Redirected or missing "+str(path))
        data=path.read_bytes()
        require(hashlib.sha256(data).hexdigest()==expected, "Changed capture "+str(path))
        return data
    require(re.fullmatch("[a-z0-9-]+",name),"Invalid case")
    sources=[]
    for root,pin,original in ((go_root,go_hash,True),(gd_root,gd_hash,False)):
        summary=json.loads(load(root/"summary.json",pin))
        record=summary["cases"][name]
        folder=root/name
        proc=json.loads(load(folder/"console.process.json",record["console.process.json"]["sha256"]))
        require(proc==record["process"] and proc["session_id"]==proc["exit"]==0 and proc["job_closed"]
                and not proc["after_exit"]["active"],"Process boundary")
        scene=json.loads(load(folder/"scenario.json",record["scenario_sha256"]))
        require(scene["input"]==[] and scene["arguments"]==record["arguments"] and "stop" not in scene
                and scene["arguments"][-2:]==["-log","quick-match.log"],"Wrong team request")
        trace=json.loads(load(folder/"trace.json",record["trace_sha256"]))
        require(trace["completion"]=="complete","Incomplete trace")
        raw=load(folder/("phases.json" if original else "phases.jsonl"),record["phases_sha256"])
        phase=json.loads(raw)["rows"] if original else [json.loads(line) for line in raw.splitlines()]
        require(all(v["seq"]==i for i,v in enumerate(phase)), "Dropped phase")
        if not original:
            require(phase[-1]["phase"]=="closed" and phase[-1]["sample"]["preceding_rows"]==len(phase)-1,
                    "Incomplete host sidecar")
        log=load(folder/"game/quick-match.log",record["log"]["sha256"]).decode("utf-8-sig")
        inputs=[r for r in trace["observations"] if r["domain"]=="battle" and r["phase"]=="input"]
        calls=[r for r in phase if r["phase"]=="input"]
        require(len(inputs)==len(calls)>0, "Missing inputs")
        resets=[]
        for i,(row,callback) in enumerate(zip(inputs,calls,strict=True)):
            values=row["values"]
            sample=callback if original else callback["sample"]
            require(row["tick"]==i and values["engine_tick"]==sample["engine_tick"] and
                    values["session_clock"]==callback["session_clock"] and
                    values["game_time"]==sample["game_time"],"Unbound input "+str(i))
            if values["engine_tick"]==0:
                resets.append(dict(absolute=i,game_time=values["game_time"],session=values["session_clock"],
                                   ids=[p["id"] for p in (sample["players"] if original else
                                        [sample["player1"],sample["player2"]])]))
        sources.append((scene,phase,log,resets,trace["events"],len(inputs)))
    a,b=sources
    require(a[0]==b[0],"Different scenarios")
    result=logs(a[2],b[2])
    times=schedule(a[1],b[1])
    return dict(name=name, ticks=[a[5],b[5]], resets=[a[3],b[3]], events=[a[4],b[4]], schedule=times,
                journal=result, verdict="pass" if a[3:]==b[3:] and not result["changes"] and not times["first"] else "difference")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("original","candidate","output"):
        parser.add_argument("--"+key,type=Path,required=True)
    for key in ("original-sha256","candidate-sha256","case"):
        parser.add_argument("--"+key,required=True)
    args=parser.parse_args()
    data=readback(args.original.resolve(strict=True),args.candidate.resolve(strict=True),
                  args.original_sha256,args.candidate_sha256,args.case)
    with args.output.open("x",encoding="utf8",newline="\n") as stream:
        json.dump(data,stream,allow_nan=False,indent=2)
    return 0 if data["verdict"]=="pass" else 1


if __name__=="__main__":
    raise SystemExit(main())
