"""Compare script clocks and actual submitted requests. Never infer displayed colors."""
from blend_matrix import ARMS, GROUPS

MODES={"opaque":0,"add":1,"subtract":2,"subtract-add":3,None:4}
PROJECTION={"orthographic":0,"perspective":1,"perspective2":2}
DEFAULT=[4,255,0]


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[blend]" not in line:continue
        group,site,*values=line.partition("[blend]")[2].split()
        need(len(values)==10,"Unexpected blend marker")
        rows.append([group,site,*map(int,values)])
    return rows


def palette(effect):
    if effect is None:return None
    def rgb(key):return [effect[key][k] for k in ("red","green","blue")]
    return dict(add=rgb("add"),mul=rgb("multiply"),color=effect["color"],hue=effect["hue"],invert=effect["invert"])


def submitted(body,blend,tick,errors):
    def weights(data):
        if data is None:return DEFAULT
        return [MODES[data.get("blend")],data["source_alpha"],data["destination_alpha"]]
    local=body.get("sprite_transform",{})
    clip=local.get("window",{})
    slot=body["slot"]
    layer=body["sprite_layer"]
    priority=body["sprite_priority"]
    display=body["draw_transparency"]
    mode,a,b=weights(display)
    if not (body["visible"] and body["textured"] and body["group"]==body["number"]==0 and
            body["z_index"]==1032+520*layer+priority and
            display["normalized_destination_alpha"]==(255-a if a+b==256 else b)):
        errors.append(dict(reason="sprite, layer or normalized destination",tick=tick,body=body))
    return dict(slot=slot,facing=body["facing"],raw=weights(body.get("transparency")),draw=[mode,a,b],
        layer=layer,priority=priority,under=body["draw_under"],pos=[body["sprite_origin"][k] for k in ("x","y")],
        window=[clip.get(k,0) for k in ("left","top","right","bottom")],shear=local.get("x_shear",0),
        focal=local.get("focal_length",2048),projection=PROJECTION[local.get("projection","orthographic")],
        local=palette(body.get("palette_effect")),all=palette(blend.get("all_palette")),
        bg=palette(blend.get("stage_palette",{}).get("global")))


def expected(group,arm,tick,slot):
    if arm!="active" or group=="visual":return DEFAULT
    return {
         5:[1,255,255],6:[1,41,128],7:[1,120,136],8:[0,0,255],
         9:[2,255,255] if group=="legacy" else [2,25,40],10:[3,51,104],
         11:[4,11,22],12:[1,55,90] if slot==2 else DEFAULT,13:[1,254,5]
    }.get(tick,DEFAULT)


