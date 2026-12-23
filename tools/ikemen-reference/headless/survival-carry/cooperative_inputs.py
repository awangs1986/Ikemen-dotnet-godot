"""Two ordered local Survival Co-op encounters from the title menu, using two virtual pads."""
import hashlib,json,sys
PROFILE=b"[Config]\nFirstRun = 0\nLanguage = en\nBootLoadingMode = 0\n\n[Keys_P1]\nmenu = m\n"
STOCK="45463cc9b2b0aa66c197c3e46a1ec6e4c9f1403e4ca2a00baac043e544bbe35e"
CONFIG="4b8838815dd909c186e6f1483022fb9e93e1cdc514e6ad263bdf0b2cee324d18"

def sha(data):return hashlib.sha256(data).hexdigest()
def encoded(data):return (json.dumps(data,indent=2)+"\n").encode()


NAMES=("tag-00","simul-00","tag-01","tag-10","tag-11","stable-00")
STOP=dict(domain="ui",tick=960)
LIMITS=dict(ui=1150,battle=5000)
ROSTER=b"""[Characters]
kfm_zss, stages/kfm.def, order=0, ordersurvival=0
kfm720, stages/kfm.def, order=0, ordersurvival=0
kfm, stages/kfm.def, order=1, ordersurvival=1, ai=0, time=1
kfm_zaxis, stages/kfm.def, order=2, ordersurvival=2, ai=0, time=1
[ExtraStages]
stages/kfm.def
[Options]
arcade.maxmatches = 1,1
survival.maxmatches = 1,1
survivalcoop.maxmatches = 1,1
"""

def roster(name,original):
    if name not in NAMES or sha(original)!=STOCK:raise ValueError("Wrong source roster")
    return ROSTER

def state(name):
    tag=name.startswith("tag-")
    switch="""
        if PlayerNo = 1 { TagOut{} }
        if PlayerNo = 3 { TagIn{leader:3; ctrl:1} }
""" if tag else ""
    return ("""[Statedef -4]
if !IsHelper && GameMode = "survivalcoop" && RoundState = 2 {
    if Map(r21match) != MatchNo {
        MapSet{map:"r21match";value:MatchNo}
        MapSet{map:"r21tick";value:0}
    }
    MapAdd{map:"r21tick";value:1}
    if Map(r21tick) = 1 || Map(r21tick) = 3 || Map(r21tick) = 5 || Map(r21tick) = 8 {
        PrintToConsole{text:"[relay] %d %d %d %d %d %d %d %d %d %d %d %d";params:MatchNo,Map(r21tick),PlayerNo,ID,MemberNo,TeamLeader,Life,Power,PalNo,GameVar(persistlife),GameVar(persistrounds),GameTime}
    }
    if MatchNo = 1 {
        if Map(r21tick) = 2 && PlayerNo = 1 {
            LifeSet{value:777}
            PowerSet{value:121}
        }
        if Map(r21tick) = 4 && PlayerNo = 3 {
            LifeSet{value:443}
            PowerSet{value:237}
        }
        if Map(r21tick) = 6 && PlayerNo = 2 {
            LifeSet{value:1}
            PowerSet{value:53}
        }
""" + ("        if Map(r21tick) = 6 {\n"+switch+"        }\n" if switch else "") + """
    } else if MatchNo = 2 && TeamSide = 1 && Map(r21tick) = 4 {
        LifeSet{value:2}
    }
}
""").encode()

def payload(name):
    if sys.platform!="win32" or name not in NAMES:raise ValueError("Windows fixed inputs only")
    cfg=PROFILE
    if sha(cfg)!=CONFIG:raise ValueError("Baseline changed")
    cfg+=("""
[Common]
States = data/functions.zss, data/action.zss, data/demo.zss, data/dizzy.zss, data/guardbreak.zss, data/score.zss, data/system.zss, data/training.zss, save/carry.zss
[Options]
Time = 1
Team.LifeShare = %s
Team.PowerShare = %s
Tag.LoseOnKO = 0
Simul.LoseOnKO = 0
[Debug]
ConsoleRows = 256
""" % tuple(name[-2:])).encode()
    u,d,a,right=1,2,16,8
    keys=[(245+i*20,u,0) for i in range(4)]+[(345,a,0),(355,d,0),(395,a,0)]
    if not name.startswith("simul-"):keys.append((452,d,0))
    keys.extend([(486,a,0),(532,a,0),(550,a,0),(574,0,right),(600,0,a),(622,0,a),(660,a,0),(700,right,0),(730,a,0)])
    ui=[dict(domain="ui",tick=t,players=[v,w]) for t,v,w in keys]
    scene=dict(schema=1,id="relay-"+name,entry="game",seed=1729,arguments=["-nojoy","-nosound"],
               ui_from_startup=True,observe_match_lineup=True,observe_damage=True,
               prevent_frame_skip=True,input=ui,limits=LIMITS,stop=STOP)
    return {"scenario.json":encoded(scene),"config.ini":cfg,"carry.zss":state(name)}

def write_controls(root,original):
    if sys.platform!="win32" or root.drive.lower()!="e:":raise ValueError("Fresh Windows controls only")
    root.mkdir()
    rows={}
    for name in NAMES:
        folder=root/name
        folder.mkdir()
        row=rows[name]=dict(stop=STOP,roster_sha256=sha(roster(name,original)))
        for filename,raw in payload(name).items():
            with (folder/filename).open("xb") as output:output.write(raw)
            row[filename.split(".")[0]+"_sha256"]=sha(raw)
    with (root/"cases.json").open("xb") as output:output.write(encoded(rows))
