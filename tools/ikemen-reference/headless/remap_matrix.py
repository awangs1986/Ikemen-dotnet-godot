"""Common actor scripts for comparing submitted CPU draw requests. No pixel reads."""
from zipfile import ZipFile

ARMS=("active","false","deleted")
CASES=tuple(f"{lang}-{arm}" for lang in ("cns","zss") for arm in ARMS)


def atlas(slot):
    """Two raw indexed SFF 2.1 sprites. Axes, extents and color banks distinguish both owners."""
    import struct
    header=bytearray(512)
    header[:16]=b"ElecbyteSpr\x00\x00\x00\x01\x02"
    banks=(((211,17,33),(59,125,208)),((33,178,74),(209,128,11)))[slot-1]
    table=bytearray()
    pixels=bytearray()
    nodes=bytearray()
    for index,color in enumerate(banks):
        bank=bytes(4)+bytes((*color,255))+bytes((255,241,219,255))+bytes(253*4)
        table.extend(struct.pack("<HHHHII",1,index+1,256,0,len(pixels),len(bank)))
        pixels.extend(bank)
    for pose in (0,1):
        x=slot*4+pose
        y=12+slot+pose*3
        width=x*2
        data=bytes(2 if i==j or i+j==width-1 else 1 for j in range(y) for i in range(width))
        nodes.extend(struct.pack("<HHHHhhHBBIIHH",0,pose,width,y,x,y,0,0,8,len(pixels),len(data),pose,0))
        pixels.extend(data)
    body=512+len(nodes)+len(table)
    struct.pack_into("<8I",header,36,512,2,512+len(nodes),2,body,len(pixels),body+len(pixels),0)
    return bytes(header+nodes+table+pixels)


def script(lang,arm):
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
        add(t,"PrintToConsole",dict(text=f'"[remap] art {site} %d %d %d %d %d %d %d %d %d"',
            params="GameTime, PlayerNo, ID, Facing, Anim, PalNo, DrawPal(group), DrawPal(index), SpriteVar(image)"),control=False)
    for t in range(5,15):
        sample(t,"before")
        if t==5:add(t,"RemapPal",dict(source="1,1",dest="1,2"),1)
        if t==6:add(t,"RemapPal",dict(source="1,1",dest="1,77"),1)
        if t==7:add(t,"RemapPal",dict(source="-1,0",dest="-1,0"),1)
        if t==8:add(t,"RemapSprite",dict(source="0,9",dest="0,1"),1)
        if t==9:add(t,"RemapSprite",dict(source="0,0",dest="0,1"),1)
        if t==10:add(t,"RemapPal",dict(source="1,2",dest="1,1"),1)
        if t==11:add(t,"RemapSprite",dict(reset=1),1)
        if t==12:add(t,"RemapSprite",dict(source="0,0",dest="0,1",redirectid="(P2,ID)"),1)
        if t==13:add(t,"RemapSprite",dict(reset=1,redirectid="(P2,ID)"),1)
        sample(t,"after")
    return "\n".join(out)+"\n"


def scene(mode):
    return dict(schema=1,id="r23remap-"+mode,entry="engine",seed=783,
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
    language,control=mode.split("-")
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = subjects."+language.encode())
    data[home+"walker.cns"]+=b"\n[Statedef 8871]\ntype = S\nmovetype = I\nphysics = N\nanim = 0\nctrl = 0\n[State 8871, passive]\ntype = PlayerPush\ntrigger1 = 1\nvalue = 0\n"
    data[home+"subjects."+language]=script(language,control).encode()
    data["reference/config.ini"]+=b"\n[Debug]\nConsoleRows = 512\n"
    for k,v in list(data.items()):
        if k.startswith(home):data[k.replace(home,"chars/receiver/")]=v
    data[home+"walker.sff"]=atlas(1)
    data["chars/receiver/walker.sff"]=atlas(2)
    lua="reference/match.lua"
    add(lua,b"for player = 1, 2 do",b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    add(lua,b"selectChar(player, 0, 1)",b"selectChar(player, player - 1, 1)")
    for k,v in data.items():
        file=game/k
        file.parent.mkdir(parents=True,exist_ok=True)
        with file.open("xb") as out:out.write(v if k.endswith(".sff") else v.replace(b"\r\n",b"\n"))
    return scene(mode)
