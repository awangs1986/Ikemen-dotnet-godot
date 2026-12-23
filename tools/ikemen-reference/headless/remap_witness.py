"""Read the original sprite axis and palette slots against the live Godot submission."""
from remap_matrix import ARMS
from struct import unpack_from


def need(ok,reason):
    if not ok:raise ValueError(reason)


def markers(lines):
    rows=[]
    for line in lines:
        if "[remap]" not in line:continue
        group,site,*values=line.partition("[remap]")[2].split()
        need(group=="art" and len(values)==9,"Unexpected remap marker")
        rows.append([group,site,*map(int,values)])
    return rows


def axes(slot,pose):return [slot*4+pose,12+slot+pose*3]


def art(raw,slot):
    need(raw[:12]==b"ElecbyteSpr\0" and raw[15]==2,"Atlas format")
    base,n,pal,count,local,length,tail,size=unpack_from("<8I",raw,36)
    need(n==count==2 and tail==local+length==len(raw) and size==0,"Tables")
    colors=[]
    for pose in (0,1):
        group,key,w,h,x,y,link,fmt,depth,offset,total,index,bank=unpack_from("<HHHHhhHBBIIHH",raw,base+pose*28)
        need([group,key,x,y,index]==[0,pose,*axes(slot,pose),pose] and w==2*x and h==y and depth==8 and
             link==fmt==bank==0 and total==w*h and set(raw[local+offset:local+offset+total])=={1,2},"Sprite")
        g,k,entries,link,start,length=unpack_from("<HHHHII",raw,pal+pose*16)
        need((g,k,entries,link,length)==(1,pose+1,256,0,1024),"Palette")
        colors.append(tuple(raw[local+start+4:local+start+8]))
    return colors


def sample(name,trace,lines,sidecar,original):
    lang,arm=name.split("-")
    series=markers(lines)
    readings={}
    errors=[]
    for group,site,tick,slot,owner,facing,*v in series:
        key=tick,slot,site
        need(key not in readings and slot in (1,2) and owner==55+slot and facing==(1 if slot==1 else -1),"Wrong subject")
        readings[key]=v
    need(len(readings)==40,"Sample count")
    frames={}
    def save(p,tick,slot,pose,palette):
        need((tick,slot) not in frames and pose in (0,1) and palette in (0,1),"Invalid sprite")
        frames[tick,slot]=[p,tick,slot,pose,palette]
    if original:
        for row in sidecar:
            if row["event"]!="remap" or not 5<=row["tick"]<=14:continue
            slot=row["slot"]
            need(slot in (1,2) and row["id"]==55+slot and row["queued"],"Sprite owner or queue")
            pose=[axes(slot,p) for p in (0,1)].index(row["axis"])
            need(row["source"]==pose,"Wrong atlas")
            save(row["pass"],row["tick"],slot,pose,row["resolved"])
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
            for body in blend["bodies"]:
                need(body["group"]==0 and body["textured"] and body["visible"],"Missing sprite")
                index=body["number"]
                mapping=body.get("palette_remap",{}).get("indices",[])
                save(row["pass"],data["tick"],body["slot"],index,mapping[index] if index<len(mapping) else index)
        need(markers(history)==series,"Console drift")
    for tick in range(5,15):
        for slot in (1,2):
            row=frames[tick,slot]
            live=arm=="active"
            pose=int(live and (slot==1 and tick in (9,10) or slot==2 and tick==12))
            slot_index=int(live and (slot==1 and tick in (5,6,9) or slot==2 and tick==12))
            if row[3:]!=[pose,slot_index]:errors.append(dict(tick=tick,slot=slot,expected=[pose,slot_index],actual=row))
            if slot==1 or tick not in (12,13):
                observed=readings[tick,slot,"after"]
                if observed[:4]!=[0,1,1,slot_index+1]:errors.append(dict(tick=tick,slot=slot,script=observed))
    return dict(ticks=sum(r["domain"]=="battle" and r["phase"]=="end" for r in trace["observations"]),
                script=series,draws=[frames[k] for k in sorted(frames)],gaps=errors)


def assess(cases):
    controls=[]
    issues=[]
    for i,side in enumerate(("go","gd")):
        for lang in ("cns","zss"):
            def take(arm):return cases[lang+"-"+arm]["witnesses"][i]
            if take("false")!=take("deleted"):issues.append([side,lang,"disabled"])
            for pos,name in ((3,"sprite"),(4,"palette")):
                changed=[a[1:3] for a,b in zip(take("active")["draws"],take("false")["draws"],strict=True) if a[pos]!=b[pos]]
                if not changed:issues.append([side,lang,name])
                controls.append([side,lang,name,changed])
        for arm in ARMS:
            if cases["cns-"+arm]["witnesses"][i]!=cases["zss-"+arm]["witnesses"][i]:
                issues.append([side,arm,"language"])
    return dict(issues=issues,controls=controls)
