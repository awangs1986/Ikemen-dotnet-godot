"""Exercise a newly authored dialogue through the native 2D battle window."""
import argparse
import json
from pathlib import Path
import subprocess
import sys

from check_fight_hud import SAMPLE
from check_screenpack_text import bitmap_archive
from check_selection_graphics import archive, solid


STYLE = """
[Dialogue Info]
enabled = 1
starttime = 16
endtime = 0
switchtime = 60
p1.bg.spr = 6500,0
p1.bg.offset = 20,155
p1.active.spr = 6500,1
p1.active.offset = 140,205
p1.name.font = 0,0,1,241,205,154
p1.name.offset = 34,174
p1.text.font = 0,0,1,241,205,154
p1.text.offset = 40,190
p1.text.textdelay = 30
p1.face.spr = 7100,0
p1.face.offset = 101,175
p1.face.active.spr = 7100,1
p1.face.active.offset = 101,175
p2.face.spr = -1,0
p2.face.active.spr = -1,0
p2.name.font = -1
"""


def prepare(game, wide):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    reference = game / "reference"
    system = reference / "system.def"
    source = system.read_text(encoding="utf-8")
    updated = source.replace("spr =\n", "spr = authored-dialogue.sff\n", 1).replace(
        "font0 =\n", "font0 = authored-dialogue-font.def\n", 1)
    assert updated != source
    style = STYLE
    if wide:
        updated = updated.replace("localcoord = 320,240", "localcoord = 426,240", 1)
        style = STYLE.replace("p1.bg.spr = 6500,0", "p1.bg.anim = 6500")
        style += "\n[Begin Action 6500]\n6500,0, 0,0, -1,, AS192D64\n"
        config = game / "save/config.ini"
        config.write_text(config.read_text(encoding="utf-8").replace("WindowWidth = 320", "WindowWidth = 426"),
                          encoding="utf-8")
    system.write_text(updated + style, encoding="utf-8")
    (reference / "authored-dialogue.sff").write_bytes(archive([
        solid(6500, 0, 132, 70, (29, 67, 81)),
        solid(6500, 1, 8, 6, (237, 167, 67)),
    ]))
    fight = reference / "fight.def"
    fight.write_text(fight.read_text(encoding="utf-8").replace("spr =\n", "sff = dialogue-hud.sff\n", 1)
                     .replace("[Lifebar]\n", "[Lifebar]\np1.pos = 8,3\np1.bg0.spr = 6501,0\n", 1), encoding="utf-8")
    (reference / "dialogue-hud.sff").write_bytes(archive([solid(6501, 0, 16, 8, (21, 33, 40))]))
    (reference / "authored-dialogue-font.sff").write_bytes(bitmap_archive())
    (reference / "authored-dialogue-font.def").write_text(
        "[Def]\ntype = bitmap\nsize = 4,6\nspacing = 2,0\ncolors = 255\nfile = authored-dialogue-font.sff\n",
        encoding="utf-8")
    (game / "chars/hit-confirm/robot_preload.sff").write_bytes(archive([
        solid(7100, 0, 8, 8, (145, 20, 180)),
        solid(7100, 1, 8, 8, (49, 205, 220)),
        solid(7100, 2, 8, 8, (12, 165, 111)),
    ]))
    with (game / "chars/hit-confirm/round.cns").open("a", encoding="utf-8") as states:
        states.write('''
[Statedef -3]
[State -3, opening dialogue]
type = Dialogue
triggerall = TeamSide = 1 && RoundState < 2
trigger1 = Time = 0
hidebars = 1
text0 = "<p1name=E>AB<p1face=playerno(1),7100,2>"
''')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True, type=Path)
    parser.add_argument("--evidence", required=True, type=Path)
    parser.add_argument("--wide", action="store_true", help="Test a wide motif over a narrower fight viewport")
    args = parser.parse_args()
    game = args.evidence.resolve()
    prepare(game, args.wide)
    trace = game / "battle.json"
    options = ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
               "-p1.ai", "0", "-p2.ai", "0", "-rounds", "1", "-draws", "0", "-time", "1",
               "-width", "426" if args.wide else "320", "-height", "240", "-ikemen-seed", "783", "-ikemen-trace", str(trace),
               "-log", "quick-match.log"]
    if args.wide:
        options.append("--dialogue-wide")
    cmd = [str(args.godot.resolve()), "--path", str(SAMPLE), "--fixed-fps", "60", "res://tests/FightDialogueCheck.tscn",
           "--", "--ikemen-root", str(game), *options]
    result = subprocess.run(cmd, capture_output=True, text=True, timeout=35)
    (game / "console.log").write_text(result.stdout + result.stderr, encoding="utf-8")
    result.check_returncode()
    assert "PASS authored battle dialogue" in result.stdout
    rows = json.loads(trace.read_bytes())["frames"]
    assert rows[0]["tick"] > 16 and [row["frame"] for row in rows] == list(range(len(rows)))
    assert (game / "quick-match.log").is_file()
    print(f"PASS opening graphics and input, playable frame zero at tick {rows[0]['tick']}, {len(rows)} battle rows")


if __name__ == "__main__":
    main()
