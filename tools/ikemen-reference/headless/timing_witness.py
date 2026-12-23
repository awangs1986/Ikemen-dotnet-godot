"""Compare timing probes, bindings, global environment color and the two controls."""
from timing_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[timing]" not in line:continue
        kind,site,*fields=line.partition("[timing]")[2].split()
        need(len(fields)==11,"Malformed controller marker")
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
    required={(op,site,t,1) for t,op,fields,probe in GROUPS[group] for site in ("before","after")}
    required.update((op,"next",tick,1) for t,op,fields,probe in GROUPS[group] for tick in range(t+1,17))
    need(readings.keys()==required,"Incomplete or surplus markers")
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
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=[],gaps=errors)


def assess(cases):
    issues=[]
    checks={}
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            active,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([group,side,"disabled"])
            a,b=[v["script"] for v in (active,muted)]
            if group in ("loop","timed"):
                pos=next((r[2] for r in a if r[5]=="4.5"),None)
                ok=pos==(10 if group=="loop" else 11) and all(r[5]=="2" for r in b)
                ok=ok and float(a[-1][7])>float(b[-1][7])
            elif group=="unknown":
                ok=a[1][9:11]==["71","1"] and b[1][9:11]==["0","0"] and all(r[8]=="2" for r in a)
            elif group=="message":
                ok=a[1][11]=="5" and b[1][11]=="0"
            else:
                ok=all(r[12]=="0" for r in a+b)
            if not ok:issues.append([group,side,"transition"])
            checks.setdefault(group,{})[side]=dict(active=a,muted=b)
    return dict(issues=issues,checks=checks)
