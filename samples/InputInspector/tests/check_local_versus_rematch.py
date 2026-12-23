"""Drive two successive Local VS matches through the actual desktop menu without a display."""
import argparse
from pathlib import Path
import subprocess
import sys

from check_watch_mode import SAMPLE, prepare as prepare_base


def prepare(root):
    prepare_base(root)
    motif = root / "reference/system.def"
    text = motif.read_text().replace("Viewing Hall", "VS Mode").replace("menuwatch", "menuversus")
    text = text.replace("menuversus.watch = CPU Match", "menuversus.versus = Local VS")
    motif.write_text(text, encoding="utf-8")
    stage = root / "stages/hit-confirm.def"
    stage.write_text(stage.read_text().replace("tension = 50", "tension = 42"), encoding="utf-8")
    fighters = root / "chars/hit-confirm"
    for name in ("robot", "fighter"):
        path = fighters / (name + ".def")
        path.write_text(path.read_text().replace("st5 = watch.zss", f"st5 = {name}-rematch.zss"), encoding="utf-8")
        (fighters / (name + "-rematch.zss")).write_text('''[Statedef -2]
ignoreHitPause if GameMode = "versus" && RoundState = 2 {
    if Var(55) = 0 {
        Var(55) := 1;
        PrintToConsole { text: "local-vs-opening FIXTURE slot=%d life=%d power=%d time=%d round=%d stage=%d state=%d anim=%d clock=%d";
            params: PlayerNo, Life, Power, Time, RoundNo, StageVar(Camera.Tension), StateNo, Anim, GameTime }
    }
    if PlayerNo = 2 && Var(55) < 5 {
        Var(55) := Var(55) + 1;
        LifeSet { value: 210 - 50 * Var(55) }
        PrintToConsole { text: "local-vs-life slot=%d life=%d"; params: PlayerNo, Life }
    }
}
'''.replace("FIXTURE", name), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--vs-loading", action="store_true", help="enable background loading at real frame cadence")
    parser.add_argument("--cancel-preload", action="store_true", help="cancel the VS page before its initial launch")
    parser.add_argument("--play-attacks", action="store_true", help="finish with mapped P1/P2 attacks, not scripted life changes")
    args = parser.parse_args()
    if args.cancel_preload and not args.vs_loading:
        parser.error("--cancel-preload requires --vs-loading")
    args.output.mkdir()
    root = args.output.resolve() / "game"
    prepare(root)
    if args.play_attacks:
        fighters = root / "chars/hit-confirm"
        body = fighters / "body.cns"
        body.write_text(body.read_text(encoding="utf-8").replace("life = 130", "life = 40", 1), encoding="utf-8")
        for probe in fighters.glob("*-rematch.zss"):
            script = probe.read_text(encoding="utf-8").replace("RoundState = 2 {", "RoundState >= 2 {", 1)
            prefix = script.split("    if PlayerNo = 2", 1)[0].replace(
                '        Var(55) := 1;',
                '        Var(55) := 1;\n'
                '        PrintToConsole { text: "local-vs-open-wins slot=%d wins=%d"; params: PlayerNo, RoundsWon }')
            probe.write_text(prefix + '''    if Life = 0 && Var(54) = 0 {
        Var(54) := 1;
        PrintToConsole { text: "local-vs-hitdef-ko defender=%d"; params: PlayerNo }
    }
    if WinKO && Var(53) = 0 {
        Var(53) := 1;
        PrintToConsole { text: "local-vs-won slot=%d"; params: PlayerNo }
    }
}
''', encoding="utf-8")
    if args.vs_loading:
        config = root / "save/config.ini"
        text = config.read_text(encoding="utf-8")
        if "[Config]" not in text:
            raise ValueError("Missing fixture config section")
        config.write_text(text.replace("[Config]", "[Config]\nVsScreenLoading = 1", 1), encoding="utf-8")
    # A fixed-FPS fast-forward does not give the background loader wall-clock time.
    cadence = [] if args.vs_loading else ["--fixed-fps", "60"]
    run = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), *cadence,
        "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), "--local-versus-rematch",
        *(["--local-versus-cancel-preload"] if args.cancel_preload else []),
        *(["--local-versus-play-attack"] if args.play_attacks else [])],
        capture_output=True, text=True, timeout=60)
    (args.output / "stdout.log").write_text(run.stdout, encoding="utf-8")
    (args.output / "stderr.log").write_text(run.stderr, encoding="utf-8")
    print(run.stdout, end="")
    print(run.stderr, end="", file=sys.stderr)
    run.check_returncode()
    expected = [
        "local-vs-opening fighter slot=1 life=130 power=0 time=4 round=1 stage=42 state=0 anim=0",
        "local-vs-opening robot slot=2 life=130 power=0 time=4 round=1 stage=42 state=0 anim=0",
    ]
    actual = [line for line in run.stdout.splitlines() if line.startswith("local-vs-opening ")]
    rows = [line.rsplit(" clock=", 1) for line in actual]
    clocks = [int(clock) for _, clock in rows]
    life = [line for line in run.stdout.splitlines() if line.startswith("local-vs-life ")]
    intended_life = [f"local-vs-life slot=2 life={value}" for value in (110, 60, 10, 0)]
    if args.play_attacks:
        expected = [line.replace("life=130", "life=40") for line in expected]
        ko = [line for line in run.stdout.splitlines() if line.startswith("local-vs-hitdef-ko ")]
        if ko != ["local-vs-hitdef-ko defender=2", "local-vs-hitdef-ko defender=1"]:
            raise ValueError(f"The real button attacks did not KO the opposite slot in turn: {ko}")
        wins = [line for line in run.stdout.splitlines() if line.startswith("local-vs-won ")]
        openings = [line for line in run.stdout.splitlines() if line.startswith("local-vs-open-wins ")]
        if wins != ["local-vs-won slot=1", "local-vs-won slot=2"] or openings != [
                "local-vs-open-wins slot=1 wins=0", "local-vs-open-wins slot=2 wins=0"] * 2:
            raise ValueError(f"Unexpected KO winners or a retained win count: {wins}, {openings}")
        intended_life = []
    else:
        intended_life *= 2
    if ([row for row, _ in rows] != expected * 2
            or not (clocks[0] == clocks[1] < clocks[2] == clocks[3])
            or life != intended_life
            or "PASS two Local VS matches" not in run.stdout or "ERROR:" in run.stderr):
        raise ValueError(f"Local VS fresh opening, session progression or fixture KO differs: {actual}, {life}")
    if args.cancel_preload and "PASS cancelled Local VS preload stays at roster" not in run.stdout:
        raise ValueError("Did not observe the VS preload cancellation before the two completed matches")
    print("PASS both matches reset life, power, action, state time and round number; session time keeps advancing")


if __name__ == "__main__":
    main()
