"""Attribute the R09 witnesses to fixed script goals. This reader does not execute any game code."""
from collections import defaultdict
from hashlib import sha256
import re
from zipfile import ZipFile

from r09_witness import COMMANDS, COMMON, DEPTH, require


def controllers(path, raw):
    """Lexical sites only. Keep expressions separate from literal changeState targets."""
    text = raw.decode("utf-8-sig", errors="replace")
    if path.lower().endswith(".zss"):
        clean = "\n".join(line.partition("#")[0] for line in text.splitlines())
        regex = r"(?i)\b(changeState|selfState|targetState)\s*\{([^{}]*)\}"
        for site in re.finditer(regex, clean):
            value = re.search(r"(?i)\bvalue\s*:\s*([^;}]+)", site[2])
            if value:
                yield site[1].lower(), clean.count("\n", 0, site.start(2)+value.start(1))+1, value[1].strip()
    else:
        kind, in_command = None, False
        for line, entry in enumerate(text.splitlines(), 1):
            code = entry.partition(";")[0].strip()
            if code.startswith("["):
                kind = None
                if re.match(r"(?i)\[\s*statedef\b", code):
                    in_command = bool(re.match(r"(?i)\[\s*statedef\s+-1\s*\]", code))
            parts = code.split("=", 1)
            if len(parts) != 2:
                continue
            key = parts[0].strip().lower()
            if key == "type":
                kind = parts[1].strip().lower()
            if key == "value" and kind in ("changestate","selfstate","targetstate"):
                if not path.endswith(".cmd") or in_command:
                    yield kind, line, parts[1].strip()


def explanation(phase):
    if phase:
        return "Entry observed before hit resolution, outside adjacent end states."
    return "No paired entry in the accepted windows."


def summarize(archive, assets, batches):
    sites = defaultdict(list)
    dynamic, odd = [], []
    with ZipFile(archive) as stock:
        for fighter, (script, locked) in COMMANDS.items():
            command = f"chars/{fighter}/{script}"
            require(assets[command] == locked, command)
            for key, expected in assets.items():
                if not key.startswith(f"chars/{fighter}/") or not key.lower().endswith((".cmd",".cns",".zss")):
                    continue
                raw = stock.read(key)
                require(sha256(raw).hexdigest() == expected, key)
                for kind, line, expr in controllers(key, raw):
                    item = dict(source=key, sha256=expected, line=line, controller=kind, value=expr)
                    if not re.fullmatch(r"[+-]?\d+", expr):
                        dynamic.append(item)
                    elif key == command and kind == "changestate":
                        sites[fighter,int(expr)].append(item)
    accepted, before_hit = defaultdict(list), defaultdict(list)
    for batch, report in batches.items():
        for name in report["passing"]:
            case = report["cases"][name]
            go, gd = (case["witnesses"][which] for which in ("go","gd"))
            require(go == gd and not go["gaps"] and set(case["verdicts"].values()) == {"pass"}, name)
            fighter = name.split("-")[0]
            for slot, role in enumerate(go["players"],1):
                for tick, target in role["state"]:
                    if tick > 207:
                        accepted[fighter,target].append(dict(batch=batch, name=name, slot=slot, tick=tick))
            for hit in go["contact_poses"]:
                for slot, pose in enumerate(hit["players"],1):
                    if pose[1] == 800:
                        before_hit[fighter,800].append(dict(batch=batch,name=name,slot=slot,tick=hit["tick"]))
    rows = []
    for fighter in COMMANDS:
        targets = COMMON | (DEPTH if fighter == "kfm_zaxis" else set())
        for target in sorted(targets):
            key = fighter, target
            end, phase = accepted[key], before_hit[key]
            if not sites[key]:
                odd.append([fighter,target,"source-not-found"])
            rows.append(dict(fighter=fighter, target=target, sites=sites[key], entries=len(end),
                             first_entry=end[:1], contact_phase_entries=len(phase), first_contact=phase[:1],
                             limitation=None if end else explanation(phase)))
        for name, value in sites:
            if name == fighter and value not in targets:
                odd.append([name,value,"additional-literal"])
    return dict(rows=rows, missing_or_extra_source=odd, dynamic_sites=dynamic,
                counts=dict(literals=len(rows), adjacent=sum(bool(row["entries"]) for row in rows),
                            phase_only=sum(bool(row["contact_phase_entries"]) and not row["entries"] for row in rows),
                            neither=sum(not (row["entries"] or row["contact_phase_entries"]) for row in rows)),
                scope="Only paired passing cases. Scripts are indexed lexically. No inference that an entry came from a specific controller, or an unobserved goal was unreachable.")
