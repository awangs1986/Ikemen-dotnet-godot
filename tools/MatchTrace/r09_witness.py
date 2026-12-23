"""Extract R09 mirror witnesses from actual QuickVS observations and commit callbacks.

A witness establishes that the intended original branch ran. The caller must also
compare full traces, including phase order, attack and hurt geometry, and bind both
process receipts to the same approved scenario. A control flag alone is never
counted as a successful command.
"""
from collections import defaultdict
from r09_cases import GROUPS, make_tape


def require(ok, message):
    if not ok:
        raise ValueError(message)


def changes(series):
    return [[tick, value] for tick, value in enumerate(series) if tick >= 207 and value != series[tick-1]]


def observe(name, trace, phase_rows, reference, *, tape=None, validate_branch=True):
    if tape is None:
        tape = make_tape(name)
    _, player, branch = name.split("-")
    attack = int(player[1]) - 1
    defend = 1 - attack
    stop = tape["stop"]["tick"]
    stream = defaultdict(list)
    for row in trace["observations"]:
        if row["domain"] == "battle":
            stream[row["phase"]].append(row)
    ticks = list(range(stop + 1))
    for phase in ("input", "collision", "hit-check", "damage", "end"):
        require([r["tick"] for r in stream[phase]] == ticks, f"{name}: incomplete {phase}")
    args = tape["arguments"]
    lineup, = stream["match-lineup"]
    require(lineup["tick"] == 207 and lineup["values"]["fighters"] == [args[3], args[5]] and
            lineup["values"]["palettes"] == [2, 1] and lineup["values"]["stage"] == args[7], "Lineup")
    expected = {r["tick"]: r["players"] for r in tape["input"]}
    anchors = []
    for r in stream["input"]:
        tick, values = r["tick"], r["values"]
        require(values["input"] == expected.get(tick, [0, 0]), f"{name}: input {tick} {values['input']}")
        anchors.append(values["engine_tick"])
    require(len(set(anchors)) == len(ticks), "Duplicate engine tick")
    commits = [r if reference else r["sample"] for r in phase_rows if r["phase"] == "commit"]
    require([r["engine_tick"] for r in commits] == anchors, "Commit identity")
    players = [r["values"]["players"] for r in stream["end"]]
    require(next((r["tick"] for r in stream["end"] if r["values"]["round_state"] == 2), None) == 207, "Opening tick")
    require(all(len(p) == 2 for p in players), "Root count")
    hits = [[r["tick"], c["attacker"], c["target"], c["guarded"]] for r in stream["collision"]
            for c in r["values"]["resolved_contacts"]]
    unusual = [r["tick"] for r in stream["collision"] for c in r["values"]["resolved_contacts"]
               if c["reversed"] or c["projectile_id"] is not None]
    result = {"contacts": hits, "non_melee": unusual, "ticks": len(ticks), "players": []}
    checks = [r["values"] for r in stream["hit-check"]]
    result["contact_geometry"] = []
    for tick, attacker, target, guarded in hits:
        roles = checks[tick]["players"]
        attack_boxes = roles[attacker - 1]["attack" if reference else "world_attack"]
        hurt_boxes = roles[target - 1]["hurt" if reference else "world_hurt"]
        result["contact_geometry"].append([tick, len(attack_boxes or []), len(hurt_boxes or [])])
    samples = [r if reference else r["sample"] for r in phase_rows if r["phase"] == "hit-check"]
    require([r["engine_tick"] for r in samples] == anchors, "Hit-check identity")
    result["contact_poses"] = []
    for tick, attacker, target, guarded in hits:
        sample = samples[tick]
        poses = sample["players"] if reference else [sample["player1"], sample["player2"]]
        result["contact_poses"].append(dict(tick=tick, players=[[p[k] for k in
            ("id", "state", "state_time", "action", "air_element", "facing")] for p in poses]))
    for i in (0, 1):
        roots = [r["players"][i] if reference else r[f"player{i+1}"] for r in commits]
        ends = [p[i] for p in players]
        control = [p["control"] for p in roots]
        require(all(type(v) is bool for v in control), "Invalid control")
        require(all(p["air_element"] is not None for p in ends[207:]), "Missing AIR element")
        y = [p["position"][1] for p in ends]
        airborne = [t for t in ticks[207:] if y[t] < 0]
        pos = [p["position"] for p in ends]
        entry = {field: changes([p[field] for p in ends])
                 for field in ("state", "action", "life", "hit_pause_time")}
        entry.update(first_control=next((t for t in ticks[207:] if control[t]), None), control=changes(control),
                     pending=changes([p["pending_damage"] for p in roots]),
                     first_air=airborne[0] if airborne else None,
                     apex=min(airborne, key=y.__getitem__) if airborne else None,
                     land=next((t for t in ticks[207:] if y[t-1] < 0 <= y[t]), None),
                     last_life=ends[-1]["life"], last_control=control[-1],
                     positions={str(t): pos[t] for t in (208, 209, 234, 235, 277, 278, 281, 288, 319, 359, stop)})
        # ctrl() denotes a flag at commit. Commands are dispatched on later input callbacks.
        if hits:
            t = hits[0][0]
            entry["regained_control"] = next((j for j in ticks[t:] if control[j] and not control[j-1]), None)
        result["players"].append(entry)
    result["attack_slot"] = attack + 1
    result["branch"] = branch
    result["gaps"] = branch_gaps(branch, attack, defend, players, result) if validate_branch else []
    return result


