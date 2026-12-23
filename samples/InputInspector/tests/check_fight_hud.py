"""Render the same quick-match tape with two original Fight DEF/SFF life-bar themes."""

import argparse
from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_arcade_flow import SAMPLE
from check_arcade_palette_menu import indexed_archive
from check_selection_graphics import archive, solid
from check_screenpack_text import bitmap_archive


STYLE = """
[Lifebar]
p1.pos = 116,22
p1.range.x = 0,-79
p1.bg0.spr = 6000,0
p1.bg0.offset = -79,0
p1.front100.spr = 6000,1
p1.front100.offset = -79,0
p1.front.spr = 6000,2
p1.front.offset = -79,0
p1.top.spr = 6000,3
p1.top.offset = -1,-1
p2.pos = 205,22
p2.range.x = 0,79
p2.scalefill = 1
p2.bg0.spr = 6000,0
p2.front100.spr = 6000,1
p2.front.spr = 6000,2
p2.top.anim = 8200

[Action]
team1.pos = 120,44
team1.start.x = -8
team1.showspeed = 1
team1.hidespeed = 8
team1.front.offset = 1,1
team1.bg.anim = 8201

[Begin Action 8201]
6000,6,0,0,1
6000,7,0,0,-1

[Begin Action 8200]
6000,4,0,-1,7
6000,3,0,-1,-1

[Begin Action 8210]
6010,2,0,0,1
6010,1,0,0,-1
"""

WIN_ICONS = """
useiconupto = {limit}
p1.pos = 50,100
p1.iconoffset = 15,0
p1.bg0.spr = 6010,0
p1.n.anim = 8210
p1.clutch.spr = 6010,4
p1.clutch.offset = 1,0
p1.perfect.spr = 6010,5
p1.perfect.offset = 1,0
p1.top.spr = 6010,3
p1.top.offset = 2,0
p1.top.layerno = 1
p1.counter.font = 4,0,1,149,225,81
p1.counter.offset = 0,-2
p2.pos = 250,100
p2.iconoffset = -15,0
p2.bg0.spr = 6010,0
"""

READOUTS = """
[Score]
p1.pos = 35,64
p1.text.font = 4,0,1,210,125,92
p1.text.text = %s
p1.enabled.quickvs = 1
p2.pos = 245,64
p2.text.font = 4,0,1,210,125,92
p2.text.text = %s
p2.enabled.arcade = 1
format.integer.pad = 1
format.integer.separator = ,
format.decimal.places = 2
score.min = 0
score.max = 5000

[Match]
pos = 245,50
text.font = 4,0,1,143,202,190
text.text = %s
enabled.quickvs = 1
"""


