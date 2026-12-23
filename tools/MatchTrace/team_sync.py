"""Verify local SyncTest visits against separately sealed live and audited candidate traces."""
import argparse
from collections import Counter, defaultdict
from copy import deepcopy
from itertools import zip_longest
from pathlib import Path
import hashlib
import json
import sys
from team_routes import SYNC, FPS, payload
from team_results import logs

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from parity_acceptance import fighter_box_samples, fighter_box_difference

MISSING = object()
LUA = {f"external/script/{name}.lua" for name in ("debug","default","main","menu","options","start")}


def need(test, error):
    if not test:
        raise ValueError(error)


def raw(path,sha):
    need(path.resolve(strict=True)==path and path.is_file(),"Redirected evidence "+str(path))
    data=path.read_bytes()
    need(hashlib.sha256(data).hexdigest()==sha,"Unbound evidence "+str(path))
    return json.loads(data)

def brief(v):
    if v is MISSING: return {"missing":True}
    if isinstance(v,(dict,list,tuple)) and len(str(v))>350: return {"excerpt":str(v)[:350],"items":len(v)}
    return v

def difference(a,b,path=""):
    if isinstance(a,dict) and isinstance(b,dict):
        for key in sorted(a.keys()|b.keys()):
            diff=difference(a.get(key,MISSING),b.get(key,MISSING),path+"/"+key)
            if diff: return diff
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip_longest(a,b,fillvalue=MISSING)):
            diff=difference(x,y,path+"/"+str(i))
            if diff: return diff
    elif a!=b or (type(a)!=type(b) and not (type(a) in (float,int) and type(b) in (float,int))):
        return dict(field=path,reference=brief(a),candidate=brief(b))
    return None

def boxes(phase,a,b):
    left=fighter_box_samples(a,True)
    if phase=="collision":
        need(len(b["players"])==2,"Unexpected QuickVS roster")
        left={k:{field:v[field] for field in ("world_attack","world_hurt")} if v else None for k,v in left.items()}
        right={str(i+1):v for i,v in enumerate(b["players"])}
        right.update({str(p["slot"]):p["sample"] for p in b["partners"]})
    else:
        right=fighter_box_samples(b,False)
    diff=fighter_box_difference(left,right)
    if diff:
        if diff[1] is None or diff[2] is None: raise ValueError("one-sided pose at "+diff[0])
        return {"field":diff[0],"reference":brief(diff[1]),"candidate":brief(diff[2])}


def bound(path,sha):
    data=path.read_bytes()
    need(path.resolve(strict=True)==path and hashlib.sha256(data).hexdigest()==sha,"Changed input "+str(path))
    return data


