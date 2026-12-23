"""Compare first eligible writes, a single suppressed music command and the following one."""
from freeze_matrix import ARMS,GROUPS


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[freeze]" not in line:continue
        kind,site,*fields=line.partition("[freeze]")[2].split()
        need(len(fields)==10,"Malformed controller marker")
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
    ticks=[t for kind,site,t,slot,owner,*values in series if site=="before"]
    need(ticks==list(range(5,17)),"Unbound observation window")
    required={(group,site,t,1) for t in ticks for site in ("before","after")}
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
    clipboard={}
    clock={}
    if original:
        for row in sidecar:
            if row['event']=='script-print' and '[freeze]' in row['text']:
                need(clock.setdefault(row['engine_tick'],row['game_time'])==row['game_time'],'Ambiguous time')
        need(sorted(clock.values())==ticks,'Unbound original script visits')
    for row in sidecar:
        if original:
            if row["event"]=="music-stop":stops.append(row["game_time"])
            if row["event"]=="clipboard" and row["tick"] in clock:
                key=clock[row["tick"]],row["slot"]
                need(key not in clipboard,"Repeated clipboard commit")
                clipboard[key]=row["lines"]
        else:
            if row["phase"]!="frame":continue
            sample=row["sample"]
            t=sample["script_game_time"]
            out=sample["controller_output"]
            need(len(out["music"])==out["music_count"],"Truncated music commands")
            stops.extend(t for command in out["music"] if command=="Stop")
            if 5<=t<=16:
                for slot in (1,2):
                    need((t,slot) not in clipboard,"Repeated observation")
                    clipboard[t,slot]=sample.get("script_output",{}).get("player"+str(slot),[])
    need(len(clipboard)==24,"No clipboard read")
    selected=[r[2] for r in series if r[1]=="after" and r[5]==str(r[2])]
    if len(selected)!=1:errors.append(["one-shot",selected])
    else:
        at=selected[0]
        expected=[14] if arm in ("mute","deleted") else [at,14]
        if stops!=expected:errors.append(["music-stop",stops,expected])
        if not 8<=at<14:errors.append(["wrong visit",at])
        for tick in range(5,17):
            expected=[] if tick<at else ["ONE "+str(at)] if tick<14 else ["TWO 14"]
            if clipboard[tick,1]!=expected or clipboard[tick,2]:
                errors.append(["text",tick,clipboard[tick,1],clipboard[tick,2],expected])
        for row in series:
            if row[1]=="after" and row[2]>=at and row[6]!="1":errors.append(["repeat",row])
    color=[[r["tick"]+4,r["values"]["effect"]] for r in trace["observations"]
           if r["domain"]=="battle" and r["phase"]=="environment-color" and r["values"]["effect"]]
    if not selected or not color or color[0][0]!=selected[0] or color[0][1]["color"]!=[21,82,123]:errors.append(["color",color])
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
        script=series,draws=color,stops=stops,first=selected,eligible=ticks,
        clip=[[t,n,clipboard[t,n]] for t,n in sorted(clipboard)],gaps=errors)


def assess(cases):
    issues=[]
    effects={}
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            active,normal,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([side,group,"disabled"])
            if not (active["clip"]==muted["clip"] and active["draws"]==muted["draws"] and
                    active["stops"][1:]==muted["stops"]==[14] and len(active["stops"])==2):
                issues.append([side,group,"single suppression"])
            if group=="hit" and not (active["first"]==[8] and normal["first"]==[11]):
                issues.append([side,group,"ignore-hit-pause"])
            effects.setdefault(group,{})[side]=[dict(first=v["first"],music=v["stops"],eligible=v["eligible"],color=v["draws"])
                                                 for v in (active,normal,muted,deleted)]
    return dict(issues=issues,checks=effects)
