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
    actions=[]
    if original:
        times={r["engine_tick"]:r["game_time"] for r in sidecar if r["event"]=="script-print" and "[timing]" in r["text"]}
        need(sorted(times.values())==list(range(7,17)),"Queue clock")
        for row in sidecar:
            if row["event"]!="action-queue" or row["tick"] not in times:continue
            t=times[row["tick"]]
            team=row["side"]
            after=row["stage"]=="after"
            age=t-7+int(after)
            want=[["TRY",age,5-age,False]] if team==1 and arm=="active" and 0<=age<=5 else []
            actual=[[m["text"],m["age"],m["rest"],m["deleted"]] for m in row["messages"]]
            if actual!=want:errors.append([t,team,row["stage"],actual,want])
            if after:
                visible=[[m["text"],m["age"]-1] for m in row["messages"] if m["rest"]>0 or m["offset"]!=m["start"]*2]
                actions.append([t,team,visible])
    else:
        for row in sidecar:
            if row["phase"]!="frame":continue
            frame=row["sample"]
            t=frame["script_game_time"]
            if not 7<=t<=16:continue
            obs=frame["controller_output"]
            count = obs["action_count"]
            observed = obs["actions"] if "actions" in obs else ([] if count == 0 else None)
            need(type(count) is int and isinstance(observed, list) and len(observed) == count, "Clipped HUD")
            for team in (1,2):
                actions.append([t,team,[[m["caption"],m["animation_tick"]] for m in observed if m["team"]==team]])
    expected=[[t,team,[["TRY",t-7]] if team==1 and arm=="active" and t<11 else []] for t in range(7,17) for team in (1,2)]
    if actions!=expected:errors.append(["visible",actions,expected])
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=actions,gaps=errors)


def assess(cases):
    issues=[]
    checks={}
    for i,side in enumerate(("go","gd")):
        active,muted,deleted=[cases["message-"+arm]["witnesses"][i] for arm in ARMS]
        if muted!=deleted:issues.append([side,"disabled"])
        if active["script"][1][11]!="5" or muted["script"][1][11]!="0":issues.append([side,"transition"])
        if active["draws"]==muted["draws"]:issues.append([side,"no visible change"])
        checks[side]=dict(active=active["draws"],muted=muted["draws"])
    return dict(issues=issues,checks=checks)
