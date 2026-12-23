"""Script-level input, internal debug lines and no-device feedback at the observed tick."""
from control_matrix import ARMS,GROUPS


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[control]" not in line:continue
        scope,site,*fields=line.partition("[control]")[2].split()
        need(scope in GROUPS and len(fields)==(8 if scope=="command" else 7),"Marker fields")
        rows.append([scope,site,*map(int,fields[:3]),*fields[3:]])
    return rows


def sample(name,trace,lines,sidecar,original):
    lang,scope,arm=name.split("-")
    active=arm=="active"
    series=markers(lines)
    readings={}
    errors=[]
    for group,site,t,slot,owner,*values in series:
        key=t,slot,site
        need(scope==group and slot in (1,2) and key not in readings and owner==55+slot,"Wrong actor or duplicate")
        readings[key]=values
        if any(v.startswith(("(Undefined)","%!")) for v in values):errors.append([key,values])
    slots=(1,) if scope=="object" else (1,2)
    need(readings.keys()=={(t,slot,site) for t in range(6,15) for slot in slots for site in ("before","after")},"Inventory")
    notes={}
    requests=[]
    if original:
        ticks={}
        for row in sidecar:
            if row["event"]=="script-print" and "[control]" in row["text"]:
                stamp=row["game_time"]
                need(ticks.setdefault(row["engine_tick"],stamp)==stamp,"Inconsistent engine and script times")
        need(sorted(ticks.values())==list(range(6,15)),"Unbound script clock")
        for row in sidecar:
            if row["event"]=="clipboard" and row["tick"] in ticks:
                key=ticks[row["tick"]],row["slot"]
                need(key not in notes and isinstance(row["lines"],list),"Clipboard timing")
                notes[key]=row["lines"]
            if row["event"]=="feedback":
                requests.append([ticks[row["tick"]]]+[row[k] for k in ("source","recipient","lo","hi","ticks")])
    else:
        history=[]
        for row in sidecar:
            if row["phase"]!="frame":continue
            data=row["sample"]
            delta=data.get("console_delta")
            if delta:
                keep=delta["keep_last"]
                need(0<=keep<=len(history) and delta["tick"]==data["tick"] and
                     delta["script_game_time"]==data["script_game_time"] and delta["game_time"]==row["game_time"],"Clock")
                history=(history[-keep:] if keep else [])+delta["append"]
                need(len(history)==delta["count"],"History")
                need(all(m[2]==delta["script_game_time"] for m in markers(delta["append"])),"Print time")
            t=data["script_game_time"]
            content=data.get("script_output",{})
            if 6<=t<=14:
                for slot in (1,2):
                    need((t,slot) not in notes,"Duplicate publication")
                    notes[t,slot]=content.get("player"+str(slot),[])
            for q in content.get("force_feedback",[]):
                requests.append([t,q["controller_slot"],q["recipient_slot"],q["low"],q["high"],q["ticks"]])
        need(markers(history)==series,"Unbound console")
    need(len(notes)==18,"Missing publication")
    draws=[]
    for t in range(6,15):
        for slot in (1,2):
            v=notes[t,slot]
            expected=[]
            if scope=="diagnostic":
                expected=["old "+str(slot)]
                if active:
                    if slot==1:expected=["new 56"]
                    elif t>=8:expected=[]
                    elif t==7:expected=["old 2 +1"]
            if v!=expected:errors.append(dict(tick=t,slot=slot,lines=v,want=expected))
            draws.append([t,slot,v])
    wanted=[[12,1,1,1337,3711,5]] if active and scope=="command" else []
    if requests!=wanted:errors.append(dict(requests=requests,expected=wanted))
    if scope=="diagnostic":
        # CNS evaluates this inline assignment even inside a false trigger.
        # ZSS short-circuits. Deleting the controller omits the assignment in both.
        eager=lang=="cns" and arm!="deleted"
        for (t,slot,site),actual in readings.items():
            past=t>9 or (t==9 and site=="after")
            own=t+int(past) if eager else int(active and slot==1 and past)
            other=t+slot-1 if eager else int(active and slot==2 and t>=9)
            following=(13 if eager else 4 if active else 3) if slot==1 and past else 0
            expected=list(map(str,(own,following,0,other)))
            if actual!=expected:errors.append(dict(time=t,slot=slot,site=site,actual=actual,expected=expected))
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=draws,requests=requests,gaps=errors)


def assess(cases):
    issues=[]
    controls=[]
    results={}
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            for lang in ("cns","zss"):
                live,muted,deleted=[cases[lang+"-"+group+"-"+arm]["witnesses"][i] for arm in ARMS]
                if group=="diagnostic" and lang=="cns":
                    if live["script"]!=muted["script"] or muted["script"]==deleted["script"] or muted["draws"]!=deleted["draws"]:
                        issues.append([side,group,lang,"eager trigger"])
                elif muted!=deleted:issues.append([side,group,lang,"false versus deleted"])
                def read(doc,tick,slot,field,site="after"):
                    return next(r[5+field] for r in doc["script"] if r[1:4]==[site,tick,slot])
                def observe(kind,fn):
                    a,b,c=map(fn,(live,muted,deleted))
                    if a==b or b!=c:issues.append([side,group,lang,kind,a,b,c])
                    controls.append([kind,side,lang,a,b])
                    results.setdefault(kind,[]).append(a!=b and b==c)
                if group=="diagnostic":
                    for kind,t,slot in (("DisplayToClipboard",6,1),("AppendToClipboard",7,2),("ClearClipboard",8,2)):
                        observe(kind,lambda doc:next(r[2] for r in doc["draws"] if r[:2]==[t,slot]))
                    triple=[read(d,9,1,0) for d in (live,muted,deleted)]
                    expected=["10","10","0"] if lang=="cns" else ["1","0","0"]
                    controls.append(["Null",side,lang,triple,expected])
                    results.setdefault("Null",[]).append(triple==expected)
                    if triple!=expected:issues.append([side,lang,"Null",triple])
                elif group=="command":
                    observe("AssertCommand",lambda doc:[read(doc,t,1,0) for t in (6,7,8)])
                    observe("AssertInput",lambda doc:read(doc,8,1,1))
                    observe("ShiftInput",lambda doc:[read(doc,11,1,i) for i in (1,2)])
                    observe("AssertAnalogVector",lambda doc:[read(doc,9,2,i) for i in (3,4)])
                    observe("ForceFeedback",lambda doc:doc["requests"])
                else:
                    observe("ExplodBindTime",lambda doc:read(doc,7,1,1))
                    observe("ModifyProjectile",lambda doc:read(doc,8,1,3))
            for arm in ARMS:
                if group=="diagnostic":
                    if cases["cns-"+group+"-"+arm]["witnesses"][i]["draws"]!=cases["zss-"+group+"-"+arm]["witnesses"][i]["draws"]:
                        issues.append([side,group,arm,"clipboard language"])
                    continue
                if cases["cns-"+group+"-"+arm]["witnesses"][i]!=cases["zss-"+group+"-"+arm]["witnesses"][i]:
                    issues.append([side,group,arm,"language"])
    return dict(issues=issues,controls=controls,operations=results)
