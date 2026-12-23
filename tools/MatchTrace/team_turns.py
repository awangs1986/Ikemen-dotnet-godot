"""Turns handoffs retain the live controller slot but change selection and palette."""
from copy import deepcopy
from team_grid import make_tape
from team_results import require
from team_witness import analyze


def turns_evidence(name,trace,phases,recorded,stats):
    args=make_tape(name)["arguments"]
    shape=name.split("-")[0]
    sides=[s for s in (1,2) if shape[s]=="2"]
    require(sides and "3" not in shape[1:3],"Unscoped mixed Tag/Turns formation")
    def request(slot,field):
        return int(args[args.index("-p"+str(slot)+"."+field)+1])
    def slot_fields(c):
        s=c["team"]
        if s not in sides or s!=c["slot"]:return "slot"
        if not 0<=c["member"]<int(shape[3+s]):return "member"
        selection=s+c["member"]*2
        if c["palette"]!=request(selection,"pal"):return "palette"
        if c["ai"]!=request(s,"ai"):return "ai"

    replay=analyze(name,trace,phases)
    for k in set(recorded)|set(replay):
        if k not in ("issues","verified"):require(replay[k]==recorded[k],"Changed field "+k)
    inputs=[r for r in phases["rows"] if r["phase"]=="input"]
    commits=[r for r in phases["rows"] if r["phase"]=="commit"]
    legacy=None
    controls=[]
    changes=[]
    errors=dict(replay["issues"])
    seen={}
    for i,(before,after) in enumerate(zip(inputs,commits,strict=True)):
        for label,row in (("input",before),("commit",after)):
            for s in sides:
                actors=[c for c in row["team"] if c["team"]==s]
                require(len(actors)==1,"Expected one live slot on Turns side")
                c=actors[0]
                err=slot_fields(c)
                if err:errors.setdefault(err,[i,label,c])
                sel=s+2*c["member"]
                if label=="input":
                    # Reproduce the old selection-based test on the very same input rows.
                    if legacy is None and (c["ai"]!=request(sel,"ai") or c["palette"]!=sel):
                        legacy=dict(absolute=i,actor=sel,level=request(sel,"ai"),actual=c)
                    if s in seen and seen[s][0]==c["member"]:
                        if seen[s][1]!=c["owner"]:errors.setdefault("owner",[i,s,c])
                    else:
                        if s in seen and (seen[s][1]==c["owner"] or seen[s][0]+1!=c["member"] or row["engine_tick"]!=0):
                            errors.setdefault("handoff",[i,s,c])
                        seen[s]=(c["member"],c["owner"])
                        changes.append(dict(absolute=i,side=s,round=row["round"],selection=sel,actor=c))
                        for field,value in (("ai",4 if c["ai"]==8 else 8),("palette",s if sel!=s else s+2)):
                            bad=deepcopy(c)
                            bad[field]=value
                            detected=slot_fields(bad)
                            require(detected==field,"Missed independent mutation "+field)
                            controls.append(dict(absolute=i,side=s,field=field,original=c[field],changed=value,detected=detected))
    require(recorded["issues"]==({"member-request":legacy} if legacy else {}) and
            recorded["verified"]==(legacy is None),"Cannot account for prior rejection")
    checks=[]
    for r in replay["rounds"]:
        for c in r["members"]:
            if c["team"] not in sides:continue
            prefix=f'.rounds[{r["round"]}].fighters[{c["team"]}][1].'
            for key,field in (("id","owner"),("memberno","member"),("ailevel","ai"),("palno","palette")):
                observed=[stats[side].get(prefix+key) for side in ("go","gd")]
                checks.append([prefix+key,c[field],*observed])
                if observed!=[c[field],c[field]]:errors[prefix+key]=[c[field],*observed]
    return dict(former_failure=legacy,transitions=changes,controls=controls,journal=checks,issues=errors)
