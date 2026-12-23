"""Pair frozen QuickVS raw files without running a game. Preserve data gaps independently."""
from collections import Counter,defaultdict
from datetime import datetime,timezone
from itertools import zip_longest
from pathlib import Path
import hashlib,json,os,re,shutil,sys,time
from copy import deepcopy
from inherit_matrix import CASES, ARMS, script, scene
from inherit_witness import sample, markers, assess
from phases import parse_rows,inspect_consumption
from phase_pair import measure
from roots import check_roots
from boxes import fighter_box_samples,fighter_box_difference,WORLD_BOX_PRECISION
from round_sites import round_visits, group_sites, commits_at, commit_controls, capture_recheck

ROOT=Path(__file__).resolve().parent
OUT=ROOT/"evidence"
DEADLINE=time.monotonic()+815
MISSING=object()
LUA={f"external/script/{name}.lua" for name in ("debug","default","main","menu","options","start")}

def need(test,error):
    if not test: raise ValueError(error)

def budget():
    need(time.monotonic()<DEADLINE and shutil.disk_usage(ROOT).free>=40*1024**3 and
         sum(p.stat().st_size for p in ROOT.rglob("*") if p.is_file())<2*1024**3,"Pairing deadline or disk")

def write(name,data):
    with (OUT/name).open("x",encoding="utf8",newline="\n") as f:
        json.dump(data,f,indent=2,allow_nan=False)
        f.write("\n")

def bound_bytes(path,sha):
    need(path.resolve(strict=True)==path and path.is_file(),"Redirected evidence "+str(path))
    data=path.read_bytes()
    need(hashlib.sha256(data).hexdigest()==sha,"Unbound evidence "+str(path))
    return data

def raw(path,sha):
    return json.loads(bound_bytes(path,sha))

def brief(v):
    if v is MISSING: return {"missing":True}
    if isinstance(v,(dict,list,tuple)) and len(str(v))>350: return {"excerpt":str(v)[:350],"items":len(v)}
    return v

def difference(a,b,path=""):
    if isinstance(a,dict) and isinstance(b,dict):
        for key in sorted(a.keys()|b.keys()):
            diff=difference(a.get(key,MISSING),b.get(key,MISSING),path+"/"+key)
            if diff: return diff
    elif isinstance(a,list) and isinstance(b,list):
        for i,(x,y) in enumerate(zip_longest(a,b,fillvalue=MISSING)):
            diff=difference(x,y,path+"/"+str(i))
            if diff: return diff
    elif a!=b or (type(a)!=type(b) and not (type(a) in (float,int) and type(b) in (float,int))):
        return dict(field=path,reference=brief(a),candidate=brief(b))
    return None

def index(doc):
    order=Counter()
    keyed={}
    for i,r in enumerate(doc["observations"]):
        k=r["domain"],r["tick"],r["phase"]
        keyed[(*k,order[k])]=(i,r["values"])
        order[k]+=1
    return keyed

def boxes(phase,a,b):
    left=fighter_box_samples(a,True)
    if phase=="collision":
        need(len(b["players"])==2 and not b["partners"],"Unexpected QuickVS roster")
        left={k:{field:v[field] for field in ("world_attack","world_hurt")} for k,v in left.items()}
        right={str(i+1):v for i,v in enumerate(b["players"])}
    else:
        right=fighter_box_samples(b,False)
    diff=fighter_box_difference(left,right)
    if diff:
        if diff[1] is None or diff[2] is None: raise ValueError("one-sided pose at "+diff[0])
        return {"field":diff[0],"reference":brief(diff[1]),"candidate":brief(diff[2])}

def check_mutations(go,gd):
    # Freeze the first equal collision pair with a P1 hurt box and the first equal contact.
    # Mutate only disposable deep copies of these payloads.
    left=index(go)
    changes={}
    for key,(_,b) in index(gd).items():
        if key[:1]!=("battle",) or key[2]!="collision" or key not in left: continue
        a=left[key][1]
        if "edge" not in changes and b["players"][0]["world_hurt"] and boxes("collision",a,b) is None:
            changed=deepcopy(b)
            changed["players"][0]["world_hurt"][0]["left"]+=1
            diff=boxes("collision",a,changed)
            need(diff and diff["field"]=="/fighter_boxes/1/world_hurt/0/left","World edge control not detected")
            changes["edge"]={"key":key,**diff}
        if "target" not in changes and b["resolved_contacts"] and a["resolved_contacts"]==b["resolved_contacts"]:
            contacts=deepcopy(b["resolved_contacts"])
            need(contacts[0]["target"] in (1,2),"Invalid QuickVS target")
            contacts[0]["target"]=3-contacts[0]["target"]
            diff=difference(a["resolved_contacts"],contacts)
            need(diff and diff["field"]=="/0/target","Target control not detected")
            changes["target"]={"key":key,**diff}
        if len(changes)==2:break
    return changes

EXE="ikemen-r24inherit-cpu.exe"
GD_ARGS=["-nojoy","-nosound","-config","reference/config.ini","-p2","receiver/reference-walker.def",
         "-s","stages/reference-flat.def","-fight","reference/fight.def","-rounds","2"]