def prepare(game, tape, alternate=False, readouts=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    fighter = game / "chars/hit-confirm"
    fighter_def = fighter / "robot.def"
    fighter_def.write_text(fighter_def.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = action.zss"))
    (fighter / "action.zss").write_text("""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && StateNo = 0 && Time = 20 {
    LifebarAction { spr: 6000,5; time: 4 }
}
""", encoding="utf-8")
    if readouts:
        with (fighter / "action.zss").open("a", encoding="utf-8") as states:
            states.write("""
if TeamSide = 1 && RoundNo = 1 && RoundState = 2 && RoundTime = 15 {
    ScoreAdd { value: 1234.5 }
}
""")
    fight = game / "reference" / "fight.def"
    definition = fight.read_text(encoding="utf-8").replace("spr =\n", "sff = authored-hud.sff\n", 1)
    definition = definition.replace("[Files]\n", "[Files]\nfont4 = authored-timer.def\n", 1)
    definition = definition.replace("[Time]\n", """[Time]
pos = 140,62
counter.font = 4,0,1,235,101,89
counter99.font = 4,0,1,70,210,130
counter99.offset = 1,5
""", 1)
    definition = definition.replace("[Round]\n", "[Round]\nclutch.threshold = 70\n", 1)
    # The win-icon checkpoints sample raw HUD colors while the round is ending.
    definition = definition.replace("over.time = 15\nfadeout.time = 30", "over.time = 30\nfadeout.time = 0", 1)
    definition = definition.replace("[WinIcon]\n", "[WinIcon]\n" + WIN_ICONS.format(limit=1 if alternate else 2), 1)
    if readouts:
        definition = definition.replace("[Score]\n", "", 1).replace("[Match]\n", "", 1)
    style = STYLE
    if alternate:
        style = style.replace("[Lifebar]\n", """[Lifebar]
mid.freeze = 0
mid.delay = 8
p1.mid.spr = 6000,8
p1.mid.offset = -79,0
p2.mid.spr = 6000,8
""", 1)
    fight.write_text(definition.replace("[Lifebar]\n", "", 1).replace("[Action]\n", "", 1) + style
                     + (READOUTS if readouts else ""),
                     encoding="utf-8")
    (fight.parent / "authored-timer.def").write_text(
        "[Def]\ntype = bitmap\nsize = 6,6\nspacing = 1,0\nfile = authored-timer.sff\n", encoding="utf-8")
    glyphs = {
        "2": ["######", ".....#", "######", "#.....", "#.....", "######"],
        "8": ["######", "#....#", "######", "#....#", "#....#", "######"],
        "9": ["######", "#....#", "######", ".....#", ".....#", "######"],
    }
    if readouts:
        glyphs.update({
            "0": ["######", "#....#", "#....#", "#....#", "#....#", "######"],
            "1": ["..##..", "..##..", "..##..", "..##..", "..##..", "######"],
            "3": ["######", ".....#", "######", ".....#", ".....#", "######"],
            "4": ["#....#", "#....#", "######", ".....#", ".....#", ".....#"],
            "5": ["######", "#.....", "######", ".....#", ".....#", "######"],
            ".": ["......", "......", "......", "......", "......", "##...."],
            ",": ["......", "......", "......", "......", "..##..", ".##..."],
        })
    (fight.parent / "authored-timer.sff").write_bytes(bitmap_archive(glyphs))
    high = (219, 106, 173) if alternate else (70, 203, 157)
    cap = bytes((201, 221, 243, 255)) * 6 + bytes((0, 0, 0, 0)) * 2 + bytes((201, 221, 243, 255)) * 8
    (fight.parent / "authored-hud.sff").write_bytes(archive([
        solid(6000, 0, 80, 6, (73, 92, 129)),
        solid(6000, 1, 80, 6, high),
        solid(6000, 2, 80, 6, (228, 117, 67)),
        (6000, 3, 2, 8, cap),
        solid(6000, 4, 2, 8, (140, 170, 193)),
        solid(6000, 5, 5, 4, (122, 109, 248)),
        solid(6000, 6, 8, 6, (228, 173, 91)),
        solid(6000, 7, 8, 6, (109, 70, 180)),
        solid(6000, 8, 80, 6, (153, 78, 119)),
        solid(6010, 0, 5, 4, (48, 104, 91)),
        solid(6010, 1, 5, 4, (233, 181, 72)),
        solid(6010, 2, 5, 4, (132, 92, 206)),
        solid(6010, 3, 1, 4, (218, 228, 245)),
        solid(6010, 4, 1, 4, (253, 181, 50)),
        solid(6010, 5, 1, 4, (210, 238, 123)),
    ]))
    (game / "keyboard.json").write_bytes(tape)


def configure_wobble_hud(game, shader):
    fighter = game / "chars/hit-confirm"
    shutil.copyfile(shader, fighter / "wobble.frag")
    with (fighter / "robot.def").open("a", encoding="utf-8") as definition:
        definition.write("\n[Shaders]\nwave = wobble.frag\n")
    with (fighter / "action.zss").open("a", encoding="utf-8") as states:
        states.write("""
if TeamSide = 1 && RoundState = 2 && StateNo = 0 && Time = 8 {
    Explod { id: 80; anim: 0; space: screen; postype: left; pos: 160,120;
             scale: 9999,9999; removetime: 10; ontop: 1; shader: "wave";
             shaderparam.p0: 0.08; shaderparam.p1: 1.570796; shaderparam.p2: 0.000001; }
}
""")
    fight = game / "reference" / "fight.def"
    definition = fight.read_text(encoding="utf-8")
    start = definition.index("[Lifebar]")
    end = definition.index("[Action]", start)
    fight.write_text(definition[:start] + """
[Lifebar]
p1.pos = 160,90
p1.bg0.spr = 6100,0
p1.bg0.layerno = 0
p1.bg1.spr = 6100,1
p1.bg1.offset = 0,20
p1.bg1.layerno = 1
p1.bg2.spr = 6100,2
p1.bg2.offset = 40,20
p1.bg2.layerno = 2

""" + definition[end:], encoding="utf-8")
    (fight.parent / "authored-hud.sff").write_bytes(archive([
        solid(6100, 0, 8, 7, (244, 57, 80)),
        solid(6100, 1, 8, 7, (66, 238, 127)),
        solid(6100, 2, 8, 7, (242, 183, 57)),
    ]))


def configure_hidden_countdown(game, flag="NoBarDisplay"):
    fight = game / "reference/fight.def"
    definition = fight.read_text(encoding="utf-8").replace("counter99.offset = 1,5", """counter99.offset = 1,5
counter98.font = 4,0,1,255,255,255
counter98.palfx.mul = 256,128,128
counter98.palfx.sinmul = 0,64,64,4""")
    fight.write_text(definition, encoding="utf-8")
    with (game / "chars/hit-confirm/action.zss").open("a", encoding="utf-8") as states:
        states.write(f"""
if TeamSide = 1 && RoundState = 2 && (RoundTime = [55,75] || RoundTime = [80,82]) {{
    AssertSpecial {{ flag: {flag} }}
}}
""")


def configure_countdown_art(game):
    configure_hidden_countdown(game, "NoTimeDisplay")
    fight = game / "reference/fight.def"
    definition = fight.read_text(encoding="utf-8").replace("[Time]\n", """[Time]
bg.anim = 8230
bg.offset = -2,0
bg.palfx.time = 66
bg.palfx.color = 0
top.spr = 6000,5
top.offset = 3,0
top.window = 0,0,146,240
top.palfx.time = 66
top.palfx.hue = 256
top.palfx.invertall = 1
""", 1)
    definition = definition.replace("counter98.palfx.sinmul = 0,64,64,4", """counter98.palfx.sinmul = 0,64,64,4
counter98.palfx.time = 3
counter98.palfx.invertall = 1
counter98.palfx.add = 64,128,192""", 1)
    fight.write_text(definition + """

[Begin Action 8230]
6000,6,0,0,60
6000,7,1,0,-1
""", encoding="utf-8")


def configure_countdown_blend(game, invert_blend, *, duration=30, apply_color=True,
                              air_blends=("A", "S", "", "A"), soft_alpha=False):
    fight = game / "reference/fight.def"
    color = f"top.palfx.time = {duration}\ntop.palfx.invertall = 1\ntop.palfx.add = 16,20,24\n" if apply_color else ""
    definition = fight.read_text(encoding="utf-8").replace("[Time]\n", f"""[Time]
bg.spr = 6100,0
bg.offset = 20,15
top.anim = 8231
top.offset = 20,15
top.palfx.invertblend = {invert_blend}
{color}""", 1)
    elements = [f"6100,1,0,0,{10 if index < len(air_blends) - 1 else -1}" + (",," + blend if blend else "")
                for index, blend in enumerate(air_blends)]
    fight.write_text(definition + "\n\n[Begin Action 8231]\n" + "\n".join(elements) + "\n", encoding="utf-8")
    pixel = bytes((126, 120, 116, 255))
    soft_pixel = bytes((126, 120, 116, 128)) if soft_alpha else pixel
    masked = pixel * 2 + bytes(4) + soft_pixel + pixel * (8 * 6 - 4)
    (fight.parent / "authored-hud.sff").write_bytes(archive([
        solid(6100, 0, 8, 6, (128, 126, 124)),
        (6100, 1, 8, 6, masked),
    ]))


def configure_countdown_partial_blend(game, invert_blend, *, duration=60, apply_color=True):
    configure_countdown_blend(game, invert_blend, duration=duration, apply_color=apply_color,
                              air_blends=("AS128D255", "A1", "SS128D127", "SA", "AS128D128"), soft_alpha=True)


def configure_countdown_indexed_blend(game):
    configure_countdown_blend(game, 2, apply_color=False, air_blends=("AS3D0", "AS0D128", "AS0D255"))
    fight = game / "reference/fight.def"
    fight.write_text(fight.read_text(encoding="utf-8").replace("top.palfx.invertblend = 2",
        "top.palfx.invertblend = 2\ntop.palfx.mul = 2048,2048,2048"), encoding="utf-8")
    write_countdown_indexed_art(game)


def configure_countdown_indexed_soft_blend(game):
    configure_countdown_blend(game, 2, duration=10, air_blends=("AS128D255", "SS128D255"))
    write_countdown_indexed_art(game, soft_alpha=True)


def write_countdown_indexed_art(game, *, soft_alpha=False):
    colors = bytes((0, 0, 0, 0, 126, 120, 116, 255, 128, 126, 124, 255, 126, 120, 116, 128)) + bytes(252 * 4)
    pixels = bytes((1, 1, 0, 3 if soft_alpha else 1)) + bytes((1,)) * 44
    (game / "reference/authored-hud.sff").write_bytes(indexed_archive([
        (6100, 0, 8, 6, bytes((2,)) * 48),
        (6100, 1, 8, 6, pixels),
    ], [(1, 1, colors)]))


def configure_demo(game, show_bars):
    motif = game / "reference/system.def"
    with motif.open("a", encoding="utf-8") as file:
        file.write(f"""
[Demo Mode]
title.waittime = 9
fight.endtime = 40
fight.bars.display = {int(show_bars)}
fadein.time = 0
fadeout.time = 0
""")
    fight = game / "reference/fight.def"
    definition = fight.read_text(encoding="utf-8").replace("[Mode]\n", """[Mode]
demo.pos = 261,50
demo.text.font = 4,0,1,235,101,89
demo.text.text = 9
demo.bg.spr = 6000,6
demo.bg.offset = 0,-5
demo.top.spr = 6000,5
demo.top.offset = 3,-5
""", 1)
    fight.write_text(definition, encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--negative", action="store_true", help="Compare the alternate artwork with the original pixel expectation.")
    group.add_argument("--readouts", action="store_true", help="Check the authored score and match number.")
    group.add_argument("--demo", action="store_true", help="Check the authored demo HUD with bars hidden and shown.")
    group.add_argument("--debug-shortcuts", action="store_true", help="Check Ctrl+L and Ctrl+V with Debug Keys off and on.")
    group.add_argument("--hidden-countdown", action="store_true", help="Check countdown palette timing across a threshold hidden by AssertSpecial.")
    group.add_argument("--countdown-only-hidden", action="store_true", help="Check NoTimeDisplay with the rest of the fight bars visible.")
    group.add_argument("--countdown-art", action="store_true", help="Check countdown artwork and its timed PalFX through NoTimeDisplay.")
    group.add_argument("--countdown-blend", action="store_true", help="Check full AIR blending with the countdown PalFX invertblend modes.")
    group.add_argument("--countdown-partial-blend", action="store_true", help="Check weighted AIR blends and SubAdd in the fight timer.")
    group.add_argument("--wobble-hud", type=Path, metavar="OFFICIAL_FRAGMENT",
                       help="Check HUD layer order using the stock wobble.frag.")
    args = parser.parse_args()
    evidence_zip = SAMPLE.parents[1] / ".scratch/ikemen-godot-port/evidence/61/windows-x64/evidence.zip"
    with ZipFile(evidence_zip) as bundle, tempfile.TemporaryDirectory(prefix="fight-hud-") as temporary:
        tape = bundle.read("reference/keyboard.json")
        prior_trace = bundle.read("raw/final-keys-30/battle.json")
        root = Path(temporary)
        try:
            single_theme = args.readouts or args.hidden_countdown or args.countdown_only_hidden or args.countdown_art or args.wobble_hud
            themes = ("original",) if single_theme else ("original", "alternate")
            if args.countdown_blend or args.countdown_partial_blend:
                themes = ("invert-mode-one", "invert-mode-three", "invert-zero-time", "invert-only")
                if args.countdown_partial_blend:
                    themes += ("invert-indexed", "invert-indexed-soft")
            for label in themes:
                alternate = label == "alternate"
                if args.negative and not alternate:
                    continue
                game = root / label
                prepare(game, tape, alternate and not args.debug_shortcuts, args.readouts)
                options = ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                           "-p1.ai", "0", "-p2.ai", "0", "-rounds", "2", "-draws", "0", "-time", "99",
                           "-p1.pal", "1", "-p2.pal", "2", "-width", "320", "-height", "240",
                           "-ikemen-input", str(game / "keyboard.json"), "-ikemen-trace", str(game / "battle.json")]
                if args.demo:
                    configure_demo(game, alternate)
                    options = ["--demo-hud-check", "-width", "320", "-height", "240"]
                if args.debug_shortcuts:
                    with (game / "save/config.ini").open("a", encoding="utf-8") as config:
                        config.write(f"\n[Debug]\nAllowDebugMode = 0\nAllowDebugKeys = {int(alternate)}\n")
                    options = options[:options.index("-ikemen-input")] + ["--debug-shortcuts-check"]
                    if alternate:
                        options.append("--debug-keys-enabled")
                if args.hidden_countdown:
                    configure_hidden_countdown(game)
                    options.append("--hidden-countdown-check")
                if args.countdown_only_hidden:
                    configure_hidden_countdown(game, "NoTimeDisplay")
                    options.extend(["--hidden-countdown-check", "--countdown-only"])
                if args.countdown_art:
                    configure_countdown_art(game)
                    options.extend(["--hidden-countdown-check", "--countdown-only", "--countdown-art-check"])
                if label == "invert-indexed-soft":
                    configure_countdown_indexed_soft_blend(game)
                    options.append("--countdown-indexed-soft-blend-check")
                elif label == "invert-indexed":
                    configure_countdown_indexed_blend(game)
                    options.append("--countdown-indexed-blend-check")
                elif args.countdown_blend or args.countdown_partial_blend:
                    configure = configure_countdown_partial_blend if args.countdown_partial_blend else configure_countdown_blend
                    duration = 60 if args.countdown_partial_blend else 30
                    configure(game, -2 if label == "invert-mode-three" else 1,
                              duration=0 if label == "invert-zero-time" else duration, apply_color=label != "invert-only")
                    options.append("--countdown-partial-blend-check" if args.countdown_partial_blend else "--countdown-blend-check")
                    if label != "invert-mode-one":
                        options.append("--countdown-blend-" + label.removeprefix("invert-"))
                if args.wobble_hud:
                    configure_wobble_hud(game, args.wobble_hud)
                    options.append("--wobble-hud-check")
                if alternate and not args.negative and not args.debug_shortcuts:
                    options.append("--alternate-hud-check")
                if args.readouts:
                    options.append("--readout-hud-check")
                cmd = [args.godot, "--path", str(SAMPLE), "--fixed-fps", "60",
                       "res://tests/FightHudCheck.tscn", "--", "--ikemen-root", str(game), *options]
                result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
                print(result.stdout, end="")
                print(result.stderr, end="")
                if args.negative:
                    if result.returncode != 1 or "full life high threshold at 45,23" not in result.stderr:
                        raise SystemExit("The negative case did not fail on the replaced HUD art.")
                    print("PASS rejected a different high-life sprite at its authored HUD pixel")
                    return
                result.check_returncode()
                if args.wobble_hud:
                    if "PASS layer 0 and layer 1 wobble together" not in result.stdout:
                        raise AssertionError("Wobble reached no HUD layer verdict.")
                    continue
                if args.hidden_countdown:
                    if "PASS countdown palette resumes after a hidden threshold change" not in result.stdout:
                        raise AssertionError("AssertSpecial reached no countdown verdict.")
                    if "PASS showing a resized HUD restores its frozen countdown and palette" not in result.stdout:
                        raise AssertionError("The frozen HUD reached no countdown verdict.")
                    continue
                if args.debug_shortcuts:
                    if "PASS Debug Keys gates Ctrl+L and Ctrl+V" not in result.stdout:
                        raise AssertionError("Debug Keys reached no shortcut verdict.")
                    continue
                if args.demo:
                    if "PASS authored demo mode text and artwork" not in result.stdout:
                        raise AssertionError("The demo reached no graphical verdict.")
                    continue
                if args.readouts:
                    if "PASS Fight DEF match number and cumulative score" not in result.stdout:
                        raise AssertionError("The score and match number were not verified.")
                elif label == "invert-indexed-soft":
                    if "PASS countdown AIR clamps indexed opacity after palette coverage" not in result.stdout:
                        raise AssertionError("Countdown indexed palette coverage reached no graphical verdict.")
                elif label == "invert-indexed":
                    if "PASS countdown AIR indexed blend scales source color and alpha separately" not in result.stdout:
                        raise AssertionError("Countdown indexed blends reached no graphical verdict.")
                elif args.countdown_partial_blend:
                    if "PASS countdown AIR weighted blends follow the authored pass order" not in result.stdout:
                        raise AssertionError("Countdown weighted blends reached no graphical verdict.")
                elif args.countdown_blend:
                    if "PASS countdown AIR full blend follows active invertblend and expiry" not in result.stdout:
                        raise AssertionError("Countdown blend reached no graphical verdict.")
                elif args.countdown_only_hidden or args.countdown_art:
                    if "PASS NoTimeDisplay hides only the countdown and preserves its palette phase" not in result.stdout:
                        raise AssertionError("NoTimeDisplay reached no countdown verdict.")
                    if args.countdown_art and "PASS countdown background and top follow their authored order and visibility" not in result.stdout:
                        raise AssertionError("Countdown artwork reached no drawing verdict.")
                    if args.countdown_art and "PASS countdown artwork PalFX expires while hidden and stays expired in the next round" not in result.stdout:
                        raise AssertionError("Countdown artwork PalFX reached no timing verdict.")
                    if args.countdown_art and "PASS countdown bitmap glyph PalFX expires while hidden" not in result.stdout:
                        raise AssertionError("Countdown glyph PalFX reached no timing verdict.")
                elif any(marker not in result.stdout for marker in (
                    "PASS authored fight life bars", "PASS authored lifebar actions", "PASS Fight DEF empty win slots",
                )):
                    raise AssertionError(f"{label} HUD did not reach all graphical checkpoints")
                if (game / "battle.json").read_bytes() != prior_trace:
                    raise AssertionError(f"{label} HUD changed the 343-frame fight trace")
                print(f"PASS {label} HUD preserves the 343-frame trace")
        finally:
            if args.evidence:
                for game in root.iterdir():
                    target = args.evidence / game.name
                    target.mkdir(parents=True, exist_ok=True)
                    for item in game.iterdir():
                        if item.suffix == ".png" or item.name == "battle.json":
                            shutil.copy2(item, target / item.name)


if __name__ == "__main__":
    main()
