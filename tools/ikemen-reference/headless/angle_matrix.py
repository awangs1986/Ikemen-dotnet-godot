"""Independent angle controller controls. An unrotated AIR separates script and presented angles."""
from zipfile import ZipFile

ARMS=("active","false","deleted","late","hidden")
CASES=tuple(f"{lang}-{arm}" for lang in ("cns","zss") for arm in ARMS)
OPERATIONS=(
    (6,"AngleSet",(15,-5,12)),
    (9,"AngleAdd",(22,-2,4)),
    (12,"AngleMul",(-2,3,-1)),
)
BASE=(5,7,-3)


def script(lang,arm):
    out=["[Statedef -4]"]
    def add(tick,kind,fields,enabled=True):
        guard=f"!IsHelper && GameTime = {tick} && "+("1" if enabled else "0")
        if lang=="zss":
            out.append("if "+guard+" { "+kind+" { "+" ".join(f"{k}: {v};" for k,v in fields.items())+" } }")
        else:
            out.extend(["","[State -4, angle test]","type = "+kind,"trigger1 = "+guard])
            out.extend(f"{k} = {v}" for k,v in fields.items())
    def sample(tick,op,site):
        add(tick,"PrintToConsole",dict(text=f'"[rotation] {op} {site} %d %d %d %d %.4f %.4f %.4f"',
             params="GameTime, PlayerNo, ID, Facing, Angle, XAngle, YAngle"))
    def angles(values):
        return dict(zip(("value","xangle","yangle"),values))
    for t,kind,operand in OPERATIONS:
        add(t,"AngleSet",angles(BASE))
        if arm in ("active","false","deleted"):add(t,"AngleDraw",dict(scale="1,1"))
        sample(t,kind,"before")
        if arm!="deleted":add(t,kind,angles(operand),enabled=arm!="false")
        sample(t,kind,"after")
        if arm=="late":add(t,"AngleDraw",dict(scale="1,1"))
        sample(t,kind,"present")
        sample(t+1,kind,"cleared")
        add(t+1,"AngleDraw",dict(scale="1,1"))
        sample(t+1,kind,"reveal")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23angle-"+mode,entry="engine",seed=783,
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