GO_ARGS=GD_ARGS[:4]


def load_case(folder,record,go,enabled,case):
    need(record["status"]=="captured","Missing capture "+str(folder))
    proc=raw(folder/"console.process.json",record["console.process.json"]["sha256"])
    need(proc["session_id"]==proc["exit"]==proc["after_exit"]["active"]==0 and proc["job_closed"] and
         Path(proc["cwd"])==folder/"game" and proc==record["process"],"Unverified process")
    runtime=folder.parent.parent/"runtime"
    cmd=([str(runtime/EXE),*GO_ARGS] if go else
        [str(runtime/"Ikemen.exe"),"--godot","--headless","--audio-driver","Dummy","--fixed-fps","60",
         "--log-file",str(folder/"godot.log"),"--",*GD_ARGS])
    need(proc["command"]==cmd,"Wrong binding")
    scene=raw(folder/"scenario.json",record["scenario_sha256"])
    init=raw(folder/"initial-content.json",record["initial_sha256"])
    trace=raw(folder/"trace.json",record["trace_sha256"])
    need(trace["schema"]==1 and trace["completion"]=="complete","Incomplete trace")
    if go:
        need(record["scenario_sha256"]==case["scenario_sha256"] and init==case["assets"] and
             proc["job_accounting_verified"] and not proc["cleanup_errors"],"Original input or process drift")
        phases=raw(folder/"phases.json",record["phases_sha256"])
        need(phases["enabled"]==enabled and bool(phases["rows"])==enabled and
             phases["completion"]=="complete" and phases["scenario_sha256"]==record["scenario_sha256"] and
             phases["seed"]==scene["seed"] ==783 and not phases["clock"]["tick_interpolation"],"Wrong original phases")
    else:
        original=raw(folder/"original-scene.json",case["scenario_sha256"])
        need(record["sampling"]==enabled and scene==dict(original,arguments=GD_ARGS),"Modified scenario")
        path=folder/"phases.jsonl"
        need(path.exists()==enabled,"Unexpected sidecar switch")
        phases=[]
        if enabled:
            need(path.resolve(strict=True)==path and path.stat().st_size<=64*1024**2,"Wrong sidecar path")
            data=path.read_bytes()
            need(hashlib.sha256(data).hexdigest()==record["phases_sha256"],"Sidecar drift")
            phases=parse_rows(data)
    return trace,phases,init


def candidate_publications(gd):
    # Candidate frame publication carries the acceptance tick and closes its
    # input/commit span. The engine tick can repeat after a round restart.
    publications = defaultdict(list)
    pending = defaultdict(list)
    for row in gd:
        if row["phase"] in ("input", "commit"):
            pending[row["phase"]].append(row)
        elif row["phase"] == "frame":
            publications[row["sample"]["frame"]].append((pending["input"], pending["commit"], row))
            pending = defaultdict(list)
    return publications, pending


def clock_site(row, candidate=False, round_no=None):
    return dict(seq=row["seq"], pass_index=row["pass"], ordinal=row["ordinal"],
                phase=row["phase"], session_clock=row["session_clock"], game_time=row["game_time"],
                match_time=row["match_time"], round=round_no,
                engine_tick=row["sample"]["engine_tick"] if candidate else row["engine_tick"],
                pass_entry_tick=row["tick"] if not candidate else None)


