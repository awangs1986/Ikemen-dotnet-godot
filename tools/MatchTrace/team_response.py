"""Observe the effect of a single lead AI change on an otherwise identical stock request."""
from itertools import zip_longest
from team_grid import make_tape
from team_results import require


def changed_side(name):
    side=int(name[-1])
    require(side in (1,2),"Expected one changed level")
    original=make_tape(name[:-1]+"0")
    altered=make_tape(name)
    args=original["arguments"].copy()
    k=args.index(f"-p{side}.ai")+1
    require(args[k]=="4","Wrong baseline level")
    args[k]="8"
    require({**original,"arguments":args,"id":altered["id"]}==altered,"Unexpected independent variable")
    return side


def response(previous,current):
    def stream(trace,phase,field):
        for r in trace["observations"]:
            if r["domain"]=="battle" and r["phase"]==phase:
                yield r["tick"],r["values"][field]
    def first(phase,field):
        for x,y in zip_longest(stream(previous,phase,field),stream(current,phase,field)):
            if x!=y:
                return dict(prior=x,changed=y)
    def result(trace):
        items=[e for e in trace["events"] if e["key"]=="match-complete"]
        require(len(items)==1,"Missing or repeated final result")
        return items[0]
    return dict(input=first("input","input"),partner=first("partner-input","partners"),
                random=first("end","rng_state"),results=[result(previous),result(current)])