def branch_gaps(branch, attack, defend, players, result):
    gaps = []
    history = result["historical_departures"] = []
    def historical(ok, key):
        if not ok:
            history.append(key)
    def check(ok, key):
        if not ok:
            gaps.append(key)
    def state(t, slot):
        return players[t][slot]["state"]
    def contact(t, guard=False):
        return [t, attack + 1, defend + 1, guard]
    def entered(slot, states):
        seq = iter([s for _, s in result["players"][slot]["state"]])
        return all(s in seq for s in states)
    a, d = (result["players"][i] for i in (attack, defend))
    hits = result["contacts"]
    check(a["first_control"] == d["first_control"] == 207, "opening-control")
    check(not result["non_melee"], "unexpected-reversal-or-projectile")
    check(all(attack_count > 0 and hurt_count > 0 for _, attack_count, hurt_count in result["contact_geometry"]),
          "contact-without-boxes")
    check(a["last_control"] and d["last_control"], "control-before-stop")
    if branch in GROUPS["air"]:
        guard = branch in ("standguard", "airguard")
        check(state(285, attack) == 200, "standing-X")
        t = hits[0][0] if hits else None
        check(t is not None and t >= 285 and hits == [contact(t, guard)], "standing-X-contact")
        historical(t == 288, "contact-at-288")
        states = {"airguard": [154, 155, 52, 0], "jumphit": [5020, 5030, 52, 0],
                  "standguard": [150, 151, 130], "standhit": [5000, 5001, 0]}[branch]
        historical(entered(defend, states), "KFM720-recovery-chain")
        historical(d["life"] == ([] if guard else [[289, 977]]), "KFM720-life")
        check(t is not None and state(t, defend) == states[0] and entered(defend, states[:2]),
              "guard-or-hit-states")
        check(not d["life"] if guard else len(d["life"]) == 1 and d["last_life"] < players[207][defend]["life"],
              "guard-or-hit-life")
        if branch in ("airguard", "jumphit"):
            check(t is not None and d["first_air"] is not None and d["land"] is not None and
                  d["first_air"] < t < d["land"], "jump")
    elif branch in GROUPS["low"] + GROUPS["counter"]:
        guarded = branch == "crouchguard" or branch in GROUPS["counter"]
        check(state(281, attack) == 440, "low-attack")
        historical(hits[:1] == [contact(290, guarded)], "low-at-290")
        check(hits and hits[0][1:] == contact(0, guarded)[1:], "low-contact")
        check(entered(defend, [152, 153] if guarded else [5070, 5071, 5110]), "low-states")
        if branch == "highlow":
            historical(state(283, defend) == 130, "standing-at-283")
            check(entered(defend, [130, 5070]), "standing-against-low")
        if branch in GROUPS["counter"]:
            when = int(branch[-3:])
            check([t for t, s in d["state"] if s == 400] == ([] if when == 315 else [when]), "counter-boundary")
        elif branch == "follow":
            historical(hits == [contact(290), contact(341)], "follow-at-341")
            check(len(hits) == 2 and hits[1][1:] == contact(0)[1:] and
                  entered(defend, [5110, 5080, 5081, 5110]), "follow")
        else:
            check(len(hits) == 1 and not entered(defend, [5080]), "no-second-contact")
        historical(d["life"] == ([] if guarded else [[291, 928]] + ([[342, 909]] if branch == "follow" else [])),
                   "low-life")
        check(len(d["life"]) == (0 if guarded else 2 if branch == "follow" else 1), "low-life-changes")
    elif branch in ("throwfront", "throwback"):
        check(hits == [contact(278)] and state(278, attack) == 810 and state(278, defend) == 820, "throw-grab")
        historical(state(319, defend) == 821 and state(359, defend) == 5100 and d["last_life"] == 922, "throw-timing-life")
        check(entered(defend, [820, 821, 5100, 5110, 5120, 0]) and
              d["last_life"] < players[207][defend]["life"], "throw-release")
    else:
        check(not hits and not a["life"] and not d["life"], "unintended-contact")
        pos = a["positions"]
        dx = (pos["277"][0] - pos["208"][0]) * (1 if attack == 0 else -1)
        if branch in ("reverse", "whiff"):
            check(state(285, attack) == 200 and (dx < 0 if branch == "reverse" else dx == 0), "whiff")
        elif branch == "step":
            check(dx > 0 and entered(attack, [20, 0]), "step")
        elif branch == "jump":
            check(entered(attack, [40, 50, 52, 0]) and a["land"] is not None, "jump")
        elif branch == "far":
            check(state(278, attack) == 210 and dx == 0, "throw-out-of-range")
        elif branch == "nothrow":
            check(dx > 0 and not entered(attack, [810]), "no-Y")
        elif branch in GROUPS["depth"]:
            z = [p[attack]["position"][2] for p in players]
            sign = {"up": -1, "down": 1, "idle": 0}[branch]
            check(all((z[t] * sign > 0 if sign else z[t] == 0) for t in range(209, 235))
                  and all(v == z[234] for v in z[235:]) and
                  all(p[defend]["position"][2] == 0 for p in players), "depth")
    return gaps


