"""Compare the captured sites without projecting commits onto neighboring refreshes."""
from collections import Counter, defaultdict
from itertools import zip_longest

CORE = {"input", "collision-begin", "collision", "pre-push", "hit-check", "collision-end", "speed", "commit"}
SITES = CORE | {"refresh", "clock"}
ROOT_FIELDS = ("id", "state", "state_time", "action", "air_element", "position", "facing",
               "life", "pending_damage", "hit_pause_time", "guarded", "control")


def need(ok, reason):
    if not ok:
        raise ValueError(reason)


def first_difference(a,b):
    for i,(x,y) in enumerate(zip_longest(a,b)):
        if x != y:
            return {"index":i, "reference":x, "candidate":y}


def controls(rows):
    # Use only logical markers; do not let a stale seq/ordinal make a negative control pass.
    stream = [(r["sample"]["engine_tick"],r["pass"],r["phase"]) for r in rows if r["phase"] in CORE]
    start = next(i for i,k in enumerate(stream) if k[2]=="pre-push")
    tick = stream[start][0]
    commit = stream.index((tick,stream[start][1],"commit"))
    need(stream[start+1][2]=="hit-check","Missing adjacent pre-push/hit-check controls")
    mutations = {
        "drop_tick": [k for k in stream if k[0]!=tick],
        "exchange": stream[:start]+[stream[start+1],stream[start]]+stream[start+2:],
        "repeat_commit":stream[:commit+1]+stream[commit:],
    }
    result = {key:first_difference(stream,changed) for key,changed in mutations.items()}
    expected = {"drop_tick":next(i for i,k in enumerate(stream) if k[0]==tick),"exchange":start,"repeat_commit":commit+1}
    need(first_difference(stream,stream) is None and all(result[k] and result[k]["index"]==i for k,i in expected.items()),
         "An isolated callback control failed")
    return result


def by_pass(rows):
    result = defaultdict(list)
    for i,r in enumerate(rows):
        need(r["seq"]==i and r["pass"]==len(result)-(0 if r["phase"]=="refresh" else 1)
             and r["ordinal"]==len(result[r["pass"]]),f"Broken callback identity at {i}")
        result[r["pass"]].append(r)
    return result


def site_index(rows):
    counts = Counter()
    result = {}
    for r in rows:
        if r["phase"] not in SITES: continue
        key = r["pass"],r["phase"]
        result[(*key,counts[key])] = r
        counts[key]+=1
    return result


def logical_index(rows, go):
    counts = Counter()
    result = {}
    for r in rows:
        if r["phase"] not in CORE: continue
        tick = r["tick"] if go else r["sample"]["engine_tick"]
        key = tick,r["phase"]
        result[(*key,counts[key])] = r
        counts[key]+=1
    return result


def pose(player, go):
    result = {k:player.get(k) for k in ROOT_FIELDS}
    if not go:
        result["position"] = [player["position"][k] for k in "xyz"]
    return result


