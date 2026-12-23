"""Common actor scripts for comparing submitted CPU draw requests. No pixel reads."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
GROUPS=("legacy","ikemen","visual")
CASES=tuple(f"{lang}-{group}-{arm}" for lang in ("cns","zss") for group in GROUPS for arm in ARMS)
WEIGHTS={
    5:("add",None),6:("add1","41"),7:("addalpha","120,136"),8:("none","-8,300"),
    9:("sub","25,40"),10:("subadd","51,104"),11:("default","11,22"),
    12:("addalpha","PlayerNo*55,90"),13:("add","254,5")
}


def script(prefix,arm):
    lang,group=prefix.split("-")
    out=["[Statedef -4]"]
    def add(tick,kind,fields,player=0,control=True):
        if control and arm=="deleted":return
        guard=f"!IsHelper && GameTime = {tick}"
        if player:guard+=f" && PlayerNo = {player}"
        if control and arm=="false":guard+=" && 0"
        if lang=="zss":
            out.append("if "+guard+" { "+kind+" { "+" ".join(f"{k}: {v};" for k,v in fields.items())+" } }")
        else:
            out.extend(["","[State -4, draw case]","type = "+kind,"trigger1 = "+guard])
            out.extend(f"{k} = {v}" for k,v in fields.items())
    def sample(t,site):
        add(t,"PrintToConsole",dict(text=f'"[blend] {group} {site} %d %d %d %d %d %d %d %d %d %d"',
            params="GameTime, PlayerNo, ID, Facing, Alpha source, Alpha dest, PalFXVar(time), PalFXVar(add.r), PalFXVar(all.add.g), PalFXVar(bg.add.b)"),control=False)
    for tick in range(5,15):
        sample(tick,"before")
        if group=="visual":
            if tick in (6,7,8,9):
                add(tick,"Offset",dict(x="60 * Facing",y="-4"))
                add(tick,"SprPriority",dict(value={6:"7 * Facing",7:"-7 * Facing",8:"0",9:"-4 * Facing"}[tick],
                    layerno="Facing" if tick==9 else "0"))
            if tick==10:add(tick,"SprPriority",dict(value="0"))
            if tick in (10,11):
                add(tick,"TransformSprite",dict(window="-7,-18,5,-2",xshear="0.25",
                    focallength="160",projection="perspective" if tick==10 else "perspective2"))
            if tick==5:add(tick,"PalFX",dict(time=4,add="25,-10,8",mul="230,240,256",sinadd="16,0,0,4"),1)
            if tick==7:add(tick,"AllPalFX",dict(time=3,add="-5,19,8",mul="220,256,230"),1)
            if tick==9:add(tick,"BGPalFX",dict(time=3,add="5,15,38",mul="256,201,250"),1)
        elif tick in WEIGHTS:
            mode,alpha=WEIGHTS[tick]
            fields=dict(trans=mode)
            if alpha is not None:fields["alpha"]=alpha
            if tick==12:fields["redirectid"]="(P2, ID)"
            if tick==13:add(tick,"Trans",dict(trans="subadd",alpha="11,22"))
            add(tick,"Trans",fields,1 if tick==12 else 0)
        sample(tick,"after")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23blend-"+mode,entry="engine",seed=783,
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
    if group!="legacy":add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(language+'-'+group,control).encode()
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
