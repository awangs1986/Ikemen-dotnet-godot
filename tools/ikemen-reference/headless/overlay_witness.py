"""Observe one optional music stop and the script clock during an empty battle overlay."""
from overlay_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[overlay]" not in line:continue
        kind,site,*fields=line.partition("[overlay]")[2].split()
        need(len(fields)==7,"Malformed controller marker")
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
    required={(group,site,t,1) for t in range(5,17) for site in ("before","after")}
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
    stops=[]
    if original:
        events=[row for row in sidecar if row["event"].startswith("panel-")]
        started=[r["game_time"] for r in events if r["event"]=="panel-start"]
        details=[r["game_time"] for r in events if r["event"]=="panel-step"]
        if started!=([7] if arm=="active" else []) or bool(details)!=(arm=="active"):
            errors.append(dict(starts=started,steps=details))
        stops=[r["game_time"] for r in events if r["event"]=="panel-stop"]
    else:
        for row in sidecar:
            if row["phase"]!="frame":continue
            frame=row["sample"]
            output=frame["controller_output"]
            need(output["music_count"]==len(output["music"]),"Clipped commands")
            stops.extend(frame["script_game_time"] for m in output["music"] if m=="Stop")
    if stops!=([7] if arm=="active" and group=="stop" else []):errors.append(dict(stops=stops))
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=stops,gaps=errors)


def assess(cases):
    issues=[]
    checks=[]
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            a,b,c=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if b!=c or b["draws"]:issues.append([group,side,"negative controls"])
            if a["draws"]!=([7] if group=="stop" else []):issues.append([group,side,"music consumption"])
            checks.append([side,group,a["draws"],b["draws"],c["draws"]])
    return dict(issues=issues,checks=checks)
