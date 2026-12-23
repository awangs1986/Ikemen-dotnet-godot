"""Discriminate overlapping actors and palette cancellation on copies of the observed CPU requests."""
from copy import deepcopy


def first_change(expected,actual):
    if len(expected)!=len(actual):raise ValueError("Missing record")
    for x,y in zip(expected,actual):
        if x.keys()!=y.keys():raise ValueError("Changed schema")
        for field in sorted(x):
            if x[field]!=y[field]:
                return dict(tick=x["tick"],slot=x["slot"],field=field,old=x[field],new=y[field])


def exercise(pair):
    # Use both values on either side. Do not mutate the stored receipt.
    original,candidate=[w["draws"] for w in pair["witnesses"]]
    if original!=candidate or len(original)!=20:raise ValueError("Already different")
    results={}
    for side,source in (("original",original),("candidate",candidate)):
        for tick,field,slots in ((6,"priority",[1,2]),(9,"layer",[1,2]),(6,"local",[1]),(8,"all",[2]),(10,"bg",[1])):
            copy=deepcopy(source)
            subjects=[r for r in copy if r["tick"]==tick and r["slot"] in slots]
            if [r["slot"] for r in subjects]!=slots:raise ValueError("Actor identity")
            if len(slots)==2:
                a,b=subjects
                if a["pos"]!=b["pos"] or a[field]==b[field]:raise ValueError("Wrong overlap")
                a[field],b[field]=b[field],a[field]
            else:
                if subjects[0][field] is None:raise ValueError("Missing effect")
                subjects[0][field]=None
            rejected=first_change(original,copy)
            if rejected is None or [rejected[x] for x in ("tick","slot","field")]!=[tick,slots[0],field]:
                raise ValueError("Mutation went undetected")
            results[side+"/"+field]=rejected
        if first_change(original,source):raise ValueError("Not restored")
    return results