def compare_traces(name,a,b,gd,limit,reference_sites,candidate_sites):
    checks,issues=Counter(),{}
    def compare(label,tick,x,y):
        checks[label]+=1
        delta=difference(x,y)
        if delta:issues.setdefault(label,dict(tick=tick,**delta))
    def select(trace,phase):
        rows=[r for r in trace["observations"] if r["domain"]=="battle" and r["phase"]==phase]
        need([r["tick"] for r in rows]==list(range(limit)),"Missing or repeated "+phase)
        return [r["values"] for r in rows]
    def unique(trace,phase):
        rows=[r for r in trace["observations"] if r["phase"]==phase]
        need(len(rows)==1,"Wrong number of "+phase)
        return rows[0]["values"]
    compare("events",None,a["events"],b["events"])
    compare("lineup",None,unique(a,"lineup"),unique(b,"lineup"))
    go_inputs,go_rounds,go_sites=reference_sites
    _,gd_rounds,gd_sites=candidate_sites
    publications,unclosed=candidate_publications(gd)
    delayed, split, clocks = [], [], []
    pairs = {}
    compare("candidate-frame-coverage",None,list(range(limit)),[t for t in publications if t >= 0])
    compare("candidate-frame-tail",None,0,sum(map(len,unclosed.values())))
    for phase in ("input","end","environment-color","damage","helpers","object-contacts","motif-end","hit-check","collision"):
        for tick,(x,y) in enumerate(zip(select(a,phase),select(b,phase))):
            if phase=="input":
                compare("reference-frame-skipped",tick,False,x["frame_skipped"])
                left = go_inputs.get(x["session_clock"], [])
                published = publications.get(tick, [])
                compare("reference-input-site-count",tick,1,len(left))
                compare("candidate-publication-count",tick,1,len(published))
                reference_key=(go_rounds.get(x["session_clock"]),x["session_clock"])
                left_commit=commits_at(go_sites,reference_key)
                compare("reference-commit-site-count",tick,1,len(left_commit))
                right,span_commits,frame=published[0] if len(published)==1 else ([], [], None)
                candidate_session=right[0]["session_clock"] if len(right)==1 else None
                candidate_key=(gd_rounds.get(candidate_session),candidate_session)
                right_commit=commits_at(gd_sites,candidate_key)
                compare("candidate-input-site-count",tick,1,len(right))
                compare("round-and-session",tick,list(reference_key),list(candidate_key))
                compare("candidate-commit-site-count",tick,1,len(right_commit))
                compare("candidate-publication-commit",tick,[r["seq"] for r in span_commits],[r["seq"] for r in right_commit])
                if len(left)==1:
                    compare("reference-input-engine-tick",tick,x["engine_tick"],left[0]["engine_tick"])
                if len(left)==len(left_commit)==1 and left[0]["pass"]!=left_commit[0]["pass"]:
                    split.append(tick)
                if len(right)==len(right_commit)==1:
                    compare("candidate-cursors",tick,[tick]*3,[row["battle_tick"] for row in (right[0],right_commit[0],frame)])
                    compare("candidate-input-engine-tick",tick,y["engine_tick"],right[0]["sample"]["engine_tick"])
                    compare("candidate-publication-engine-tick",tick,y["engine_tick"],frame["sample"]["tick"])
                if len(left)==len(right)==1:
                    compare("input-site",tick,left[0]["session_clock"],right[0]["session_clock"])
                if len(left_commit)==len(right_commit)==1 and frame is not None:
                    pairs[tick]=(left_commit[0],right_commit[0],frame)
                clocks.append(dict(tick=tick,reference_engine_tick=x["engine_tick"],candidate_engine_tick=y["engine_tick"],
                    reference_game_time=x["game_time"],candidate_game_time=y["game_time"],
                    reference_round=reference_key[0],candidate_round=candidate_key[0],
                    reference_input=[clock_site(row,round_no=reference_key[0]) for row in left],
                    reference_commit=[clock_site(row,round_no=reference_key[0]) for row in left_commit],
                    candidate_input=[clock_site(row,True,candidate_key[0]) for row in right],
                    candidate_commit=[clock_site(row,True,candidate_key[0]) for row in right_commit],
                    candidate_publication=[dict(seq=p[2]["seq"],pass_index=p[2]["pass"],ordinal=p[2]["ordinal"],
                        session_clock=p[2]["session_clock"],engine_tick=p[2]["sample"]["tick"],
                        game_time=p[2]["game_time"],script_game_time=p[2]["sample"]["script_game_time"]) for p in published]))
                compare("input-engine-tick",tick,x["engine_tick"],y["engine_tick"])
                x={k:v for k,v in x.items() if k!="frame_skipped"}
            if phase=="end" and "session_clock" in x:
                delayed.append(tick)
                observed=[r["session_clock"] for r in pairs[tick]] if tick in pairs else MISSING
                compare("delayed-end-vs-commit-publication",tick,[x["session_clock"]]*3,observed)
                x={k:v for k,v in x.items() if k!="session_clock"}
            if phase in ("hit-check","collision"):
                checks[phase+"/world"]+=1
                try:
                    delta=boxes(phase,x,y)
                    if delta:issues.setdefault(phase+"/world",dict(tick=tick,**delta))
                except (ValueError,KeyError,TypeError) as exc:
                    issues.setdefault(phase+"/unavailable",dict(tick=tick,reason=str(exc)))
                if phase=="collision":compare("contacts",tick,x["resolved_contacts"],y["resolved_contacts"])
            else:compare(phase,tick,x,y)
    compare("delayed-ticks",None,split,delayed)
    return dict(verdict="difference" if issues else "pass",checked=dict(checks),first=issues,clock_sites=clocks,
                reference_only_end_clocks=delayed,precision=WORLD_BOX_PRECISION,controls="see controller readback mutations")


STARTUP="reference/match.lua"
WIN_PREFIX="for player = 1, 2 do setMatchWins(player, 2) end\n"
BASE_PREFIX="hook = { run = function(...) end }\n"


def verify_policy_change(old,new,gd):
    identity=dict(fixture_commit="84384f2930f03905fd019550e635ab5ad172566d",
                  fixture_tree="1c72ddeca418180eff84ed17ffb88ff0f597fd19")
    for policy in (old,new):
        need({key:value for key,value in policy.items() if key!="cases"}==identity and
             set(policy["cases"])==set(CASES),"Unexpected fixture policy identity")
    need(gd["references"]==old["cases"],"The candidate did not use the frozen build02 policy")
    def unchanged(row):
        fields={key:value for key,value in row.items() if key not in ("assets","compatibility_prefix")}
        fields["assets"]={key:value for key,value in row["assets"].items() if key!=STARTUP}
        return fields
    for name in CASES:
        a,b=old["cases"][name],new["cases"][name]
        need(unchanged(a)==unchanged(b) and a["compatibility_prefix"]==BASE_PREFIX and
             b["compatibility_prefix"]==BASE_PREFIX+WIN_PREFIX and a["assets"][STARTUP]!=b["assets"][STARTUP],
             "Unapproved fixture policy change "+name)


