"""Inputs only. Never launch a fight for any of these scripts."""
import json
from pathlib import Path

# The first field is the one omitted or replaced. A missing optional field may be accepted.
SEEDS={}
def put(names,params):
    for name in names.split():
        if name in SEEDS:raise ValueError("Duplicate token "+name)
        SEEDS[name]=dict(v.split("=",1) for v in params.split(";")) if params else {}


put("ctrlset targetfacing posfreeze playerpush dizzyset guardbreakset victoryquote screenbound","value=1")
put("modifyplayer","powermax=2300")
put("dizzypointsset dizzypointsadd guardpointsset guardpointsadd roundtimeset roundtimeadd scoreadd hitadd","value=17")
put("helper","stateno=0;id=91")
put("destroyself","recursive=0")
put("bindtoparent bindtoroot targetbind bindtotarget","time=3;pos=2,0")
put("changeanim2","value=20;elem=1")
put("statetypeset","statetype=C;movetype=I")
put("turn gravity movehitreset hitfallvel hitfalldamage fallenvshake","redirectid=56")
put("targetadd","playerid=57")
put("targetdrop","keepone=0")
put("targetstate","value=0")
put("targetvelset targetveladd posset posadd velset veladd velmul offset hitvelset","x=1;y=1")
put("targetlifeadd targetredlifeadd targetpoweradd targetdizzypointsadd targetguardpointsadd targetscoreadd","value=-7")
put("hitdef","attr=S, NA;damage=12;hitflag=MAF;ground.type=High;ground.hittime=5;ground.velocity=0,0")
put("modifyhitdef modifyreversaldef","damage=7")
put("attackdist","value=20")
put("attackmulset defencemulset","value=1.25")
put("hitby nothitby","value=SCA, NA;time=4")
put("hitoverride","attr=SCA, NA;stateno=0;time=3")
put("reversaldef","reversal.attr=SCA, NA;pausetime=2,2")
put("gethitvarset","damage=12")
put("hitfallset","value=1")
put("groundleveloffset height","value=12")
put("width depth","player=12,12")
put("overrideclsn","index=0;group=clsn2;rect=-8,-20,8,0")
put("transformclsn","scale=1,1")
put("assertcommand",'name="probe";buffer.time=1')
put("assertinput","flag=a")
put("assertanalogvector","leftx=0.5")
put("assertspecial","flag=Invisible")
put("shiftinput","input=a;output=z")
put("forcefeedback","time=7;waveform=sine")
put("pause superpause","time=3")
put("tagin tagout","self=1")
put("savestate loadstate","")
put("matchrestart","resetmatch=1")
put("savefile loadfile",'path="probe.gob";savedata=map')
put("explod","anim=20;id=91")
put("modifyexplod","sprpriority=4;id=91")
put("explodbindtime","time=3;id=91")
put("removeexplod","id=91")
put("projectile","projanim=20;projid=7;attr=S, NP;damage=12;hitflag=MAF;ground.type=High;ground.hittime=5;ground.velocity=0,0")
put("modifyprojectile","projheightbound=20;id=7")
put("gamemakeanim","value=20")
put("makedust","spacing=1;pos=2,-1")
put("afterimage afterimagetime palfx allpalfx bgpalfx","time=6")
put("angleset angleadd anglemul angledraw","value=17")
put("transformsprite","xshear=0.25")
put("trans","trans=addalpha;alpha=128,64")
put("sprpriority","value=7")
put("remappal","source=1,1;dest=1,2")
put("remapsprite","source=0,0;dest=0,1")
put("modifyshadow modifyreflection","intensity=120")
put("shaderset",'shader="probe";time=2')
put("camera","view=Free;pos=1,2")
put("zoom","scale=1.1;time=3")
put("envcolor","value=255,0,42;time=3")
put("envshake","time=3")
put("modifystagevar","camera.boundleft=-230")
put("modifystagebg","id=1;pos.x=7")
put("modifybgctrl","id=1;value=2")
put("modifybgctrl3d","ctrlid=1;value=1")
put("changemovelist","value=1")
put("dialogue",'text0="probe";force=1')
put("lifebaraction",'text="probe"')
put("text modifytext",'text="probe";id=12')
put("removetext","id=12")
put("storyboard",'path="reference/edges.def"')
put("playbgm",'bgm="";volume=33')
put("modifybgm","volume=55")
put("playsnd","value=3,0;channel=1")
put("modifysnd","channel=1;volume=37")
put("sndpan","channel=1;abspan=2")
put("stopsnd","channel=1")


def jobs():
    for name,fields in SEEDS.items():
        first=next(iter(fields),"unexpected")
        bad="r23_invalid_identifier" if not fields or not fields[first].startswith('"') else "unquoted"
        for arm,params in [("normal",fields),("missing",{k:v for k,v in fields.items() if k!=first}),
                           ("invalid",{**fields,first:bad}),("inactive",fields),("sentinel",fields)]:
            yield dict(Name=name+"-"+arm,Kind=name,Field=first,Arm=arm,Fields=params,
                       Script="[Statedef -4]\n[State -4, compatibility]\ntype = "+name+"\ntrigger1 = "+("0" if arm=="inactive" else "1")+"\n"+
                       "".join(k+" = "+v+"\n" for k,v in params.items()))
