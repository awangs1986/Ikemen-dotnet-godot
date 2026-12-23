"""Neutral physical tape; input changes are produced only by authored controllers."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS=("diagnostic","command","object")
CASES=tuple(f"{lang}-{group}-{arm}" for lang in ("cns","zss") for group in GROUPS for arm in ARMS)

def script(prefix,arm):
    lang,group=prefix.split("-")
    rows=["[Statedef -4]"]
    def add(t,kind,fields,slot=1,control=True,condition=""):
        if control and arm=="deleted":return
        guard=f"!IsHelper && GameTime = {t}"
        if slot:guard+=f" && PlayerNo = {slot}"
        if control and arm=="false":guard+=" && 0"
        guard+=condition
        if lang=="zss":
            rows.append(f"if {guard} {{ {kind} {{ "+" ".join(f"{k}: {v};" for k,v in fields.items())+" } }")
        else:
            rows.extend(["","[State -4, observe]","type = "+kind,"trigger1 = "+guard])
            rows.extend(f"{k} = {v}" for k,v in fields.items())
    def read(t,site):
        args={"diagnostic":"Var(29), Var(30), Var(31), (P2, Var(29))",
              "command":'Command = "probe", InputTime(a), InputTime(z), Analog(leftx), Analog(righttrigger)',
              "object":"NumExplod(921), ExplodVar(921,0,bindtime), NumProjID(711), ProjVar(711,0,vel x)"}[group]
        total=5 if group=="command" else 4
        out=f"[control] {group} {site} %d %d %d"+" %v"*total
        add(t,"PrintToConsole",dict(text='"'+out+'"',params="GameTime, PlayerNo, ID, "+args),
            slot=1 if group=="object" else 0,control=False)
    if group=="object":
        add(5,"Explod",dict(anim=20,id=921,postype="p1",bindtime=14,removetime=24),control=False)
        add(5,"Projectile",dict(projid=711,projanim=20,attr="S, NP",offset="5,-80",
            velocity="1,0",projremovetime=22,projremanim=-1),control=False)
    for t in range(6,15):
        read(t,"before")
        if group=="diagnostic":
            if t==6:
                add(t,"DisplayToClipboard",dict(text='"old %d"',params="PlayerNo"),slot=0,control=False)
                add(t,"DisplayToClipboard",dict(text='"new %d"',params="ID"))
            if t==7:add(t,"AppendToClipboard",dict(text='" +%d"',params="PlayerNo",redirectid="(P2, ID)"))
            if t==8:add(t,"ClearClipboard",dict(redirectid="(P2, ID)"))
            if t==9:
                add(t,"Null",{},condition=" && (var(29) := var(29)+1)")
                add(t,"VarSet",dict(v=30,value="Var(29)+3"),control=False)
            if t==10:add(t,"AppendToClipboard",dict(redirectid=-999,text='"%d"',params="(var(31) := 13)"))
        if group=="command":
            if t==6:add(t,"AssertCommand",{"name":'"probe"',"buffer.time":2})
            if t==7:add(t,"AssertInput",dict(flag="a"))
            if t==9:add(t,"AssertAnalogVector",dict(redirectid="(P2, ID)",leftx="-0.5",righttrigger=2))
            if t==10:
                add(t,"AssertInput",dict(flag="a"),control=False)
                add(t,"ShiftInput",dict(input="a",output="z"))
            if t==12:add(t,"ForceFeedback",dict(time=5,lo=1337,hi=3711))
        if group=="object":
            if t==7:add(t,"ExplodBindTime",dict(id=921,time=5))
            if t==8:add(t,"ModifyProjectile",dict(id=711,velocity="3,0"))
        read(t,"after")
    return "\n".join(rows)+"\n"


def scene(mode):
    return dict(schema=1,id="r23control-"+mode,entry="engine",seed=783,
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
    language,group,control=mode.split("-")
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(language+'-'+group,control).encode()
    add(home+"walker.cmd",b"[Statedef -1]",b'[Command]\nname = "probe"\ncommand = m+x\ntime = 10\nbuffer.time = 1\n\n[Statedef -1]')
    data["reference/config.ini"]+=b"\n[Debug]\nConsoleRows = 512\nClipboardRows = 8\n"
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
