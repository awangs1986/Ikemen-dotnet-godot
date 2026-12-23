"""Validate ordering and provenance of actual QuickVS rows independently of Go parity."""
from collections import Counter, defaultdict
from itertools import zip_longest
import json


def need(ok, message):
    if not ok:
        raise ValueError(message)


def parse_rows(data):
    need(0 < len(data) <= 64*1024**2 and data.endswith(b"\n"), "Missing or truncated QuickVS sidecar")
    lines = data.splitlines()
    need(1 < len(lines) <= 65536, "Invalid sidecar length")
    rows = [json.loads(line) for line in lines]
    tail = rows[-1]
    need(tail["phase"] == "closed" and tail["seq"] == tail["sample"]["preceding_rows"] == len(rows)-1
         and 1 <= tail["pass"]+1 == tail["sample"]["passes"] <= 4096, "Missing or inconsistent close receipt")
    return rows


def inspect_stream(rows, trace):
    issues = {}
    groups = defaultdict(list)
    for i,r in enumerate(rows):
        p = r["pass"]
        if r["seq"] != i or r["ordinal"] != len(groups[p]):
            issues.setdefault("sequence",i)
        groups[p].append(r)
    if list(groups)!=list(range(len(groups))):
        issues["passes"]=list(groups)[:12]
    for p,g in groups.items():
        if g[0]["phase"] != "refresh" or sum(r["phase"]=="refresh" for r in g)!=1:
            issues.setdefault("refresh",p)
    counts=Counter(r["phase"] for r in rows)
    expected=sum(r["domain"]=="battle" and r["phase"]=="input" for r in trace["observations"])
    for label in ("input","roots-action-end","commit","frame"):
        if counts[label]!=expected:issues[label]=[counts[label],expected]
    return dict(counts=dict(counts),issues=issues,passes=len(groups),rows=len(rows),
                rng=[rows[0]["rng_state"],rows[-1]["rng_state"]],
                first=groups[0][0],last=groups[max(groups)][-1])


from copy import deepcopy

MISSING=object()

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

def rows(doc,domain="battle"):
    return [r for r in doc["observations"] if r["domain"]==domain]

def analyze(source,trace,rows_gd):
    stream=inspect_stream(rows_gd,trace)
    need(not stream["issues"],"Sidecar consistency")
    phases=defaultdict(dict)
    sites=("input","roots-action-end","collision-begin","collision","pre-push","hit-check","collision-end","commit","speed","frame")
    for row in rows_gd:
        if row["phase"] not in sites:continue
        index=row["battle_tick"]
        need(row["phase"] not in phases[index],"Duplicate site")
        phases[index][row["phase"]]=row
    go={(r["tick"],r["phase"]):r["values"] for r in rows(source)}
    inputs=[r for r in rows(source) if r["phase"]=="input"]
    need(len(inputs)==len(phases),"Unpaired input")
    checks=Counter()
    split=[]
    first={}
    def test(k,t,x,y):
        checks[k]+=1
        d=difference(x,y)
        if d:first.setdefault(k,dict(tick=t,**d))
    for r in inputs:
        t=r["tick"]
        initial=r["values"]
        end=go[t,"end"]
        action=go.get((t,"action-end"))
        at=phases[t]
        need(tuple(at)==sites,"Missing callback "+str((t,tuple(at))))
        entrance=initial["session_clock"]
        finish=end.get("session_clock",entrance)
        test("session-start",t,entrance,at["input"]["session_clock"])
        test("script-clock",t,initial["game_time"],at["input"]["sample"]["game_time"])
        test("input-actor",t,entrance,at["roots-action-end"]["session_clock"])
        for phase in sites[2:]:
            test("terminal/"+phase,t,finish,at[phase]["session_clock"])
        test("end-rng",t,end["rng_state"],at["frame"]["sample"]["rng_state"])
        test("end-engine",t,end["engine_tick"],at["frame"]["sample"]["tick"])
        if action:
            test("delayed-clock",t,action["session_clock"],at["roots-action-end"]["session_clock"])
            test("delayed-rng",t,action["rng_state"],at["roots-action-end"]["sample"]["rng_state"])
            sample=at["roots-action-end"]["sample"]
            for key in ("time","round_state","engine_tick"):
                test("actor/"+key,t,action[key],sample[key])
            for index,player in enumerate(action["players"],1):
                slot="player"+str(index)
                person=sample[slot]
                for key in ("state","state_time","action","air_element","position","facing","life","hit_pause_time","guarded"):
                    value=person.get(key) if key!="position" else [person["position"][axis] for axis in "xyz"]
                    test("actor/"+slot+"/"+key,t,player[key],value)
            entry=dict(tick=t,engine=initial["engine_tick"],go=[entrance,action["session_clock"],finish],
                gd=[at[x]["session_clock"] for x in sites],draws=[at[x]["consumption"]["random_draws"] for x in sites],
                rng=[action["rng_state"],end["rng_state"],at["roots-action-end"]["sample"]["rng_state"],at["frame"]["sample"]["rng_state"]])
            if not split:entry["raw"]=dict(go=[initial,action,end],gd=[at[x] for x in sites])
            split.append(entry)
    need(len(split)==86 and split[0]["tick"]==241,"Unexpected reference scope")
    handoff=[i for i,p in phases.items() if p["input"]["sample"]["engine_tick"]==0]
    need(handoff==[0,594],"KO handoff")
    ids=[phases[i]["input"]["sample"]["player1"]["id"] for i in handoff]
    need(ids[0]!=ids[1],"No member replacement")
    mutation=deepcopy(split[0])
    mutation["gd"][-1]=mutation["go"][0]
    need(mutation["gd"][-1]!=mutation["go"][-1],"Early publication undetected")
    return dict(handoff=handoff,ids=ids,stream=stream,checks=dict(checks),first=first,split=split,
                early=sum(r["go"][-1]!=r["gd"][-1] for r in split))
