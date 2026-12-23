"""Observe battle text lifetimes, background controller timing, effects and silent command packets."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS={
    "stage":[(6,"ModifyStageBG","id: 66; delta.x: 3.25;","StageBGVar(66,0,delta.x)"),
             (9,"ModifyBGCtrl","id: 71; x: 4.5;","StageBGVar(66,0,velocity.x)")],
    "caption":[(6,"Text",'id: 7; text: "Seven"; removetime: -1;',"NumText(7)"),
               (9,"RemoveText","id: 7;","NumText(7)")],
    "expiry":[(7,"ModifyText",'id: 7; text: "Two"; removetime: 2;',"NumText(7)")],
    "dust":[(7,"MakeDust","pos: 7,0; spacing: 1;","NumExplod")],
    "anim":[(7,"GameMakeAnim","value: S20; pos: 3,-4;","NumExplod(0)")],
    "sound":[(6,"PlaySnd","value: 3,0; channel: (Var(34) := 1); freqmul: (Var(35) := 1); priority: (Var(35) := Var(35)*10+2); loop: 1;","Var(35)"),
             (8,"ModifySnd","channel: (Var(36) := 1); freqmul: (Var(37) := 2);","Var(36)"),
             (10,"SndPan","channel: (Var(38) := 1); abspan: (Var(39) := 23);","Var(38)"),
             (12,"StopSnd","channel: (Var(40) := 1);","Var(40)")],
    "music":[(6,"PlayBGM",'bgm: ""; volume: 37; loop: (Var(36) := BgmVar(volume)); freqmul: (Var(35) := Var(35)*10+2); loopcount: (Var(35) := 1);',"BgmVar(volume)"),
             (9,"ModifyBGM","position: (Var(37) := 7); freqmul: (Var(38) := 1);","Var(37)")],
}
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)
STAGE=b"""
[BG Probe]
type = normal
spriteno = 0,0
id = 66
start = 20,8
delta = 0.5,0.75
velocity = 1,2
[BGCtrlDef Probe]
ctrlid = 66
looptime = 4
[BGCtrl Set]
type = VelSet
time = 0,3,-1
x = 2
sctrlid = 71
"""


def script(group,arm):
    out=["[Statedef -4]"]
    def emit(t,src,guard=""):
        out.append(f"if !IsHelper && PlayerNo = 1 && GameTime = {t}"+guard+" { "+src+" }")
    if group in ("caption","expiry"):
        emit(5,'Text { id: 8; text: "Other"; removetime: -1; }')
    if group=="expiry":emit(6,'Text { id: 7; text: "Seven"; removetime: -1; }')
    details="NumExplod, NumExplod(0), Pos X, Pos Y, StateNo, Life, GameTime"
    if group=="stage":
        details="StageTime, StageBGVar(66,0,delta.x), StageBGVar(66,0,delta.y), StageBGVar(66,0,pos.x), StageBGVar(66,0,pos.y), StageBGVar(66,0,velocity.x), StageBGVar(66,0,velocity.y)"
    if group in ("caption","expiry"):
        details="NumText(7), NumText(8), NumText, (P2, NumText), (P2, NumText(7)), StateNo, GameTime"
    if group=="sound":details="Var(34), Var(35), Var(36), Var(37), Var(38), Var(39), SoundVar(1,isplaying)"
    if group=="music":details="Var(35), Var(36), Var(37), Var(38), BgmVar(volume), StateNo, GameTime"
    for t,kind,fields,probe in GROUPS[group]:
        def read(tick,phase):
            label=f"[surface] {kind} {phase} %d %d %d"+" %v"*8
            emit(tick,'PrintToConsole { text: "'+label+'"; params: GameTime, PlayerNo, ID, '+probe+', '+details+'; }')
        read(t,"before")
        if arm!="deleted":emit(t,kind+" { "+fields+" }"," && 0" if arm=="false" else "")
        read(t,"after")
        for tick in range(t+1,17):read(tick,"next")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23surface-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[],
        limits=dict(battle=16,ui=0),prevent_frame_skip=True,observe_helpers=True,observe_damage=True,observe_environment_color=True)


def prepare(game,mode,bundle):
    if mode not in CASES: raise ValueError("Invalid arm")
    with ZipFile(bundle) as z:
        source={k.removeprefix("tools/ikemen-reference/"):z.read(k) for k in z.namelist() if not k.endswith("/")}
    data={k.removeprefix("fixture/"):v for k,v in source.items() if k.startswith("fixture/")}
    home="chars/reference-walker/"
    def add(key,old,new):
        if data[key].count(old)!=1: raise ValueError("Wrong input "+key)
        data[key]=data[key].replace(old,new)
    group,control=mode.split("-")
    language="zss"
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(group,control).encode()
    if group=="stage":data["stages/reference-flat.def"]+=STAGE
    add("stages/reference-flat.def",b"p1startx = -60",b"p1startx = -18")
    add("stages/reference-flat.def",b"p2startx = 60",b"p2startx = 18")
    data["reference/config.ini"]+=b"\n[Debug]\nConsoleRows = 512\n"
    for k,v in list(data.items()):
        if k.startswith(home):data[k.replace(home,"chars/receiver/")]=v
    lua="reference/match.lua"
    add(lua,b"for player = 1, 2 do",b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    add(lua,b"selectChar(player, 0, 1)",b"selectChar(player, player - 1, 1)")
    for k,v in data.items():
        file=game/k
        file.parent.mkdir(parents=True,exist_ok=True)
        with file.open("xb") as out:out.write(v if k.endswith(".sff") else v.replace(b"\r\n",b"\n"))
    return scene(mode)
