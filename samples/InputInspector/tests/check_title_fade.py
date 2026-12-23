"""Standalone R05 public-trace regression. No engine or product-source imports."""
import argparse
import json
from pathlib import Path

# Default menu order validated against the original script and theme in
# tools/verify_cpu_title_repeat.py (no active StoryMode in stock select.def).
ROOT_ITEMS = ["menuarcade","menuversus","menunetwork","menupractice","menumission","menuwatch","options","exit"]
CASES = {
    "boundary": (1880, {1859:2,1860:8,1861:2,1862:8,1863:2}),
    "hold-release": (300, {t:2 for t in range(246,285)}),
    "early-held": (256, {**{t:2 for t in range(207,224)},231:8}),
    "confirm-once": (276, {t:16 for t in range(246,260)}),
    "welcome-guard": (265, {242:16,243:2,250:2}),
}

def scenario(name,base):
    stop,keys = CASES[name]
    return dict(base,id="title-nav-"+name,stop={"domain":"ui","tick":stop},
                input=[dict(domain="ui",tick=t,players=[bits,0]) for t,bits in sorted(keys.items())])

def require(ok,message):
    if not ok:
        raise ValueError(message)

def observe(name,document,tape):
    stop,keys = CASES[name]
    require(tape["input"]==[dict(domain="ui",tick=t,players=[bits,0]) for t,bits in sorted(keys.items())]
            and tape["stop"]=={"domain":"ui","tick":stop} and tape["ui_from_startup"] and
            tape["seed"]==22 and tape["arguments"]==["-nojoy","-nosound"] and tape["entry"]=="game" and
            tape["prevent_frame_skip"], "Wrong fixed input")
    require(document["schema"]==1 and document["completion"]=="complete","Incomplete trace")
    ui,end = {},{}
    for row in document["observations"]:
        if row["domain"]!="ui" or row["phase"] not in ("input","end"):
            continue
        t = row["tick"]
        dest = ui if row["phase"]=="input" else end
        require(t not in dest, f"Duplicate UI record at {t}")
        dest[t] = row["values"]
    require(set(ui)==set(end)==set(range(stop+1)), "Missing UI refresh")
    for t in range(stop+1):
        require(ui[t].get("input")==[keys.get(t,0),0], f"Input differs at {t}")
    def ticks(stage):
        return [t for t in range(stop+1) if end[t].get("stage")==stage]
    title,rank = ticks("title"),ticks("ranking")
    require(title, "Title never reached")
    start = title[0]
    actual = {t:ui[t].get("selected") if ui[t].get("stage")=="title" else ui[t].get("stage") for t in ui}
    def point(t):
        return dict(tick=t,input=ui[t],end_stage=end[t].get("stage"),session_clock=end[t].get("session_clock"),
                    frame_counter=end[t].get("frame_counter"))
    result = dict(first_title=start,loading=ticks("loading"),rank_ticks=len(rank),actual_buttons=keys,
                  first_difference=None,checks={})
    def check(label,ok):
        result["checks"][label] = bool(ok)
    def expect(t,value):
        if actual[t]!=value and result["first_difference"] is None:
            result["first_difference"] = dict(tick=t,expected=value,actual=actual[t],previous=point(t-1),current=point(t))
    if name=="boundary":
        require(len(rank)==410 and rank==list(range(rank[0],rank[-1]+1)), "Missing 410-tick read-only table")
        back = rank[-1]+1
        require(back in title and all(t in title for t in range(back,stop+1)), "Not a direct title return")
        last = back+9
        require({last-1,last,last+1}<=keys.keys(), "Input window did not straddle the observed transition")
        result.update(return_to_title=back,last_fade=last,rank_end=rank[-1],rank_start=rank[0])
        moves=[t+1 for t in keys if t>=last]
        first = next((t for t in range(back,stop+1) if actual[t]=="menuversus"),None)
        result.update(first_vs=first,first_vs_relative=None if first is None else first-back)
        check("no_early_move",all(actual[t]=="menuarcade" for t in range(back,last+1)))
        check("next_after_last_fade",first==last+1)
        check("later_direction_works",any(actual[t]!=actual[t-1] for t in range(last+2,max(keys)+2)))
        check("release_stable",len({actual[t] for t in range(max(keys)+1,stop+1)})==1)
        for t in range(back,stop+1):
            expect(t,ROOT_ITEMS[sum(x<=t for x in moves)])
        low = rank[-1]
    else:
        low = start+1
        require(200<=start<220, "Startup outside the fixed controls")
        if name=="hold-release":
            # Original input decisions at 246, 276, 280, 284 are visible on the next input refresh.
            for t in range(240,stop+1):
                expect(t,ROOT_ITEMS[sum(x<=t for x in (247,277,281,285))])
            check("released_no_more_moves",len({actual[t] for t in range(285,stop+1)})==1)
        if name=="early-held":
            require(start<207<start+9<223, "Early hold did not cross fade interior")
            for t in range(207,stop+1):
                expect(t,"menuarcade" if t<232 else "menuversus")
        if name=="confirm-once":
            for t in range(240,stop+1):
                expect(t,"menuarcade" if t<=246 else "arcade")
            check("single_submenu",all(actual[t]=="arcade" for t in range(247,stop+1)))
        if name=="welcome-guard":
            check("welcome_observed",bool(ticks("info-box")) and actual[242]=="info-box")
            for t in range(243,stop+1):
                expect(t,"menuarcade" if t<251 else "menuversus")
            check("first_press_after_warning_ignored",actual[244]=="menuarcade")
    result["changes"]=[point(t) for t in range(low+1,stop+1) if actual[t]!=actual[t-1]]
    result["window"]=[point(t) for t in range(low,stop+1)]
    result["status"]="pass" if result["first_difference"] is None and all(result["checks"].values()) else "difference"
    return result

if __name__=="__main__":
    cli=argparse.ArgumentParser()
    cli.add_argument("folder",type=Path,help="One preserved case directory")
    args=cli.parse_args()
    def read(key):
        return json.loads((args.folder/key).read_bytes())
    data=observe(args.folder.name,read("trace.json"),read("scenario.json"))
    print(json.dumps(data,ensure_ascii=False,indent=2))
    raise SystemExit(0 if data["status"]=="pass" else 1)
