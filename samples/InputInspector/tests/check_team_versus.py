"""Play the desktop Team Versus menu with separate physical-side inputs."""
import argparse
import json
from pathlib import Path
import subprocess
import sys

from check_freebattle_simul import SAMPLE, prepare as prepare_simul


def prepare(root, *, zero_time=False, suppress=False):
    prepare_simul(root)
    motif = root / "reference/system.def"
    theme = motif.read_text()
    theme = theme.replace("menuversus.freebattle = Quick Match", "menuversus.freebattle = Quick Match\n"
                         "menu.itemname.menuversus.teamversus = Team Versus")
    theme = theme.replace("orderselect.enabled = 0", """orderselect.enabled = 1
p1.key = a
p2.key = a
p3.key = b
p4.key = b""")
    theme = theme.replace("p2.teammenu.done.key = b", "p2.teammenu.done.key = a")
    if zero_time:
        timing = "\ntime = 50\nfadein.time = 0\nfadeout.time = 0\n"
        if theme.count(timing) != 1 or timing not in theme.split("[VS Screen]\n", 1)[1].split("\n[", 1)[0]:
            raise ValueError("Expected the fixture's single VS duration block")
        theme = theme.replace(timing, "\ntime = 0\ndone.time = 36\ndone.key = z\ntimer.count = -1\n"
                              "fadein.time = 0\nfadeout.time = 0\n")
    if suppress:
        # Opt out through a non-leading member of P2, not through VS timing.
        roster = root / "reference/select.def"
        entries = roster.read_text()
        member = "hit-confirm/vale.def, ai = 0"
        if entries.splitlines().count(member) != 1:
            raise ValueError("Expected one Vale entry")
        roster.write_text(entries.replace(member, member + ", vsscreen = 0"), encoding="utf-8")
    motif.write_text(theme, encoding="utf-8")
    config = root / "save/config.ini"
    config.write_text(config.read_text().replace("Simul.Max = 3", "Simul.Max = 2"), encoding="utf-8")
    for actor in (root / "chars/hit-confirm").glob("*-watch.zss"):
        actor.write_text(actor.read_text().replace('GameMode = "freebattle"', 'GameMode = "versus"'),
                         encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--vs-loading", action="store_true", help="Load the selected team while its VS page is visible.")
    parser.add_argument("--zero-vs-time", action="store_true", help="Keep VS ordering interactive at time = 0.")
    parser.add_argument("--suppress-vs", action="store_true", help="Set vsscreen = 0 on the second P2 pick.")
    parser.add_argument("--p2-first", action="store_true", help="Press A instead of B to pick the first slot.")
    parser.add_argument("--p2-pad", action="store_true", help="Send P2's order choice through a gamepad button.")
    options = parser.parse_args()
    if (options.p2_first or options.p2_pad) and (not options.zero_vs_time or options.suppress_vs):
        parser.error("The scan probes require --zero-vs-time and an enabled VS screen.")
    options.output.mkdir()
    game = options.output.resolve() / "game"
    prepare(game, zero_time=options.zero_vs_time, suppress=options.suppress_vs)
    flags = []
    if options.zero_vs_time:
        flags.append("--zero-vs-time")
    if options.p2_first:
        flags.append("--p2-first")
    if options.p2_pad:
        flags.append("--p2-pad")
        with (game / "save/config.ini").open("a", encoding="utf-8") as stream:
            stream.write("\n[Joystick_P2]\nJoystick = 4\na = A\nb = B\n")
    if options.suppress_vs:
        flags.append("--expect-roster-skip")
    if options.vs_loading:
        config = game / "save/config.ini"
        config.write_text(config.read_text().replace("[Config]", "[Config]\nVsScreenLoading = 1", 1))
    # Leave the worker wall time to load resources while the UI consumes 60 ticks per second.
    timing = [] if options.vs_loading else ["--fixed-fps", "60"]
    result = subprocess.run([options.godot, "--headless", "--path", str(SAMPLE), *timing,
        "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(game), "--team-versus-route", *flags],
        capture_output=True, text=True, timeout=50)
    (options.output / "stdout.log").write_text(result.stdout, encoding="utf-8")
    (options.output / "stderr.log").write_text(result.stderr, encoding="utf-8")
    print(result.stdout, end="")
    print(result.stderr, end="", file=sys.stderr)
    result.check_returncode()
    selected = sorted(line for line in result.stdout.splitlines() if line.startswith("simul-route "))
    expected = [
        "simul-route slot=1 side=1 member=1 team=2 palette=1 ai=0 def=north",
        "simul-route slot=2 side=2 member=1 team=2 palette=1 ai=0 def=south",
        "simul-route slot=3 side=1 member=2 team=2 palette=2 ai=0 def=ridge",
        "simul-route slot=4 side=2 member=2 team=2 palette=2 ai=0 def=vale",
    ] if options.suppress_vs else [
        "simul-route slot=1 side=1 member=1 team=2 palette=2 ai=0 def=ridge",
        "simul-route slot=2 side=2 member=1 team=2 palette=2 ai=0 def=vale",
        "simul-route slot=3 side=1 member=2 team=2 palette=1 ai=0 def=north",
        "simul-route slot=4 side=2 member=2 team=2 palette=1 ai=0 def=south",
    ]
    if options.p2_first:
        expected[1] = "simul-route slot=2 side=2 member=1 team=2 palette=1 ai=0 def=south"
        expected[3] = "simul-route slot=4 side=2 member=2 team=2 palette=2 ai=0 def=vale"
    if selected != expected:
        raise ValueError(f"Unexpected fighters or palettes after VS: {selected}")
    inputs = sorted(line for line in result.stdout.splitlines() if line.startswith("simul-input "))
    if inputs != [f"simul-input slot={slot}" for slot in range(1, 5)]:
        raise ValueError(f"Both controllers must reach their team's slots: {inputs}")
    if not any(line.startswith("simul-ko slot=") for line in result.stdout.splitlines()):
        raise ValueError("Neither side landed the finishing hit")
    # The team item aliases Versus in the stock menu. A successful battle
    # must be recorded exactly once, before both selectors reopen.
    stats_path = game / "save/stats.json"
    if not stats_path.is_file():
        raise ValueError("Team Versus returned to selection without saving its result")
    stats = json.loads(stats_path.read_text(encoding="utf-8"))
    mode = stats["modes"]["versus"]
    lead = "north" if options.suppress_vs else "ridge"
    if (mode["clear"] != 1 or mode["clearcount"] != {lead: 1}
            or "teamversus" in stats["modes"]
            or mode["playtime"] <= 0 or mode["playtime"] != stats["playtime"]):
        raise ValueError(f"Expected one Team Versus settlement for {lead}, got {stats}")


if __name__ == "__main__":
    main()
