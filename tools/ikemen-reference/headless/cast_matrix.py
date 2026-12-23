"""Read the sprite requests, shadows, reflections and trails of the two actual actors."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
TRAIL="time: 11; length: 4; timegap: 1; framegap: 1; trans: add;"
GROUPS={
    "cast":[(6,"ModifyShadow","color: 7,13,25; intensity: 87; offset: 3,-6; xshear: 0.25;","Pos X"),
            (8,"ModifyReflection","redirectid: (P2, ID); color: 11,17,31; intensity: 117; offset: -5,4; xshear: -0.5;","(P2, Pos X)")],
    "trail":[(6,"AfterImage",TRAIL,"Pos X")],
    "shorten":[(9,"AfterImageTime","time: 1;","Pos X")],
    "quote":[(7,"VictoryQuote","value: 12;","ID"),
             (10,"VictoryQuote","redirectid: (P2, ID); value: 33;","(P2, ID)")],
    "invalid":[(7,"ChangeMovelist","value: (Var(36) := 777);","Var(36)"),
               (9,"ShaderSet",'shader: "absent"; time: (Var(37) := 2);',"Var(37)")],
}
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)


def script(group,arm):
    out=["[Statedef -4]"]
    def emit(t,src,guard=""):
        out.append(f"if !IsHelper && PlayerNo = 1 && GameTime = {t}"+guard+" { "+src+" }")
    if group in ("trail","shorten"):emit(5,"VelSet { x: -2; }")
    if group=="shorten":emit(6,"AfterImage { "+TRAIL+" }")
    for t,kind,fields,probe in GROUPS[group]:
        name=kind+str(t)
        def read(tick,phase):
            label=f"[cast] {name} {phase} %d %d %d"+" %v"*8
            emit(tick,'PrintToConsole { text: "'+label+'"; params: GameTime, PlayerNo, ID, '+probe+
                ', Pos X, (P2, Pos X), Var(36), Var(37), StateNo, Anim, GameTime; }')
        read(t,"before")
        if arm!="deleted":emit(t,kind+" { "+fields+" }"," && 0" if arm=="false" else "")
        read(t,"after")
        for tick in range(t+1,17):read(tick,"next")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23cast-"+mode,entry="engine",seed=783,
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
    add("stages/reference-flat.def",b"[PlayerInfo]",b"[PlayerInfo]\ntopbound = -100\nbotbound = 100")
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
