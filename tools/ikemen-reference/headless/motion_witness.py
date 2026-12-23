"""Compare motion probes, bindings, global environment color and the two controls."""
from motion_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[motion]" not in line:continue
        kind,site,*fields=line.partition("[motion]")[2].split()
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
    color=[[r["tick"],r["values"]["effect"]] for r in trace["observations"]
           if r["domain"]=="battle" and r["phase"]=="environment-color"]
    need([v[0] for v in color]==list(range(16)),"Unobserved environment")
    return dict(ticks=len(color),script=series,draws=color,gaps=errors)


def assess(cases):
    issues=[]
    operations={}
    for group,ops in GROUPS.items():
        for i,side in enumerate(("go","gd")):
            active,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([group,side,"false and deleted"])
            for t,op,fields,probe in ops:
                def read(doc):
                    if op=="EnvColor":return [v for v in doc["draws"] if v[1] is not None]
                    return [r[5] for r in doc["script"] if r[0]==op]
                a,b,c=map(read,(active,muted,deleted))
                changed=a!=b==c
                if op=="EnvColor":
                    changed=changed and not b and all(v[1]["color"]==[255,0,42] for v in a)
                elif op=="Zoom":
                    changed=changed and a[:3]==["1","1","1.3125"] and b[:3]==["1","1","1"]
                elif op in ("Height","Width","Depth"):
                    changed=changed and a[0]==b[0] and a[1]!=b[1] and a[-1]==b[-1]
                elif op in ("PosFreeze","ScreenBound","PlayerPush","BindToParent","BindToRoot","BindToTarget"):
                    changed=changed and a[2]!=b[2]
                else:changed=changed and a[0]==b[0] and a[1]!=b[1]
                if not changed:issues.append([op,side,"missing transition",a,b,c])
                operations.setdefault(op,{})[side]=dict(probe=probe,changed=changed,active=a,muted=b)
    return dict(issues=issues,operations=operations)
