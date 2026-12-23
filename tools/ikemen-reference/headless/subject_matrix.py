"""R22. Authored Windows reference-walker scripts for live and missing subjects."""
from zipfile import ZipFile

CASES=tuple(f"{language}-{control}" for language in ("cns","zss")
            for control in ("lifecycle","no-create","no-remove","no-rebuild"))
PROBES={
    "root": ["ID","(Parent, ID)","(Root, ID)","(Partner, ID)","(Enemy, ID)","(Enemy, PlayerID(ID), ID)"],
    "chain": ["(Helper(71), ID)","(Helper(72), ID)","(Helper(72), Parent, ID)","(Helper(72), Root, ID)",
              "(HelperIndex(1), ID)","(HelperIndex(2), ID)"],
    "original": ["Var(28)","PlayerIDExist(Var(28))","(PlayerID(Var(28)), ID)","(Target, ID)",
                 "(Target, Enemy, ID)","(Enemy, PlayerID(ID), StateNo)"],
    "bounds": ["(Helper(71,-1), ID)","(HelperIndex(-1), ID)","(Enemy(-1), ID)","(Partner(-1), ID)",
               "(PlayerID(2147483647), ID)","(Helper(71), Var(0))"],
}


def script(language,control):
    result=["[Statedef -4]"]
    def add(trigger,kind,**params):
        condition="!IsHelper && TeamSide = 1 && ("+trigger+")"
        if language=="zss":
            result.append("if "+condition+" { "+kind+" { "+" ".join(f"{k}: {v};" for k,v in params.items())+" } }")
        else:
            result.extend(["","[State -4, probe]", "type = "+kind,"trigger1 = "+condition])
            result.extend(f"{k} = {v}" for k,v in params.items())
    spawn="GameTime = 6"
    if control!="no-create":
        add(spawn,"Helper",id=71,stateno=8871)
        add(spawn,"VarSet",v=28,value="(Helper(71), ID)")
        add(spawn,"Helper",redirectid="Var(28)",id=72,stateno=8871)
        add(spawn,"TargetAdd",playerid="(P2, ID)")
        if control!="no-remove":
            add("GameTime = 8","DestroySelf",redirectid="Var(28)")
            add("GameTime = 9","TargetDrop")
            if control!="no-rebuild":
                add("GameTime = 10","Helper",id=71,stateno=8871)
                add("GameTime = 10","TargetAdd",playerid="(P2, ID)")
                add("GameTime = 11","DestroySelf",redirectid="(Helper(72), ID)")
                add("GameTime = 12","Helper",redirectid="(Helper(71), ID)",id=72,stateno=8871)
    for label,expressions in PROBES.items():
        values=["GameTime"]+[e for e in expressions for _ in range(2)]
        add("GameTime >= 5 && GameTime <= 13","PrintToConsole",
            text='"[r22] '+label+' %d'+' %T=%v'*len(expressions)+'"',params=", ".join(values))
    return "\n".join(result)+"\n"


def scene(mode):
    return dict(schema=1,id="r22-"+mode,entry="engine",seed=783,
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
