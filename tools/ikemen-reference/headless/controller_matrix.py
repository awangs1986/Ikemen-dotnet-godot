"""R23. Exercise paired operations on one root, two nested Helpers and the opponent."""
from zipfile import ZipFile

CASES=tuple(f"{language}-{control}" for language in ("cns","zss")
            for control in ("active","inactive","motion","identity"))
VARIABLES=("VarSet","VarAdd","ParentVarSet","ParentVarAdd","RootVarSet","RootVarAdd")
MAPS=("MapSet","MapAdd","ParentMapSet","ParentMapAdd","RootMapSet","RootMapAdd","TeamMapSet","TeamMapAdd")

def script(language,control):
    result=["[Statedef -4]"]
    def add(trigger,kind,**params):
        condition="!IsHelper && TeamSide = 1 && ("+trigger+")"
        if language=="zss":
            result.append("if "+condition+" { "+kind+" { "+" ".join(f"{k}: {v};" for k,v in params.items())+" } }")
        else:
            result.extend(["","[State -4, probe]", "type = "+kind,"trigger1 = "+condition])
            result.extend(f"{k} = {v}" for k,v in params.items())
    if control in ("active","inactive"):
        add("GameTime = 6","Helper",id=71,stateno=8871)
        add("GameTime = 6","Helper",redirectid="(Helper(71), ID)",id=72,stateno=8871)
        def check(label,trigger):
            reads=["Var(40)","Map(r23)"]
            for subject in ("Helper(71)","Helper(72)","P2"):
                reads.extend([f"({subject}, Var(40))",f"({subject}, Map(r23))"])
            add(trigger,"PrintToConsole",text=f'"[r23] {label} %d %d'+' %d %.2f'*4+'"',
                params=", ".join(["GameTime","Var(49)"]+reads))
        for slot,target in enumerate(("ID","(Helper(71),ID)","(Helper(72),ID)","(P2,ID)"),1):
            add("GameTime = 8","VarSet",redirectid=target,v=40,value=slot*11)
            add("GameTime = 8","MapSet",redirectid=target,map='"r23"',value=slot*11+.25)
        check("baseline","GameTime = 8")
        condition="GameTime = 8" if control=="active" else "GameTime = -901"
        for i,kind in enumerate(VARIABLES+MAPS):
            key={"v":40} if kind in VARIABLES else {"map":'"r23"'}
            value=f"(Var(49) := Var(49) + 1) + {100+i}" + ("" if kind in VARIABLES else ".5")
            add(condition,kind,redirectid="(Helper(72), ID)",value=value,**key)
            check(kind.lower(),"GameTime = 8")
        check("next","GameTime = 9")
    else:
        for label,kind,fields in [("set","VelSet",dict(x=6,y=-4)),("add","VelAdd",dict(x=-2,y=1)),
                ("multiply","VelMul",dict(x=-1,y=0.5) if control=="motion" else dict(x=1,y=1)),
                ("gravity","Gravity",{}),("restore","VelSet",dict(x=0,y=0))]:
            if label!="gravity" or control=="motion":
                add("GameTime = 7",kind,**fields)
            add("GameTime = 7","PrintToConsole",text=f'"[r23] {label} %d %d %d %.6f %.6f %.6f"',
                params="GameTime, StageTime, ID, Vel X, Vel Y, Const(movement.yaccel)")
    return "\n".join(result)+"\n"


def scene(mode):
    return dict(schema=1,id="r23-"+mode,entry="engine",seed=783,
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
    language,control=mode.split("-",1)
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(language,control).encode()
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
