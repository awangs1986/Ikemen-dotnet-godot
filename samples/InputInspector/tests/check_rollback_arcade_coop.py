"""Exercise the public Arcade Co-op menu with two rollback-enabled Godot peers."""
import argparse
import json
import os
from pathlib import Path
from shutil import copyfile
import socket
import struct
import subprocess

from check_arcade_flow import prepare, SAMPLE

CONFIRM = 1 << 4
START = 1 << 10
FRAME_BYTES = 64
SYNC = b"IKRPLSYN"


def prepare_peer(game, port, rollback):
    prepare(game, loss=True)
    motif = game / "reference/system.def"
    text = motif.read_text()
    text = text.replace("menu.itemname.camp = Camp", """menu.itemname.menunetwork = Network
menu.itemname.menunetwork.serverhost = Host Game
menu.itemname.menunetwork.serverjoin = Join Game
menu.itemname.menunetwork.serverjoin.joinadd = New Address
menu.itemname.menunetwork.serverjoin.back = Back
menu.itemname.menunetwork.back = Back
menu.itemname.server.netplayteamcoop = Arcade Co-op
menu.itemname.server.back = Exit
menu.itemname.camp = Camp""")
    text = text.replace("title.arcade.text = Field Trials", """title.teamcoop.text = Network Trials
coopqueue = 1
paletteselect = 0
teammenu.itemname.teamcoop.single = Single
teammenu.itemname.teamcoop.simul = Simul
teammenu.itemname.teamcoop.tag = Tag
p1.teammenu.done.key = a
p2.teammenu.done.key = a
title.arcade.text = Field Trials""")
    motif.write_text(text + """
[Continue Screen]
legacymode.enabled = 1
fadein.time = 4
fadeout.time = 5
credits.font = f-6x9.def, 0, 0
""")
    copyfile(SAMPLE / "tests/fixtures/advance-rectangles.ttf", motif.with_name("fixture.ttf"))
    for name in ("default-3x5", "f-6x9"):
        motif.with_name(name + ".def").write_text("[Def]\ntype = truetype\nsize = 0,9\nfile = fixture.ttf\n")
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("Team.Duplicates = false", "Team.Duplicates = true") + f"""
[Netplay]
ListenPort = {port}
RollbackNetcode = {int(rollback)}
Rollback.FrameDelay = 2
IP.Loopback = 127.0.0.1
""")
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace("time=1, rounds=2", "time=4, rounds=1"))
    moves = game / "chars/hit-confirm/moves.cns"
    moves.write_text(moves.read_text().replace("damage = 3000,0", "damage = 0,0"))
    states = game / "chars/hit-confirm/arcade-mode.zss"
    # Tag the continue probe with PlayerNo so 2-member co-op asserts strictly
    # one state-5510 emission for each team member (slots 1 and 3, no rollback duplication).
    states.write_text(states.read_text().replace(
        'if TeamSide = 1 && Time = 0 { PrintToConsole { text: "[arcade-continue] 5510" } }',
        'if TeamSide = 1 && Time = 0 { PrintToConsole { text: "[arcade-continue] 5510 player %d"; params: PlayerNo } }',
    ).replace("[StateDef -2]", """[StateDef -2]
if TeamSide = 1 && RoundState = 2 {
    LifeSet { value: LifeMax / 2 }
}
if RoundState = 2 && Command = "tap_a" && Var(53) = 0 {
    Var(53) := 1;
    PrintToConsole { text: "cooperative fighter slot %d received A"; params: PlayerNo }
}""", 1))


def read_replay(folder):
    recording, = (folder / "save/replays").glob("*.replay")
    data = recording.read_bytes()
    assert data[:8] == b"IKRPLCFG", recording
    version, size = struct.unpack_from("<HI", data, 8)
    assert version == 2, recording
    position = 14 + size
    header = data[:position]
    phases = []
    while position < len(data):
        assert data[position:position + 8] == SYNC, (recording, position)
        timing = struct.unpack_from("<ii", data, position + 8)
        position += 16
        frames = []
        while position < len(data) and data[position:position + 8] != SYNC:
            assert position + FRAME_BYTES <= len(data), (recording, position)
            frames.append(data[position:position + FRAME_BYTES])
            position += FRAME_BYTES
        phases.append((timing, frames))
    return header, phases


def controllers(frame):
    return struct.unpack_from("<H6b", frame, 0), struct.unpack_from("<H6b", frame, 8)


