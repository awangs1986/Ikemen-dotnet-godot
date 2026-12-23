"""Compare an isolated recovery probe against its original engine-specific baseline."""
from r09_recovery import probe, make_tape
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
        if active or completed or t <= tick + 1:
            commands.append([t, active, completed, start["state"], start["state_time"], start["hit_pause_time"]])
    target = plan["target"]
    def actor(t):
        return ends[t]["values"]["players"][slot-1]
    # A cancel can restart 200 from 200. Do not infer it from the state number alone.
    activated = next((t for t in range(tick, len(ends)) if actor(t)["state"] == target and
                      (actor(t-1)["state"] != target or actor(t)["state_time"] < actor(t-1)["state_time"])), None)
    result["commands"] = commands
    result["activated"] = activated
    result["response"] = "none" if activated is None else "same-tick" if activated == tick else "later"
    result["around"] = [[t, *[actor(t)[k] for k in ("state", "state_time", "action", "air_element")]]
                        for t in range(tick-1, tick+2)]
    if not any((active or completed) and t >= tick for t, active, completed, *_ in commands):
        result["gaps"].append("command-not-observed")
    return result


def boundaries(group, results):
    """Only report advantage when a failing probe precedes an immediate success on each side."""
    pairs = {}
    for name, result in results.items():
        base, role = name.rsplit("-", 1)
        if not base.endswith("-" + group) or role not in ("a0", "a1", "d0", "d1"):
            continue
        if set(result["verdicts"].values()) != {"pass"}:
            continue
        item = result["witnesses"]["go"]
        pairs.setdefault(base, {})[role] = [item["probe"]["tick"], item["activated"]]
    for row in pairs.values():
        for side in ("a", "d"):
            early, now = row.get(side + "0"), row.get(side + "1")
            if early and now and early[1] is None and early[0] + 1 == now[0] == now[1]:
                row[side + "_first_in_window"] = now[0]
        if "a_first_in_window" in row and "d_first_in_window" in row:
            row["attacker_jump_advantage_vs_defender_X"] = row["d_first_in_window"] - row["a_first_in_window"]
    return pairs


def crouch_windows(results):
    series = {}
    for name, result in results.items():
        if "-crouchguard-x" not in name:
            continue
        base = name.rsplit("-", 1)[0]
        row = series.setdefault(base, {})
        if set(result["verdicts"].values()) == {"pass"}:
            sample = result["witnesses"]["go"]
            row[sample["probe"]["tick"]] = sample["activated"]
    return {base: dict(activations=row, first_in_window=next((t for t in sorted(row)
            if t-1 in row and row[t-1] is None and row[t] == t), None)) for base, row in series.items()}


def cancel_windows(results):
    """Only count a direct cancel while in the original attack, before its recovery."""
    series = {}
    for name, result in results.items():
        base, role = name.rsplit("-", 1)
        if role not in ("c0", "c1", "c2"):
            continue
        row = series.setdefault(base, {})
        if set(result["verdicts"].values()) != {"pass"}:
            continue
        sample = result["witnesses"]["go"]
        t = sample["probe"]["tick"]
        if sample["around"][0][1] == 200 and any(
                tick == t and active and completed and state == 200
                for tick, active, completed, state, *_ in sample["commands"]):
            row[t] = sample["activated"]
    return {base: dict(activations=row, first_in_window=next((t for t in sorted(row)
            if t-1 in row and row[t-1] is None and row[t] == t), None)) for base, row in series.items()}
