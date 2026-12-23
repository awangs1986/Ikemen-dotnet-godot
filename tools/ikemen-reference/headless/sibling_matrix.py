"""Reference Walker sibling controls and bound-target replacement using one P2 X edge."""
import importlib.util
import json
from pathlib import Path
import shutil

CASES = ("siblings", "keep", "replace")
HERE = Path(__file__).resolve().parent.parent


def prepare(game, name, root=HERE):
    if name not in CASES:
        raise ValueError(name)
    spec = importlib.util.spec_from_file_location("walker_hits", root / "hits/cases.py")
    hits = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(hits)
    hits.prepare(game, "near")
    fighter = game / hits.FIGHTER
    text = fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = siblings.zss")
    fighter.write_text(text)
    script = (root / "headless/helper-siblings.zss").read_text()
    if name != "siblings":
        # test_hits.py::test_removing_bound_helper_does_not_leave_stale_target_id
        # Add a new Helper 81 outside the active attack after removing the bound instance.
        script = script.replace("[Statedef 380;", """
if TeamSide = 2 && RoundState = 2 && !IsHelper && InputTime(x) = 1 && NumHelper(81) > 0 {
    let removed = Helper(81),ID;
    DestroySelf { redirectid: $removed }
    Helper { id: 81; stateno: 381; postype: none; pos: 110,-80 }
}
[Statedef 380;""").replace("ChangeAnim { value: 200; elem: 2 }", """
if Time = 1 && NumTarget > 0 { TargetBind { time: 4; pos: 19,2 } }
ChangeAnim { value: 200; elem: 2 }
""")
    fighter.with_name("siblings.zss").write_text(script)
    shutil.copytree(fighter.parent, game / "chars/receiver")
    startup = game / "reference/match.lua"
    startup.write_text(startup.read_text().replace("for player = 1, 2 do",
        'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
        .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    scene = json.loads((root / "headless/helper-siblings.json").read_bytes())
    scene.update(id="r19-life-" + name, observe_damage=True,
                 arguments=["-nojoy","-nosound","-config","reference/config.ini"])
    if name == "replace":
        scene["input"] = [dict(domain="battle", tick=2, players=[0,128])]
    return scene
