"""Check each intermediate write independently and keep the opposite order as a separate case."""
from inherit_matrix import ARMS
from struct import pack,unpack


def float32(text):
    return unpack('<f',pack('<f',float(text)))[0]


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[inherit]" not in line:continue
        kind,site,*fields=line.partition("[inherit]")[2].split()
        need(len(fields)==17,"Malformed controller marker")
        rows.append([kind,site,*map(int,fields[:3]),*fields[3:]])
    return rows


def sample(name,trace,lines,sidecar,original):
    group,arm=name.split("-")
    series=markers(lines)
    readings={}
    errors=[]
    for kind,site,t,slot,owner,*values in series:
        key=kind,site,t,slot
        need(slot in (1,2) and key not in readings and owner==55+slot,"Wrong actor or duplicate marker")
        readings[key]=values
        if values[0].startswith(("(Undefined)","%!")):errors.append([key,values])
    full={(group,site,t,slot) for site in ("begin","end") for t in range(100) for slot in (1,2)}
    full.update((group,site,7,1) for site in ("first","anim","other","score","last"))
    need(readings.keys()==full,"Missing or extra visits")
    if not original:
        history=[]
        for row in sidecar:
            if row["phase"]!="frame":continue
            data=row["sample"]
            delta=data.get("console_delta")
            if not delta:continue
            keep=delta["keep_last"]
            need(0<=keep<=len(history) and delta["tick"]==data["tick"] and
                 delta["script_game_time"]==data["script_game_time"] and delta["game_time"]==row["game_time"],"Clock")
            history=(history[-keep:] if keep else [])+delta["append"]
            need(len(history)==delta["count"],"Console queue")
            need(all(m[2]==delta["script_game_time"] for m in markers(delta["append"])),"Wrong console tick")
        need(markers(history)==series,"Unbound output")
    handoff=[]
    for slot in (1,2):
        prev=[readings[group,"begin",t,slot] for t in range(100)]
        rounds=[int(r[0]) for r in prev]
        change=next((t for t,rnd in enumerate(rounds) if rnd==2),None)
        live=next((t for t,rnd in enumerate(rounds) if rnd==2 and prev[t][1]=="2"),None)
        if not change or not live or rounds!=[1]*change+[2]*(100-change):
            errors.append(["round boundary",slot,change,live])
        else:
            for tick in (7,10,change-1,change,live,live+1):
                handoff.append([tick,slot,readings[group,"begin",tick,slot],readings[group,"end",tick,slot]])
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=handoff,gaps=errors)


def assess(cases):
    issues=[]
    effects={}
    for i,side in enumerate(("go","gd")):
        active,blocked,deleted,cancel,reverse=[cases["round-"+arm]["witnesses"][i] for arm in ARMS]
        if blocked!=deleted:issues.append([side,"inactive"])
        effects[side]={}
        for arm in ARMS:
            item=cases["round-"+arm]["witnesses"][i]
            sites={r[1]:list(map(float32,r[5:])) for r in item["script"] if r[2:4]==[7,1]}
            effects[side][arm]=dict(handoff=item["draws"],wrote=sites)
            if arm=="noanim":
                if sites["anim"][4:6]!=sites["first"][4:6]:issues.append([side,arm,"cancellation"])
            elif sites["anim"][4:6]!=[20,2]:issues.append([side,arm,"animation"])
            if arm in ("active","noanim","reverse"):
                if sites["other"][6:11]!=[713,1423,827,674,316] or sites["other"][13]!=12:issues.append([side,arm,"pool order"])
                if sites["score"][11]!=(2000003.25 if arm=="reverse" else -1000001.5) or sites["last"][11]!=1000001.75:
                    issues.append([side,arm,"score order"])
            elif sites["end"][6:]!=sites["begin"][6:]:issues.append([side,arm,"unexpected effect"])
        if any(a[:9]+a[11:]!=b[:9]+b[11:] for a,b in zip(active["script"],cancel["script"],strict=True)):
            issues.append([side,"animation changed non-animation operands"])
    return dict(issues=issues,checks=effects)