def verify_startup(name,old,new,roots):
    for suffix in ("","-off"):
        go_path=roots[0]/(name+suffix)/"game"/STARTUP
        gd_path=roots[1]/(name+suffix)/"game"/STARTUP
        authored=bound_bytes(gd_path,old["original_match_lua_sha256"])
        old_payload=old["compatibility_prefix"].encode()+authored
        new_payload=new["compatibility_prefix"].encode()+authored
        need(hashlib.sha256(old_payload).hexdigest()==old["assets"][STARTUP] and
             bound_bytes(go_path,new["assets"][STARTUP])==new_payload,
             "The Go-only wins prefix does not reconstruct the retained fixture "+name+suffix)


def round_clock_report(clocks):
    segments=[]
    resets={"reference":[],"candidate":[]}
    previous={}
    for row in clocks:
        tick=row["tick"]
        rounds=[row["reference_round"],row["candidate_round"]]
        if not segments or rounds!=segments[-1]["rounds"]:
            segments.append(dict(rounds=rounds,start=tick,end=tick,first={},missing=[]))
        part=segments[-1]
        part["end"]=tick
        if None in rounds:
            part["missing"].append(tick)
            part["first"].setdefault("round-witness",dict(tick=tick,reference=row["reference_input"],candidate=row["candidate_input"]))
        elif rounds[0]!=rounds[1]:
            part["first"].setdefault("round-number",dict(tick=tick,reference=rounds[0],candidate=rounds[1]))
        for side in ("reference","candidate"):
            value=row[f"{side}_engine_tick"]
            if side in previous and value<previous[side]["engine_tick"]:
                resets[side].append(dict(before=previous[side],after=dict(tick=tick,engine_tick=value)))
            previous[side]=dict(tick=tick,engine_tick=value)
        for key in ("engine_tick","game_time"):
            a,b=row[f"reference_{key}"],row[f"candidate_{key}"]
            if a!=b:
                part["first"].setdefault(key,dict(tick=tick,reference=a,candidate=b))
        for phase in ("input","commit"):
            a,b=row[f"reference_{phase}"],row[f"candidate_{phase}"]
            if len(a)!=1 or len(b)!=1:
                part["missing"].append(tick)
                part["first"].setdefault(phase+"-site",dict(tick=tick,reference=a,candidate=b))
                continue
            for key in ("engine_tick","game_time","match_time","session_clock"):
                if a[0][key]!=b[0][key]:
                    part["first"].setdefault(phase+"/"+key,dict(tick=tick,reference=a[0][key],candidate=b[0][key]))

    for part in segments:
        part["missing"]=sorted(set(part["missing"]))
        part["verdict"]="missing-witness" if part["missing"] else "difference" if part["first"] else "pass"
    coverage=[part["rounds"] for part in segments]
    complete=coverage==[[1,1],[2,2]]
    differs=any(set(part["first"])-{"round-witness","input-site","commit-site"} for part in segments)
    verdict="difference" if differs else "missing-witness" if not complete or any(part["missing"] for part in segments) else "pass"
    return dict(verdict=verdict,segments=segments,round_coverage=coverage,engine_resets=resets)


def candidate_identity(doc,pins):
    identity=doc["candidate"]
    need(identity["candidate"]["sha256"]==pins["pin"] and identity["summary"]["sha256"]==pins["summary"] and
         identity["installation"]["sha256"]==pins["installation"] and
         identity["managed"]["Ikemen.Core.dll"]["sha256"]==pins["core"] and
         identity["commit"]==pins["commit"] and identity["tree"]==pins["tree"] and
         Path(identity["candidate"]["path"]).parent.parent.name==pins["product"],"Wrong candidate identity")


CONFIG="reference/config.ini"


def final_candidate_config(folder,record):
    manifest_path=folder/"final-content.json"
    fact=record["final-content.json"]
    manifest_bytes=bound_bytes(manifest_path,fact["sha256"])
    need(Path(fact["path"])==manifest_path and len(manifest_bytes)==fact["bytes"],
         "Final content receipt does not identify the retained manifest: "+str(folder))
    manifest=json.loads(manifest_bytes)
    config=bound_bytes(folder/"game"/CONFIG,manifest[CONFIG])
    return manifest,config,dict(manifest_sha256=fact["sha256"],config_sha256=manifest[CONFIG])


