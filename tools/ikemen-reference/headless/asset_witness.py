"""Compare asset probes, bindings, global environment color and the two controls."""
from asset_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[asset]" not in line:continue
        kind,site,*fields=line.partition("[asset]")[2].split()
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
    required={(op,site,t,1) for t,op in GROUPS[group] for site in ("before","after")}
    required.update((op,"next",tick,1) for t,op in GROUPS[group] for tick in range(t+1,17))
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
            if muted!=deleted:issues.append([group,side,"negative controls disagree"])
            a,b=[v["script"] for v in (active,muted)]
            clean=all(row[8:10]==["0","0"] for row in a+b)
            if group=="write":
                ok=a==b and a[1][6:8]==["73","52"] and a[2][6:8]==["11","44"]
            elif group=="restore":
                ok=a[0][6:8]==["11","44"] and a[1][6:8]==a[-1][6:8]==["73","44"] and b[1][6:8]==["11","44"]
            else:
                ok=a[0][5]=="0" and a[1][5]=="1" and a[-1][5]=="0" and all(row[5]=="0" for row in b)
            if not (ok and clean):issues.append([group,side,"missing discriminating transition"])
            checks.setdefault(group,{})[side]=dict(active=a,muted=b)
        def save(case):
            return cases[case]["map_files"][i]
        values=[save("restore-"+arm) for arm in ARMS]
        if not all(values) or any(save("write-"+arm) for arm in ("false","deleted")) or not save("write-active"):
            issues.append([side,"file inventory"])
        if not all(v==save("write-active") for v in values):issues.append([side,"different initial map"])
    return dict(issues=issues,checks=checks)
