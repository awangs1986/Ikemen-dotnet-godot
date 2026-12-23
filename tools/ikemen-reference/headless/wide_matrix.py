"""Grouped Windows controller effects. Isolate every before/after/next marker and both controls."""
from zipfile import ZipFile

# Each operation has an independent setup at the same GT, one controller, one direct observation
# and a sibling readback. The next-tick sample precedes any setup for the next operation.
TARGET="TargetAdd { playerid: (P2, ID); }"
P2="redirectid: (P2, ID); "
GROUPS={
    "reset":[
        ('MapReset','exclude: "keep";','Map(r23)','Map(keep)','MapSet { map: "r23"; value: 17; } MapSet { map: "keep"; value: 22; }'),
        ("VarRangeSet","first: 21; last: 23; value: 19;","Var(21)","Var(23), Var(20), Var(24)","VarSet { v: 20; value: 11; } VarSet { v: 24; value: 27; }"),
        ("VarRandom","v: 30; range: 7,7;","Var(30)","Var(31)",""),
    ],
    "life":[
        ("LifeSet","value: 735;","Life","(P2, Life)",""),
        ("LifeAdd","value: -32; absolute: 1;","Life","(P2, Life)",""),
        ("PowerSet","value: 370;","Power","(P2, Power)",""),
        ("PowerAdd","value: 43;","Power","(P2, Power)",""),
        ("ModifyPlayer","powermax: 2300;","PowerMax","(P2, PowerMax)",""),
    ],
    "red":[
        ("RedLifeSet","value: 816;","RedLife","Life, (P2, RedLife)","LifeSet { value: 500; }"),
        ("RedLifeAdd","value: -41; absolute: 1;","RedLife","Life, (P2, RedLife)","RedLifeSet { value: 840; }"),
    ],
    "meters":[
        ("DizzyPointsSet","value: 371;","DizzyPoints","GuardPoints",""),
        ("DizzyPointsAdd","value: -17; absolute: 1;","DizzyPoints","GuardPoints",""),
        ("GuardPointsSet","value: 512;","GuardPoints","DizzyPoints",""),
        ("GuardPointsAdd","value: -31; absolute: 1;","GuardPoints","DizzyPoints",""),
        ("DizzySet","value: 1;","Dizzy","(P2, Dizzy)",""),
        ("GuardBreakSet","value: 1;","GuardBreak","(P2, GuardBreak)",""),
    ],
    "timers":[
        ("RoundTimeSet","value: 240;","TimeRemaining","(P2, TimeRemaining)",""),
        ("RoundTimeAdd","value: -15;","TimeRemaining","(P2, TimeRemaining)",""),
        ("ScoreAdd","value: 2.75;","Score","(P2, Score)",""),
    ],
    "state":[
        ("CtrlSet","value: 0;","Ctrl","(P2, Ctrl)",""),
        ("ChangeAnim","value: 20; elem: 2;","Anim","AnimElemNo(0), (P2, Anim)",""),
        ("StateTypeSet","statetype: C; movetype: A; physics: N;","(StateType = C)","(MoveType = A)",""),
        ("Turn","","Facing","(P2, Facing)",""),
    ],
    "target":[
        ("TargetAdd","playerid: (P2, ID);","NumTarget","(P2, NumTarget)",""),
        ("TargetFacing","value: 1;","(P2, Facing)","Facing",TARGET),
        ("TargetVelSet","x: 4; y: -3;","(P2, Vel X)","(P2, Vel Y), Vel X",TARGET),
        ("TargetVelAdd","x: 3; y: 1;","(P2, Vel X)","(P2, Vel Y), Vel X",TARGET),
        ("TargetDrop","","NumTarget","(P2, NumTarget)",TARGET),
    ],
    "targetlife":[
        ("TargetLifeAdd","value: -23; absolute: 1;","(P2, Life)","Life",TARGET),
        ("TargetPowerAdd","value: 78;","(P2, Power)","Power",TARGET),
        ("TargetScoreAdd","value: 3.25;","(P2, Score)","Score",TARGET),
        ("TargetRedLifeAdd","value: -30; absolute: 1;","(P2, RedLife)","RedLife",TARGET+" LifeSet { "+P2+"value: 550; } RedLifeSet { "+P2+"value: 930; }"),
        ("TargetDizzyPointsAdd","value: -11; absolute: 1;","(P2, DizzyPoints)","DizzyPoints",TARGET),
        ("TargetGuardPointsAdd","value: -15; absolute: 1;","(P2, GuardPoints)","GuardPoints",TARGET),
    ],
    "position":[
        ("PosSet","x: -45; y: -5;","Pos X","Pos Y, (P2, Pos X)",""),
        ("PosAdd","x: 5; y: -2;","Pos X","Pos Y, (P2, Pos X)",""),
        ("GroundLevelOffset","value: 7;","GroundLevel","Pos Y, (P2, GroundLevel)",""),
    ],
    "angles":[
        ("AngleSet","value: 15;","Angle","(P2, Angle)",""),
        ("AngleAdd","value: 22;","Angle","(P2, Angle)","AngleSet { value: -4; }"),
        ("AngleMul","value: -2;","Angle","(P2, Angle)","AngleSet { value: 9; }"),
        ("AngleDraw","value: 21; scale: 1.5,0.75;","Angle","(P2, Angle)",""),
    ],
    "misc":[
        ("HitAdd","value: 3;","HitCount","UniqHitCount, (P2, HitCount)",""),
        ("AssertSpecial","flag: Invisible;","IsAsserted(Invisible)","(P2, IsAsserted(Invisible))",""),
        ("EnvShake","time: 5; freq: 180; ampl: 2; dir: 15;","EnvShakeVar(time)","EnvShakeVar(freq), EnvShakeVar(ampl)",""),
    ],
    "objects":[
        ("Explod","id: 92; anim: 20; postype: p1; removetime: 12; bindtime: 2;","NumExplod(92)","(P2, NumExplod(92))",""),
        ("ModifyExplod","id: 93; sprpriority: 5;","ExplodVar(93,0,sprpriority)","NumExplod(93)","Explod { id: 93; anim: 20; postype: p1; removetime: 12; sprpriority: 2; }"),
        ("RemoveExplod","id: 94;","NumExplod(94)","NumExplod(93)","Explod { id: 94; anim: 20; postype: p1; removetime: 12; }"),
    ],
}
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ("active","false","deleted"))