def counter_closure(name,old_gd,new_gd,old_base,new_base,policy,clock_sites,previous_case):
    old_rows,new_rows=None,None
    initial_config_sha=policy["assets"][CONFIG]
    initial_config=ROOT.parent/"r24inheritbuild02"/"fixtures"/name/CONFIG
    bound_bytes(initial_config,initial_config_sha)
    config_evidence={}
    for enabled in (True,False):
        label=name if enabled else name+"-off"
        old,new=old_gd["cases"][label],new_gd["cases"][label]
        keys=("initial_sha256","scenario_sha256","original_scene_sha256","arguments","seed","sampling")
        need(all(old[k]==new[k] for k in keys),"Candidate input or initial manifest drift: "+label)
        left,old_side,old_init=load_case(old_base/label,old,False,enabled,policy)
        right,new_side,new_init=load_case(new_base/label,new,False,enabled,policy)
        need(old_init==new_init,"Candidate initial assets or configuration drift: "+label)
        need(old_init[CONFIG]==new_init[CONFIG]==initial_config_sha,"Candidate initial configuration drift: "+label)
        old_manifest,old_config,old_fact=final_candidate_config(old_base/label,old)
        new_manifest,new_config,new_fact=final_candidate_config(new_base/label,new)
        config_evidence[label]=dict(initial_config_sha256=initial_config_sha,
            initial_manifest_sha256=old["initial_sha256"],reference=old_fact,candidate=new_fact)
        if old_fact!=new_fact or old_manifest!=new_manifest or old_config!=new_config:
            return dict(verdict="difference",location=label,configuration=config_evidence,
                        first_final_content_difference=difference(old_manifest,new_manifest))
        if left!=right or old["trace_sha256"]!=new["trace_sha256"]:
            return dict(verdict="difference",location=label,configuration=config_evidence,
                        first_public_difference=difference(left,right),trace_sha256=dict(before=old["trace_sha256"],after=new["trace_sha256"]))
        if enabled:
            old_rows,new_rows=old_side,new_side
    old_gap=previous_case["capture_recheck"]["candidate"]["issues"].get("command-consumption")
    boundary=next((row for row in clock_sites if row["candidate_round"]==2),None)
    if not old_gap or boundary is None or len(boundary["candidate_input"])!=1:
        return dict(verdict="missing-witness",old_gap=old_gap,round_entry=boundary,configuration=config_evidence)
    first_input=boundary["candidate_input"][0]
    pass_index=first_input["pass_index"]
    need(old_gap["p"]==pass_index,"Prior counter gap is not at the independently observed round boundary")
    before=[row for row in old_rows if row["pass"]==pass_index]
    after=[row for row in new_rows if row["pass"]==pass_index]
    need(before and after,"Missing round-entry pass")
    findings={}
    def check(label,wanted,observed,where):
        delta=difference(wanted,observed)
        if delta:findings.setdefault(label,dict(where=where,**delta))
    visible={}
    offsets={}
    for actor in ("player1","player2"):
        fields=("command_updates","command_samples")
        old_initial,old_final=(row["consumption"][actor] for row in (before[0],before[-1]))
        new_initial,new_final=(row["consumption"][actor] for row in (after[0],after[-1]))
        check(actor+"/old-updates",0,old_final["command_updates"]-old_initial["command_updates"],pass_index)
        check(actor+"/new-updates",1,new_final["command_updates"]-new_initial["command_updates"],pass_index)
        offsets[actor]={key:new_final[key]-old_final[key] for key in fields}
        visible[actor]=dict(before=[old_initial,old_final],after=[new_initial,new_final])
    for i,(old,new) in enumerate(zip_longest(old_rows,new_rows)):
        if old is None or new is None:
            check("phase-length",len(old_rows),len(new_rows),i)
            continue
        check("phase-state",{k:v for k,v in old.items() if k!="consumption"},
              {k:v for k,v in new.items() if k!="consumption"},i)
        expected=deepcopy(old["consumption"])
        if old["seq"]>=first_input["seq"]:
            for actor,changes in offsets.items():
                for key,value in changes.items():expected[actor][key]+=value
        check("counter-offset",expected,new["consumption"],i)
    return dict(verdict="difference" if findings else "pass",round_entry=first_input,old_gap=old_gap,
                counter_witnesses=visible,expected_offsets=offsets,first=findings,configuration=config_evidence)