def sample(name,trace,lines,sidecar,original):
    lang,group,arm=name.split("-")
    series=markers(lines)
    readings={}
    errors=[]
    for case,site,tick,slot,owner,facing,*v in series:
        key=tick,slot,site
        need(key not in readings and case==group and slot in (1,2) and owner==55+slot and
             facing==(1 if slot==1 else -1),"Duplicate or wrong subject")
        readings[key]=v
    need(len(readings)==40,"Missing or surplus script readings")
    frames={}
    def save(p,tick,data):
        slot=data["slot"]
        need((tick,slot) not in frames,"Repeated world submission")
        frames[tick,slot]=dict(tick=tick,refresh=p,**data)
    if original:
        for row in sidecar:
            if row["event"]!="blend" or not 5<=row["tick"]<=14:continue
            need(row["slot"] in (1,2) and row["id"]==55+row["slot"] and row["queued"],"Sprite owner or queue")
            subset={k:row[k] for k in ("slot","facing","layer","priority","under","pos","window","shear","focal",
                                       "projection","local","all","bg")}
            save(row["pass"],row["tick"],dict(raw=[row["trans"],*row["alpha"]],draw=[row["mode"],*row["weights"]],**subset))
    else:
        history=[]
        for row in sidecar:
            data=row.get("sample")
            if row["phase"]=="frame":
                delta=data.get("console_delta")
                if delta:
                    keep=delta["keep_last"]
                    need(0<=keep<=len(history) and delta["tick"]==data["tick"] and
                        delta["script_game_time"]==data["script_game_time"] and
                        delta["game_time"]==row["game_time"],"Unbound console")
                    history=(history[-keep:] if keep else [])+delta["append"]
                    need(len(history)==delta["count"],"Unreconstructable queue")
                    for command in markers(delta["append"]):
                        need(command[2]==delta["script_game_time"],"Incorrect print timing")
            if row["phase"]!="world-submitted" or not 5<=data["tick"]<=14:continue
            blend=data["blend"]
            need(len(blend["bodies"])==data["fighters"]==2,"Wrong number of submitted sprites")
            for body in blend["bodies"]:save(row["pass"],data["tick"],submitted(body,blend,data["tick"],errors))
        need(markers(history)==series,"Submitted script and retained console differ")
    for tick in range(5,15):
        for slot in (1,2):
            point=frames[tick,slot]
            sign=1 if slot==1 else -1
            raw=expected(group,arm,tick,slot)
            visual=group=="visual" and arm=="active"
            overlap=visual and tick in (6,7,8,9)
            projected=visual and tick in (10,11)
            want=dict(raw=raw,draw=raw if raw[0]!=4 else [0,255,0],facing=sign,
                 layer=sign if visual and tick==9 else 0,under=False,
                 priority=sign*{6:7,7:-7,9:-4}.get(tick,0) if visual else 0,
                 pos=[0,-4] if overlap else [-60*sign,0],
                 window=[-7*sign,-18,5*sign,-2] if projected else [0]*4,
                 shear=0.25 if projected else 0,projection=tick-9 if projected else 0,focal=160 if projected else 2048)
            for k,v in want.items():
                if point[k]!=v:errors.append(dict(tick=tick,slot=slot,key=k,want=v,got=point[k]))
            redirected=group!="visual" and arm=="active" and tick==12 and slot==2
            if readings[tick,slot,"before"][:2]!=(raw[1:] if redirected else DEFAULT[1:]):
                errors.append(dict(tick=tick,slot=slot,unexpected_before=readings[tick,slot,"before"]))
            if readings[tick,slot,"after"][:2]!=raw[1:]:
                errors.append(dict(tick=tick,slot=slot,alpha=readings[tick,slot,"after"],expected=raw[1:]))
            if not visual and any(point[k] is not None for k in ("local","all","bg")):
                errors.append(dict(tick=tick,slot=slot,unexpected_palette=point))
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=[frames[k] for k in sorted(frames)],gaps=errors)


def assess(cases):
    issues=[]
    controls=[]
    for i,side in enumerate(("go","gd")):
        for group in GROUPS:
            for arm in ARMS:
                if cases["cns-"+group+"-"+arm]["witnesses"][i]!=cases["zss-"+group+"-"+arm]["witnesses"][i]:
                    issues.append([side,group,arm,"language"])
            for lang in ("cns","zss"):
                def take(arm):return cases[lang+"-"+group+"-"+arm]["witnesses"][i]
                if take("false")!=take("deleted"):issues.append([side,lang,group,"disabled"])
                fields={"visual":("pos","layer","priority","projection","window","shear","focal","local","all","bg")}
                for key in fields.get(group,("raw","draw")):
                    changes=[]
                    for row,base in zip(take("active")["draws"],take("false")["draws"],strict=True):
                        if row[key]!=base[key]:changes.append([row["tick"],row["slot"]])
                    if not changes:issues.append([side,lang,group,key,"non-discriminating"])
                    controls.append([side,lang,group,key,changes])
                if group=="visual":
                    rows=take("active")["draws"]
                    for key in ("local","all","bg"):
                        if any(r[key] for r in rows if r["tick"]==14 or key=="local" and r["slot"]==2):
                            issues.append([side,lang,key,"wrong recipient or expiry"])
                    if len({r["local"]["add"][0] for r in rows if r["local"]})<3:
                        issues.append([side,lang,"missing color wave"])
        for lang in ("cns","zss"):
            records=[cases[lang+"-"+v+"-active"]["witnesses"][i]["draws"] for v in ("legacy","ikemen")]
            changed=[[left["tick"],left["slot"]] for left,right in zip(*records,strict=True) if left!=right]
            if changed!=[[9,1],[9,2]]:issues.append([side,lang,"unexpected version effect",changed])
    return dict(issues=issues,controls=controls)
