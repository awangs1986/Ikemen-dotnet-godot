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
    draws=[]
    ids=set()
    if original:
        commits={(v["tick"],e["serial"]):e for v in sidecar if v["phase"]=="commit" for e in v["effects"]}
        for v in sidecar:
            if v["phase"]!="present":continue
            for effect in v["effects"]:
                ids.add(effect["serial"])
                start=commits[v["tick"],effect["serial"]]
                need(effect["owner"]==56 and effect["age"]==start["age"]+1 and
                     all(effect[k]==start[k] for k in ("owner","id","action","side","priority")),"Effect identity")
                draws.append([v["tick"],effect["side"],effect["id"],effect["action"],start["age"],
                              effect["priority"],effect["facing"],effect["inter"]])
    else:
        for v in sidecar:
            if v["phase"]!="frame":continue
            item=v["sample"]
            out=item["controller_output"]
            need(out["explod_count"]==len(out["explods"]),"Effect sample clipped")
            for effect in out["explods"]:
                need(effect["fight_effects"] and effect["layer"]==0,"Unexpected dust source")
                ids.add(effect["instance"])
                draws.append([item["tick"],effect["owner_slot"],effect["id"],effect["action"],effect["age"],
                              effect["priority"],effect["facing"],[effect["position"][k] for k in "xyz"]])
    expected=[[t,1,-1,120,t-7,2147483647,1,[-11,0,0]] for t in range(7,11)] if arm=="active" else []
    if len(ids)!=int(arm=="active") or draws!=expected:errors.append(dict(expected=expected,actual=draws))
    if not all(m[5]=="0" and m[9]=="0" for m in series):errors.append("System effect leaked into NumExplod")
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=draws,gaps=errors)


def assess(cases):
    issues=[]
    checks={}
    for i,side in enumerate(("go","gd")):
        a,b,c=[cases["dust-"+arm]["witnesses"][i] for arm in ARMS]
        if b!=c or not a["draws"] or b["draws"] or a["script"]!=b["script"]:
            issues.append([side,"dust or negative-ID visibility"])
        checks[side]=a["draws"]
    return dict(issues=issues,checks=checks)
