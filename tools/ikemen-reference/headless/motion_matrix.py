"""R23. Actor motion, temporary bounds, bindings and global scene changes."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS={
    "freeze":[(7,"PosFreeze","value: 1;","Pos X")],
    "screen":[(7,"ScreenBound","value: 0; stagebound: 1; movecamera: 0,0;","Pos X + CameraPos X")],
    "push":[(7,"PlayerPush","value: 0;","Pos X")],
    "width":[(7,"Width","player: 9,6;","P2BodyDist X")],
    "height":[(7,"Height","value: 11,2;","P2BodyDist Y")],
    "depth":[(7,"Depth","player: 4,6;","P2BodyDist Z")],
    "parent":[(8,"BindToParent","redirectid: (Helper(72), ID); time: 3; pos: 13,-4;","(Helper(72), Pos X)")],
    "root":[(8,"BindToRoot","redirectid: (Helper(72), ID); time: 3; pos: 13,-4;","(Helper(72), Pos X)")],
    "target":[(8,"BindToTarget","time: 3; pos: 13,-4;","Pos X")],
    "scene":[(6,"Zoom","pos: 24,-12; scale: 1.625; lag: 0.5; endlag: 0.5; camerabound: 0; time: 2; stagebound: 0;","ZoomVar(scale)"),
             (9,"EnvColor","value: 255,0,42; time: 3;","CameraZoom"),
             (13,"ModifyStageVar","camera.boundleft: -230;","StageVar(camera.boundleft)")],
}
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)


def script(group,arm):
    out=["[Statedef -4]"]
    def emit(t,slot,src,guard=""):
        out.append(f"if !IsHelper && PlayerNo = {slot} && GameTime = {t}"+guard+" { "+src+" }")
    if group=="freeze":emit(6,1,"VelSet { x: 3; y: -2; }")
    if group=="screen":emit(7,1,"PosSet { x: -240; }")
    if group=="push":emit(7,1,"PosSet { x: -4; } PosSet { redirectid: (P2, ID); x: 4; }")
    if group in ("height","width","depth"):emit(6,2,"PosSet { y: -80; z: 50; }")
    nested=group in ("parent","root")
    if nested:
        emit(6,1,"Helper { id: 71; stateno: 8871; } Helper { redirectid: (Helper(71), ID); id: 72; stateno: 8871; }")
        emit(7,1,"PosSet { redirectid: (Helper(71), ID); x: -40; } PosSet { redirectid: (Helper(72), ID); x: -90; }")
        for t in range(9,14):emit(t,1,"PosAdd { x: 2; } PosAdd { redirectid: (Helper(71), ID); x: -3; }")
    if group=="target":
        emit(8,1,"TargetAdd { playerid: (P2, ID); }")
        for t in range(9,14):emit(t,2,"PosAdd { x: 3; }")
    details="Pos X, Pos Y, Pos Z, (P2, Pos X), (P2, Pos Y), (P2, Pos Z), GetHitVar(isbound)"
    if nested:details="Pos X, (Helper(71), Pos X), (Helper(72), Pos X), (Helper(72), Pos Y), (Helper(72), ID), (Helper(71), ID), (Helper(72), GetHitVar(isbound))"
    if group=="scene":details="ZoomVar(time), ZoomVar(scale), ZoomVar(pos.x), CameraPos X, CameraZoom, StageVar(camera.boundleft), GameTime"
    for t,kind,fields,probe in GROUPS[group]:
        def read(tick,phase):
            label=f"[motion] {kind} {phase} %d %d %d"+" %v"*8
            emit(tick,1,'PrintToConsole { text: "'+label+'"; params: GameTime, PlayerNo, ID, '+probe+', '+details+'; }')
        read(t,"before")
        if arm!="deleted":emit(t,1,kind+" { "+fields+" }"," && 0" if arm=="false" else "")
        read(t,"after")
        for tick in range(t+1,17):read(tick,"next")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23motion-"+mode,entry="engine",seed=783,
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
