"""Compare script rows at actual operation boundaries. Keep inactive and deleted arms independent."""
from wide_matrix import GROUPS


def markers(lines):
    rows=[]
    for line in lines:
        if "[wide]" not in line:continue
        fields=line.partition("[wide]")[2].split()
        if len(fields)<6:raise ValueError("Incomplete marker "+line[:200])
        kind,phase,gt,owner,*values=fields
        rows.append([kind,phase,int(gt),int(owner),*values])
    return rows


def sample(name,trace,lines):
    group=name.split("-")[0]
    rows=markers(lines)
    expect=[[op[0],phase,6+i+int(phase=="next")] for i,op in enumerate(GROUPS[group])
            for phase in ("before","after","next")]
    if [r[:3] for r in rows]!=expect:raise ValueError("Marker order differs "+str([r[:3] for r in rows])[:540])
    if len({r[3] for r in rows})!=1:raise ValueError("Unexpected choice of speaker")
    gaps=[]
    for row in rows:
        if any(v.startswith(("(Undefined)","%!")) for v in row[4:]):gaps.append(row)
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=rows,gaps=gaps)


def violated(rows):
    return [a[0].lower() for a,b in zip(rows[::3],rows[1::3],strict=True) if a[2:]!=b[2:]]


def assess(group,arms):
    active,inactive,deleted=arms
    result={}
    for i,(kind,_,primary,peer,_) in enumerate(GROUPS[group]):
        key=kind.lower()
        a=3*i
        track=[[engine["script"][a:a+3] for engine in arm] for arm in arms]
        controls=[]
        for engine in (0,1):
            # Only the disabled operation's observed transition is replaced. Earlier active
            # commands may have changed its starting value, so replace both ends in the copy.
            test=inactive[engine]["script"].copy()
            test[a:a+2]=active[engine]["script"][a:a+2]
            controls.append(violated(test))
        baseline=track[0][0]
        before,after,following=[v[4:] for v in baseline]
        if any(left!=right for left,right in track):status="cross-engine-difference"
        elif track[1]!=track[2]:status="false-and-deleted-differ"
        elif any(violated(engine["script"]) for engine in inactive+deleted):status="inactive-write"
        elif any(row in engine["gaps"] for arm in arms for engine in arm for row in engine["script"][a:a+3]):status="unavailable"
        elif before[0]==after[0]:status="no-primary-effect"
        elif controls!=[[key],[key]]:status="activation-control-failed"
        else:status="observed"
        result[key]=dict(result=status,group=group,gt=6+i,subject=baseline[0][3],primary=primary,peer=peer,
            before=before,after=after,following=following,controls=controls,
            inactive=[row[4:] for row in track[1][0]],differences=track if status!="observed" else None)
    return result