def measure(name,go,gd):
    ref, cand = by_pass(go), by_pass(gd)
    a,b = site_index(go),site_index(gd)
    ra,rb = logical_index(go,True), logical_index(gd,False)
    counts,checked,first = Counter(),Counter(),{}
    engine_clocks = []
    def check(field,x,y,key):
        checked[field]+=1
        if x!=y or (type(x)!=type(y) and not (type(x) in (float,int) and type(y) in (float,int))):
            counts[field]+=1
            first.setdefault(field,dict(key=key,reference=x,candidate=y))
    for p in sorted(ref.keys()|cand.keys()):
        x = [r["phase"] for r in ref.get(p,[]) if r["phase"] in SITES]
        y = [r["phase"] for r in cand.get(p,[]) if r["phase"] in SITES]
        check("pass/common-site-order",x,y,p)
        # This inventory isolates genuine speed/commit inversions even where no push pass ran.
        check("pass/speed-commit-order",[z for z in x if z in ("speed","commit")],
              [z for z in y if z in ("speed","commit")],p)
    for key in sorted(ra.keys()|rb.keys()):
        x,y = ra.get(key),rb.get(key)
        check("logical/"+key[1]+"/pass",None if x is None else x["pass"],None if y is None else y["pass"],key)
    for key in sorted(a.keys()|b.keys()):
        x,y = a.get(key),b.get(key)
        stage = key[1]+"/"
        check(stage+"presence",x is not None,y is not None,key)
        def clock(row, candidate):
            if row is None: return None
            engine = row["engine_tick"] if not candidate else (
                row["sample"]["timing"]["tick"] if key[1] in ("refresh","clock") else row["sample"]["engine_tick"])
            return dict(seq=row["seq"],ordinal=row["ordinal"],session_clock=row["session_clock"],engine_tick=engine,
                        game_time=row["game_time"],match_time=row["match_time"])
        go_clock,gd_clock=clock(x,False),clock(y,True)
        engine_clocks.append(dict(key=key,reference=go_clock,candidate=gd_clock))
        if x is None or y is None: continue
        check(stage+"engine_tick",go_clock["engine_tick"],gd_clock["engine_tick"],key)
        check(stage+"session_clock",x["session_clock"],y["session_clock"],key)
        if x["session_clock"] != y["session_clock"]: continue
        for k in ("game_time","match_time","rng_state"):
            check(stage+k,x[k],y[k],key)
        s = y["sample"]
        if key[1] in ("refresh","clock"):
            timing = s["timing"]
            for field,f in (("tick_count_f","accumulated_ticks"),
                            ("next_add_time","next_step"),("tick_frame","logic_pending"),
                            ("tick_next_frame","completes_logic_tick"),("interpolation","position_interpolation")):
                check(stage+field,x[field],timing[f],key)
            continue
        if x["engine_tick"] != s["engine_tick"]: continue
        for k in ("intro","time"):
            check(stage+k,x[k],s[k],key)
        if key[1]=="speed":check(stage+"turbo",x["turbo"],s["speed_multiplier"],key)
        if key[1]=="input" and "input" in x:check(stage+"buttons",x["input"],[s["input1"],s["input2"]],key)
        for slot in (1,2):
            label = stage+f"p{slot}/"
            left,right = x["players"][slot-1],s[f"player{slot}"]
            need(right["slot"]==slot,"Invalid player slot")
            check(label+"id",left["id"],right["id"],key)
            if left["id"] != right["id"]:continue
            l,r = pose(left,True),pose(right,False)
            for k in ROOT_FIELDS[1:]:check(label+k,l[k],r[k],key)

    def sequence(rows,is_go):
        return [(r["tick"] if is_go else r["sample"]["engine_tick"],r["pass"],r["phase"])
                for r in rows if r["phase"] in CORE]
    go_stream,gd_stream = sequence(go,True),sequence(gd,False)
    returns = []
    for tick,phase,i in sorted(ra):
        if phase!="commit" or i:continue
        inp = ra.get((tick,"input",0))
        commit = ra[(tick,phase,i)]
        check("reference-commit-input-presence",True,inp is not None,(tick,phase,i))
        if inp is None: continue
        if inp["pass"]==commit["pass"]:continue
        observed = rb.get((tick,"commit",0))
        returns.append(dict(tick=tick,go_input=inp["pass"],go_commit=commit["pass"],gd_commit=observed["pass"] if observed else None))
    probes = controls(gd)
    if (11,"commit",0) in ra and (11,"input",0) in ra and ra[(11,"commit",0)]["pass"]-ra[(11,"input",0)]["pass"]==3:
        key=(11,"commit",0)
        baseline=rb.get(key)
        if baseline and baseline["pass"]==ra[key]["pass"]:
            changed=dict(baseline,**{"pass":baseline["pass"]-3})
            delta=first_difference([(key,ra[key]["pass"])],[(key,changed["pass"])])
            need(delta and delta["index"]==0,"GT11 early commit negative control")
            probes["advance_three"]=delta
        else:probes["advance_three"]={"status":"baseline-mismatch"}
    return dict(phase_key=["pass","phase","same_phase_ordinal"],same_tick_key=["engine_tick","phase","same_phase_ordinal"],
                checked=dict(checked),differences=dict(counts),first=first,engine_clocks=engine_clocks,
                first_core_order=first_difference(go_stream,gd_stream),controls=probes,
                go_counts=dict(Counter(r["phase"] for r in go)),gd_counts=dict(Counter(r["phase"] for r in gd)),
                split_go_ticks=returns,pass_counts=[len(ref),len(cand)],
                unilateral={"go":["action-end","contact","sound","present","root_input_callbacks"],
                            "gd":["roots-action-end","sound-dispatch","world-submitted","frame","presentation-accounted","settlement-return","closed"]},
                unilateral_fields={"go":["slow_time","frame_skipped","root_input_callbacks","contact.result","sound","present"],
                    "gd":["battle_tick","sample.round_state","sample.contact_count","frame.sound_event_count",
                          "refresh.intro_pending","refresh.settling","refresh.next_frame","clock.presentation_due"]},
                limitations=["Raw clocks are compared at equal pass, phase and occurrence. State also requires the same session clock.",
                    "Require matching engine tick and root ID before comparing a player. No offset fitting.",
                    "Go finishes all character actions together. Candidate roots finish before helpers.",
                    "A presentation count or emitted command does not prove a graphics or audio callback.",
                    "Go exposes RNG state here. Candidate call counts are unilateral."])
