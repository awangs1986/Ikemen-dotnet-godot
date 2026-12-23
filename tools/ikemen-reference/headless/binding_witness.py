"""Check the controller write and the independently captured position across publication."""
from copy import deepcopy
from binding_matrix import ARMS,GROUPS


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[binding]" not in line:continue
        kind,site,*fields=line.partition("[binding]")[2].split()
        need(len(fields)==17,"Malformed controller marker")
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
    required={(group,site,t,1) for t in range(8,20) for site in ("before","after")}
    need(readings.keys()==required,"Missing actor visits")
    for k,v in readings.items():
        if v[4]!="0" or v[13]!="0":errors.append(["ground angle",k,v])
        if v[5]==v[7] or v[5:8:2]!=readings[group,"before",8,1][5:8:2]:errors.append(["identity",k,v])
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
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=[],gaps=errors)



def root_binding(rows):
    visits={(row[2],row[1]):row for row in rows}
    required=[(tick,site) for tick in range(16,20) for site in ("before","after")]
    absent=[key for key in required if key not in visits]
    if absent:
        return dict(first=dict(check="missing-visit",where=absent[0]))
    # Marker slots 6 and 13:15 are the root X and the target helper X/Y.
    def root(key):
        return float(visits[key][6])
    def target(key):
        return list(map(float,visits[key][13:15]))
    failures=[]
    def check(label,key,expected,actual):
        if actual!=expected:
            failures.append(dict(check=label,where=key,expected=expected,observed=actual))
    pre_write=(16,"before")
    write=(16,"after")
    first=(17,"before")
    last=(18,"before")
    check("write-before-publication",write,target(pre_write),target(write))
    for before in (first,last):
        tick=before[0]
        after=(tick,"after")
        check("bound-at-input",before,[root(before)-6,-8],target(before))
        check("root-moved-in-script",after,root(before)+2,root(after))
        check("target-unchanged-in-script",after,target(before),target(after))
    if target(first)==target(write):
        failures.append(dict(check="missing-publication",where=first,prior=target(write),observed=target(first)))
    for end in ((19,"before"),(19,"after")):
        check("retains-last-bound-position",end,target(last),target(end))
    end=(19,"before")
    return dict(first=failures[0] if failures else None,
                end_distinguishes_continued_binding=target(end)!=[root(end)-6,-8],
                samples=[visits[key] for key in required])


def root_binding_controls(rows):
    original={(row[2],row[1]):row for row in rows}
    mutations={}
    for label in ("delayed-publication","missing-publication"):
        affected=(17,) if label=="delayed-publication" else (17,18,19)
        changed=deepcopy(rows)
        for row in changed:
            if row[2] in affected:
                row[13:15]=original[16,"after"][13:15]
            elif label=="delayed-publication" and row[2] in (18,19):
                row[13:15]=original[row[2]-1,row[1]][13:15]
        mutations[label]=root_binding(changed)["first"]
    removed=[row for row in rows if (row[2],row[1])!=(17,"before")]
    mutations["missing-visit"]=root_binding(removed)["first"]
    need(all(delta and delta["where"]==(17,"before") for delta in mutations.values()),
         "A root binding publication control was accepted or first failed at the wrong site")
    return mutations


def assess(cases):
    issues=[]
    effects={}
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            a,b,c=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if b!=c:issues.append([group,side,"muted"])
            if a==b:issues.append([group,side,"unobserved"])
            def read(v):return [list(map(float,r[5:])) for r in v["script"] if r[1]=="after"]
            first,off=read(a),read(b)
            arms={}
            effects.setdefault(group,{})[side]=dict(active=first,disabled=off,arms=arms)
            if group=="ground":
                if [r[3] for r in first[1:5]]!=[7,8,9,10] or any(r[3] for r in off):issues.append([group,side,"ground"])
            elif not any(p[8:10]!=q[8:10] for p,q in zip(first[:8],off[:8])):
                issues.append([group,side,"missing position change"])
            if first[-1][8:10]!=off[-1][8:10]:issues.append([group,side,"old binding remained"])
            for arm,witness in zip(ARMS,(a,b,c),strict=True):
                rows=witness["script"]
                result=root_binding(rows)
                arms[arm]=dict(before=[r for r in rows if r[1]=="before"],
                               after=[r for r in rows if r[1]=="after"],root_binding=result)
                if result["first"]:
                    issues.append([group,side,arm,result["first"]])
                else:
                    arms[arm]["controls"]=root_binding_controls(rows)
    return dict(issues=issues,checks=effects)
