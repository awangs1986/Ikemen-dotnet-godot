"""Exercise two Tag teams through Quick Match using the frozen Windows release's Tag script."""

import argparse
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile

from check_freebattle_simul import SAMPLE, prepare as prepare_simul


def prepare(root, release):
    prepare_simul(root, victory_screen=True)
    theme = root / "reference/system.def"
    theme.write_text(theme.read_text().replace(".freebattle.simul = Simul", ".freebattle.tag = Tag"),
                     encoding="utf-8")
    config = root / "save/config.ini"
    settings = config.read_text().replace("Cmd =", "Cmd = data/common.cmd")
    settings = settings.replace("Const =", "Const = data/common.const").replace("States =", "States = data/tag.zss")
    settings = settings.replace("Fx =", "Fx = data/gofx/gofx.def")
    settings = settings.replace("Time = 3", "Time = 8").replace("Simul.", "Tag.")
    config.write_text(settings, encoding="utf-8")
    with ZipFile(release) as archive:
        for name in ("data/common.cmd", "data/common.const", "data/tag.zss",
                     "data/gofx/gofx.def", "data/gofx/gofx.air", "data/gofx/gofx.sff", "data/gofx/gofx.snd",
                     "font/default-3x5.def", "font/default-3x5.sff"):
            archive.extract(name, root)
    fight = root / "reference/fight.def"
    # The original resets its Simul fallback layouts even during a Tag match.
    fight.write_text(fight.read_text().replace("[Simul Face]", "[Simul Face]\n\n[Tag Face]"), encoding="utf-8")
    select = root / "reference/select.def"
    select.write_text(select.read_text().replace("vale.def, ai = 0", "vale.def, ai = 4"), encoding="utf-8")
    for inspect in (root / "chars/hit-confirm").glob("*-watch.zss"):
        inspect.write_text(inspect.read_text().replace("Simul", "Tag").replace("simul-", "tag-") + """
if GameMode = "freebattle" && TeamMode = Tag && RoundState = 2 && PlayerNo = 3
    && TeamLeader = 3 && Ctrl && Var(58) = 0 {
    Var(58) := 1;
    PrintToConsole { text: "tag-switch slot=%d side=%d member=%d"; params: PlayerNo, TeamSide, MemberNo }
}
""", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--release", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--graphical", action="store_true")
    args = parser.parse_args()
    args.output.mkdir()
    root = args.output.resolve() / "content"
    prepare(root, args.release)
    renderer = ["--rendering-method", "gl_compatibility"] if args.graphical else ["--headless"]
    flags = ["--tag-evidence", str(args.output.resolve())] if args.graphical else []
    result = subprocess.run([args.godot, *renderer, "--path", str(SAMPLE), "--fixed-fps", "60",
        "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), "--tag-route", *flags],
        capture_output=True, text=True, timeout=65)
    (args.output / "stdout.log").write_text(result.stdout, encoding="utf-8")
    (args.output / "stderr.log").write_text(result.stderr, encoding="utf-8")
    print(result.stdout, end="")
    print(result.stderr, end="", file=sys.stderr)
    result.check_returncode()
    observations = sorted(line for line in result.stdout.splitlines() if line.startswith("tag-route "))
    if observations != [
        "tag-route slot=1 side=1 member=1 team=2 palette=2 ai=0 def=north",
        "tag-route slot=2 side=2 member=1 team=2 palette=1 ai=0 def=south",
        "tag-route slot=3 side=1 member=2 team=2 palette=1 ai=0 def=ridge",
        "tag-route slot=4 side=2 member=2 team=2 palette=2 ai=4 def=vale",
    ]:
        raise ValueError(f"Unexpected Tag observations: {observations}")
    if "tag-switch slot=3 side=1 member=1" not in result.stdout or "tag-ko slot=3" not in result.stdout:
        raise ValueError("The new Tag leader did not take control and settle by a real attack.")


if __name__ == "__main__":
    main()
