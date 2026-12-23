"""Compare an isolated recovery probe against its original engine-specific baseline."""
from r09_buffer import probe, make_tape
from r09_witness import require, observe

PHASES = ("input", "collision", "hit-check", "damage", "end", "motif-end")


def rows(trace, phase):
    return [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == phase]


def response(name, trace, phases, baseline, base_phases, reference):
    plan = probe(name)
    slot, tick, command = plan["slot"], plan["tick"], plan["command"]
    result = observe(plan["base"], trace, phases, reference, tape=make_tape(name), validate_branch=command is None)
    result["probe"] = plan
    result["prefix_ticks"] = tick
    for phase in PHASES:
        a, b = rows(baseline, phase), rows(trace, phase)
        require([r["tick"] for r in a[:tick]] == list(range(tick)), "Missing baseline " + phase)
        require(a[:tick] == b[:tick], "Changed prefix " + phase)
    # Trace ticks and callback engine ticks have already been bound by observe.
    # Ignore the final present/closed callbacks of the original when extending a stop.
    limit = tick - int(command is None)
    def prefix(samples):
        return [r for r in samples if (r["tick"] if reference else r["battle_tick"]) < limit]
    before = prefix(base_phases)
    require(before and before == prefix(phases), "Changed pre-input callbacks")
    base_buttons = [r["values"]["input"] for r in rows(baseline, "input")]
    actual_buttons = [r["values"]["input"] for r in rows(trace, "input")]
    if command is None:
        require(base_buttons == actual_buttons[:tick] and all(v == [0, 0] for v in actual_buttons[tick:]),
                "Non-neutral extension")
        return result
    require(not base_buttons[tick][slot-1] & plan["bit"], "Duplicate input")
    base_buttons[tick][slot-1] |= plan["bit"]
    require(base_buttons == actual_buttons, "Probe did not isolate one bit")
    require(result["contacts"] and result["contacts"][0] ==
            [290 if plan["base"].endswith("crouchguard") else 288, result["attack_slot"], 3-result["attack_slot"], plan["base"].endswith("guard")],
            "Wrong first contact")
    scripts = rows(trace, "script-start")
    ends = rows(trace, "end")
    require([r["tick"] for r in scripts] == list(range(len(ends))), "Incomplete command trace")
    # Compare membership, because the original observes a named command and the port records the full set.
    commands = []
    for t in range(tick - 1, len(scripts)):
        start = scripts[t]["values"]["players"][slot-1]
        require(start is not None, f"No script sample at {t}")
        active, completed = (command in start[k] for k in ("commands", "completed_commands"))
        if active or completed or t <= 298:
            commands.append([t, active, completed, start["state"], start["state_time"], start["hit_pause_time"]])
    target = plan["target"]
    def actor(t):
        return ends[t]["values"]["players"][slot-1]
    # A cancel can restart 200 from 200. Do not infer it from the state number alone.
    activated = next((t for t in range(tick, len(ends)) if actor(t)["state"] == target and
                      (actor(t-1)["state"] != target or actor(t)["state_time"] < actor(t-1)["state_time"])), None)
    result["release"] = [[t, *[actor(t)[k] for k in ("state", "state_time", "action", "air_element")]]
                         for t in range(295,299)]
    result["commands"] = commands
    result["activated"] = activated
    result["response"] = "none" if activated is None else "same-tick" if activated == tick else "later"
    result["around"] = [[t, *[actor(t)[k] for k in ("state", "state_time", "action", "air_element")]]
                        for t in range(tick-1, tick+2)]
    if not any((active or completed) and t >= tick for t, active, completed, *_ in commands):
        result["gaps"].append("command-not-observed")
    return result


def buffer_windows(results):
    windows = {}
    for name, case in results.items():
        base, key = name.rsplit("-",1)
        row = windows.setdefault(base,{})
        if set(case["verdicts"].values()) != {"pass"}:
            continue
        w = case["witnesses"]["go"]
        tick = w["probe"]["tick"]
        timeline = {t:(active,complete,state,stop) for t,active,complete,state,_,stop in w["commands"]}
        row[key] = dict(tick=tick, triggered=w["activated"], completed=timeline[tick],
                        on_release=timeline.get(297), commit=w["release"][2])
    for row in windows.values():
        a, b = row.get("b288"), row.get("b289")
        if (a and b and a["completed"] == (True,True,200,0) and a["triggered"] is None and a["on_release"] == (False,False,200,0) and
                b["completed"] == (True,True,200,8) and b["triggered"] == 297 and
                b["on_release"] == (True,False,200,0) and b["commit"] == [297,200,1,200,0]):
            row["first_retained_input_in_window"] = 289
    return windows
