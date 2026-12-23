"""Authored context checks for four controller grammars. Keep the native default separate from forced strict mode."""
SEEDS={
    "assertspecial":("flag=Invisible","","flag2=Invisible","flag=UnknownR23","flag=Invisible;flag2=NoShadow","enabled=1","flag8=Invisible"),
    "transformsprite":("xshear=0.25","","redirectid=56","window=1,2,3,4","focallength=250","xshear=wrongr23","projection=orthographic"),
    "trans":("trans=addalpha;alpha=128,64","","alpha=128,64","trans=r23_invalid_identifier;alpha=128,64","trans=none","trans=add;alpha=r23_bad","trans=sub;alpha=1,2"),
    "modifybgctrl3d":("id=1;value=1","value=1","ctrlid=1;value=1","id=1;ctrlid=7;value=1","id=bad_r23;value=1","id=1;time=2,3,4","id=1;value=0,1")
}
CASES=tuple("-".join((kind,lang,version,setting)) for kind in SEEDS for lang in ("cns","zss")
    for version in ("legacy","ikemen") for setting in ("default","strict"))
ARMS=("positive","empty","alt","mixed","other","extra","tail","sentinel")

def jobs():
    for case in CASES:
        kind,lang,version,setting=case.split("-")
        values=SEEDS[kind]
        for arm,fields in zip(ARMS,(*values,values[0]),strict=True):
            data=[s.split("=",1) for s in fields.split(";") if s]
            if lang=="cns":
                script="[Statedef -4]\n[State -4, context]\ntype = "+kind+"\ntrigger1 = 1\n"+"".join(k+" = "+v+"\n" for k,v in data)
            else:
                script="[Statedef -4]\n"+kind+" { "+"".join(k+": "+v+"; " for k,v in data)+"}\n"
            yield dict(Name=case+"-"+arm,Case=case,Kind=kind,Lang=lang,Version=version,Mode=setting,Arm=arm,Script=script)
