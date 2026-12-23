"""Recreate the R10 inputs or compare two retained evidence folders without starting a game."""

import argparse
from collections import Counter, defaultdict
from decimal import Decimal, ROUND_HALF_UP
from itertools import zip_longest
import hashlib
import json
from pathlib import Path

from check_quick_versus import read_stats


SEED = Path(__file__).resolve().parents[3] / "tools/ikemen-reference/headless/arcade-continue-clock.json"
QUICK = ("-p1 kfm_zss -p2 kfm_zss -s stages/kfm.def -p1.ai 8 -p2.ai 8 "
         "-rounds 1 -time 9 -log quick-match.log").split()
BOARD = [
    dict(chars=["kfm_zss"], name="AAA", score=54321, time=34.5, win=8),
    dict(chars=["kfm720"], name="BBB", score=12345, time=67.25, win=6),
]
PROFILES = ("arcade-known", "arcade-first-run")
CASES = {"baseline": (*PROFILES, "idle-empty", "idle-saved", "quick-ai8"),
         "active": (*PROFILES, *(s + "-early" for s in PROFILES))}
ROSTER = "45463cc9b2b0aa66c197c3e46a1ec6e4c9f1403e4ca2a00baac043e544bbe35e"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def distinct(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "Repeated JSON key")
    return result


def read(path):
    return json.loads(path.read_bytes(), object_pairs_hook=distinct)


def encode(value):
    return (json.dumps(value, indent=2) + "\n").encode()


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def payload(batch, name):
    require(name in CASES[batch], "Unknown case")
    fresh = name.startswith("arcade-first-run")
    result = {} if fresh else {"config.ini": b"[Config]\nFirstRun = 0\n"}
    scene = dict(schema=1, id="r10-" + name, entry="game", seed=1729, arguments=["-nojoy", "-nosound"],
                 ui_from_startup=True, prevent_frame_skip=True, observe_match_lineup=True, input=[])
    if name.startswith("arcade-"):
        rows = read(SEED)["input"]
        expected = [("ui", t, [16, 0]) for t in (245, 285, 335, 385, 435)] + [("battle", 110, [32, 0])]
        require([(r["domain"], r["tick"], r["players"]) for r in rows] == expected, "Navigation seed changed")
        scene["input"] = rows
        if fresh:
            scene["observe_welcome_boundary"] = True
            for row in rows:
                if row["domain"] == "ui":
                    row["tick"] += 40
            rows.insert(0, dict(domain="ui", tick=242, players=[16, 0]))
        scene.update(limits=dict(ui=7200, battle=16000, postmatch=5200), observe_continue_credits=True,
                     observe_damage=True, stop=dict(domain="ui", event="title-return"))
        if batch == "active":
            start = 233 if name.endswith("-early") else 260
            for t in range(221, 501):
                attack = t >= start and (t - start) % 18 == 0
                rows.append(dict(domain="battle", tick=t, players=[136 if attack else 8, 0]))
    elif name.startswith("idle-"):
        rows = [dict(lose=0, consecutive=0, tmode=0, ailevel=0, **r) for r in BOARD]
        data = {} if name == "idle-empty" else {"modes": {"arcade": {"ranking": rows}}}
        result["stats.json"] = (json.dumps(data, sort_keys=True, separators=(",", ":")) + "\n").encode()
        scene.update(seed=22, id="r10-idle", limits=dict(ui=7200, battle=7600),
                     stop=dict(domain="ui", event="demo-cycle-complete"))
    else:
        scene["arguments"].extend(QUICK)
        scene.update(limits=dict(ui=1200, battle=4800), observe_damage=True)
    result["scenario.json"] = encode(scene)
    return result


def generate(output):
    output.mkdir(parents=True)
    hashes = {}
    for batch, cases in CASES.items():
        for name in cases:
            folder = output / batch / name
            folder.mkdir(parents=True)
            for key, raw in payload(batch, name).items():
                path = folder / key
                path.write_bytes(raw)
                hashes[path.relative_to(output).as_posix()] = digest(raw)
    (output / "hashes.json").write_bytes(encode(hashes))


def stream(doc, domain, phase):
    return [r for r in doc["observations"] if r["domain"] == domain and r["phase"] == phase]