# Literal command targets for the stock fighters' throw sequences.
# The three command digests bind this table to the stock archive, not to arbitrary fighters.
COMMANDS = {
    "kfm720": ("kfm720.cmd", "8901f1ba9eed2d8c4d3faee732adafdbbf14e312bb8a73dd252b102c99c30502"),
    "kfm_zss": ("command.zss", "c852ec0aa4733345efc3fa82fe11a18b4b30de0dfc730b03a5f85ac46dae6c37"),
    "kfm_zaxis": ("command.zss", "a25a191acd430f7b59c64c3f7038f13e09933eee4049a582d5f0b23499e691e2"),
}
COMMON = {100, 105, 195, 800, 200, 210, 230, 240, 400, 410, 430, 440, 600, 610, 630, 640,
          1000, 1010, 1020, 1050, 1060, 1070, 1100, 1110, 1120, 1200, 1210, 1220, 1300, 1320,
          1340, 1400, 1410, 1420, 3000, 3050}
DEPTH = {10, 20, 40, 45, 110, 115}


def ledger(assets, passed):
    """Only adjacent battle/end transitions, never inferred instantaneous throw entries."""
    table = {}
    for fighter, (script, digest) in COMMANDS.items():
        key = f"chars/{fighter}/{script}"
        require(assets[key] == digest, "Changed command source " + key)
        goals = COMMON | (DEPTH if fighter == "kfm_zaxis" else set())
        observed = {}
        public = {}
        for name, record in passed.items():
            if name.split("-")[0] != fighter:
                continue
            a, b = record["witnesses"]["go"], record["witnesses"]["gd"]
            require(a == b and not a["gaps"], "Unpaired witness")
            for i, player in enumerate(a["players"], 1):
                for t, s in player["state"]:
                    if t <= 207:
                        continue
                    item = dict(case=name, tick=t, slot=i)
                    if s in goals:
                        observed.setdefault(s, item)
                    if s in (150, 151, 152, 153, 154, 155, 810, 820, 821, 5080, 5081):
                        public.setdefault(s, item)
        table[fighter] = dict(script=key, sha256=digest, observed=observed, missing=sorted(goals - observed.keys()),
                              public_and_throw=public)
    return table


def counter_boundary(name, baseline, probe):
    """Confirm the single changed bit and all earlier battle observations against the crouch guard."""
    fighter, slot, branch = name.split("-")
    require(branch in GROUPS["counter"], name)
    tick = int(branch[-3:])
    defender = 2 - int(slot[1])
    def inputs(doc):
        return [row["values"]["input"] for row in doc["observations"]
                if row["domain"] == "battle" and row["phase"] == "input"]
    def prefix(doc):
        return [row for row in doc["observations"] if row["domain"] == "battle" and row["tick"] < tick]
    base, actual = inputs(baseline), inputs(probe)
    require(len(base) == len(actual) == 422, "Counter input duration")
    expected = list(base[tick])
    require(not expected[defender] & 128, "Baseline already pressed X")
    expected[defender] |= 128
    require(actual == base[:tick] + [expected] + base[tick+1:], "Counter input isolation")
    left, right = prefix(baseline), prefix(probe)
    require(left == right and left, "Counter prefix changed before X")
    return dict(baseline=f"{fighter}-{slot}-crouchguard", tick=tick, player=defender + 1,
                before=base[tick], after=actual[tick], identical_prefix_rows=len(left))
