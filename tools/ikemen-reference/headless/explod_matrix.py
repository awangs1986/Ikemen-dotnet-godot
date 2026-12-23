"""R20 KO-triggered interpolation and owner-scoped ExplodVar probes for the Reference Walker."""
from zipfile import ZipFile

SPEEDS = {"full":"1","half":"0.5","eighths":"0.375","quarter":"0.25"}
CONTROLS = ("siblings","replace","scale","depth","flip","acceleration")
CASES = tuple(f"{speed}-{kind}-{interp}" for speed in SPEEDS for kind in ("plain","pause")
              for interp in (0,1)) + CONTROLS


def scene(mode):
    return dict(schema=1,id="r20-"+mode,entry="engine",seed=783,
        arguments=["-nojoy","-nosound","-config","reference/config.ini"],input=[],
        limits=dict(battle=16,ui=0),prevent_frame_skip=True,observe_helpers=True,observe_damage=True)


def effects(mode, pause):
    def spawn(priority, variant):
        speed = "1,0,0.5" if variant=="depth" else "1,0,0"
        extra = {"scale":"scale: 2,0.5;", "flip":"facing: -1;", "acceleration":"accel: 0.25,0.5,0;"}.get(variant,"")
        z = 3 if variant=="depth" else 0
        return f"Explod {{ id: 78; anim: 978; postype: p1; pos: 2,-20,{z}; vel: {speed}; bindtime: 0; removetime: 13; sprpriority: {priority}; {extra} }}\n"
    def query(i):
        args = ["GameTime","TeamSide","ID",str(i),"NumExplod(78)"]
        args += [f"ExplodVar(78,{i},{key})" for key in ("time","sprpriority","facing","pos x","pos y","pos z","scale x","scale y")]
        args.append("CameraPos X")
        return ('if NumExplod(78) > '+str(i)+' { PrintToConsole { text: "[r20] '+
                " ".join(["%d"]*8+["%.6f"]*6)+'"; params: '+", ".join(args)+'; } }\n')
    twins = mode in ("siblings","replace")
    s = "if !IsHelper && TeamSide = 1 && GameTime = 8 { Pause { time: 2; movetime: 0 } }\n" if pause else ""
    s += ("if !IsHelper {\n" if twins else "if !IsHelper && TeamSide = 1 {\n")
    s += "if GameTime = 6 {\n"+spawn(2,mode)
    if twins:
        s += spawn(3,mode)
    s += "}\n"
    if mode=="replace":
        s += "if TeamSide = 1 && GameTime = 13 { RemoveExplod { id: 78; index: 0; } "+spawn(4,mode)+"}\n"
    s += "if GameTime >= 6 {\n"+query(0)+(query(1) if twins else "")+"}\n}\n"
    return s


def prepare(game,mode,bundle):
    if mode not in CASES: raise ValueError("Invalid arm")
    with ZipFile(bundle) as z:
        source={k.removeprefix("tools/ikemen-reference/"):z.read(k) for k in z.namelist() if not k.endswith("/")}
    data={k.removeprefix("fixture/"):v for k,v in source.items() if k.startswith("fixture/")}
    home="chars/reference-walker/"
    def add(key,old,new):
        if data[key].count(old)!=1: raise ValueError("Wrong input "+key)
        data[key]=data[key].replace(old,new)
    add(home+"walker.cns",b"life = 1000",b"life = 130")
    data[home+"walker.cns"]+=b"\n"+source["guard/fighter/guard.cns"]
    data[home+"walker.cmd"]=source["guard/fighter/guard.cmd"]+b"\n"+data[home+"walker.cmd"]
    add(home+"reference-walker.def",b"st = walker.cns",b"st = walker.cns\nst1 = reconstructed.zss")
    air=home+"walker.air"
    for action,d in ((120,1),(130,-1),(140,2),(150,-1),(5000,-1),(5001,-1),(5050,-1),(210,-1)):
        data[air]+=f"\n[Begin Action {action}]\nClsn2Default: 1\nClsn2[0] = -10,-22,10,0\n0,0,0,0,{d}\n".encode()
    data[home+"walker.cns"]+=b"\n[Statedef 5050]\ntype = A\nmovetype = H\nphysics = N\nanim = 5050\nctrl = 0\n"
    stage="stages/reference-flat.def"
    add(stage,b"p1startx = -60",b"p1startx = -52")
    add(stage,b"p2startx = 60",b"p2startx = 52")
    speed, kind, interp = ("quarter","pause","1") if mode in CONTROLS else mode.split("-")
    add("reference/config.ini", b"TickInterpolation = 0", b"TickInterpolation = "+interp.encode())
    add(home+"reference-walker.def",b"[Info]",b"[Info]\nikemenversion = 1.0")
    data[air]+=b"\n[Begin Action 978]\n0,0,0,0,-1\n"
    add("reference/fight.def",b"[Round]",("[Round]\nover.hittime = %d\nslow.time = 60\nslow.fadetime = 0\nslow.speed = %s" %
            (3,SPEEDS[speed])).encode())
    script="[Statedef -4]\n"
    for team,shot,offset,damage,delay in ((1,90,104,150,0),):
        data[air]+=f"\n[Begin Action {900+shot}]\n".encode()
        if delay: data[air]+=f"0,0,0,0,{delay}\n".encode()
        data[air]+=b"Clsn1: 1\nClsn1[0] = -5,-5,5,5\n0,0,0,0,-1\n"
        script+=f"""if !IsHelper && TeamSide = {team} && GameTime = 6 {{
    Projectile {{ projid: {shot}; projanim: {900+shot}; offset: {offset},-9; velocity: 0,0;
        projhits: 1; projremovetime: 24; pausetime: 0,0; guard.pausetime: 0,0;
        attr: S, NP; damage: {damage},7; hitflag: MAF; guardflag: MA;
        ground.type: High; ground.hittime: 8; ground.velocity: 0,0; guard.velocity: 0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1; }}
}}
"""
    script+=effects(mode,kind=="pause")
    data[home+"reconstructed.zss"]=script.encode()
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
