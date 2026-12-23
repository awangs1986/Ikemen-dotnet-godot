"""Anchor only root observations between command dispatch and the collision loop."""
from collections import Counter
from phase_pair import ROOT_FIELDS,first_difference,pose


def projection(rows,go):
    label="action-end" if go else "roots-action-end"
    observed=[]
    order=[]
    for row in rows:
        stage=row["phase"]
        if stage not in ("input",label,"collision-begin"):continue
        sample=row if go else row["sample"]
        tick=sample["engine_tick"]
        order.append((tick,row["pass"],"roots" if stage==label else stage))
        if stage!=label:continue
        fields={key:sample[key] for key in ("engine_tick","intro","time","rng_state","game_time","match_time")}
        roots=row["players"] if go else [sample["player1"],sample["player2"]]
        if len(roots)!=2 or not all(roots) or (not go and [x["slot"] for x in roots]!=[1,2]):
            raise ValueError("Missing or misordered lead slots")
        observed.append((row,fields,roots))
    return observed,order


def check_roots(go,gd):
    aa,ao=projection(go,True)
    bb,bo=projection(gd,False)
    counts,first=Counter(),{}
    def compare(field,key,left,right):
        counts[field]+=1
        if left!=right or (type(left)!=type(right) and not (type(left) in (int,float) and type(right) in (int,float))):
            counts[field+" differences"]+=1
            first.setdefault(field,dict(key=key,go=left,gd=right))
            return False
        return True
    for side,items,order in (("go",aa,ao),("gd",bb,bo)):
        counts[side+"_roots"]=len(items)
        compare(side+"-span",None,len(order),3*len(items))
        for i,(r,f,_) in enumerate(items):
            t=f["engine_tick"]
            entry,site,exit=order[3*i:3*i+3]
            compare(side+"-order",t,[entry,site,exit],[(t,r["pass"],"input"),(t,r["pass"],"roots"),(t,exit[1],"collision-begin")])
            if exit[1]<r["pass"]:raise ValueError("Collision before root action")
    compare("count",None,len(aa),len(bb))
    delta=first_difference(ao,bo)
    if delta:first["phase-order"]=delta
    for (x,a,ap),(y,b,bp) in zip(aa,bb):
        key=[x["seq"],y["seq"]]
        if not compare("anchor",key,[x["pass"],x["ordinal"],x["session_clock"],a["engine_tick"]],
                                     [y["pass"],y["ordinal"],y["session_clock"],b["engine_tick"]]):continue
        for k in a:compare(k,key,a[k],b[k])
        for slot,(left,right) in enumerate(zip(ap,bp),1):
            if not compare(f"p{slot}/id",key,left["id"],right["id"]):continue
            l,r=pose(left,True),pose(right,False)
            for k in ROOT_FIELDS[1:]:compare(f"p{slot}/"+k,key,l[k],r[k])
    if not aa or not bb:raise ValueError("Empty root traces")
    return dict(verdict="difference" if first else "pass",counts=dict(counts),first=first,
                scope="Two roots only after root actionFinish and before root update. Helper completion order is not equivalent.",
                raw_sites=["action-end","roots-action-end"])