def pair(name,go,gd,new_policy,old_policy,roots,old_gd,old_base,previous_case):
    loaded=[]
    sources=[]
    verify_startup(name,old_policy,new_policy,roots)
    for source,doc,base,policy in zip((True,False),(go,gd),roots,(new_policy,old_policy),strict=True):
        record=doc["cases"][name]
        off=doc["cases"][name+"-off"]
        trace,phases,init=load_case(base/name,record,source,True,policy)
        off_trace,_,off_init=load_case(base/(name+"-off"),off,source,False,policy)
        need(init==off_init and record["scenario_sha256"]==off["scenario_sha256"],"Toggle input drift")
        sources.append(dict(folder=str(base/name),pid=record["process"]["pid"],off_pid=off["process"]["pid"],
            trace=record["trace_sha256"],off_trace=off["trace_sha256"],phases=record["phases_sha256"],
            switch=record["trace_sha256"]==off["trace_sha256"] and trace==off_trace))
        loaded.append((trace,phases,init))
    (a,x,one),(b,y,two)=loaded
    # The P1 path and registered startup file are different by construction.
    def normalized(path):
        return path.replace("chars/hit-confirm/","chars/reference-walker/").replace("/robot.def","/reference-walker.def")
    need({k:v for k,v in one.items() if k!="reference/match.lua"}==
         {normalized(k):v for k,v in two.items() if k!="reference/match.lua"},"Different fixture content")
    payload=script(*name.rsplit("-",1)).encode()
    signature=hashlib.sha256(payload).hexdigest()
    for base,index,hero in ((roots[0],one,"reference-walker"),(roots[1],two,"hit-confirm")):
        for suffix in ("","-off"):
            game=base/(name+suffix)/"game"
            for fighter in (hero,"receiver"):
                key=f"chars/{fighter}/subjects.zss"
                file=game/key
                need(file.resolve(strict=True)==file and index[key]==signature and file.read_bytes()==payload,
                     "Different authored script "+str(file))
                definition=f"chars/{fighter}/"+("robot.def" if fighter=="hit-confirm" else "reference-walker.def")
                fn=game/definition
                need(fn.resolve(strict=True)==fn and hashlib.sha256(fn.read_bytes()).hexdigest()==index[definition] and
                     b"st1 = subjects.zss" in fn.read_bytes(),"Missing actor binding")
    r=x["rows"]
    roots_only=check_roots(r,y)
    callbacks=measure(name,r,y)
    tape=raw(roots[0]/name/"scenario.json",new_policy["scenario_sha256"])
    need(tape==scene(name),"Unexpected authored request")
    limit=tape["limits"]["battle"]
    go_lines=[event["text"] for event in x["auxiliary"] if event["event"]=="script-print"]
    raw_print=[e for e in x["auxiliary"] if e["event"]=="script-print" and "[inherit]" in e["text"]]
    go_markers=markers(go_lines)
    annotation=difference([r["game_time"] for r in raw_print],[marker[2] for marker in go_markers])
    reference_visits,candidate_visits=round_visits(go_markers,raw_print,y)
    reference_sites=group_sites(r,reference_visits)
    candidate_sites=group_sites(y,candidate_visits)
    main=compare_traces(name,a,b,y,limit,reference_sites,candidate_sites)
    round_clocks=round_clock_report(main["clock_sites"])
    expected_inputs={row["tick"]:row["players"] for row in tape["input"] if row["domain"]=="battle"}
    captures={}
    for side,doc,rows,visits,sites,original in (("reference",go,r,reference_visits,reference_sites,True),
                                              ("candidate",gd,y,candidate_visits,candidate_sites,False)):
        _,rounds,grouped=sites
        capture=capture_recheck(rows,rounds,grouped,original,main["clock_sites"],expected_inputs)
        capture["controls"]=commit_controls(rows,visits,rounds,grouped,clock_site,not original)
        legacy=doc["cases"][name]["measurement"]["issues"]
        replacements={"phase-order":"phase-order","logic-order":"phase-order","tick-order":"clock-progression",
                      "input":"input-readback","cursor":"candidate-cursors"}
        legacy_tags={item["field"] for item in legacy} if original else legacy.keys()
        capture["legacy_issues"]=legacy
        capture["legacy_classification"]={tag:("superseded-single-round-index" if tag in replacements and
            not {"round-marker","commit-anchor","input-anchor",replacements[tag]}.intersection(capture["issues"]) and
            (tag!="cursor" or "candidate-cursors" not in main["first"]) else "unresolved") for tag in sorted(legacy_tags)}
        capture["verdict"]=("difference" if capture["issues"] or "unresolved" in capture["legacy_classification"].values()
                            else "missing-witness" if "missing" in capture["controls"] else "pass")
        captures[side]=capture
    gd_lines=[]
    for suffix in ("","-off"):
        folder=roots[1]/(name+suffix)
        record=gd["cases"][name+suffix]
        log=(folder/"console.log").read_bytes()
        need(hashlib.sha256(log).hexdigest()==record["console.log"]["sha256"],"Console drift")
        gd_lines.append(log.decode("utf8","replace").splitlines())
    errors={}
    def check(ok,label,key):
        if not ok: errors.setdefault(label,key)
    gd_markers=markers(gd_lines[0])
    check(annotation is None,"script-annotation-clock",annotation)
    check(gd_markers==markers(gd_lines[1]),"script-switch",name)
    check(one[STARTUP]==new_policy["assets"][STARTUP] and
          two[STARTUP]==old_policy["original_match_lua_sha256"],"startup",name)
    witnesses=[]
    for side, trace, lines, sidecar, readings in (("go",a,go_lines,x["auxiliary"],go_markers),
                                                 ("gd",b,gd_lines[0],y,gd_markers)):
        try:
            witnesses.append(sample(name,trace,lines,sidecar,side=="go"))
        except (ValueError,TypeError,KeyError,IndexError) as exc:
            witnesses.append(dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=readings,draws=[],gaps=[dict(side=side,error=f"{type(exc).__name__}: {exc}",markers=len(readings))]))
    reference=go_markers
    mutations={}
    for j in (2,3,4) if reference else ():
        changed=deepcopy(reference)
        changed[0][j]=str(changed[0][j])+"-mutated"
        mutations[str(j)]=difference(reference,changed)
        check(mutations[str(j)] and mutations[str(j)]["field"]==f"/0/{j}","changed-"+str(j),name)
    mutations["drop-sample"]=difference(reference,reference[1:])
    check(bool(mutations["drop-sample"]),"drop-sample",name)
    # The scheduler has an unfiltered interpolation fraction, whereas Go forces 1
    # when interpolation is disabled. Retain both raw quantities.
    raw_progress={field:n for field,n in callbacks["differences"].items() if field.endswith("/interpolation")}
    common={field:n for field,n in callbacks["differences"].items() if field not in raw_progress}
    witness_change=difference(*witnesses)
    marker_change=difference(go_markers,gd_markers)
    verdicts=dict(main=main["verdict"],roots=roots_only["verdict"],round_clocks=round_clocks["verdict"],
        phases="difference" if common or callbacks["first_core_order"] else "pass",
        switches="pass" if all(row["switch"] for row in sources) else "difference",
        witnesses="missing-witness" if any(w["gaps"] for w in witnesses) else "difference" if witness_change else "pass",
        consumption_and_controls="difference" if errors else "pass",
        capture="difference" if any(c["verdict"]=="difference" for c in captures.values()) else
                "missing-witness" if any(c["verdict"]=="missing-witness" for c in captures.values()) else "pass")
    closure=counter_closure(name,old_gd,gd,old_base,roots[1],old_policy,main["clock_sites"],previous_case)
    verdicts["counter_closure"]=closure["verdict"]
    detail=dict(name=name,script_sha256=signature,counter_closure=closure,verdicts=verdicts,sources=sources,root_projection=roots_only,callbacks=callbacks,
        main=main,round_clocks=round_clocks,capture_recheck=captures,errors=errors,witnesses=witnesses,controls=mutations,first_witness_difference=witness_change,first_raw_marker_difference=marker_change,
        original_issues=go["cases"][name]["measurement"]["issues"],
        candidate_issues=gd["cases"][name]["measurement"]["issues"],raw_interpolation=raw_progress)
    write(name+".json",detail)
    return dict(script_sha256=signature,verdicts=verdicts,counter_closure=closure,errors=errors,primary=main["first"],root_first=roots_only["first"],
        witnesses=witnesses,round_clocks=round_clocks,
        capture_recheck={side:{key:row[key] for key in ("issues","legacy_classification","controls","verdict")}
                         for side,row in captures.items()},controls=mutations,first_witness_difference=witness_change,first_raw_marker_difference=marker_change,
        issues=[detail["original_issues"],detail["candidate_issues"]],phase_first=callbacks["first"],
        receipt=hashlib.sha256((OUT/(name+".json")).read_bytes()).hexdigest())


