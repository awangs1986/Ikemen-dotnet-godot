"""Bind each requested move to actual adjacent frame-end state and command observations."""
from r09_dense import plan, make_tape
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
        if entered is None:
            issues.append("target-not-seen")
        if recovery is None:
            issues.append("no-recovery-before-next-sequence")
        if goal in (1220,3000,3050):
            cost = 330 if goal == 1220 else 1000
            # Same delay as t62_stock_metered_specials.py. Reject extra or early debits.
            debit = tick + {1220:0, 3000:4, 3050:1}[goal]
            debits = [[t, ends[t-1]["power"]-ends[t]["power"]] for t in range(tick,until)
                      if ends[t-1]["power"] > ends[t]["power"]]
            w = dict(w, debits=debits, charged=sample(debit))
            if ends[tick-1]["power"] < cost or debits != [[debit,cost]] or ends[debit]["state"] != goal:
                issues.append("meter-timing-or-amount")
        result["moves"].append(dict(**w, entered=entered, recovery=recovery, issues=issues,
                         samples=[sample(t) for t in sorted({start-1,tick-1,tick,tick+1,entered,recovery}-{None})]))
    return result
