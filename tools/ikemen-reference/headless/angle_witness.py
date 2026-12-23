"""Bind the current actor's script to its own world submission and next-tick reveal."""
from angle_matrix import BASE,OPERATIONS,ARMS
from math import isfinite
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[rotation]" not in line:continue
        kind,site,*fields=line.partition("[rotation]")[2].split()
        need(len(fields)==7,"Unexpected angle record")
        values=[float(x) for x in fields[4:]]
        need(all(map(isfinite,values)),"Non-finite angle")
        rows.append([kind,site,*map(int,fields[:4]),*values])
    return rows


def result(op,arm):
    t,kind,operand=op
    if arm in ("false","deleted"):return list(BASE)
    if kind=="AngleSet":return list(operand)
    return [a+b if kind=="AngleAdd" else a*b for a,b in zip(BASE,operand,strict=True)]


def sample(name,trace,lines,sidecar,original):
    lang,arm=name.split("-")
    series=markers(lines)
    records={}
    errors=[]
    zero=[0,0,0]
    for kind,site,tick,slot,owner,facing,*values in series:
        key=(kind,site,tick,slot)
        need(key not in records and slot in (1,2),"Duplicate or wrong angle subject")
        need(owner==55+slot and facing==(1 if slot==1 else -1),"Actor changed")
        records[key]=values
    need(len(records)==30,"Missing or surplus angle readings")
    frames={}
    def add(pass_id,tick,slot,active,angles):
        if not 6<=tick<=14:return
        key=tick,slot
        need(key not in frames,"Repeated world submission")
        frames[key]=[pass_id,tick,slot,active,*angles]
    if original:
        for row in sidecar:
            if row["event"]!="rotation":continue
            need(row["id"]==55+row["slot"] and row["facing"]==(1 if row["slot"]==1 else -1),"Sprite owner")
            add(row["pass"],row["tick"],row["slot"],row["active"],[row[k] for k in ("z","x","y")])
    else:
        history=[]
        for row in sidecar:
            if row["phase"]=="frame":
                delta=row["sample"].get("console_delta")
                if delta:
                    keep=delta["keep_last"]
                    need(0<=keep<=len(history) and delta["tick"]==row["sample"]["tick"] and
                        delta["script_game_time"]==row["sample"]["script_game_time"] and
                        delta["game_time"]==row["game_time"],"Unbound console")
                    history=(history[-keep:] if keep else [])+delta["append"]
                    need(len(history)==delta["count"],"Unreconstructable queue")
                    for command in markers(delta["append"]):
                        need(command[2]==delta["script_game_time"],"Incorrect print timing")
            if row["phase"]!="world-submitted":continue
            data=row["sample"]
            for slot in (1,2):
                values=data["draw_angles"]
                label="player"+str(slot)
                add(row["pass"],data["tick"],slot,values["has_"+label],[values[label][k] for k in ("z","x","y")])
        need(markers(history)==series,"Submitted script and retained console differ")
    for op in OPERATIONS:
        t,kind,_=op
        target=result(op,arm)
        immediate=arm not in ("late","hidden")
        visible=arm!="hidden"
        for slot in (1,2):
            for phase,when,want in (("before",t,list(BASE) if immediate else zero),
                    ("after",t,target if immediate else zero),("present",t,target if visible else zero),
                    ("cleared",t+1,zero),("reveal",t+1,target)):
                key=(kind,phase,when,slot)
                if records.get(key)!=want:errors.append(dict(key=key,expected=want,actual=records.get(key)))
            for tick,live in ((t,visible),(t+1,True),(t+2,False)):
                point=frames.get((tick,slot))
                sign=1 if slot==1 else -1
                expected=[target[0]*sign,target[1],target[2]*sign] if live else zero
                if not point or point[3:]!=[live,*expected]:
                    errors.append(dict(tick=tick,slot=slot,expected=[live,*expected],actual=point))
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=[frames[k] for k in sorted(frames)],gaps=errors)


def assess(cases):
    issues=[]
    controls=[]
    for i,side in enumerate(("go","gd")):
        for lang in ("cns","zss"):
            take=lambda arm:cases[lang+"-"+arm]["witnesses"][i]
            if take("false")!=take("deleted"):issues.append([side,lang,"disabled"])
            if take("active")["draws"]!=take("late")["draws"]:issues.append([side,lang,"later activation"])
            for t,kind,operand in OPERATIONS:
                for slot in (1,2):
                    def at(arm,tick):
                        return next((r for r in take(arm)["draws"] if r[1:3]==[tick,slot]),None)
                    normal,muted=at("active",t),at("false",t)
                    if not normal or not muted or normal[4:]==muted[4:]:
                        issues.append([side,lang,kind,slot,"non-discriminating"])
                        continue
                    bad=deepcopy(muted)
                    bad[4:]=normal[4:]
                    differing=[axis for axis,x,y in zip("zxy",bad[4:],muted[4:]) if x!=y]
                    if len(differing)!=3:issues.append([side,lang,kind,slot,"mutation"])
                    controls.append([side,lang,kind,slot,differing])
                    if at("hidden",t+1)!=at("active",t+1):issues.append([side,lang,kind,slot,"stored"])
        for arm in ARMS:
            if cases["cns-"+arm]["witnesses"][i]!=cases["zss-"+arm]["witnesses"][i]:
                issues.append([side,arm,"language"])
    return dict(issues=issues,controls=controls)
