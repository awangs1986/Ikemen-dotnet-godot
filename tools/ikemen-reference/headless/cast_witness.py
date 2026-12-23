"""Compare cast probes, bindings, global environment color and the two controls."""
from cast_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[cast]" not in line:continue
        kind,site,*fields=line.partition("[cast]")[2].split()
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
    required={(op+str(t),site,t,1) for t,op,fields,probe in GROUPS[group] for site in ("before","after")}
    required.update((op+str(t),"next",tick,1) for t,op,fields,probe in GROUPS[group] for tick in range(t+1,17))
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
    frames={}
    trails={}
    if original:
        def effect(event):
            rgb,level,offset,shear=event
            if level<0 and rgb==[-1,-1,-1] and offset==[0,0] and shear==0:return None
            return [rgb[0]*65536+rgb[1]*256+rgb[2],level,*offset,shear]
        for row in sidecar:
            if row["event"] not in ("trail","cast") or not 5<=row["tick"]<=16:continue
            key=row["tick"],row["slot"]
            if row["event"]=="trail":
                trails.setdefault(key,[]).append([row["layer"],row["priority"],row["pos"][0],row["pos"][1],row["facing"]])
                continue
            need(key not in frames and row["id"]==55+row["slot"],"Unbound actor")
            need(row["count"]==len(trails.get(key,[])),"Wrong trail inventory")
            frames[key]=dict(shadow=effect(row["shadow"]),reflection=effect(row["reflection"]),
                             quote=row["quote"],trail=trails.get(key,[]),shader=bool(row["shader"]))
    else:
        def effect(style):
            if not style:return None
            return [style.get("color"),style.get("intensity"),style["offset_x"],style["offset_y"],style["x_shear"]]
        for row in sidecar:
            if row["phase"]!="frame":continue
            data=row["sample"]
            if not 5<=data["tick"]<=16:continue
            obs=data["controller_output"]
            for slot in (1,2):
                actor=obs["player"+str(slot)]
                trail=actor.get("trail",[])
                key=data["tick"],slot
                need(key not in frames and actor["slot"]==slot and actor["trail_count"]==len(trail),"Actor identity or trail clipping")
                frames[key]=dict(shadow=effect(actor.get("shadow")),reflection=effect(actor.get("reflection")),
                    quote=actor["victory_quote_index"],shader=actor.get("shader") is not None,
                    trail=[[item["layer"],item["priority"],item["position"]["x"],item["position"]["y"],item["facing"]] for item in trail])
    need(frames.keys()=={(t,n) for t in range(5,17) for n in (1,2)},"Missing sprite or publication")
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
        script=series,draws=[[t,slot,frames[t,slot]] for t,slot in sorted(frames)],gaps=errors)


def assess(cases):
    issues=[]
    checks={}
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            active,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([group,side,"disabled variants"])
            def read(doc,t,slot,field):
                return next(v[field] for tick,n,v in doc["draws"] if (tick,n)==(t,slot))
            def require(name,observed,ok):
                checks.setdefault(name,{})[side]=observed
                if not ok:issues.append([name,side,observed])
            if group=="cast":
                for field,t,slot,want in (("shadow",6,1,[0x070d19,87,3,-6,.25]),("reflection",8,2,[0x0b111f,117,-5,4,-.5])):
                    moves=[[k,n,v[field]] for k,n,v in active["draws"] if v[field] is not None]
                    require(field,moves,moves==[[t,slot,want]] and not any(v[field] for _,_,v in muted["draws"]))
            if group=="quote":
                values=[read(active,7,1,"quote"),read(active,10,2,"quote"),read(active,16,1,"quote"),read(active,16,2,"quote")]
                require(group,values,values==[12,33,12,33] and all(v["quote"]==-1 for _,_,v in muted["draws"]))
            if group in ("trail","shorten"):
                expected,control=[[len(read(doc,t,1,"trail")) for t in range(5,17)] for doc in (active,muted)]
                ok=(expected!=control and not any(read(active,t,2,"trail") for t in range(5,17)))
                ok=ok and (max(expected)>=2 and not any(control) if group=="trail" else expected[:4]==control[:4] and sum(expected)<sum(control))
                require(group,[expected,control],ok)
            if group=="invalid":
                for name,t,want in (("ChangeMovelist7",7,"777"),("ShaderSet9",9,"2")):
                    values=[next(r[5] for r in d["script"] if r[:3]==[name,"after",t]) for d in (active,muted,deleted)]
                    require(name,values,values==[want,"0","0"] and not any(v["shader"] for _,_,v in active["draws"]))
    return dict(issues=issues,checks=checks)
