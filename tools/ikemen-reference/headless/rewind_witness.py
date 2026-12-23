"""Read deployment order without collapsing repeated logical ticks on a state restore."""
from rewind_matrix import ARMS, GROUPS


def markers(lines):
    output=[]
    for line in lines:
        if "[rewind]" not in line:continue
        group,site,*fields=line.partition("[rewind]")[2].split()
        if len(fields)!=7:raise ValueError("Unexpected controller reading")
        output.append([group,site,*map(int,fields)])
    return output


def sample(name,trace,lines,sidecar,original):
    group,arm=name.split("-")
    script=markers(lines)
    if not script or not all(item[0]==group and item[3] in (1,2) and item[4]==55+item[3] for item in script):
        raise ValueError("No bound actor")
    battle=[x for x in trace["observations"] if x["domain"]=="battle"]
    def fields(kind):
        rows=[x for x in battle if x["phase"]==kind]
        if [r["tick"] for r in rows]!=list(range(16)):raise ValueError("Wrong occurrence list "+kind)
        return [r["values"] for r in rows]
    visits=[]
    errors=[]
    for index,(begin,end,motif) in enumerate(zip(fields("input"),fields("end"),fields("motif-end"),strict=True)):
        command={2:[16,0],5:[0,16]}.get(index,[0,0])
        if begin["input"]!=command:errors.append([index,"input",begin["input"],command])
        visits.append(dict(order=index,game_time=begin["game_time"],engine=begin["engine_tick"],buttons=begin["input"],
                           end=end["engine_tick"],players=end["players"],rng=end["rng_state"],after_motif=motif["rng_state"]))
    # The introductory four callbacks precede the battle cursor. Inputs are consumed only
    # at absolute positions 2 and 5 of that cursor, even when the engine clock moves back.
    scripted=[0,1,2,3]+[r["game_time"] for r in visits]
    expected=[(t,slot,site) for t in scripted for slot in (1,2) for site in ("before","after")]
    actual=[(row[2],row[3],row[1]) for row in script]
    if actual!=expected:errors.append(["actor order",actual])
    if len(script)==80:
        if script[6*4+1][5]!=100 or script[9*4+3][5]!=100:errors.append(["pulse delivery"])
        if arm=="active" and group=="checkpoint":
            if script[7*4+1][5:7]!=[100,0] or script[8*4+1][5:7]!=[300,6] or script[7*4+1]!=script[10*4+1] or script[8*4+1]!=script[11*4+1]:
                errors.append(["restored script state"])
        if arm=="active" and group=="restart" and script[10*4+1][5:7]!=[0,0]:errors.append(["restart state"])
    return dict(ticks=len(visits),script=script,draws=visits,gaps=errors)


def assess(cases):
    issues=[]
    controls=[]
    for group in GROUPS:
        for i,side in enumerate(("go","gd")):
            active,muted,deleted=[cases[group+"-"+arm]["witnesses"][i] for arm in ARMS]
            if muted!=deleted:issues.append([group,side,"inactive versus deleted"])
            if active==muted:issues.append([group,side,"no change"])
            clocks=[r["engine"] for r in active["draws"]]
            plain=[r["engine"] for r in muted["draws"]]
            changes=[j for j,(a,b) in enumerate(zip(clocks,plain)) if a!=b]
            if not changes or changes[0]<6:issues.append([group,side,"unexplained clock",clocks,plain])
            controls.append(dict(group=group,side=side,active=clocks,inactive=plain,
                post=[r for r in active["script"] if r[1]=="after" and r[2] in (6,7,8,9)]))
    return dict(issues=issues,controls=controls)