def main():
    cfg=json.loads((ROOT/"approved.json").read_bytes())
    need(sys.platform=="win32" and ROOT==Path.cwd()==Path(os.environ["PI_JOB_ROOT"]) and (ROOT/"start.lock").is_file()
         and ROOT.name==cfg["job"],"Wrong Windows job")
    OUT.mkdir()
    report=dict(cases={},failures={},verdict="incomplete",scope="Read-only R24 round-entry counter repair and cross-round inheritance evidence",release_eligible=False,inputs=cfg,
                started=datetime.now(timezone.utc).isoformat())
    code=2
    try:
        budget()
        need(all(isinstance(cfg.get(key),str) and re.fullmatch(r"[0-9a-f]{64}",cfg[key])
                 for key in ("build","policy","exe","imports","go")),"Build03 and Go02 require independent finalized pins")
        bases=[ROOT.parent/f/"evidence" for f in ("r24inheritgo02","r24inheritgd02")]
        old_base=ROOT.parent/"r24inheritgd01/evidence"
        old_pins=cfg["old_candidate"]
        old_gd=raw(old_base/"summary.json",old_pins["gd"])
        go=raw(bases[0]/"summary.json",cfg["go"])
        gd=raw(bases[1]/"summary.json",cfg["gd"])
        need(cfg["product"]=="export36" and cfg["pin"]!=old_pins["pin"] and cfg["core"]!=old_pins["core"],
             "The fix replay requires the new candidate")
        old_root=ROOT.parent/"r24inheritbuild02"
        new_root=ROOT.parent/"r24inheritbuild03"
        old_build=raw(old_root/"summary.json",cfg["old_build"])
        new_build=raw(new_root/"summary.json",cfg["build"])
        old_policy=raw(old_root/"fight-policy.json",cfg["old_policy"])
        new_policy=raw(new_root/"fight-policy.json",cfg["policy"])
        raw(new_root/"pe.json",cfg["imports"])
        verify_policy_change(old_policy,new_policy,gd)
        need(old_build["passed"] is True and old_build["policy_sha256"]==cfg["old_policy"] and
             new_build["passed"] is True and new_build["step"]=="static-audit" and new_build["execution"]=="no game runs" and
             new_build["audit"]["blocked"]==[] and new_build["audit"]["imports_sha256"]==go["imports"]["sha256"]==cfg["imports"] and
             new_build["runtime"][EXE]==go["runtime"][EXE]==cfg["exe"] and
             new_build["policy_sha256"]==go["policy"]["sha256"]==cfg["policy"] and go["build"]["sha256"]==cfg["build"] and
             new_build["fixture_source"]==old_build["fixture_source"] and
             new_build["reconstruction_sha256"]==old_build["reconstruction_sha256"]==gd["sources"]["inherit_matrix.py"],
             "Unverified Go-only rebuild")
        candidate_identity(gd,cfg)
        candidate_identity(old_gd,old_pins)
        need(old_gd["references"]==gd["references"] and old_gd["sources"]==gd["sources"],"Candidate fixture policy drift")
        need(all(set(receipt["cases"])=={name+suffix for name in CASES for suffix in ("","-off")}
                 for receipt in (go,gd,old_gd)),"Capture inventory drift")
        previous=raw(ROOT.parent/"r24inheritpair02/evidence/summary.json",cfg["prior_pair02"])
        need(previous["inputs"]["gd"]==old_pins["gd"] and previous["inputs"]["go"]==cfg["old_go"] and
             previous["inputs"]["build"]==cfg["old_build"] and previous["inputs"]["policy"]==cfg["old_policy"] and
             previous["inputs"]["previous"]==cfg["previous"] and set(previous["cases"])|set(previous["failures"])==set(CASES),
             "Wrong prior diagnosis")
        pair03=raw(ROOT.parent/"r24inheritpair03/evidence/summary.json",cfg["prior_pair03"])
        old_inputs={**{key:value for key,value in cfg.items() if key not in ("prior_pair04","prior_pair05","old_candidate")},
                    **old_pins,"job":"r24inheritpair04"}
        expected_inputs={**{key:value for key,value in old_inputs.items() if key!="prior_pair03"},"job":"r24inheritpair03"}
        need(pair03["inputs"]==expected_inputs,"Wrong prior pair03 receipt")
        pair04=raw(ROOT.parent/"r24inheritpair04/evidence/summary.json",cfg["prior_pair04"])
        need(pair04["inputs"]==old_inputs and set(pair04["cases"])==set(CASES),"Wrong prior pair04 receipt")
        report["prior_pair04"]=dict(verdict=pair04["verdict"],failures=pair04["failures"],capture_gaps=pair04["capture_gaps"],
            totals=pair04["totals"],cases={name:{key:row[key] for key in ("verdicts","issues","capture_recheck","round_clocks","primary")}
                                       for name,row in pair04["cases"].items()})
        pair05=raw(ROOT.parent/"r24inheritpair05/evidence/summary.json",cfg["prior_pair05"])
        pair05_inputs={**{key:value for key,value in cfg.items() if key!="prior_pair05"},"job":"r24inheritpair05"}
        need(pair05["inputs"]==pair05_inputs,"Wrong prior pair05 receipt")
        report["prior_pair05"]=dict(verdict=pair05["verdict"],failures=pair05["failures"])
        report["prior_pair02"]=previous
        report["capture_gaps"]=dict(original_failures=go["failures"],original_not_run=go["not_run"],
                                    candidate_failures=gd.get("failures",[]))
        report["outside_scope"]=dict(candidate_declared=gd["missing"],prior_candidate_declared=old_gd["missing"])
        for name in CASES:
            try:report["cases"][name]=pair(name,go,gd,new_policy["cases"][name],old_policy["cases"][name],bases,
                                          old_gd,old_base,pair04["cases"][name])
            except Exception as exc:report["failures"][name]=f"{type(exc).__name__}: {exc}"
        budget()
        report["effects"]={}
        checks=Counter(v for item in report["cases"].values() for v in item["verdicts"].values())
        report["totals"]=dict(checks)
        report["passing"]=[n for n,c in report["cases"].items() if set(c["verdicts"].values())=={"pass"}]
        if len(report["cases"])==len(CASES) and not checks["missing-witness"]:
            report["effects"]=assess(report["cases"])
        for item in report["cases"].values():
            for w in item["witnesses"]:
                w["markers"]=len(w.pop("script"))
                w["submitted"]=len(w.pop("draws"))
        report["ticks_passed"]=sum(report["cases"][n]["witnesses"][0]["ticks"] for n in report["passing"])
        if not report["failures"]:
            unresolved=not report["effects"] or bool(report["effects"].get("issues")) or any(report["capture_gaps"].values())
            code=1 if checks["difference"] else 2 if checks["missing-witness"] or unresolved else 0
            report["verdict"]=["paired-scope-pass","difference","missing-witness"][code]
    except Exception as exc:
        report["failure"]=f"{type(exc).__name__}: {exc}"
    finally:
        report["ended"]=datetime.now(timezone.utc).isoformat()
        write("summary.json",report)
        print(report["verdict"],report["failures"],report.get("failure"),flush=True)
    return code

if __name__=="__main__":
    sys.exit(main())
