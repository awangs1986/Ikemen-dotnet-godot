"""Binding duration and the moving ground frame through a pause or super pause."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS=("plain","pause","super","mobile","ground")
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)

def script(group,arm):
    out=["[Statedef -4]"]
    def emit(t,src,guard=""):
        out.append(f"if !IsHelper && PlayerNo = 1 && GameTime = {t}"+guard+" { "+src+" }")
    emit(6,"Helper { id: 71; stateno: 8871; } Helper { redirectid: (Helper(71), ID); id: 72; stateno: 8871; }")
    emit(7,"PosSet { redirectid: (Helper(71), ID); x: -40; } PosSet { redirectid: (Helper(72), ID); x: -90; }")
    source="(Helper(71), ID)"
    target="(Helper(72), ID)"
    ground=group=="ground"
    def branch(t,src):
        if arm!="deleted":emit(t,src," && 0" if arm=="false" else "")
    def mark(t,site):
        args="GameTime, PlayerNo, ID, Time, Pos X, Pos Y, GroundLevel, GroundAngle, "+source+", (Helper(71), Pos X), "+target+", (Helper(72), Pos X), (Helper(72), Pos Y), (Helper(72), Time), (Helper(72), GetHitVar(isbound)), (Helper(72), GroundLevel), (Helper(72), GroundAngle)"
        emit(t,'PrintToConsole { text: "[binding] '+group+' '+site+' %d %d %d'+' %v'*14+'"; params: '+args+'; }')
    for t in range(8,20):
        mark(t,"before")
        if t==8:
            bind="BindToParent { redirectid: "+target+"; time: 4; pos: 13,-4; }"
            if ground:emit(t,bind)
            else:branch(t,bind)
            if group in ("pause","ground"):emit(t,"Pause { time: 3; movetime: 0; }")
            if group=="mobile":emit(t,"Pause { time: 3; movetime: 3; }")
            if group=="super":emit(t,"SuperPause { time: 3; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1; }")
        if t>=9:
            emit(t,"PosAdd { x: 2; } PosAdd { redirectid: "+source+"; x: -3; }")
        if ground and t in (9,10,11,12):
            branch(t,"GroundLevelOffset { value: "+str(7+t-9)+"; }")
        if t==16:emit(t,"BindToRoot { redirectid: "+target+"; time: 2; pos: -6,-8; }")
        mark(t,"after")
    return "\n".join(out)+"\n"

def scene(mode):
    return dict(schema=1,id="r25binding-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[],
        limits=dict(battle=20,ui=0),prevent_frame_skip=True,observe_helpers=True,observe_damage=True,observe_environment_color=True)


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
