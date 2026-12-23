"""R22. Compare ordered PrintToConsole markers without inferring values for missing rows."""
from subject_matrix import CASES, PROBES

UNDEFINED="main.UndefinedFormatter=(Undefined)"


def markers(lines):
    rows=[]
    for line in lines:
        if "[r22]" not in line: continue
        key,tick,*values=line.partition("[r22]")[2].split()
        if key not in PROBES or len(values)!=len(PROBES[key]) or any("=" not in v for v in values):
            raise ValueError("Unexpected marker "+line[:300])
        rows.append([key,int(tick),*values])
    return rows


def sample(name,trace,lines):
    rows=markers(lines)
    if name not in CASES or trace["completion"]!="complete":
        raise ValueError("Incomplete capture")
    order=[[label,t] for t in range(5,14) for label in PROBES]
    if [r[:2] for r in rows]!=order:raise ValueError("Missing or unordered markers: "+str([r[:2] for r in rows][:40]))
    fields={(r[0],r[1]):r[2:] for r in rows}
    gaps=[]
    def check(ok,label):
        if not ok:gaps.append(label)
    chain=lambda t:fields["chain",t]
    for t in range(5,14):
        root=fields["root",t]
        check(root[0]==root[5] and root[0]!=root[4] and root[1:4]==[UNDEFINED]*3,"redirect scope "+str(t))
        check(fields["bounds",t][4]==UNDEFINED,"invalid player "+str(t))
    # The target is observed in the same statement block as TargetAdd.
    # Without hitstun or binding the engine releases it before the next read.
    # GT9 TargetDrop therefore does not prove removal of a live target.
    created={6,10} if name.endswith("lifecycle") else set() if name.endswith("no-create") else {6}
    for t in range(5,14):
        expected=[fields["root",t][4],fields["root",t][0]] if t in created else [UNDEFINED]*2
        check(fields["original",t][3:5]==expected,"target and target enemy "+str(t))
    check(chain(5)==[UNDEFINED]*6,"missing")
    if name.endswith("no-create"):
        check(all(chain(t)==chain(5) for t in range(6,14)),"creation arm")
    else:
        actor,child=chain(7)[:2]
        check(actor!=child and UNDEFINED not in (actor,child) and chain(7)[2]==actor and
              chain(7)[3]==fields["root",7][0],"nested parent and root")
        check(fields["bounds",7][-1]=="int32=0","real zero in live helper")

        if name.endswith("no-remove"):
            check(chain(13)==chain(7),"retained subjects")
        else:
            check(fields["original",8][2]==UNDEFINED and chain(8)[4]==actor,"mark versus prune")
            check(chain(9)[2]==UNDEFINED and chain(9)[3]==fields["root",9][0] and
                  chain(9)[4]==child and fields["original",9][3]==UNDEFINED,"orphan and absent target")
            if name.endswith("no-rebuild"):
                check(chain(13)==chain(9),"no reconstruction")
            else:
                check(chain(13)[0] not in (actor,child,UNDEFINED) and
                      chain(13)[1] not in (actor,child,UNDEFINED) and chain(13)[0]==chain(13)[2] and
                      fields["original",13][2]==UNDEFINED,"new IDs and old lookup")
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=rows,gaps=gaps,missing=sum(v==UNDEFINED for r in rows for v in r[2:]))
