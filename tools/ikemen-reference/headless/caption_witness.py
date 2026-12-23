"""Validate selected and unrelated text IDs, expiration and deletion on both actors."""
from caption_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[caption]" not in line:continue
        kind,site,*fields=line.partition("[caption]")[2].split()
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
                    return [r[5:] for r in doc["script"] if r[0]==op]
                a,b,c=map(read,(active,muted,deleted))
                observed=[r[0] for r in a]
                control=[r[0] for r in b]
                changed=observed!=control and b==c
                if op=="ModifyText":
                    changed=changed and observed[:5]==["1","1","1","1","0"] and control==["1"]*len(control)
                elif op=="Text":
                    changed=changed and observed[:2]==["0","1"] and control==["0"]*len(control)
                else:
                    changed=changed and observed[:2]==["1","0"] and control==["0"]*len(control)
                changed=changed and all(r[2]=="1" and r[4:6]==["0","0"] and int(r[3])==int(r[1])+1 for r in a+b+c)
                if not changed:issues.append([op,side,"unconfirmed",observed,control])
                operations.setdefault(op,{})[side]=dict(probe=probe,confirmed=changed,active=a,muted=b)
    return dict(issues=issues,operations=operations)