def open_case(folder,record,name,reference,rate=None,audit=False):
    base=folder/"game" if reference else folder.parent.parent/"content"/folder.name
    proc=raw(folder/"console.process.json",record["console.process.json"]["sha256"])
    need(proc==record["process"] and proc["exit"]==proc["session_id"]==proc["after_exit"]["active"]==0 and proc["job_closed"],"Process")
    controls=payload(name)
    need(bound(folder/"scenario.json",record["scenario_sha256"])==controls["scenario.json"],"Scenario drift")
    tape=json.loads(controls["scenario.json"])
    argv=proc["command"]
    if reference:
        need(Path(argv[0]).name=="ikemen-six-cpu.exe" and argv[1:]==tape["arguments"],"Observer args")
    else:
        extra=["-ikemen-seed","783","-ikemen-trace","audit.json"] if audit else []
        need(Path(argv[0]).name=="Ikemen.exe" and argv[1:]==["--godot","--headless","--audio-driver","Dummy",
            "--fixed-fps",str(rate),"--log-file",str(folder/"godot.log"),"--",*tape["arguments"],*extra],"Candidate args")
    initial=raw(folder/"initial-content.json",record["initial_sha256"])
    need(initial["save/config.ini"]==hashlib.sha256(controls["config.ini"]).hexdigest(),"Initial profile")
    journal=None
    if name in SYNC:
        journal=bound(base/"quick-match.log",record["log"]["sha256"]).decode("utf-8-sig")
    if audit:
        doc=raw(base/"audit.json",record["audit_trace"]["sha256"])
        stdout=bound(folder/"console.log",record["console.log"]["sha256"]).decode("utf8","replace")
        import re
        summary=re.findall(r"Offline rollback audit: (\d+) live passes, (\d+) replayed windows, detailed=(True|False)\.",stdout)
        need(doc["seed"]==783 and len(doc["frames"])>100 and len(summary)==1 and summary[0][2]=="True" and
            int(summary[0][0])//2==int(summary[0][1])>0 and not any(k.startswith("IKEMEN_ACCEPTANCE_") for k in record["environment"]),"Missing independent audit")
        return initial,doc,journal,summary
    doc=raw(folder/"trace.json",record["trace_sha256"])
    need(doc["completion"]=="complete","Incomplete")
    sync=[]
    if reference:
        clock=raw(folder/"clock.json",record["clock_sha256"])
        need(clock["scenario_sha256"]==record["scenario_sha256"],"Unbound clock")
        sync=clock.get("sync") or []
        need(bool(sync)==(name in SYNC),"Wrong sync setting")
        if sync:
            events=Counter(e["event"] for e in sync)
            need(events==Counter(record["sync"]) and events["restore"]*2==events["replay"]>0,"Rollback callback counts")
            inputs=[r["values"] for r in rows(doc) if r["phase"]=="input"]
            replay_ticks=[e["tick"] for e in sync if e["event"]=="replay"]
            restores=[e["tick"] for e in sync if e["event"]=="restore"]
            need(restores==list(range(2,len(inputs)-1,4)) and replay_ticks==[v for t in restores for v in (t,t+1)],"Wrong restore or replay positions")
            need(all(e["engine"]==inputs[e["tick"]]["engine_tick"] and e["clock"]==inputs[e["tick"]]["session_clock"]
                     for e in sync if e["event"]=="replay"),"Unbound replay visit")
    return initial,doc,journal,sync

def sequence(name,src,dst):
    x=[r["values"]["engine_tick"] for r in src if r["phase"]=="input"]
    y=[r["values"]["engine_tick"] for r in dst if r["phase"]=="input"]
    need(x and y,"Missing input")
    if name in SYNC:
        need(y==list(range(len(y))),"Single-pass candidate clock")
        # The final partial window and settlement have no second visit.
        pairs=(len(y)-1)//2
        want=[i for k in range(pairs) for i in (2*k,2*k+1,2*k,2*k+1)]+list(range(2*pairs,len(y)))
        need(x==want,"Unexpected rollback order "+str((len(x),x[:8],x[-8:],len(y))))
        return x
    need(x==y,"Tick handoffs differ")
    if name=="ko":need(x.count(0)>=2,"Missing KO replacement")
    else:need(len(x)==1121,"Training stop")
    return list(range(len(x)))

def rows(doc,domain="battle"):
    return [r for r in doc["observations"] if r["domain"]==domain]

def inspect(name,original,gd,sync,live):
    reference=rows(original)
    candidate=rows(gd)
    logical=sequence(name,reference,candidate)
    replay={e["tick"]:e for e in sync if e["event"]=="replay"}
    observed={}
    copies={}
    native=defaultdict(dict)
    current=defaultdict(dict)
    for data,series in ((native,reference),(current,candidate)):
        for r in series:
            need(r["phase"] not in data[r["tick"]],"Duplicate absolute phase")
            data[r["tick"]][r["phase"]]=r["values"]
    for i,j in enumerate(logical):
        if i in replay:
            need(j in observed and j not in copies and replay[i]["engine"]==j,"Unmatched replay")
            copies[j]=i
        else:
            need(j not in observed,"Unlabelled revisit")
            observed[j]=i
    need(list(observed)==list(range(len(current))) and list(copies)==list(range(len(current)-1)),"Unexpected multiplicity")
    begin=next(e["tick"] for e in gd["events"] if e["key"]=="battle-start")
    end=next(e["tick"] for e in gd["events"] if e["key"]=="match-resolved")
    need(end+2==len(observed) and len(live)==end+1-begin,"Unbound playable range")
    first={}
    counts=Counter()
    missing=Counter()
    clocks={"published":[],"replayed":[]}
    def record(name,j,a,b):
        counts[name]+=1
        delta=difference(a,b)
        if delta:first.setdefault(name,dict(logical=j,original=observed[j],revisit=copies.get(j),**delta))
    for j,i in observed.items():
        a=native[i]
        b=current[j]
        clocks["published"].append([i,j,a["input"]["session_clock"],b["input"]["session_clock"]])
        for phase in a.keys()|b.keys():
            label="published/"+phase
            if phase not in a or phase not in b:
                missing[label+(" gd-only" if phase in b else " original-only")]+=1
                continue
            if phase in ("collision","hit-check"):
                delta=boxes(phase,a[phase],b[phase])
                counts[label+"/geometry"]+=1
                if delta:first.setdefault(label+"/geometry",dict(logical=j,absolute=i,**delta))
                if phase=="collision":record(label+"/contacts",j,a[phase]["resolved_contacts"],b[phase]["resolved_contacts"])
                continue
            for key in a[phase].keys()|b[phase].keys():
                if key not in a[phase] or key not in b[phase]:
                    missing[label+"/"+key+(" gd-only" if key in b[phase] else " original-only")]+=1
                elif key!="session_clock":record(label+"/"+key,j,a[phase][key],b[phase][key])
        if j in copies:
            k=copies[j]
            v=native[k]
            clocks["replayed"].append([k,j,v["input"]["session_clock"],a["input"]["session_clock"]])
            for phase in v.keys()|a.keys():
                label="original-revisit/"+phase
                if phase not in v or phase not in a:
                    missing[label+(" revisit-only" if phase in v else " first-only")]+=1
                    continue
                for key in v[phase].keys()|a[phase].keys():
                    if key=="session_clock":continue
                    record(label+"/"+key,j,a[phase].get(key,MISSING),v[phase].get(key,MISSING))
        if begin<=j<=end:
            frame=live[j-begin]
            for key in ("frame","tick","round_state","time","input","rng_state"):
                expected=(j-begin if key=="frame" else j if key=="tick" else
                          a["motif-end"]["rng_state"] if key=="rng_state" else a["end"][key])
                record("audit/"+key,j,expected,frame[key])
            need(len(frame["players"])==2,"Audit roster")
            for index,player in enumerate(frame["players"]):
                need(set(player)=={"state","state_time","action","air_element","air_element_time","draw_element","position",
                    "facing","life","hit_pause_time"},"Unrecognized actor schema")
                for key,value in player.items():record("audit/player/"+key,j,a["end"]["players"][index][key],value)
    failures={}
    for name,track in clocks.items():
        diff=[x for x in track if x[2]!=x[3]]
        failures[name]=dict(count=len(diff),first=diff[:1],last=diff[-1:])
    controls={}
    for key in ("rng_state","life","player_order"):
        damaged=deepcopy(live[0])
        if key=="life":damaged["players"][0]["life"]+=1
        elif key=="player_order":damaged["players"].reverse()
        else:damaged[key]+=1
        controls[key]=difference(live[0],damaged)
        need(controls[key],"Undetected live corruption")
    return dict(counts=dict(counts),first=first,missing=dict(missing),clock_delta=failures,anchors=[begin,end],
        replay_visits=len(copies),published_visits=len(observed),controls=controls),clocks


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--case",choices=SYNC,required=True)
    parser.add_argument("--rate",type=int,choices=FPS,required=True)
    for side in ("original","candidate"):
        parser.add_argument("--"+side,type=Path,required=True)
        parser.add_argument("--"+side+"-sha256",required=True)
    parser.add_argument("--output",type=Path,required=True)
    args=parser.parse_args()
    go=args.original.resolve(strict=True)
    gd=args.candidate.resolve(strict=True)
    a=raw(go/"summary.json",args.original_sha256)
    b=raw(gd/"summary.json",args.candidate_sha256)
    need(a["policy"]["sha256"]==b["policy"]["sha256"],"Policy")
    name,rate=args.case,args.rate
    key=f"{name}-{rate}"
    label=key+"-audit"
    stock,src,log,events=open_case(go/name,a["cases"][name],name,True)
    cold,dst,current,_=open_case(gd/key,b["cases"][key],name,False,rate)
    other,doc,audit_log,marker=open_case(gd/label,b["cases"][label],name,False,rate,True)
    need(cold==other=={k:v for k,v in stock.items() if k not in LUA} and stock.keys()-cold.keys()==LUA,"Initial identity")
    result,clocks=inspect(name,src,dst,events,doc["frames"])
    result.update(audit=marker,log=logs(log,audit_log)["first"],controls_log=logs(current,audit_log)["first"])
    with args.output.open("x",encoding="utf8",newline="\n") as out:
        json.dump(dict(result=result,clocks=clocks),out,indent=2,allow_nan=False)
        out.write("\n")
    return int(bool(result["first"] or result["log"] or result["controls_log"] or result["clock_delta"]["published"]["count"]))


if __name__=="__main__":
    sys.exit(main())
