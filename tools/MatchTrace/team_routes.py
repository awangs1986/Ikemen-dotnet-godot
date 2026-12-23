"""Four T68 routes from the public input journals and two fresh offline SyncTest cases."""
import hashlib,json
PROFILE=b"[Config]\nFirstRun = 0\nLanguage = en\nBootLoadingMode = 0\n\n[Keys_P1]\nmenu = m\n"
STOCK="45463cc9b2b0aa66c197c3e46a1ec6e4c9f1403e4ca2a00baac043e544bbe35e"
CONFIG="4b8838815dd909c186e6f1483022fb9e93e1cdc514e6ad263bdf0b2cee324d18"
TRAIN=("simul","turns","tag")
SYNC=("explicit","ai8")
NAMES=("ko",*TRAIN,*SYNC)
FPS=(60,30,120)
def sha(data):return hashlib.sha256(data).hexdigest()
def encoded(data):return (json.dumps(data,indent=2)+"\n").encode()
def roster(name,original):
    if name not in NAMES or sha(original)!=STOCK:raise ValueError("Wrong roster")
    return original

def payload(name):
    if name not in NAMES:raise ValueError(name)
    cfg=PROFILE
    if sha(cfg)!=CONFIG:raise ValueError("Baseline changed")
    args=["-nojoy","-nosound"]
    tape=dict(schema=1,id="six-"+name,entry="game",seed=1729 if name=="ko" else 783,
              arguments=args,input=[],observe_match_lineup=True,observe_damage=True,
              prevent_frame_skip=True,limits=dict(ui=2000,battle=5000))
    if name in TRAIN:
        cfg=cfg.replace(b"[Config]",b"[Config]\nTrainingChar = kfm_zss\nTrainingStage = stages/kfm.def")
        tape.update(ui_from_startup=True,limits=dict(ui=1800,battle=1450,pause=140),stop=dict(domain="battle",tick=1120))
        mode={"simul":1,"tag":2,"turns":3}[name]
        commands=[(230,2),(255,2),(280,2),(390,16)]+[(445+20*i,2) for i in range(mode)]
        commands.extend((t,16) for t in (525,585,645,705,765,825,885,950,1015,1080,1145))
        tape["input"]=[dict(domain="ui",tick=t,players=[b,0]) for t,b in commands]
        if name=="tag":tape["input"].extend(dict(domain="battle",tick=t,players=[b,0]) for t,b in ((1000,4096),(1070,2048)))
    else:
        args.extend(["-p1","kfm_zss","-p2","kfm_zss"])
        if name=="ko":
            cfg+=b"\n[Options]\nTime = 100\n"
            args.extend(["-p3","kfm","-p1.life","1","-p2.ai","8","-tmode1","2"])
        else:
            cfg+=b"\n[Netplay]\nRollback.DesyncTestFrames = 2\nRollback.DesyncTest = 1\nRollback.DesyncTestAI = 1\nRollback.LogsEnabled = 0\n"
            level="8" if name=="ai8" else "0"
            args.extend(["-p1.ai",level,"-p2.ai",level])
        args.extend(["-s","stages/kfm.def","-rounds","2" if name=="ko" else "1","-time","20" if name=="ko" else "1",
                     "-draws","0","-log","quick-match.log"])
    return {"scenario.json":encoded(tape),"config.ini":cfg}

def write_controls(root,original):
    root.mkdir()
    rows={}
    for name in NAMES:
        folder=root/name
        folder.mkdir()
        data=payload(name)
        tape=json.loads(data["scenario.json"])
        row=rows[name]=dict(stop=tape.get("stop"),arguments=tape["arguments"],roster_sha256=sha(roster(name,original)))
        for file,body in data.items():
            with (folder/file).open("xb") as out:out.write(body)
            row[file.split(".")[0]+"_sha256"]=sha(body)
    with (root/"cases.json").open("xb") as out:out.write(encoded(rows))
