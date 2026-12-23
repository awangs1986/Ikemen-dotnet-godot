"""Observe actual offline fork, input and replay order without assigning a host clock to a branch."""
from collections import Counter, defaultdict
from copy import deepcopy
from team_sync import rows, difference, need


def linked(source,events,visits):
    """Compare the actual order: checkpoint, live/publish, live/replay/replay/publish."""
    native=defaultdict(dict)
    for r in rows(source):native[r["tick"]][r["phase"]]=r["values"]
    need(len(native)==1225 and len(visits)==306*7+2,"Visit inventory")
    expected=["save","live","publish","live","replay","replay","publish"]*306+["settlement","closed"]
    need([r["phase"] for r in visits]==expected and all(r["seq"]==i for i,r in enumerate(visits)),"Order")
    need(visits[-1]["sample"]=={"LivePasses":612,"preceding":len(visits)-1},"Unclosed stream")
    first={}
    counts=Counter()
    bad=Counter()
    proof=[]
    def compare(k,j,a,b):
        counts[k]+=1
        d=difference(a,b)
        if d:
            first.setdefault(k,dict(visit=j,**d))
            bad[k]+=1
    restores=[e for e in events if e["event"]=="restore"]
    repeats=[e for e in events if e["event"]=="replay"]
    need(len(restores)==306 and len(repeats)==612,"Native restore counts")
    def actor(value):
        return [value[k] for k in ("State","StateTime","Action","Life","Facing")]
    def inputs(value):
        return [value["Player1"],value["Player2"]]
    previous=None
    for group in range(306):
        offset=group*4
        saved,one,p1,two,r1,r2,p2=[r["sample"] for r in visits[7*group:7*group+7]]
        need(saved["Checkpoint"] and not saved["Replay"] and not any(v["Checkpoint"] for v in (one,two,r1,r2)),
             "Checkpoint classification")
        compare("snapshot",offset,saved["Before"],saved["After"])
        compare("live-start",offset,saved["Before"],one["Before"])
        compare("restore",offset+2,saved["After"],r1["Before"])
        compare("next-live",offset+1,one["After"],two["Before"])
        compare("next-replay",offset+3,r1["After"],r2["Before"])
        if previous:compare("between-windows",offset,previous,one["Before"])
        previous=two["After"]
        for step,(live,replay,publication) in enumerate(((one,r1,p1),(two,r2,p2))):
            j=offset+step
            k=2*group+step
            need(not live["Replay"] and replay["Replay"],"Replay classification")
            compare("saved-pass",j,live,dict(replay,Replay=False))
            compare("publication/time",j,live["After"]["MatchTime"],publication["MatchTime"])
            compare("publication/clock",j,live["After"]["GameTime"],publication["GameTime"])
            for a,b in (("CombatTick","Tick"),("CombatRng","RngState"),("ScriptGameTime","ScriptGameTime"),("Consumed","Input")):
                compare("publication/"+b,j,live[a],publication[b])
            need(repeats[k]["tick"]==j+2 and restores[group]["tick"]==offset+2,"Unbound restore")
            for label,absolute,v in (("live",j,live),("replay",j+2,replay)):
                frame=native[absolute]
                pre=frame["input"]
                post=frame["end"]
                compare(label+"/engine",absolute,pre["engine_tick"],v["CombatTick"])
                compare(label+"/game-time",absolute,pre["game_time"],v["ScriptGameTime"])
                compare(label+"/actor-input",absolute,pre["input"],inputs(v["Consumed"]))
                compare(label+"/rng",absolute,frame["motif-end"]["rng_state"],v["CombatRng"])
                compare(label+"/post-rng",absolute,frame["motif-end"]["rng_state"],v["After"]["RngState"])
                for ix,who in enumerate(("First","Second")):
                    player=post["players"][ix]
                    compare(label+"/"+who,absolute,[player[f] for f in ("state","state_time","action","life","facing")],actor(v[who]))
                proof.append(dict(index=absolute,branch=label,original=pre,end_rng=post["rng_state"],
                    motif_rng=frame["motif-end"]["rng_state"],sample=v,
                    publication=publication if label=="live" else None,
                    restore=restores[group] if label=="replay" and step==0 else None))
    end=visits[-2]["sample"]
    original=native[1224]
    compare("settlement/input",1224,original["input"]["input"],inputs(end["Input"]))
    compare("settlement/time",1224,original["input"]["game_time"],end["ScriptGameTime"])
    compare("settlement/rng",1224,original["motif-end"]["rng_state"],end["RngState"])
    returns=[e["values"]["match_time"] for e in source["events"] if "match_time" in e.get("values",{})]
    need(returns,"No native total")
    compare("settlement/match-time",1224,returns[-1],end["MatchTime"])
    negatives={}
    for path in (("Before","MatchTime"),("After","RngState"),("Consumed","Player1"),("First","Life"),("Checksum",)):
        altered=deepcopy(visits[4]["sample"])
        parent=altered
        for part in path[:-1]:parent=parent[part]
        parent[path[-1]]+=1
        diff=difference(visits[1]["sample"],dict(altered,Replay=False))
        need(diff and diff["field"]=="/"+"/".join(path),"Mutation escaped")
        negatives["/".join(path)]=diff
    return dict(first=first,counts=dict(counts),differences=dict(bad),negatives=negatives,
                settlement=end,windows=306,live=612,replayed=612),proof
