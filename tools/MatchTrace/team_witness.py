"""Inspect actual team input, active slots and handoffs. Retain per-round tick resets."""
from collections import Counter, defaultdict
from team_cases import PILOT
from team_grid import DIMENSIONS


def analyze(name, trace, phases):
    issues = {}
    def check(ok, field, detail):
        if not ok:
            issues.setdefault(field,detail)
    main = defaultdict(list)
    for row in trace["observations"]:
        if row["domain"]=="battle":
            main[row["phase"]].append(row)
    ticks = len(main["input"])
    for site in ("input","end","collision","hit-check","damage","motif-end"):
        check([r["tick"] for r in main[site]]==list(range(ticks)),site,len(main[site]))
    lineup = main["lineup"][0]["values"]
    if name in PILOT:
        shape = PILOT[name][0]
    elif name in DIMENSIONS:
        shape = name.split("-")[0]
    else:
        raise ValueError("Unknown team shape "+name)
    check(lineup["team_modes"]==[int(x) for x in shape[1:3]] and
          lineup["team_sizes"]==[int(x) for x in shape[4:]],"lineup",lineup)
    check(any(e["key"]=="match-complete" for e in trace["events"]),"result",trace["events"][-2:])
    rows = phases["rows"]
    inputs = [r for r in rows if r["phase"]=="input"]
    commits = [r for r in rows if r["phase"]=="commit"]
    check(len(inputs)==ticks and len(commits)==ticks,"anchors",[len(inputs),len(commits),ticks])
    check(all(i==r["seq"] for i,r in enumerate(rows)),"row-order",len(rows))
    check(all(a["rng_draws"]<=b["rng_draws"] for a,b in zip(rows,rows[1:])),"draw-counter",len(rows))
    rounds = []
    leaders = []
    first_inputs = {}
    for t,(r,sample) in enumerate(zip(inputs,main["input"])):
        values = sample["values"]
        check(all(values[k]==r.get(k) for k in ("engine_tick","input","session_clock","game_time")),"input",t)
        team = r.get("team",[])
        if not rounds or rounds[-1]["round"]!=r["round"]:
            rounds.append(dict(round=r["round"],tick=t,engine=r["engine_tick"],session=r["session_clock"],
                               game_time=r["game_time"],rng=r["rng_state"],draws=r["rng_draws"],members=team))
        if name in DIMENSIONS:
            expected = {side+2*i for side in (1,2) for i in
                        range(1 if shape[side]=="2" else int(shape[3+side]))}
            check({c["slot"] for c in team}==expected and len(team)==len(expected),"active-roster",[t,team])
            for c in team:
                # Tag changes the order and leader, never the selection bound to a slot.
                # In Turns a new member enters the same lead slot in a later round.
                actor = c["team"]+2*c["member"] if shape[c["team"]]=="2" else c["slot"]
                # AI follows playerNo (char.go getAILevel), while the palette
                # uses teamSel[memberNo] in the non-preloaded Turns loader.
                requested = 8 if c["slot"]==int(name[-1]) else 4
                check(c["ai"]==requested and c["palette"]==actor,"member-request",
                      dict(absolute=t,actor=actor,level=requested,actual=c))
        current = [[c[k] for k in ("slot","member","owner","leader","standby","ai")] for c in team]
        if not leaders or current!=leaders[-1][1]:
            leaders.append([t,current])
        for i,mask in enumerate(values["input"]):
            if mask:
                first_inputs.setdefault(f'{r["round"]}.{i+1}',[t,mask])
    return dict(verified=not issues, issues=issues, ticks=ticks, lineup=lineup, events=trace["events"],
                rounds=rounds, transitions=leaders, first_inputs=first_inputs, draws=rows[-1]["rng_draws"],
                phase_counts=dict(Counter(r["phase"] for r in rows)), counts={k:len(v) for k,v in main.items()},
                first_commit=commits[:1], last_commit=commits[-1:])
