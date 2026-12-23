"""Compare surface probes, bindings, global environment color and the two controls."""
from surface_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[surface]" not in line:continue
        kind,site,*fields=line.partition("[surface]")[2].split()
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
        if group+"-active" not in cases:continue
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
                if op=="ModifyBGM":
                    # No decoder succeeded. Compare this controller with the explicit zero sentinel.
                    changed=all(r[3:5]==["0","0"] for r in a+b+c) and a[0][1:3]==["12","37"]
                elif op=="PlayBGM":
                    changed=a[1][:3]==["37","12","37"] and b[1]==c[1] and b[1][1]=="0"
                elif op in ("PlaySnd","ModifySnd","SndPan","StopSnd"):
                    changed=changed and all(row[-1]=="0" for row in a+b+c)
                elif op=="ModifyText":
                    changed=changed and observed[0]=="1" and observed[-1]=="0" and control[-1]=="1"
                elif op in ("Text","RemoveText"):
                    changed=changed and observed[0]!=observed[1] and all(r[2]=="1" for r in a+b+c)
                elif op=="ModifyBGCtrl":
                    changed=changed and "4.5" in observed and "4.5" not in control
                elif op=="ModifyStageBG":
                    changed=changed and observed[1]=="3.25"
                if not changed:issues.append([op,side,"unconfirmed",observed,control])
                operations.setdefault(op,{})[side]=dict(probe=probe,confirmed=changed,active=a,muted=b)
    return dict(issues=issues,operations=operations)
