"""Use authored test sprites and a custom roster to exercise the complete native Arcade flow."""

import argparse
import io
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile
import wave

SAMPLE = Path(__file__).resolve().parents[1]

SCREENS = """
[Title Info]
menu.done.key = a
menu.itemname.camp = Camp
menu.itemname.camp.arcade = Solo
menu.itemname.camp.back = Back
menu.itemname.exit = Exit

[Select Info]
title.arcade.text = Field Trials
rows = 2
columns = 3
wrapping = 1
showemptyboxes = 1
moveoveremptyboxes = 0
portrait.spr = 0, 0
p1.face.spr = 0, 0

[VS Screen]
time = 150
done.key = b

[Demo Mode]
enabled = 0

[Win Screen]
enabled = 1
fadein.time = 4
fadeout.time = 4
pose.time = 40
"""


def continue_sounds(repetitions=1):
    bank = bytearray(b"ElecbyteSnd\0" + struct.pack("<III", 4, 2, 24))
    for index, rate in enumerate((12000, 16000)):
        pcm = io.BytesIO()
        with wave.open(pcm, "wb") as stream:
            stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
            stream.writeframes(bytes([128, 160, 128, 96]) * (rate // 40 * repetitions))
        payload = pcm.getvalue()
        next_offset = len(bank) + 16 + len(payload) if index == 0 else 0
        bank.extend(struct.pack("<IIII", next_offset, len(payload), 85, index) + payload)
    return bank


def prepare(game, loss, team=False, quick_continue=False, no_versus=False, storyboard=False, counter=False,
            character_sounds=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference" / "system.def"
    screens = SCREENS
    if team:
        screens = screens.replace("menu.itemname.camp.back = Back", "menu.itemname.camp.teamarcade = Crew\nmenu.itemname.camp.back = Back")
        screens = screens.replace("title.arcade.text = Field Trials", "title.arcade.text = Field Trials\ntitle.teamarcade.text = Team Trials")
        screens = screens.replace("done.key = b", "done.key = b\norderselect.enabled = 1\np1.key = a\np3.key = b")
    if counter:
        screens += """
[Continue Screen]
legacymode.enabled = 0
gameover.enabled = 0
fadein.time = 2
fadeout.time = 6
counter.starttime = 0
counter.skipstart = 0
counter.9.skiptime = 19
counter.8.skiptime = 39
counter.end.skiptime = 60
counter.endtime = 72
"""
        screens += f"sounds.enabled = {int(character_sounds)}\n"
    if loss:
        screens += "\n[Game Over Screen]\nenabled = 1\nstoryboard = game-over.def\n"
        (motif.parent / "game-over.def").write_text("[Scene 0]\nclearcolor = 20,80,110\nend.time = 120\n")
    if storyboard:
        screens += "\n[Default Ending]\nenabled = 1\nstoryboard = default-ending.def\n"
        screens += "\n[End Credits]\nenabled = 1\nstoryboard = credits.def\n"
        (motif.parent / "default-ending.def").write_text("[Scene 0]\nclearcolor = 88,55,34\nend.time = 120\n")
        (motif.parent / "credits.def").write_text("[Scene 0]\nclearcolor = 73,30,91\nend.time = 120\n")
    motif.write_text(motif.read_text() + screens, encoding="utf-8")
    config = game / "save" / "config.ini"
    contents = config.read_text().replace("Time = 99", "Time = 2\nMatch.Wins = 2\nMatch.MaxDrawGames = 0\n"
                                                      "Credits = 2\nTeam.Duplicates = false\nQuickContinue = " + str(quick_continue).lower())
    config.write_text(contents, encoding="utf-8")

    folder = game / "chars" / "hit-confirm"
    # This fixture defines its own SFFv2 entry state, which applies the selected
    # palette the same way as the release's common 5900 state.
    common = folder / "common.cns"
    common.write_text(common.read_text().replace("[State 5900, idle]", """[State 5900, Apply selected palette]
type = RemapPal
trigger1 = 1
source = 1,1
dest = 1,PalNo

[State 5900, idle]""", 1), encoding="utf-8")
    source = (folder / "robot.def").read_text()
    source = source.replace("st4 = round.cns", "st4 = round.cns\nst5 = arcade-mode.zss")
    arcade_states = """[StateDef -2]
if TeamSide = 1 && MemberNo = 1 && RoundNo = 1 && RoundState = 2 && var(57) = 0 {
    var(57) := 1;
    PrintToConsole { text: "[arcade-mode] match %d home %d enemy home %d";
                     params: MatchNo, IsHomeTeam, Enemy, IsHomeTeam }
}
if TeamSide = 1 && TeamMode = Simul && RoundNo = 1 && RoundState = 2 && var(56) = 0 {
    var(56) := 1;
    PrintToConsole { text: "[arcade-team] match %d member %d palette %d"; params: MatchNo, MemberNo, PalNo }
}

[StateDef 5500; type: S; ctrl: 0; anim: 0; velset: 0,0;]
if TeamSide = 1 && Time = 0 {
    PrintToConsole { text: "[arcade-continue] 5500" }
    PrintToConsole { text: "[continue-enemy-count] %d"; params: NumEnemy }
}
[StateDef 5510; type: S; ctrl: 0; anim: 0; velset: 0,0;]
if TeamSide = 1 && Time = 0 { PrintToConsole { text: "[arcade-continue] 5510" } }
[StateDef 5520; type: S; ctrl: 0; anim: 0; velset: 0,0;]
if TeamSide = 1 && Time = 0 { PrintToConsole { text: "[arcade-continue] 5520" } }
"""
    if counter:
        (folder / "continue.snd").write_bytes(continue_sounds())
        source = source.replace("sound = trainingdummy.snd", "sound = continue.snd")
        arcade_states = arcade_states.replace("[StateDef -2]", """[StateDef -2]
if TeamSide = 1 && RoundState = 2 {
    LifeSet { value: LifeMax - 1 }
    if RoundNo = 2 && !SoundVar(0,isplaying) {
        PlaySnd { value: 85,0; channel: 0; loop: 1 }
    }
}
if TeamSide = 2 && RoundState = 2 && !IsHelper && NumHelper(6400) = 0 {
    Helper { id: 6400; stateno: 6400 }
}
""", 1) + """
[StateDef 6400; type: S; ctrl: 0; anim: 0; velset: 0,0;]
if Time = 0 { PrintToConsole { text: "[continue-winner-helper] spawned" } }
"""
        arcade_states = arcade_states.replace('    PrintToConsole { text: "[arcade-continue] 5500" }',
            """    PlaySnd { value: 85,1; channel: 1; loop: 1 }
    PrintToConsole { text: "[continue-channels] %d %d"; params: SoundVar(0,isplaying), SoundVar(1,isplaying) }
    PrintToConsole { text: "[arcade-continue] 5500" }""")
    (folder / "arcade-mode.zss").write_text(arcade_states, encoding="utf-8")
    for name in ("Grove", "Rider", "Warden", "Keeper"):
        (folder / f"{name.lower()}.def").write_text(source.replace("Robot Duelist", name), encoding="utf-8")
    if storyboard:
        rider = folder / "rider.def"
        rider.write_text(rider.read_text() + "\n[Arcade]\nintro.storyboard = opening.def\nending.storyboard = ending.def\n",
                         encoding="utf-8")
        (folder / "ending.def").write_text("[Scene 0]\nclearcolor = 22,75,48\nend.time = 120\n")
        (folder / "opening.def").write_text("""
[SceneDef]
spr = robot.sff
[Scene 0]
clearcolor = 16,42,82
layerall.pos = 100,120
layer0.anim = 1
fadein.time = 4
end.time = 90
[Scene 1]
clearcolor = 82,42,16
layer0.anim = 1
end.time = 90
[Begin Action 1]
0,0,0,0,5
0,0,3,0,-1
""", encoding="utf-8")
    moves = folder / "moves.cns"
    moves.write_text(re.sub(r"(?mi)^damage\s*=.*$", "damage = 3000,0", moves.read_text()), encoding="utf-8")
    stage = (game / "stages" / "robot-duel.def").read_text().replace("p1startx = -52", "p1startx = -17")
    stage = stage.replace("p2startx = 52", "p2startx = 17")
    (game / "stages" / "north.def").write_text(stage, encoding="utf-8")
    (game / "stages" / "south.def").write_text(stage, encoding="utf-8")
    rounds = 2 if loss else 1
    versus = ", vsscreen=0" if no_versus else ""
    (game / "reference" / "select.def").write_text(
        "[Characters]\nchars/hit-confirm/grove.def, order=0\ndummyslot\nchars/hit-confirm/rider.def, order=0\n"
        f"chars/hit-confirm/warden.def, stages/north.def, order=1, ai=0, time=1, rounds={rounds}{versus}\n"
        f"chars/hit-confirm/keeper.def, stages/south.def, order=2, ai=0, time=1, rounds={rounds}{versus}\n"
        "randomselect\n\n[ExtraStages]\nstages/north.def\nstages/south.def\n\n[Options]\narcade.maxmatches = 1,1\n",
        encoding="utf-8")


def prepare_roster_music(game):
    roster = game / "reference" / "select.def"
    roster.write_text(roster.read_text().replace(
        "stages/north.def, order=1,", "stages/north.def, order=1, round1.music=opponent.wav,").replace(
        "stages/south.def\n\n[Options]", "stages/south.def, round1.music=stage-row.wav\n\n[Options]"),
        encoding="utf-8")
    for name, rate in (("opponent.wav", 32000), ("stage-row.wav", 22050)):
        with wave.open(str(game / "stages" / name), "wb") as stream:
            stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
            stream.writeframes(bytes([128, 148, 128, 108]) * (rate // 4))


def check_selection_cues(godot, game, exit_fade=False):
    prepare(game, loss=False, no_versus=True)
    # Match the physical keys authored by ArcadeSelectionCueCheck, even when
    # the engine's built-in desktop profile uses arrows and Z/X/C.
    config = game / "save/config.ini"
    with config.open("a", encoding="utf-8") as stream:
        stream.write("\n[Keys_P1]\nright = d\ndown = s\na = f\nc = h\ny = t\nz = y\n")
    motif = game / "reference" / "system.def"
    motif.write_text(motif.read_text() + f"""
[Select Info]
pos = 12,34
fadeout.time = {10 if exit_fade else 0}
fadeout.col = 12,34,56
fadeout.snd = 17,6
p1.cursor.move.snd = 17,2
p1.random.move.snd = 17,3
p1.cursor.done.snd = 17,4
cancel.snd = 17,5
cancel.key = c
cell.random.switchtime = 4
""", encoding="utf-8")
    subprocess.run([godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                    "res://tests/ArcadeSelectionCueCheck.tscn", "--", str(game),
                    *(["--roster-exit-fade"] if exit_fade else [])],
                   check=True, timeout=40)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--vs-loading", action="store_true", help="Repeat the Arcade walk with background loading enabled.")
    parser.add_argument("--selection-cues-only", action="store_true", help="Check the selection sound and random roster flow.")
    parser.add_argument("--stick-roster-only", action="store_true", help="Check analog-only P1 Arcade roster navigation.")
    parser.add_argument("--storyboards-only", action="store_true", help="Check both natural and single-press campaign endings.")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="native-arcade-") as temporary:
        if not args.stick_roster_only and not args.storyboards_only:
            check_selection_cues(args.godot, Path(temporary) / "cues")
            check_selection_cues(args.godot, Path(temporary) / "exit-fade", exit_fade=True)
        if args.selection_cues_only:
            return
        for name, loss, team, quick_continue, no_versus, storyboard, counter in (
            ("clear", False, False, False, False, False, False), ("loss", True, False, False, False, False, False),
            ("team", False, True, False, False, False, False), ("team-simul", False, True, False, False, False, False),
            ("quick-continue", True, False, True, False, False, False),
            ("no-versus", False, False, False, True, False, False), ("storyboard", False, False, False, False, True, False),
            ("storyboard-natural", False, False, False, False, True, False),
            ("counter", True, False, False, False, False, True),
            ("counter-with-sound", True, False, False, False, False, True),
            ("roster-music", False, False, False, False, False, False),
            ("stick-roster", False, False, False, False, False, False),
        ):
            if args.stick_roster_only and name != "stick-roster":
                continue
            if args.storyboards_only and not storyboard:
                continue
            game = Path(temporary) / name
            character_sounds = name == "counter-with-sound"
            prepare(game, loss, team, quick_continue, no_versus, storyboard, counter, character_sounds)
            if args.vs_loading:
                config = game / "save" / "config.ini"
                config.write_text(config.read_text().replace("[Config]", "[Config]\nVsScreenLoading = 1", 1))
                motif = game / "reference" / "system.def"
                motif.write_text(motif.read_text().replace("[VS Screen]", """[VS Screen]
loading.done.font = default-3x5.def, 0, 1
loading.done.text = "LOADED"
loading.wait.font = default-3x5.def, 0, 1
loading.wait.text = "WAIT"
""", 1))
            if name == "roster-music":
                prepare_roster_music(game)
            if name == "stick-roster":
                config = game / "save" / "config.ini"
                config.write_text(config.read_text() + """
[Input]
ControllerStickSensitivity = 0.5

[Joystick_P1]
Joystick = 3
left = DP_L
right = DP_R
up = DP_U
down = DP_D

[Joystick_P2]
Joystick = 4
left = DP_L
right = DP_R
up = DP_U
down = DP_D
""", encoding="utf-8")
            run = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                "res://tests/ArcadeFlowCheck.tscn", "--", "--ikemen-root", str(game), "-ikemen-seed", "783",
                *(["-arcade-check-loss"] if loss else []), *(["-team-arcade-check"] if team else []),
                *(["-team-arcade-simul-check"] if name == "team-simul" else []),
                *(["-arcade-check-quick-continue"] if quick_continue else []),
                *(["-arcade-check-no-vs"] if no_versus else []),
                *(["-arcade-check-vs-loading"] if args.vs_loading else []),
                *(["-arcade-check-storyboard"] if storyboard else []),
                *(["-arcade-check-natural-storyboard-end"] if name == "storyboard-natural" else []),
                *(["-arcade-check-counter"] if counter else []),
                *(["-arcade-check-roster-music"] if name == "roster-music" else []),
                *(["-arcade-check-stick-roster"] if name == "stick-roster" else []),
                *(["-arcade-check-counter-sound"] if character_sounds else [])],
                capture_output=True, text=True, timeout=40)
            sys.stdout.write(run.stdout)
            sys.stderr.write(run.stderr)
            run.check_returncode()
            actual = [line for line in run.stdout.splitlines() if line.startswith("[arcade-mode]")]
            expected = [f"[arcade-mode] match {number} home 0 enemy home 1" for number in (1, 1 if loss else 2)]
            if actual != expected:
                raise AssertionError(f"{name} expected {expected}, got {actual}")
            stats = json.loads((game / "save" / "stats.json").read_text())
            arcade = stats["modes"]["arcade"]
            if arcade["clear"] != int(not loss) or arcade["playtime"] != stats["playtime"]:
                raise AssertionError(f"{name} did not save the Arcade result: {stats}")
            if not loss and arcade["clearcount"] != {"rider": 1}:
                raise AssertionError(f"{name} did not credit the selected character: {stats}")
            if name == "team-simul":
                members = sorted(line for line in run.stdout.splitlines() if line.startswith("[arcade-team]"))
                expected_members = [f"[arcade-team] match {match} member {member} palette {3 - member}"
                                    for match in (1, 2) for member in (1, 2)]
                if members != expected_members:
                    raise AssertionError(f"Team Arcade did not preserve both picks and their VS order: {members}")
            poses = [line.split()[-1] for line in run.stdout.splitlines() if line.startswith("[arcade-continue]")]
            if loss and poses != ["5500", "5510", "5500", "5520"]:
                raise AssertionError(f"{name} did not run the continue entry, accept and decline states, got {poses}")
            if counter:
                helpers = run.stdout.count("[continue-winner-helper] spawned")
                enemies = [line.split()[-1] for line in run.stdout.splitlines() if line.startswith("[continue-enemy-count]")]
                if helpers < 2 or enemies != ["0", "0"]:
                    raise AssertionError(f"Expected winning helpers before continue and no active enemies during continue, got {helpers}, {enemies}")
                channels = [line.split()[1:] for line in run.stdout.splitlines() if line.startswith("[continue-channels]")]
                expected = [["0", str(int(character_sounds))]] * 2
                if channels != expected:
                    raise AssertionError(f"{name}: expected only configured continue channels, got {channels}")


if __name__ == "__main__":
    main()