def script(group,arm):
    lines=["[Statedef -4]"]
    def emit(when,src):
        lines.append("if !IsHelper && TeamSide = 1 && "+when+" { "+src+" }")
    def sample(tick,kind,phase,expr):
        count=1
        depth=0
        for ch in expr:
            if ch=="(":depth+=1
            if ch==")":depth-=1
            if ch=="," and depth==0:count+=1
        if depth:raise ValueError(expr)
        text=f"[wide] {kind} {phase} %d %d"+" %v"*count
        emit("GameTime = "+str(tick),'PrintToConsole { text: "'+text+'"; params: GameTime, ID, '+expr+'; }')
    for i,(kind,fields,read,peer,setup) in enumerate(GROUPS[group]):
        t=6+i
        at="GameTime = "+str(t)
        if setup:emit(at,setup)
        sample(t,kind,"before",read+", "+peer)
        if arm!="deleted":emit(at+(" && 0" if arm=="false" else " && 1"),kind+" { "+fields+" }")
        sample(t,kind,"after",read+", "+peer)
        sample(t+1,kind,"next",read+", "+peer)
    return "\n".join(lines)+"\n"


def scene(mode):
    return dict(schema=1,id="r23wide-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[],
        limits=dict(battle=16,ui=0),prevent_frame_skip=True,observe_helpers=True,observe_damage=True)


def prepare(game,mode,bundle):
    if mode not in CASES: raise ValueError("Invalid arm")
    with ZipFile(bundle) as z:
        source={k.removeprefix("tools/ikemen-reference/"):z.read(k) for k in z.namelist() if not k.endswith("/")}
    data={k.removeprefix("fixture/"):v for k,v in source.items() if k.startswith("fixture/")}
    home="chars/reference-walker/"
    def add(key,old,new):
        if data[key].count(old)!=1: raise ValueError("Wrong input "+key)
        data[key]=data[key].replace(old,new)
    language,control="zss",mode.split("-",1)[1]
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(mode.split("-")[0],control).encode()
    data["reference/config.ini"]+=b"\n[Debug]\nConsoleRows = 512\n"
    if mode.split("-")[0] in ("meters","red","targetlife"):
        add("reference/config.ini",b"[Options]",b"[Options]\nDizzy = 1\nGuardBreak = 1\nRedLife = 1")
        add("reference/match.lua",b'loadStart("pausemenu=false")',b'setFightScreenElements({ stunbar = true, guardbar = true, redlifebar = true })\nloadStart("pausemenu=false")')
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
