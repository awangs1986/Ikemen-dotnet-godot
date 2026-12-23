"""Separate a Tag order or leader change from a change to the physical roster."""
from copy import deepcopy
from team_results import require
from team_witness import analyze


def tag_evidence(name,trace,phases,recorded,stats):
    shape=name.split("-")[0]
    if "2" in shape[1:3]:
        from team_turns import turns_evidence
        return turns_evidence(name,trace,phases,recorded,stats)
    sides=[i for i in (1,2) if shape[i]=="3"]
    slots=sorted(side+2*i for side in sides for i in range(int(shape[3+side])))
    inputs=[r for r in phases["rows"] if r["phase"]=="input"]
    commits=[r for r in phases["rows"] if r["phase"]=="commit"]
    require(len(inputs)==len(commits)>0,"Unpaired Tag callbacks")
    initial={c["slot"]:c for c in inputs[0]["team"] if c["slot"] in slots}
    require(sorted(initial)==slots and len({c["owner"] for c in initial.values()})==len(slots),"Invalid Tag origin")
    keys=("slot","team","owner","palette","ai","member","leader","standby")
    def validate(team):
        members=[c for c in team if c["team"] in sides]
        if sorted(c["slot"] for c in members)!=slots:return "slot"
        for c in members:
            origin=initial[c["slot"]]
            for field in ("team","owner","palette","ai"):
                if c[field]!=origin[field]:return field
        for side in sides:
            roster=[c for c in members if c["team"]==side]
            if sorted(c["member"] for c in roster)!=list(range(len(roster))):return "member"
            leaders={c["leader"] for c in roster}
            if len(leaders)!=1 or not leaders<={c["slot"] for c in roster}:return "leader"

    replay=analyze(name,trace,phases)
    for k in set(replay)|set(recorded):
        if k not in ("issues","verified"):require(replay[k]==recorded[k],"Changed capture "+k)
    legacy=recorded["issues"]
    previously_rejected=None
    if legacy:
        require(set(legacy)=={"member-request"} and not recorded["verified"],"Unrelated source failure")
        rejected=legacy["member-request"]
        t=rejected["absolute"]
        c=rejected["actual"]
        require(c in inputs[t]["team"] and c["team"] in sides and
                c["team"]+2*c["member"]==rejected["actor"]!=c["slot"] and
                c["slot"]==c["palette"],"Unexpected old failure")
        previously_rejected=rejected
    errors={}
    changes=[]
    prior=None
    for i,(x,y) in enumerate(zip(inputs,commits,strict=True)):
        for site,row in (("input",x),("commit",y)):
            issue=validate(row["team"])
            if issue:errors.setdefault(issue,[i,site])
        current=[{k:c[k] for k in keys} for c in x["team"] if c["slot"] in slots]
        if prior!=current:
            changes.append(dict(tick=i,team=current))
            prior=current
    controls={}
    if slots:
        anchor=next((v for v in changes if any(c["team"]+2*c["member"]!=c["slot"] for c in v["team"])),changes[0])
        for field in ("slot","owner","palette","ai","member","leader"):
            clone=deepcopy(anchor["team"])
            clone[0][field]+=100
            caught=validate(clone)
            require(caught==field,"Mutation missed for "+field)
            controls[field]=dict(tick=anchor["tick"],detected=caught)
        last=commits[-1]
        for c in last["team"]:
            if c["slot"] not in slots:continue
            prefix=f'.rounds[{last["round"]}].fighters[{c["team"]}][{(c["slot"]+1)//2}].'
            for key,field in (("id","owner"),("memberno","member"),("ailevel","ai"),("palno","palette")):
                for side in ("go","gd"):
                    demand=prefix+key
                    if stats[side].get(demand)!=c[field]:
                        errors[demand+"/"+side]=[c[field],stats[side].get(demand)]
    return dict(former_failure=previously_rejected,transitions=changes,controls=controls,issues={**errors,**replay["issues"]})
