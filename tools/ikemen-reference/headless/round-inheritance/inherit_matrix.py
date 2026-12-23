"""Resource ownership across a real time-over. Separate animation cancellation and score order."""
from zipfile import ZipFile

ARMS=("active","false","deleted","noanim","reverse")
CASES=tuple("round-"+arm for arm in ARMS)

def script(group,arm):
    guard="!IsHelper && RoundNo = 1 && GameTime = 7 && PlayerNo = 1"
    out=["[Statedef -4]"]
    def mark(site,when):
        args="GameTime, PlayerNo, ID, RoundNo, RoundState, TimeRemaining, StateNo, Anim, AnimElemNo(0), Life, Power, RedLife, GuardPoints, DizzyPoints, Score, ScoreTotal, Var(43)"
        out.append('if !IsHelper && '+when+' { PrintToConsole { text: "[inherit] '+group+' '+site+' %d %d %d'+' %v'*14+'"; params: '+args+'; } }')
    def write(src,conditional=True):
        if conditional and arm=="deleted":return
        out.append("if "+guard+(" && 0" if conditional and arm=="false" else "")+" { "+src+" }")
    mark("begin","1")
    write("LifeSet { value: 713; } PowerSet { value: 1423; } Var(43) := 1;")
    mark("first",guard)
    if arm!="noanim":write("ChangeAnim { value: 20; elem: 2; }",False)
    mark("anim",guard)
    write("RedLifeSet { value: 827; } GuardPointsSet { value: 674; } DizzyPointsSet { value: 316; } Var(43) := Var(43)*10+2;")
    mark("other",guard)
    a,b=("-1000001.5","2000003.25") if arm!="reverse" else ("2000003.25","-1000001.5")
    write("ScoreAdd { value: "+a+"; }")
    mark("score",guard)
    write("ScoreAdd { value: "+b+"; }")
    mark("last",guard)
    out.append("if !IsHelper && RoundNo = 1 && GameTime = 7 && PlayerNo = 2 { LifeSet { value: 391; } PowerSet { value: 687; } RedLifeSet { value: 589; } GuardPointsSet { value: 461; } DizzyPointsSet { value: 387; } ScoreAdd { value: -23.75; } }")
    out.append("if !IsHelper && RoundNo = 1 && GameTime = 10 && PlayerNo = 1 { RoundTimeSet { value: 1; } }")
    mark("end","1")
    return "\n".join(out)+"\n"

def scene(mode):
    return dict(schema=1,id="r24inherit-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[],
        limits=dict(battle=96,ui=0),prevent_frame_skip=True,observe_helpers=True,observe_damage=True,observe_environment_color=True)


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
    data[home+"walker.cns"]+=b"\n[Statedef 8112]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n"
    data[home+"subjects."+language]=script(group,control).encode()
    add("stages/reference-flat.def",b"[PlayerInfo]",b"[PlayerInfo]\ntopbound = -100\nbotbound = 100")
    add("stages/reference-flat.def",b"p1startx = -60",b"p1startx = -18")
    add("stages/reference-flat.def",b"p2startx = 60",b"p2startx = 18")
    data["reference/config.ini"]+=b"\n[Debug]\nConsoleRows = 512\n"
    for k,v in list(data.items()):
        if k.startswith(home):data[k.replace(home,"chars/receiver/")]=v
    add("reference/config.ini",b"[Options]",b"[Options]\nDizzy = 1\nGuardBreak = 1\nRedLife = 1")
    add("reference/match.lua",b'loadStart("pausemenu=false")',b'setFightScreenElements({ stunbar = true, guardbar = true, redlifebar = true })\nloadStart("pausemenu=false")')
    add("reference/fight.def",b"match.wins = 1",b"match.wins = 2\nslow.time = 0\nover.hittime = 3\nover.waittime = 10\nover.wintime = 3\nover.forcewintime = 16\nover.time = 15\nfadeout.time = 30")
    for k in (home+"walker.cns","chars/receiver/walker.cns"):
        for state in (170,175,180):
            data[k]+=f"\n[Statedef {state}]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n".encode()
    lua="reference/match.lua"
    add(lua,b"for player = 1, 2 do",b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    add(lua,b"selectChar(player, 0, 1)",b"selectChar(player, player - 1, 1)")
    for k,v in data.items():
        file=game/k
        file.parent.mkdir(parents=True,exist_ok=True)
        with file.open("xb") as out:out.write(v if k.endswith(".sff") else v.replace(b"\r\n",b"\n"))
    return scene(mode)
