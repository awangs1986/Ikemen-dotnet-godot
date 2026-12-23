"""Drive the native Quick Match menu from roster order through an actual Turns knockout."""
import argparse
from pathlib import Path
import struct
import subprocess
import sys

from check_freebattle import SAMPLE, prepare as prepare_base


def prepare(root, explicit_remap=False, background_loading=False):
    prepare_base(root)
    motif = root / "reference/system.def"
    theme = motif.read_text().replace("columns = 2", "columns = 3").replace("p2.cursor.startcell = 0,1", "p2.cursor.startcell = 0,2")
    theme = theme.replace("teammenu.itemname.freebattle.simul = Simul", "teammenu.itemname.freebattle.turns = Turns")
    theme = theme.replace("[VS Screen]", """[VS Screen]
orderselect.enabled = 1
p1.key = a
p3.key = b
done.time = 180
p1.num = 2
p1.pos = 45,30
p1.spacing = 42,0
p1.spr = 0,0
p1.applypal = 1
p2.pos = 220,30
p2.spr = 0,0""")
    motif.write_text(theme, encoding="utf-8")
    config = root / "save/config.ini"
    settings = config.read_text().replace("Time = 1", "Time = 3\nTurns.Min = 2\nTurns.Max = 3\nTeam.Duplicates = 0")
    if background_loading:
        settings = settings.replace("[Config]", "[Config]\nTurnsLoading = 1", 1)
    config.write_text(settings, encoding="utf-8")
    (root / "reference/select.def").write_text("""[Characters]
hit-confirm/reserve.def, ai = 0
hit-confirm/starter.def, ai = 0
hit-confirm/opponent.def, ai = 0
[ExtraStages]
stages/robot-duel.def
stages/hit-confirm.def
""", encoding="utf-8")

    fighters = root / "chars/hit-confirm"
    template = (fighters / "robot.def").read_text()
    colors = {"reserve": ((44, 78, 230), (37, 215, 99)),
              "starter": ((230, 63, 37), (223, 159, 62)),
              "opponent": ((147, 68, 212), (248, 100, 202))}
    source = (fighters / "robot.sff").read_bytes()
    for name, palettes in colors.items():
        definition = template.replace("Robot Duelist", name.title()).replace("sprite = robot.sff", f"sprite = {name}.sff")
        definition = definition.replace("st5 = watch.zss", f"st5 = {name}-watch.zss")
        (fighters / (name + ".def")).write_text(definition, encoding="utf-8")
        indexed = bytearray(source)
        palette_table, palette_count, data = struct.unpack_from("<III", indexed, 44)
        assert palette_count == len(palettes)
        for i, rgb in enumerate(palettes):
            start, length = struct.unpack_from("<II", indexed, palette_table + 16 * i + 8)
            for pixel in range(data + start + 4, data + start + length, 4):
                indexed[pixel:pixel + 3] = bytes(rgb)
        (fighters / (name + ".sff")).write_bytes(indexed)

    moves = fighters / "moves.cns"
    moves.write_text(moves.read_text().replace("damage = 45,7", "damage = 600,0"), encoding="utf-8")
    observations = """[Statedef -2]
if GameMode = "freebattle" && RoundState = 2 {
    if var(55) = 0 {
        var(55) := 1;
        PrintToConsole { text: "turns-route round=%d side=%d member=%d team=%d palette=%d x=%d def=FIGHTER_DEF";
          params: RoundNo, TeamSide, MemberNo, TeamSize, PalNo, Floor(Pos X) }
    }
    if Ctrl && TeamSide = 2 && RoundNo = 1 {
        ChangeState { value: 200 }
    }
}
if GameMode = "freebattle" && MoveHit > 0 && (Enemy, Life) = 0 && Var(56) = 0 {
    Var(56) := 1;
    PrintToConsole { text: "turns-ko round=%d side=%d"; params: RoundNo, TeamSide }
}
"""
    for name in colors:
        (fighters / (name + "-watch.zss")).write_text(
            observations.replace("FIGHTER_DEF", f"chars/hit-confirm/{name}.def"), encoding="utf-8")
    if explicit_remap:
        common = fighters / "common.cns"
        common.write_text(common.read_text().replace("[State 5900, idle]", """[State 5900, Apply selected palette]
type = RemapPal
trigger1 = 1
source = 1,1
dest = 1,PalNo

[State 5900, idle]""", 1), encoding="utf-8")
    fight = root / "reference/fight.def"
    fight.write_text(fight.read_text().replace("[Face]", """[Face]
p2.pos = 290,42
p2.face.spr = 0,0
p2.face.scale = 0.5,0.5
""").replace("[Turns Face]", """[Turns Face]
p1.pos = 28,42
p1.face.spr = 0,0
p1.face.scale = 0.5,0.5
"""), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--graphical", action="store_true")
    parser.add_argument("--explicit-remap", action="store_true")
    parser.add_argument("--background-loading", action="store_true")
    args = parser.parse_args()
    args.output.mkdir()
    root = args.output.resolve() / "content"
    prepare(root, args.explicit_remap, args.background_loading)
    renderer = ["--rendering-method", "gl_compatibility"] if args.graphical else ["--headless"]
    flags = ["--turns-evidence", str(args.output.resolve())] if args.graphical else []
    if args.explicit_remap:
        flags.append("--turns-explicit-remap")
    result = subprocess.run([args.godot, *renderer, "--path", str(SAMPLE), "--fixed-fps", "60",
        "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), "--turns-route", *flags],
        capture_output=True, text=True, timeout=45)
    (args.output / "stdout.log").write_text(result.stdout, encoding="utf-8")
    (args.output / "stderr.log").write_text(result.stderr, encoding="utf-8")
    print(result.stdout, end="")
    print(result.stderr, end="", file=sys.stderr)
    result.check_returncode()
    observed = sorted(line for line in result.stdout.splitlines() if line.startswith("turns-route "))
    if observed != [
        "turns-route round=1 side=1 member=1 team=2 palette=1 x=-18 def=chars/hit-confirm/starter.def",
        "turns-route round=1 side=2 member=1 team=1 palette=2 x=18 def=chars/hit-confirm/opponent.def",
        "turns-route round=2 side=1 member=2 team=2 palette=2 x=-18 def=chars/hit-confirm/reserve.def",
        "turns-route round=2 side=2 member=1 team=1 palette=2 x=18 def=chars/hit-confirm/opponent.def",
    ]:
        raise ValueError(f"Unexpected Turns observations: {observed}")
    knockouts = [line for line in result.stdout.splitlines() if line.startswith("turns-ko ")]
    if knockouts != ["turns-ko round=1 side=2", "turns-ko round=2 side=1"]:
        raise ValueError(f"Unexpected knockouts: {knockouts}")


if __name__ == "__main__":
    main()
