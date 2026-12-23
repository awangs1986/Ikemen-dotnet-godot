"""One common neutral collision, with scoped operations before and after contact."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS={
    "patch":[(7,1,"AttackDist","width: 13,5;","HitDefVar(guard.dist.width.front)"),
             (7,1,"ModifyHitDef","damage: 37,2;","HitDefVar(hitdamage)")],
    "attack":[(7,1,"AttackMulSet","value: 1.5;","AttackMul")],
    "defence":[(7,2,"DefenceMulSet","value: 2;","DefenceMul")],
    "allow":[(7,2,"HitBy","attr: A, SA; time: 5; slot: 0;","HitByAttr(S, NA)")],
    "deny":[(7,2,"NotHitBy","attr: S, NA; time: 5; slot: 0;","HitByAttr(S, NA)")],
    "replace":[(7,2,"HitOverride","attr: S, NA; time: 5; stateno: 5008;","StateNo")],
    "reverse":[(7,2,"ReversalDef","reversal.attr: S, NA; pausetime: 0,0; sparkno: -1; hitsound: -1;","(ReversalDefAttr = S, NA)")],
    "retune":[(7,2,"ModifyReversalDef","reversal.attr: S, NA;","(ReversalDefAttr = S, NA)")],
    "impact":[(10,1,"MoveHitReset","","MoveHit"),
              (10,2,"GetHitVarSet","xvel: -4; yvel: -2; fall.damage: 17; fall.envshake.time: 5; fall.envshake.ampl: 2;","GetHitVar(fall.damage)"),
              (11,2,"HitVelSet","x: 1; y: 1;","Vel X"),
              (12,2,"HitFallSet","value: 1; xvel: 3; yvel: -5;","GetHitVar(fall)"),
              (13,2,"HitFallVel","","Vel Y"),
              (14,2,"HitFallDamage","","Life"),
              (15,2,"FallEnvShake","","EnvShakeVar(time)")],
    "clip":[(7,2,"OverrideClsn","group: clsn2; index: 0; rect: -10,-64,10,-50;","ClsnVar(clsn2,0,top)")],
    "scale":[(7,1,"TransformClsn","scale: 0.25,1;","ClsnVar(clsn1,0,front)")],
}
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)
ATTACK="""StateTypeSet { movetype: A; }
ChangeAnim { value: 1831; elem: 1; }
HitDef { attr: S, NA; hitflag: MAF; guardflag: H; damage: 20,2; priority: 6,Hit;
    guard.dist: 140; pausetime: 0,0; ground.hittime: 18; ground.velocity: 0,0;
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
    def emit(t,slot,src,guard=""):
        out.append(f"if !IsHelper && PlayerNo = {slot} && GameTime = {t}"+guard+" { "+src+" }")
    emit(7,1,ATTACK)
    if group in ("reverse","retune"):
        emit(7,2,"StateTypeSet { movetype: A; } ChangeAnim { value: 1831; elem: 1; }")
    if group=="retune":
        emit(7,2,"ReversalDef { reversal.attr: C, SA; pausetime: 0,0; sparkno: -1; hitsound: -1; }")
    for t,slot,kind,fields,probe in GROUPS[group]:
        def read(tick,phase):
            label=f"[impact] {kind} {phase} %d %d %d %v %d %d %d %d %d %d"
            emit(tick,slot,'PrintToConsole { text: "'+label+'"; params: GameTime, PlayerNo, ID, '+probe+
                 ', StateNo, Life, (P2, Life), MoveHit, NumTarget, GetHitVar(hitcount); }')
        read(t,"before")
        if arm!="deleted":emit(t,slot,kind+" { "+fields+" }"," && 0" if arm=="false" else "")
        read(t,"after")
        read(t+1,"next")
    for t in (8,9,10,16):
        for slot in (1,2):
            emit(t,slot,'PrintToConsole { text: "[impact] result status %d %d %d %v %d %d %d %d %d %d"; params: GameTime, PlayerNo, ID, Vel X, StateNo, Life, (P2, Life), MoveHit, NumTarget, GetHitVar(hitcount); }')
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23impact-"+mode,entry="engine",seed=783,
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
