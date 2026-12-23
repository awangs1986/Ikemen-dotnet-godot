"""Prepare identical headless guard fixtures for the v1.0.0 reference and MatchTrace."""
import argparse
import importlib.util
import json
from pathlib import Path


HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("guard_cases", HERE.parent / "guard" / "cases.py")
guard = importlib.util.module_from_spec(spec)
spec.loader.exec_module(guard)

# Original-engine expectations. They also keep two idle traces from certifying a hit.
# Each row gives life before contact, nominal hit/chip, pending damage, effective
# kill, guard KO, guarded, and the remaining life after the next action.
CASES = {
    "nonlethal-hit": (20, 45, 7, 19, False, False, False, 1),
    "nonlethal-chip": (5, 45, 7, 4, False, False, True, 1),
    "chip-ko": (5, 45, 7, 5, True, True, False, 0),
    "immune-hit": (20, 45, 7, 0, True, False, False, 20),
    "immune-chip": (20, 45, 7, 0, True, False, True, 20),
    "unmatched-override": (20, 45, 7, 45, True, False, False, 0),
    "script-rewrites-damage": (20, 45, 7, 20, True, False, False, 17),
    "no-guard-ko": (5, 45, 7, 5, True, False, True, 0),
    "stack-nonlethal": (20, 24, 0, 19, False, False, False, 1),
    "stack-after-ko": (20, 37, 0, 32, True, False, False, 0),
}


def comparison_check(case, ticks):
    stacked = case.startswith("stack-")
    fields = [("damage", "/players"), ("collision", "/resolved_contacts"), ("end", "/players")]
    if stacked:
        fields.extend([("object-contacts", "/contacts"), ("helpers", "/helpers")])
    life, nominal, chip, pending, kill, guard_ko, guarded, remaining = CASES[case]
    committed = {"life": remaining, "pending_damage": 0, "hit_damage": 0, "guard_damage": 0}
    if case == "no-guard-ko":
        committed["alive"] = True
    return {
        "assertion": "T43-A03", "case": case, "exact": True,
        "windows": [{"domain": "battle", "phase": phase, "first": 0, "last": ticks - 1, "fields": [field]}
                    for phase, field in fields],
        "damage_contact": {"target": 2, "count": 2 if stacked else 1,
                           "at_contact": {"life": life, "hit_damage": nominal, "guard_damage": chip,
                                          "pending_damage": pending, "kill": kill, "guard_ko": guard_ko,
                                          "guarded": guarded}, "after_contact": committed},
    }


def prepare(directory, case):
    if case not in CASES:
        raise ValueError(f"Unknown damage case: {case}")
    game = directory / "fixture"
    guarded = case in ("nonlethal-chip", "chip-ko", "immune-chip", "no-guard-ko")
    tape = guard.prepare(game, "guard" if guarded else "hit")
    definition = game / guard.FIGHTER
    cns = definition.with_name("walker.cns")
    source = cns.read_text().replace("life = 1000", "life = 5" if guarded and case != "immune-chip" else "life = 20")
    if case in ("nonlethal-hit", "chip-ko"):
        source = source.replace("damage = 45,7", "damage = 45,7\nkill = 0")
    elif case == "nonlethal-chip":
        source = source.replace("damage = 45,7", "damage = 45,7\nguard.kill = 0")
    cns.write_bytes(source.encode())

    script = ""
    if case in ("immune-hit", "immune-chip", "unmatched-override", "no-guard-ko"):
        effect = {
            "immune-hit": "AssertSpecial { flag: NoHitDamage }",
            "immune-chip": "AssertSpecial { flag: NoGuardDamage }",
            "no-guard-ko": "AssertSpecial { flag: NoGuardKO }",
            "unmatched-override": "HitOverride { attr: A, HP; time: -1 }",
        }[case]
        script = f"[Statedef -3]\nignoreHitPause if TeamSide = 2 {{ {effect} }}\n"
    if case == "script-rewrites-damage":
        script = """[Statedef -3]
ignoreHitPause if TeamSide = 2 && GetHitVar(kill) && !GetHitVar(guardko) && GetHitVar(damage) > 0 {
    GetHitVarSet { damage: GetHitVar(hitdamage) - 6 * GetHitVar(guarddamage) }
}
"""
    stacked = case.startswith("stack-")
    if stacked:
        first_damage = 25 if case == "stack-after-ko" else 12
        first_kill = int(case == "stack-after-ko")
        script = f"""[Statedef -3]
if RoundState = 2 && !IsHelper && TeamSide = 1 && var(55) = 0 {{
    var(55) := 1;
    Helper {{ id: 81; stateno: 381 }}
    Helper {{ id: 82; stateno: 381 }}
}}

[Statedef 381; type: S; movetype: A; physics: N; anim: 200;]
if Time = 0 {{
    HitDef {{ attr: S, NA; affectteam: E; damage: Cond(IsHelper(81), {first_damage}, 12),0;
        kill: IsHelper(81) && {first_kill}; hitflag: MAF; pausetime: 0,0; ground.hittime: 9;
        ground.velocity: 0,0; sparkno: -1; hitsound: -1 }}
}}
ChangeAnim {{ value: 200; elem: 2 }}
"""
    if script:
        definition.write_bytes(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = damage.zss").encode())
        definition.with_name("damage.zss").write_bytes(script.encode())
    scenario = {
        "schema": 1, "id": case, "entry": "engine", "seed": tape["seed"],
        "arguments": ["-windowed", "-nojoy", "-config", "reference/config.ini"],
        "input": [] if stacked else [{"domain": "battle", "tick": tick, "players": buttons}
                                     for tick, buttons in enumerate(tape["inputs"][:8]) if any(buttons)],
        "limits": {"battle": 8, "ui": 0}, "prevent_frame_skip": True, "observe_damage": True,
    }
    if stacked:
        scenario["observe_helpers"] = True
    path = directory / "scenario.json"
    with path.open("x", encoding="utf-8") as destination:
        json.dump(scenario, destination, indent=2)
    with (directory / "check.json").open("x", encoding="utf-8") as destination:
        json.dump(comparison_check(case, scenario["limits"]["battle"]), destination, indent=2)
    return game, path


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=CASES)
    parser.add_argument("directory", type=Path)
    options = parser.parse_args()
    prepare(options.directory, options.case)
