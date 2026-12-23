"""Exercise two active Simul fighters per team from the native Quick Match menu."""

import argparse
from pathlib import Path
import struct
import subprocess
import sys
import wave

from check_freebattle import SAMPLE, prepare as prepare_base


def prepare(root, victory_screen=False):
    prepare_base(root, victory_screen)
    reference = root / "reference"
    motif = reference / "system.def"
    theme = motif.read_text().replace("columns = 2", "columns = 4").replace("p2.cursor.startcell = 0,1", "p2.cursor.startcell = 0,2")
    theme = theme.replace("[VS Screen]", """[VS Screen]
orderselect.enabled = 0
p1.num = 2
p2.num = 2
p1.pos = 40,30
p2.pos = 228,30
p1.spacing = 46,0
p2.spacing = 46,0
p1.spr = 0,0
p2.spr = 0,0
p1.applypal = 1
p2.applypal = 1""")
    if victory_screen:
        theme = theme.replace("[Victory Screen]", """[Victory Screen]
p1.num = 2
p2.num = 2
p1.spr = 0,0
p2.spr = 0,0""")
    motif.write_text(theme, encoding="utf-8")
    config = root / "save/config.ini"
    config.write_text(config.read_text().replace("Time = 1", """Time = 3
Simul.Min = 2
Simul.Max = 3
Simul.Match.Wins = 1
Simul.LoseOnKO = 1
Team.Duplicates = 0"""), encoding="utf-8")
    (reference / "select.def").write_text("""[Characters]
hit-confirm/north.def, ai = 0
hit-confirm/ridge.def, ai = 0
hit-confirm/south.def, ai = 0
hit-confirm/vale.def, ai = 0
[ExtraStages]
stages/robot-duel.def
stages/hit-confirm.def
""", encoding="utf-8")

    fighters = root / "chars/hit-confirm"
    colors = {"north": ((44, 78, 230), (37, 215, 99)), "ridge": ((230, 63, 37), (223, 159, 62)),
              "south": ((147, 68, 212), (248, 100, 202)), "vale": ((76, 197, 221), (246, 211, 46))}
    template = (fighters / "robot.def").read_text()
    source = (fighters / "robot.sff").read_bytes()
    for index, (name, palettes) in enumerate(colors.items()):
        definition = template.replace("Robot Duelist", name.title()).replace("sprite = robot.sff", f"sprite = {name}.sff")
        definition = definition.replace("st5 = watch.zss", f"st5 = {name}-watch.zss").replace(
            "sound = trainingdummy.snd", f"sound = {name}.snd")
        (fighters / (name + ".def")).write_text(definition, encoding="utf-8")
        indexed = bytearray(source)
        palette_table, palette_count, data = struct.unpack_from("<III", indexed, 44)
        assert palette_count == len(palettes)
        for palette, rgb in enumerate(palettes):
            start, length = struct.unpack_from("<II", indexed, palette_table + 16 * palette + 8)
            for pixel in range(data + start + 4, data + start + length, 4):
                indexed[pixel:pixel + 3] = bytes(rgb)
        (fighters / (name + ".sff")).write_bytes(indexed)

        pcm = fighters / (name + ".wav")
        rate = (8000, 12000, 16000, 24000)[index]
        with wave.open(str(pcm), "wb") as stream:
            stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
            stream.writeframes(bytes([128, 160, 128, 96]) * (rate // 40))
        payload = pcm.read_bytes()
        pcm.unlink()
        header = b"ElecbyteSnd\0" + struct.pack("<7I", 4, 1, 24, 0, len(payload), 85, 0)
        (fighters / (name + ".snd")).write_bytes(header + payload)
        zss = """[Statedef -2]
if GameMode = "freebattle" && TeamMode = Simul && RoundState = 2 {
    if Var(55) = 0 {
        var(55) := 1;
        PlaySnd { value: 85,0; channel: 0; loop: 1 }
        PrintToConsole { text: "simul-route slot=%d side=%d member=%d team=%d palette=%d ai=%d def=FIGHTER";
            params: PlayerNo, TeamSide, MemberNo, TeamSize, PalNo, AILevel }
    }
    if InputTime(F) = 1 && Var(56) = 0 {
        var(56) := 1;
        PrintToConsole { text: "simul-input slot=%d"; params: PlayerNo }
    }
}
if GameMode = "freebattle" && TeamMode = Simul && MoveHit > 0 && (Enemy, Life) = 0 && Var(57) = 0 {
    var(57) := 1;
    PrintToConsole { text: "simul-ko slot=%d"; params: PlayerNo }
}
"""
        (fighters / (name + "-watch.zss")).write_text(zss.replace("FIGHTER", name), encoding="utf-8")
    common = fighters / "common.cns"
    common.write_text(common.read_text().replace("[State 5900, idle]", """[State 5900, Apply selected palette]
type = RemapPal
trigger1 = 1
source = 1,1
dest = 1,PalNo

[State 5900, idle]""", 1), encoding="utf-8")
    moves = fighters / "moves.cns"
    moves.write_text(moves.read_text().replace("damage = 45,7", "damage = 600,0"), encoding="utf-8")
    air = fighters / "robot.air"
    air.write_text(air.read_text().replace("Clsn1[0] = 12,-20,32,-5", "Clsn1[0] = 0,-20,108,-5"), encoding="utf-8")
    fight = reference / "fight.def"
    styles = "\n".join(f"p{slot}.pos = {x},42\np{slot}.face.spr = 0,0\np{slot}.face.scale = 0.5,0.5"
                       for slot, x in ((1, 28), (2, 290), (3, 87), (4, 231)))
    fight.write_text(fight.read_text().replace("[Simul Face]", "[Simul Face]\n" + styles, 1), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--graphical", action="store_true")
    parser.add_argument("--victory", action="store_true")
    parser.add_argument("--selection-only", action="store_true", help="check the native menu and battle lineup without audio or visuals")
    args = parser.parse_args()
    args.output.mkdir()
    root = args.output.resolve() / "content"
    prepare(root, args.victory)
    renderer = ["--rendering-method", "gl_compatibility"] if args.graphical else ["--headless"]
    flags = ["--simul-evidence", str(args.output.resolve())] if args.graphical else []
    if args.victory:
        flags.append("--simul-victory")
    if args.selection_only:
        flags.append("--simul-selection-only")
    result = subprocess.run([args.godot, *renderer, "--path", str(SAMPLE), "--fixed-fps", "60",
        "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), "--simul-route", *flags],
        capture_output=True, text=True, timeout=48)
    (args.output / "stdout.log").write_text(result.stdout, encoding="utf-8")
    (args.output / "stderr.log").write_text(result.stderr, encoding="utf-8")
    print(result.stdout, end="")
    print(result.stderr, end="", file=sys.stderr)
    result.check_returncode()
    observations = sorted(line for line in result.stdout.splitlines() if line.startswith("simul-route "))
    if observations != [
        "simul-route slot=1 side=1 member=1 team=2 palette=2 ai=0 def=north",
        "simul-route slot=2 side=2 member=1 team=2 palette=1 ai=0 def=south",
        "simul-route slot=3 side=1 member=2 team=2 palette=1 ai=0 def=ridge",
        "simul-route slot=4 side=2 member=2 team=2 palette=2 ai=0 def=vale",
    ]:
        raise ValueError(f"Unexpected Simul observations: {observations}")
    if args.selection_only:
        return
    inputs = sorted(line for line in result.stdout.splitlines() if line.startswith("simul-input "))
    if inputs != [f"simul-input slot={slot}" for slot in range(1, 5)]:
        raise ValueError(f"Unexpected active Simul inputs: {inputs}")
    if not any(line.startswith("simul-ko slot=") for line in result.stdout.splitlines()):
        raise ValueError("The Simul match did not settle by a real attack.")


if __name__ == "__main__":
    main()
