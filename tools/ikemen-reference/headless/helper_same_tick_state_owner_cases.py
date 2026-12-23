"""Reference Walker fixture: two helpers, one defender, same authored state number."""
import importlib.util
import json
from pathlib import Path
import shutil

spec = importlib.util.spec_from_file_location("same_tick_hit_cases", Path(__file__).resolve().parent.parent / "hits/cases.py")
cases = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cases)

SECOND = "chars/second/reference-walker.def"
VARIANTS = {
    "different-owner": (True, "borrow"),
    "same-owner": (False, "borrow"),
    "ordinary-follow": (True, None),
    "second-defender-owned": (False, "own"),
}


def prepare(game: Path, name: str):
    first_uses_defender, second_transfer = VARIANTS[name]
    cases.prepare(game, "near")
    first = game / cases.FIGHTER
    second = game / SECOND
    shutil.copytree(first.parent, second.parent)
    follow_up = "" if second_transfer is None else (
        f"p2stateno: 880; p2getp1state: {int(second_transfer == 'borrow')}")
    for author, fighter in enumerate((first, second), start=1):
        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = same-tick-owner.zss"))
        fighter.with_name("same-tick-owner.zss").write_text(f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && !IsHelper && var(55) = 0 {{
    var(55) := 1;
    Helper {{ id: 80; stateno: 380; postype: none; pos: 0,0; facing: 1 }}
    Helper {{ id: 81; stateno: 381; postype: none; pos: 0,0; facing: 1 }}
}}
[Statedef 380; type: S; movetype: A; physics: N; anim: 200;]
if Time = 0 {{
    HitDef {{ attr: S, NA; damage: 17,0; hitflag: MAF; hitonce: 1; pausetime: 0,0;
        ground.type: High; ground.hittime: 8; ground.velocity: 0,0; sparkno: -1; hitsound: -1;
        p2stateno: 880; p2getp1state: {int(not first_uses_defender)} }}
}}
ChangeAnim {{ value: 200; elem: 2 }}

[Statedef 381; type: S; movetype: A; physics: N; anim: 200;]
if Time = 0 {{
    HitDef {{ attr: S, NA; damage: 7,0; hitflag: MAF; hitonce: 1; pausetime: 0,0;
        ground.type: High; ground.hittime: 8; ground.velocity: 0,0; sparkno: -1; hitsound: -1;
        {follow_up} }}
}}
ChangeAnim {{ value: 200; elem: 2 }}

[Statedef 880; type: S; movetype: H; physics: N; anim: 5000; ctrl: 0;]
if Time = 0 {{
    PrintToConsole {{ text: "[trace-console] author {author} game %d life %d hit %d"; params: GameTime, Life, GetHitVar(Damage) }}
}}
""")
    lua = game / "reference/match.lua"
    lua.write_text(lua.read_text().replace(
        "for player = 1, 2 do", 'assert(addChar("second/reference-walker.def"))\nfor player = 1, 2 do')
        .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    return {"schema": 1, "id": name, "entry": "engine", "seed": 1729,
            "arguments": ["-nojoy", "-nosound", "-config", "reference/config.ini"], "input": [],
            "limits": {"battle": 8, "ui": 0}, "prevent_frame_skip": True, "observe_helpers": True}


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=VARIANTS)
    parser.add_argument("game", type=Path)
    parser.add_argument("scenario", type=Path)
    args = parser.parse_args()
    args.scenario.write_text(json.dumps(prepare(args.game, args.case)) + "\n")
