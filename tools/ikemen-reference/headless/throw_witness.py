"""Decode actual -2 script observations and committed object lifetimes in R19."""
from collections import defaultdict
import re
from throw_matrix import MODES, NAMES

FIELDS = ("game_time", "state", "state_time", "state_owner", "custom_state",
          "action", "air_slot", "sprite_slot", "custom_air", "control", "is_bound", "hit_pause")


def split_markers(lines):
    owners, motions = [], []
    for line in lines:
        for match in re.finditer(r"\[throw-(owner|motion)\]\s+([^\r\n\[]+)", line):
            group, payload = match.groups()
            cells = payload.strip().split()
            if group == "owner":
                owners.append([cells[0], *map(int, cells[1:])])
            else:
                if len(cells) != len(FIELDS):
                    raise ValueError("Missing throw-motion field: " + line)
                motions.append(dict(zip(FIELDS, map(int, cells))))
    return owners, motions


def sample(name, trace, lines, phases, reference):
    label = name.removesuffix("-base")
    if label not in NAMES or trace["completion"] != "complete":
        raise ValueError(name)
    gaps, departures = [], []
    def check(ok, reason):
        if not ok:
            gaps.append(reason)
    table = defaultdict(list)
    for row in trace["observations"]:
        if row["domain"] == "battle" and row["phase"] in ("input", "end", "helpers", "damage", "object-contacts"):
            if row["tick"] != len(table[row["phase"]]):
                raise ValueError("Out-of-order " + row["phase"])
            table[row["phase"]].append(row["values"])
    n = 25 if label in ("landing","recovery") else 18
    for key in ("input","end","helpers","damage","object-contacts"):
        if len(table[key]) != n:
            raise ValueError("Incomplete " + key)
    clocks = [r["game_time"] for r in table["input"]]
    engine_ticks = [r["engine_tick"] for r in table["input"]]
    check(len(set(clocks)) == n and len(set(engine_ticks)) == n, "clock-identity")
    commits = [r if reference else r["sample"] for r in phases if r["phase"] == "commit"]
    by_tick = {r["engine_tick"]: r for r in commits}
    p2 = [by_tick[t]["players"][1] if reference else by_tick[t]["player2"] for t in engine_ticks]
    victim = [r["players"][1] for r in table["end"]]
    check(all(p["id"] == 57 for p in p2), "receiver-id")
    owners, records = split_markers(lines)
    observations = [None] * n
    if not name.endswith("-base"):
        wanted = [i for i in range(n) if not (label in ("pause","super") and 3 <= i <= 5)]
        observed = []
        for record in records:
            if record["game_time"] not in clocks:
                gaps.append("script-outside-window")
                continue
            t = clocks.index(record["game_time"])
            if observations[t] is not None:
                raise ValueError("Repeated script clock")
            observations[t] = record
            observed.append(t)
            foreign = record["state"] == 880
            check((record["state_owner"],record["custom_state"]) == ((56,1) if foreign else (57,0)), "state-owner")
            check(record["sprite_slot"] == 2 and (record["air_slot"],record["custom_air"]) ==
                  ((1,1) if record["action"] == 881 else (2,0)), "animation-owner")
        check(observed == wanted, "script-coverage")
    else:
        check(not records, "unexpected-probe")
    contacts = [[t,c["attacker_id"],c["target_id"]] for t,r in enumerate(table["object-contacts"])
                for c in r["contacts"]]
    expected = [] if label == "whiff" else [[0,58,57]]
    if label in ("interrupt","recovery"):
        expected.append([3,59,58])
    if label in ("landing","recovery"):
        expected.append([20,57,58])
    check(expected == contacts, "object-contact-order")
    helpers = []
    for t,row in enumerate(table["helpers"]):
        actors = {h["id"]:h for h in row["helpers"]}
        check(len(actors) == len(row["helpers"]), "reused-helper-id")
        for key,h in actors.items():
            root = 56 if key == 58 else 57
            check(key in (58,59) and (h["parent_id"],h["root_id"],h["helper_id"]) ==
                  (root,root,80 if key == 58 else 81), "helper-family")
        helpers.append([[h[k] for k in ("id","parent_id","root_id","helper_id","slot","target_ids","bind_time",
                                             "binder_id","hit_pause_time","facing")] for h in actors.values()])
    check(any(helpers), "no-helper")
    life = [p["life"] for p in victim]
    if label == "whiff":
        check(all(p["state"] == 0 and p["control"] for p in p2) and all(v == 1000 for v in life), "whiff")
    else:
        check(life[:2] == [1000,970] and table["damage"][0]["players"][1]["pending_damage"] == 30, "charge")
        check(any(p["state"] == 880 for p in victim), "takeover")
        if not name.endswith("-base"):
            check(any(row and row["is_bound"] for row in observations), "no-bound-read")
        if label in ("interrupt","recovery"):
            check(victim[3]["state"] == 5050, "interruption")
        if label in ("landing","recovery"):
            floor = 8 if label=="recovery" else 10
            check([victim[t]["state"] for t in (floor,floor+2,floor+4,18)] == [5100,5120,0,200]
                  and p2[floor+4]["control"] and table["input"][18]["input"] == [0,16], "landing-recovery")
        elif label == "round-bound":
            check(life[3] == 0 and table["end"][4]["round_state"] == 3, "KO-during-binding")
        elif label != "interrupt":
            check(any(p["state"] == 0 and p["control"] for p in p2[5:]), "no-return")
        if label in ("turn","wall-left","wall-right"):
            target = {"turn":-23,"wall-left":-145,"wall-right":145}[label]
            check(victim[2]["position"][0] == target, "turn-or-wall")
        if label == "freeze-target":
            check([p["hit_pause_time"] for p in victim[2:5]] == [2,1,0] and victim[6]["state"] == 880,
                  "target-only-pause")
    return dict(group="original" if label in MODES else "extension", ticks=n, owners=owners, motion=observations,
                absent=[i for i,v in enumerate(observations) if v is None], contacts=contacts,
                helpers=helpers, life=life, states=[p["state"] for p in victim],
                control=[p["control"] for p in p2], gaps=sorted(set(gaps)))
