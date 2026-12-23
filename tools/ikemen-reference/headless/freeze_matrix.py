"""One-shot writes on the first eligible actor visit. No sound file or device."""
from zipfile import ZipFile

GROUPS=("plain","hit","pause","super","mobile")
ARMS=("ignore","normal","mute","deleted")
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)
ATTACK="""StateTypeSet { movetype: A; }
ChangeAnim { value: 1831; elem: 1; }
HitDef { attr: S, NA; hitflag: MAF; guardflag: H; damage: 20,2; priority: 6,Hit;
    guard.dist: 140; pausetime: 3,3; ground.hittime: 18; ground.velocity: 0,0;
    air.velocity: 0,0; ground.type: High; sparkno: -1; hitsound: -1; guardsound: -1; }"""
AIR=b"""
[Begin Action 1831]
Clsn1Default: 1
Clsn1[0] = 8,-20,42,-1
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1
"""
REACT=b"""
[Statedef 5000]
type = S
movetype = H
physics = N
anim = 0
ctrl = 0

[Statedef 5008]
type = S
movetype = H
physics = N
anim = 0
ctrl = 0
"""


def script(group,arm):
    out=["[Statedef -4]"]
    def p1(guard,src,always=False):
        out.append(("ignoreHitPause " if always else "")+"if !IsHelper && PlayerNo = 1 && "+guard+" { "+src+" }")
    setup={
        "plain":"Var(42) := 0;",
        "hit":ATTACK,
        "pause":"Pause { time: 3; movetime: 0; }",
        "super":"SuperPause { time: 3; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1; }",
        "mobile":"Pause { time: 3; movetime: 3; }",
    }
    p1("GameTime = 7",setup[group])
    def read(site):
        p1("GameTime >= 5 && GameTime <= 16",'PrintToConsole { text: "[freeze] '+group+' '+site+' %d %d %d %v %v %v %v %v %v %v"; params: GameTime, PlayerNo, ID, Var(41), Var(42), BgmVar(volume), HitPauseTime, MoveHit, (P2, Life), Time; }',True)
    read("before")
    packet='Var(41) := GameTime; Var(42) := Var(42)+1; DisplayToClipboard { text: "ONE %d"; params: GameTime; } EnvColor { value: 21,82,123; time: 3; }'
    music='PlayBGM { bgm: ""; volume: 37; }'
    if arm=="mute":music='if 0 { '+music+' }'
    if arm=="deleted":music=''
    p1("GameTime >= 8 && Var(41) = 0",packet+music,arm!="normal")
    p1("GameTime = 14",'PlayBGM { bgm: ""; volume: 52; } DisplayToClipboard { text: "TWO %d"; params: GameTime; }')
    read("after")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r25freeze-"+mode,entry="engine",seed=783,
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
    data[home+"walker.air"]+=AIR
    data[home+"walker.cns"]+=REACT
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
