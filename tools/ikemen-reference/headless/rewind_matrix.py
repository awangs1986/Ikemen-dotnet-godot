"""Observe local script checkpoints and match reset using two internal input pulses."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS=("checkpoint","restart")
CASES=tuple(f"{group}-{arm}" for group in GROUPS for arm in ARMS)


def script(group,arm):
    out=["[Statedef -4]"]
    def request(guard,content):
        if arm=="deleted":return
        out.append("if !IsHelper && "+guard+(" && 0" if arm=="false" else "")+" { "+content+" }")
    def observe(label):
        out.append('if !IsHelper { PrintToConsole { text: "[rewind] '+group+' '+label+' %d %d %d %v %v %v %v"; params: GameTime, PlayerNo, ID, Var(30), Var(31), InputTime(a), Time; } }')
    observe("before")
    if group=="checkpoint":
        request("PlayerNo = 1 && InputTime(a) = 1","SaveState {}")
        request("PlayerNo = 2 && InputTime(a) = 1","LoadState {}")
    else:request("PlayerNo = 2 && InputTime(a) = 1","MatchRestart { resetmatch: 1; }")
    out.append("if !IsHelper && InputTime(a) = 1 { Var(30) := Var(30) + 100; }")
    out.append("if !IsHelper && PlayerNo = 1 && GameTime = 8 { Var(31) := Random; Var(30) := Var(30) + 200; }")
    observe("after")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23rewind-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[dict(domain='battle',tick=2,players=[16,0]),dict(domain='battle',tick=5,players=[0,16])],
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
