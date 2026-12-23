"""Validate ordering and provenance of actual QuickVS rows independently of Go parity."""
from collections import Counter, defaultdict
from itertools import zip_longest
import json


def need(ok, message):
    if not ok:
        raise ValueError(message)


def parse_rows(data):
    need(0 < len(data) <= 64*1024**2 and data.endswith(b"\n"), "Missing or truncated QuickVS sidecar")
    lines = data.splitlines()
    need(1 < len(lines) <= 65536, "Invalid sidecar length")
    rows = [json.loads(line) for line in lines]
    tail = rows[-1]
    need(tail["phase"] == "closed" and tail["seq"] == tail["sample"]["preceding_rows"] == len(rows)-1
         and 1 <= tail["pass"]+1 == tail["sample"]["passes"] <= 4096, "Missing or inconsistent close receipt")
    return rows



def inspect_consumption(passes,check):
    """Reconcile calls at the actual input, damage, RNG, sound and scene-graph boundaries."""
    prior = None
    pending = []
    prior_world = None
    pure_draws,dispatched,published,direct,split_tail=0,0,0,0,0
    witnesses={}
    for p,group in passes.items():
        sites={r["phase"]:r for r in group}
        start,stop=group[0],group[-1]
        timing=start["sample"]["timing"]
        actor,tail=timing["logic_pending"],timing["completes_logic_tick"]
        tick=timing["tick"]
        before,after=start["consumption"],stop["consumption"]
        if prior is not None:check(before==prior,"consumption-between-passes",p)
        prior=after
        for player in ("player1","player2"):
            a,b=before[player],after[player]
            updates=b["command_updates"]-a["command_updates"]
            sampled=b["command_samples"]-a["command_samples"]
            applied=b["damage_applications"]-a["damage_applications"]
            check(updates==int(actor) and 0<=sampled<=updates,"command-consumption",dict(p=p,player=player,before=a,after=b))
            check(0<=applied<=int(actor) and (applied or a["buffered_damage"]==b["buffered_damage"]),
                  "damage-consumption",dict(p=p,player=player,before=a,after=b))
            if applied:witnesses.setdefault("first_damage",dict(p=p,player=player,before=a,after=b))
            for row in group:
                state=row["consumption"][player]
                if actor and row["phase"]=="input":
                    check(state["command_updates"]==b["command_updates"] and state["command_samples"]==b["command_samples"] and
                          state["damage_applications"]==a["damage_applications"],"command-stage",p)
                if row["phase"]=="roots-action-end":check(state==b,"damage-stage",p)
        check(after["random_draws"]>=before["random_draws"],"RNG-counter",p)
        world=sites.get("world-submitted",{}).get("sample")
        check(world is not None and world["tick"]==tick and world["fighters"]==2,"world-submit",p)
        if not actor and not tail:
            pure_draws+=1
            check(all(r["consumption"]==before and r["rng_state"]==start["rng_state"] for r in group),
                  "repeated-draw-consumption",p)
            check(world==prior_world and "sound-dispatch" not in sites and "frame" not in sites,
                  "repeated-draw-state",p)
            witnesses.setdefault("pure_draw",dict(p=p,world=world,before=before,after=after))
        prior_world=world
        if actor or tail:
            sound=sites.get("sound-dispatch",{}).get("sample")
            check(sound is not None and sound["tick"]==tick and sound["accepted"]==len(sound["events"]),
                  "sound-acceptance",p)
            if sound is not None:
                pending.extend(sound["events"][:sound["accepted"]])
                dispatched+=sound["accepted"]
                if sound["events"]:witnesses.setdefault("first_sound",dict(p=p,sample=sound))
        if tail:
            frame=sites.get("frame",{}).get("sample")
            check(frame is not None and pending==frame["events"] and frame["sound_event_count"]==len(pending) and
                  all(e["tick"]==tick and e["ordinal"]==i for i,e in enumerate(pending)),"sound-sequence",p)
            if frame:published+=frame["sound_event_count"]
            if actor:direct+=1
            else:split_tail+=1
            pending=[]
    check(not pending and dispatched==published,"sound-total",dict(dispatched=dispatched,published=published))
    return dict(pass_count=len(passes),pure_draws=pure_draws,dispatch_events=dispatched,published_events=published,
                single_pass_commits=direct,delayed_commits=split_tail,final_counters=prior,witnesses=witnesses)