def check_recordings(output, rollback):
    (host_header, host), (guest_header, guest) = (read_replay(output / role) for role in ("host", "guest"))
    assert host_header == guest_header
    assert len(host) == len(guest) == 3, (len(host), len(guest))
    for phase, ((host_timing, host_frames), (guest_timing, guest_frames)) in enumerate(zip(host, guest)):
        assert host_timing == guest_timing, (phase, host_timing, guest_timing)
        common = min(len(host_frames), len(guest_frames))
        assert common > 0, phase
        assert host_frames[:common] == guest_frames[:common], phase
        if phase < 2:
            assert len(host_frames) == len(guest_frames), phase
        print(f"Replay phase {phase}: {common} shared frames, seed={host_timing[0]}, pmTime={host_timing[1]}")

    for role in ("host", "guest"):
        log = (output / f"{role}.log").read_text()
        assert "cooperative fighter slot 1 received A" in log and "cooperative fighter slot 3 received A" in log, role
        assert "cooperative fighter slot 2 received A" not in log, role
        assert log.count("[arcade-continue] 5510 player 1") == 1, role
        assert log.count("[arcade-continue] 5510 player 3") == 1, role
        assert log.index("PASS P2 Start leaves Continue open") < log.index("[arcade-continue] 5510 player 1"), role
    print("PASS both peers observed attacks in fighter slots 1 and 3 while the CPU's slot 2 stayed clear")

    battle = list(map(controllers, host[1][1]))
    assert any(first[0] == CONFIRM and second[0] == 0 for first, second in battle), "P1 attack missing"
    assert any(not any(first) and second[0] == CONFIRM and second[3] == 63 for first, second in battle), "P2 attack + RS_X missing"
    guest_start = next(i for i, (first, second) in enumerate(battle) if first[0] == 0 and second[0] == START)
    host_start = next(i for i, (first, second) in enumerate(battle[guest_start + 1:], guest_start + 1)
                      if first[0] == START and second[0] == 0)
    assert host_start - guest_start > 100, (guest_start, host_start)
    assert any(first[0] == 0 and second[0] == CONFIRM for first, second in map(controllers, host[2][1]))
    print(f"PASS P2 Start at replay frame {guest_start} left Continue active until P1 Start at frame {host_start}")
    print("PASS one recording per TCP connection holds the same three phases and the guest's resumed TCP confirmation")

    if rollback:
        host_trace, guest_trace = ([json.loads(line) for line in (output / f"{role}.jsonl").read_text().splitlines()]
                                   for role in ("host", "guest"))
        assert host_trace == guest_trace and len(host_trace) == len(battle)
        assert [frame["input"] for frame in host_trace] == [[first[0], second[0]] for first, second in battle]
        assert [frame["ended"] for frame in host_trace] == [False] * (len(battle) - 1) + [True]
        assert len(battle) > host_start + 1
        print(f"PASS {len(battle)} UDP confirmed inputs and CRCs agree through exactly one terminal frame")


def run_pair(godot, output, rollback, prepare_game, extra=()):
    output.mkdir()
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    processes = {}
    try:
        for role in ("host", "guest"):
            game = output / role
            prepare_game(game, port, rollback)
            command = [godot, "--headless", "--path", str(SAMPLE), "res://tests/RollbackArcadeCoopCheck.tscn",
                       "--", "--ikemen-root", str(game), "--coop-check-folder", str(output), *extra]
            if role == "host":
                command.append("--coop-check-host")
            with (output / f"{role}.log").open("w") as log:
                processes[role] = subprocess.Popen(
                    command, stdout=log, stderr=subprocess.STDOUT,
                    env={**os.environ, "IKEMEN_ROLLBACK_TRACE": str(output / f"{role}.jsonl")})
        results = {role: process.wait(timeout=35) for role, process in processes.items()}
    finally:
        for process in processes.values():
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=5)
    for role, status in results.items():
        print(f"{role} exit {status}\n" + (output / f"{role}.log").read_text())
    if any(results.values()):
        raise SystemExit(1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--delay", action="store_true", help="Run the existing delay route as a driver control.")
    args = parser.parse_args()
    output = args.output.resolve()
    run_pair(args.godot, output, not args.delay, prepare_peer)
    check_recordings(output, rollback=not args.delay)


if __name__ == "__main__":
    main()