def campaign(doc, stats, active):
    events = defaultdict(list)
    for row in doc["events"]:
        events[row["key"]].append(row)
    for key in ("selection-open", "battle-start", "match-resolved", "continue-open", "match_complete",
                "match-complete", "title-return"):
        require(len(events[key]) == 1, "Missing or repeated " + key)
    result, returned = events["match-complete"][0], events["match_complete"][0]
    require(result["tick"] == returned["tick"] and returned["values"]["winner"] == result["values"]["winner"] == 2
            and result["values"] == events["match-resolved"][0]["values"], "Wrong settlement")
    credits = stream(doc, "postmatch", "continue-credits")
    require(len(credits) == 1 and not credits[0]["values"]["accepted"] and
            credits[0]["values"]["before"] == credits[0]["values"]["after"], "Continue decision")
    title = stream(doc, "ui", "input")[events["title-return"][0]["tick"]]["values"]
    require(title.get("stage") == "title" and title.get("selected") == "arcade", "Wrong return focus")
    frames = stream(doc, "battle", "end")
    timers = [r["values"]["time"] for r in frames]
    elapsed = sum(max(0, a - b) for a, b in zip(timers, timers[1:]))
    seconds = float((Decimal(elapsed) / 60).quantize(Decimal(".01"), rounding=ROUND_HALF_UP))
    mode = stats["modes"]["arcade"]
    require(seconds > 0 and stats["playtime"] == mode["playtime"] == seconds and mode["clear"] == 0,
            "Elapsed time or clear tally differs")
    require(any(r["values"]["players"][0]["life"] == 0 for r in frames), "Missing KO")
    hits = {}
    for row in stream(doc, "battle", "collision"):
        for hit in row["values"]["resolved_contacts"]:
            if not hit["guarded"] and not hit["reversed"] and hit["target"] == 3 - hit["attacker"]:
                hits.setdefault(hit["attacker"], row["tick"])
    if active:
        require(set(hits) == {1, 2}, "Need an actual unguarded hit by each side")
        require(any(r["values"]["players"][0]["state"] == 20 and r["values"]["input"][0] & 8
                    for r in frames), "No player walk")
        ranking = mode["ranking"]
        require(len(ranking) == 1 and ranking[0]["score"] > 0 and ranking[0]["time"] == seconds,
                "Expected a single scored entry")
        require(any(r["values"].get("ranking", {}).get("place") == 1 for r in stream(doc, "ui", "end")),
                "No actual placement")
    return dict(hits=hits, settlement=result, credits=credits, seconds=seconds)


def capture(folder, batch, name):
    files = payload(batch, name)
    require((folder / "scenario.json").read_bytes() == files["scenario.json"], "Input identity")
    initial, final = read(folder / "initial-content.json"), read(folder / "final-content.json")
    require(initial["data/select.def"] == ROSTER and "quick-match.log" not in initial, "Initial roster or log")
    for filename in ("config.ini", "stats.json"):
        expected = digest(files[filename]) if filename in files else None
        require(initial.get("save/" + filename) == expected, "Initial " + filename)
    doc = read(folder / "trace.json")
    require(doc["schema"] == 1 and doc["completion"] == "complete" and
            "diagnostic_startup_clock_sha256" not in doc, "Expected a natural, complete trace")
    tape = json.loads(files["scenario.json"])
    commands = {(r["domain"], r["tick"]): r["players"] for r in tape["input"]}
    for domain in ("ui", "battle", "postmatch"):
        inputs = stream(doc, domain, "input")
        require([r["tick"] for r in inputs] == list(range(len(inputs))), "Input coverage " + domain)
        require(all(t < len(inputs) for d, t in commands if d == domain), "Unconsumed input")
        if domain != "postmatch":
            require([r["tick"] for r in stream(doc, domain, "end")] == list(range(len(inputs))), "End coverage")
        count = (1 if name.startswith("arcade") else 0) if domain == "battle" else 2
        for r in inputs:
            require(r["values"]["input"][:count] == commands.get((domain, r["tick"]), [0, 0])[:count],
                    f"{domain} input at {r['tick']}")
    events = Counter(r["key"] for r in doc["events"])
    lineup = stream(doc, "battle", "match-lineup")
    require(len(lineup) == (2 if name.startswith("idle") else 1), "Lineup count")
    result = dict(trace=digest((folder / "trace.json").read_bytes()), lineup=lineup, events=events)
    if name == "quick-ai8":
        log = folder / "final-quick-match.log"
        require(digest(log.read_bytes()) == final["quick-match.log"], "Quick log hash")
        public = read_stats(log)
        require(events["match_complete"] == events["match-complete"] == 1 and
                [public[k] for k in ("MatchTime", "RoundTime", "LastRound", "Draws", "WinSide")] == [540, 540, 1, 0, 0],
                "Quick settlement")
        result["quick_log"] = public
    else:
        stats = folder / "final-stats.json"
        require(digest(stats.read_bytes()) == final["save/stats.json"], "Save hash")
        result["stats"] = read(stats)
        if name.startswith("idle"):
            ranking = [r["values"] for r in doc["events"] if r["key"] == "demo-ranking"]
            demos = [r["values"] for r in doc["events"] if r["key"] == "demo-start"]
            require(len(demos) == events["demo-end"] == events["demo-title-return"] == 2 and
                    all(d["ai"] == [8, 8] and not d["bars"] for d in demos), "Idle cycle")
            require(len(ranking) == 1 and ranking[0]["read_only"] and
                    ranking[0]["rows"] == ([] if name == "idle-empty" else BOARD), "Idle board")
        else:
            result["campaign"] = campaign(doc, result["stats"], batch == "active")
    return doc, result


