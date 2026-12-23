"""Create or verify one isolated QuickVS debug fixture. This tool never starts the game."""
from pathlib import Path
import argparse
import hashlib
import json
import sys

ROOT=Path(__file__).resolve().parents[3]
sys.path.insert(0,str(ROOT/"samples/InputInspector"))
from prepare_duel import prepare

CASES=("local","keys-off","display-off","audit","switch-local","switch-display-off","switch-keys-off")
ARCHIVE="68bd9d69d1773b642754819c82e01e805112d66e8fa4d5d487d5697ef7eb1c32"


def need(ok,why):
    if not ok:raise ValueError(why)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


PROBE="""[Statedef -4]
if !IsHelper && TeamSide = 1 {
    PrintToConsole { text: "[rate] %.5f %d %.5f %d %d";
        params: DebugMode(Accel), TicksPerSecond, (P2, DebugMode(Accel)), (P2,TicksPerSecond), GameTime; }
}
"""


SWITCH="""[Statedef -4]
if !IsHelper && TeamSide = 1 {
    let own = DebugMode(ClsnDisplay) + 2 * DebugMode(WireframeDisplay) + 4 * DebugMode(DebugDisplay) + 8 * DebugMode(LifeBarHide) + 16 * DebugMode(RoundReset);
    let other = (P2, DebugMode(ClsnDisplay)) + 2 * (P2, DebugMode(WireframeDisplay)) + 4 * (P2, DebugMode(DebugDisplay)) + 8 * (P2, DebugMode(LifeBarHide)) + 16 * (P2, DebugMode(RoundReset));
    PrintToConsole { text: "[switch] %d %d %d"; params: GameTime, $own, $other; }
}
"""


def stage(game,name):
    need(digest(ROOT/"samples/SpriteDuel/content/duel.zip")==ARCHIVE,"Fixture drift")
    need(not game.exists() and game.name=="game","Expected a fresh game directory")
    prepare(game,sample_keys=False)
    marker=game/"rate-fixture.txt"
    with marker.open("x",encoding="ascii") as f:f.write("isolated-debug-acceleration-v1")
    use_switches=name.startswith("switch-")
    name=name.removeprefix("switch-")
    if use_switches:
        with (game/"switch-fixture.txt").open("x",encoding="ascii") as f:f.write("switches")
    cfg=game/"save/config.ini"
    text=cfg.read_text(encoding="utf8")
    if name=="audit":
        text=text.replace("Rollback.DesyncTestFrames = 0","Rollback.DesyncTestFrames = 2\nRollback.DesyncTest = 1\nRollback.DesyncTestAI = 1")
    text+=f"\nAllowDebugMode = {int(name!='display-off')}\nAllowDebugKeys = {int(name!='keys-off')}\nConsoleRows = 80\n"
    text+="".join(f"\n[Keys_P{i}]\nJoystick = 0\n" for i in range(1,5))
    cfg.write_text(text,encoding="utf8",newline="\n")
    actor=game/"chars/hit-confirm/robot.def"
    src=actor.read_text(encoding="utf8")
    need(src.count("st4 = round.cns")==1,"Wrong robot")
    actor.write_text(src.replace("st4 = round.cns","st4 = round.cns\nst5 = debug-live.zss"),encoding="utf8",newline="\n")
    with actor.with_name("debug-live.zss").open("x",encoding="utf8",newline="\n") as f:f.write(SWITCH if use_switches else PROBE)


def verify(folder,name):
    source=folder.parent/"summary.json"
    need(digest(source)=="5b234ec39e4a8550e8f61c884067a63bf53f5f84831492e625947326ad97bfbd","Expected the r22host02 receipt")
    report=json.loads(source.read_bytes())
    record=report["cases"][name]
    path=folder/"clock.json"
    need(record["passed"] and digest(path)==record["clock_sha256"],"Clock receipt")
    rows=json.loads(path.read_bytes())
    need(len(rows)==record["samples"] and {r["label"]:r for r in rows}==record["milestones"],"Lost samples")
    for key in ("console.log","godot.log","console.process.json"):
        need(digest(folder/key)==record[key]["sha256"],"Changed "+key)
    proc=json.loads((folder/"console.process.json").read_bytes())
    need(proc==record["process"] and proc["session_id"]==proc["exit"]==proc["after_exit"]["active"]==0 and
         proc["job_closed"],"Process")
    for key in ("console.log","godot.log"):
        lines=(folder/key).read_text(encoding="utf8",errors="replace").splitlines()
        if any("PASS debug acceleration" in line for line in lines):break
    else:raise ValueError("No success marker")
    marker="[host-switch] " if name.startswith("switch-") else "[clock] "
    need(rows==[json.loads(s.partition(marker)[2]) for s in lines if marker in s],"Clock log")
    if name=="audit":
        need(not rows and any("[rate-control] offline rollback" in l for l in lines),"Audit gate")
    elif name.startswith("switch-"):
        enabled={"switch-local":31,"switch-display-off":24,"switch-keys-off":7}[name]
        for row,mask in zip(rows,(0,0,1,3,7,15,13,12,4,0,0,16,0),strict=True):
            need(row["row"]==f'[switch] {row["previous"]} {mask&enabled} {mask&enabled}',row["label"])
    else:
        for key,row in record["milestones"].items():
            tag,speed,rate,other,hz,tick=row["line"].split()
            need(tag=="[rate]" and speed==other and hz==rate and int(tick)==row["now"]-1 and
                 row["now"]>row["first"] and abs(row["NextStep"]-int(rate)/60)<1e-6,key)
        if name=="local":
            need(record["milestones"]["floor-25"]["line"].split()[1:3]==["0.01000","1"],"Floor")
        if name!="keys-off":
            need(record["milestones"]["next-match"]["line"].split()[1]==
                 ("2.00000" if name=="local" else "1.00000"),"Carry")
    print(name,len(rows),digest(path))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action",choices=("prepare","verify"))
    parser.add_argument("case",choices=CASES)
    parser.add_argument("path",type=Path)
    args=parser.parse_args()
    if args.action=="prepare":stage(args.path,args.case)
    else:verify(args.path,args.case)
