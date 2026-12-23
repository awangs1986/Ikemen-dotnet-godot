"""Bind each requested move to actual adjacent frame-end state and command observations."""
from r09_extra import plan, make_tape, cases
from r09_witness import observe, require, changes


def response(name, trace, phases, reference):
    tape = make_tape(name)
    result = observe(name, trace, phases, reference, tape=tape, validate_branch=False)
    def stream(phase):
        return [r["values"]["players"][0] for r in trace["observations"]
                if r["domain"] == "battle" and r["phase"] == phase]
    ends, scripts = stream("end"), stream("script-start")
    commits = [r["players"][0] if reference else r["sample"]["player1"]
               for r in phases if r["phase"] == "commit"]
    require(len(scripts) == len(ends) == len(commits) == tape["stop"]["tick"]+1, "Unbound dense command sample")
    cmd = tape["observe_command"]
    result["command"] = cmd
    result["command_edges"] = [[t, cmd in s["commands"], cmd in s["completed_commands"]]
                               for t,s in enumerate(scripts) if t >= 207 and
                               (cmd in s["commands"] or cmd in s["completed_commands"])]
    result["power"] = changes([p["power"] for p in ends])
    result["moves"] = []
    windows = plan(name)
    for i,w in enumerate(windows):
        start, tick, goal = w["start"], w["tick"], w["target"]
        until = windows[i+1]["start"] if i+1 < len(windows) else len(ends)
        entered = next((t for t in range(tick,until) if ends[t]["state"] == goal and
                        ends[t-1]["state"] != goal), None)
        recovery = next((t for t in range((entered or tick)+1,until)
                         if ends[t]["state"] == 0 and commits[t]["control"]), None)
        def sample(t):
            p = ends[t]
            return [t,p["state"],p["action"],p["air_element"],p["power"],commits[t]["control"],
                    commits[t]["facing"],p["position"]]
        issues = []
        if not commits[start-1]["control"] or commits[start-1]["facing"] != 1:
            issues.append("setup-control-or-facing")
        negative = w["kind"] in ("noex","noblock")
        if negative and entered is not None:
            issues.append("activated-without-button")
        if not negative and entered != tick:
            issues.append("target-not-seen-at-input")
        if recovery is None:
            issues.append("no-recovery-before-next-sequence")
        if w["kind"] in ("noex","ex"):
            debits = [[t, ends[t-1]["power"]-ends[t]["power"]] for t in range(tick,until)
                      if ends[t-1]["power"] > ends[t]["power"]]
            w = dict(w, debits=debits)
            if ends[tick-1]["power"] < 330 or debits != ([] if negative else [[tick,330]]):
                issues.append("meter-timing-or-amount")
        if w["kind"] in ("block","noblock"):
            active = cmd in scripts[tick]["commands"]
            completed = cmd in scripts[tick]["completed_commands"]
            if (active,completed)!=(not negative,not negative):
                issues.append("blocking-command")
            if tick==608:
                w=dict(w, follow=[[t,ends[t]["state"],ends[t]["life"]] for t in range(606,613)])
                if not negative and not any(ends[t]["state"]==1310 for t in range(608,613)):
                    issues.append("no-close-reversal")
        result["moves"].append(dict(**w, entered=entered, recovery=recovery, issues=issues,
                         samples=[sample(t) for t in sorted({start-1,tick-1,tick,tick+1,entered,recovery}-{None})]))
    return result


def verify_controls(results):
    pairs = {}
    for key in ("block","ex"):
        for positive,negative in zip(cases(key),cases("no"+key)):
            if positive not in results or negative not in results:
                continue
            left, right = make_tape(positive),make_tape(negative)
            require(all(left[k]==right[k] for k in left if k not in ("id","input")), "Different non-button setup")
            changes = []
            for a,b in zip(left["input"],right["input"],strict=True):
                if a==b:
                    continue
                require(a["tick"]==b["tick"] and a["players"][1]==b["players"][1],"Opponent drift")
                av,bv = a["players"][0],b["players"][0]
                require(av&bv==bv,"Not a dropped button")
                changes.append([a["tick"],av^bv])
            require(changes==([[226,128],[310,128],[407,128],[608,128]] if key=="block" else
                             [[564,384],[1076,384],[1588,48],[2100,48]]),"Wrong input changes")
            pairs[positive]=dict(negative=negative,dropped=changes)
    return pairs