MISSING = object()

def index(doc):
    streams = defaultdict(lambda: defaultdict(list))
    for row in doc["observations"]:
        streams[("observation",row["domain"],row["phase"])][row["tick"]].append(row)
    for row in doc["events"]:
        streams[("event", row["domain"], row.get("phase",""), row["key"])][row["tick"]].append(row)
    return streams

def compare_streams(left, right):
    result = {}
    first = {}
    for scope in sorted(left.keys() | right.keys()):
        label = "/".join(scope)
        before, after = left.get(scope,{}), right.get(scope,{})
        report = result[label] = dict(go_rows=sum(map(len,before.values())), godot_rows=sum(map(len,after.values())),
                                      counts=Counter(), first_by_kind={}, different_ticks=0)
        def delta(kind, path, a, b):
            report["counts"][kind] += 1
            if kind in report["first_by_kind"]:
                return
            row = dict(stream=label, tick=t, ordinal=ord_, field=path)
            if a is not MISSING:
                row["go"] = a
            if b is not MISSING:
                row["godot"] = b
            report["first_by_kind"][kind] = row
            parent = first.setdefault(scope[1],{})
            if kind not in parent or parent[kind]["tick"] > t:
                parent[kind] = row
        def walk(p,a,b):
            if a is MISSING or b is MISSING:
                delta("only_go_field" if b is MISSING else "only_godot_field",p,a,b)
            elif isinstance(a,dict) and isinstance(b,dict):
                for k in sorted(a.keys() | b.keys()):
                    walk(p+"/"+k,a.get(k,MISSING),b.get(k,MISSING))
            elif isinstance(a,list) and isinstance(b,list):
                for k,(x,y) in enumerate(zip_longest(a,b,fillvalue=MISSING)):
                    walk(p+"/"+str(k),x,y)
            elif a!=b or isinstance(a,bool)!=isinstance(b,bool):
                delta("unequal",p,a,b)
        for t in sorted(before.keys() | after.keys()):
            n = sum(report["counts"].values())
            for ord_,(a,b) in enumerate(zip_longest(before.get(t,()),after.get(t,()),fillvalue=MISSING)):
                if a is MISSING or b is MISSING:
                    delta("only_go_row" if b is MISSING else "only_godot_row","",a,b)
                else:
                    walk("",a,b)
            if sum(report["counts"].values()) != n:
                report["different_ticks"] += 1
    return result, first

def sequence(a,b):
    different = 0
    first = None
    for i,(x,y) in enumerate(zip_longest(a,b,fillvalue=MISSING)):
        if x!=y:
            different += 1
            if first is None:
                first = dict(ordinal=i,go=None if x is MISSING else x,godot=None if y is MISSING else y)
    return dict(different=different, first=first)


def address_order(a,b):
    def addresses(doc,section):
        return [(r["domain"],r["tick"],r["phase"],r.get("key")) for r in doc[section]]
    return {k:sequence(addresses(a,k),addresses(b,k)) for k in ("observations","events")}


def compare(a,b):
    full,first=compare_streams(index(a),index(b))
    order=address_order(a,b)
    totals=defaultdict(Counter)
    for key,report in full.items():
        totals[key.split("/")[1]].update(report["counts"])
    return dict(streams=full,first=first,totals=totals,order=order,
                strict_equal=not any(totals.values()) and not any(x["different"] for x in order.values())
                             and a["completion"]==b["completion"]=="complete")



def compare_case(batch, name, reference, candidate):
    go, left = capture(reference, batch, name)
    gd, right = capture(candidate, batch, name)
    report = compare(go, gd)
    report["reference"], report["candidate"] = left, right
    report["same_public_values"] = all(left.get(k) == right.get(k) for k in ("quick_log", "stats"))
    report["same_save_bytes"] = all(read(reference / "final-content.json").get(k) ==
                                    read(candidate / "final-content.json").get(k)
                                    for k in ("save/config.ini", "save/stats.json"))
    report["release_eligible"] = False
    return report


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    commands = cli.add_subparsers(dest="action", required=True)
    commands.add_parser("generate").add_argument("output", type=Path)
    pair = commands.add_parser("compare")
    pair.add_argument("batch", choices=CASES)
    pair.add_argument("case")
    for key in ("reference", "candidate", "report"):
        pair.add_argument(key, type=Path)
    args = cli.parse_args()
    if args.action == "generate":
        generate(args.output)
        return 0
    report = compare_case(args.batch, args.case, args.reference, args.candidate)
    with args.report.open("xb") as output:
        output.write(encode(report))
    return int(not (report["strict_equal"] and report["same_save_bytes"] and report["same_public_values"]))


if __name__ == "__main__":
    raise SystemExit(main())
