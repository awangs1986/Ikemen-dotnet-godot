"""Inspect contact, recovery, controller writes and no-op arms without identity remapping."""
from impact_matrix import ARMS,GROUPS
from copy import deepcopy


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[impact]" not in line:continue
        kind,site,*fields=line.partition("[impact]")[2].split()
        need(len(fields)==10,"Malformed controller marker")
        rows.append([kind,site,*map(int,fields[:3]),fields[3],*map(int,fields[4:])])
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
    required={(op,site,t+int(site=="next"),slot) for t,slot,op,fields,probe in GROUPS[group]
              for site in ("before","after","next")}
    required.update(("result","status",t,slot) for t in (8,9,10,16) for slot in (1,2))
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
    contacts=[[r["tick"]+4,c] for r in trace["observations"] if r["domain"]=="battle" and r["phase"]=="collision"
              for c in r["values"]["resolved_contacts"]]
    if arm!="active" or group in ("attack","defence","patch","impact"):
        if not contacts or contacts[0][0]!=7:errors.append(["expected contact",contacts[:1]])
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=contacts,gaps=errors)


def assess(cases):
    issues=[]
    controls=[]
    operations={}
    for group,ops in GROUPS.items():
        for i,side in enumerate(("go","gd")):
            active,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([group,side,"false and deleted"])
            def find(doc,op,site,slot):
                return next(r[5:] for r in doc["script"] if r[0]==op and r[1]==site and r[3]==slot)
            hit=lambda doc:any(c[0]==7 for c in doc["draws"])
            for t,slot,op,fields,probe in ops:
                a,b,c=[find(active,op,site,slot) for site in ("before","after","next")]
                x,y,z=[find(muted,op,site,slot) for site in ("before","after","next")]
                operation=operations.setdefault(op.lower(),{})
                changed=a[0]!=b[0]
                if op=="DefenceMulSet":
                    # char.go 12424-12428 commits finalDefense in update after controller reads.
                    changed=a[0]==b[0]==x[0]==y[0]==z[0]=="1" and c[0]=="2"
                if op=="HitOverride":changed=c[0]=="5008" and c[0]!=z[0]
                if op in ("TransformClsn","OverrideClsn","HitBy","NotHitBy"):
                    changed=not hit(active) and hit(muted)
                if op in ("AttackMulSet","DefenceMulSet","ModifyHitDef"):
                    # GT8 still observes pending damage. The recipient reads the new life on GT9.
                    def settled(doc):
                        return next(r[7] for r in doc["script"] if r[:4]==["result","status",9,2])
                    operation[side+"_settlement"]=[settled(active),settled(muted),settled(deleted)]
                    changed=changed and settled(active)!=settled(muted)==settled(deleted)
                if op in ("ReversalDef","ModifyReversalDef"):
                    changed=changed and active["draws"]!=muted["draws"]
                if not changed or x!=y:issues.append([op,side,"no discriminating transition"])
                operation[side]=dict(probe=probe,before=a,after=b,following=c,muted=[x,y,z],
                    effective=changed and x==y,contacts=[active["draws"],muted["draws"]])
                test=deepcopy(muted)
                for row in test["script"]:
                    if row[:2]==[op,"after"]:row[5]="altered"
                need(find(test,op,"after",slot)!=y,"Missing disabled-arm control")
                controls.append([side,op,slot,t])
    return dict(issues=issues,controls=controls,operations=operations)
