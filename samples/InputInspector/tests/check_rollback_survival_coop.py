"""Exercise the public Survival Co-op menu with two rollback-enabled Godot peers."""
import argparse
import json
import os
from pathlib import Path
import re
import wave

from check_rollback_arcade_coop import CONFIRM, controllers, prepare_peer, read_replay, run_pair

B = 1 << 5
DOWN = 1 << 1


def prepare_survival(game, port, rollback):
    prepare_peer(game, port, rollback)
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text()
                     .replace("netplayteamcoop = Arcade Co-op", "netplaysurvivalcoop = Survival Co-op")
                     .replace("teammenu.itemname.teamcoop.", "teammenu.itemname.netplaysurvivalcoop.") + """
[Win Screen]
results.netplaysurvivalcoop = Survival Results Screen

[Survival Results Screen]
enabled = 1
show.time = 600
fadein.time = 4
fadeout.time = 14
winstext.font = f-6x9.def, 0, 0
winstext.text = Rounds survived: %i
cancel.key = b

[Hiscore Info]
ranking.netplaysurvivalcoop = win
""")
    (game / "reference/select.def").write_text("""[Characters]
chars/hit-confirm/grove.def, ordersurvival=0
dummyslot
chars/hit-confirm/rider.def, ordersurvival=0
chars/hit-confirm/warden.def, ordersurvival=1, ai=0, time=4
chars/hit-confirm/keeper.def, ordersurvival=2, ai=0, time=4

[ExtraStages]
stages/north.def

[Options]
survival.maxmatches = 1,1
""")
    stage = game / "stages/north.def"
    stage.write_text(stage.read_text().replace("p1startx = -17", "p1startx = -29") + """
[Music]
round1.bgmusic = round.wav
round2.bgmusic = round.wav
""")
    with wave.open(str(stage.with_name("round.wav")), "wb") as track:
        track.setparams((1, 1, 12000, 0, "NONE", "not compressed"))
        track.writeframes(bytes([128, 136, 128, 120]) * 3000)
    states = game / "chars/hit-confirm/arcade-mode.zss"
    states.write_text("""[StateDef -2]
if GameMode = "netplaysurvivalcoop" && RoundState = 2 && Var(54) = 0 {
    Var(54) := 1;
    PrintToConsole { text: "survival-open match=%d slot=%d life=%d x=%d"; params: MatchNo, PlayerNo, Life, Floor(Pos X) }
    PrintToConsole { text: "survival-rules life=%d music=%d rounds=%d"; params: GameVar(persistlife), GameVar(persistmusic), GameVar(persistrounds) }
    if MatchNo = 1 {
        if PlayerNo = 1 {
            LifeSet { value: 77 }
            ScoreAdd { value: 7000 }
        }
        if PlayerNo = 3 { LifeSet { value: 61 } }
        if PlayerNo = 2 { LifeSet { value: 1 } }
    } else if TeamSide = 1 {
        LifeSet { value: 1 }
    }
}
if MatchNo = 1 && RoundState = 2 && Command = "tap_a" && Var(53) = 0 {
    Var(53) := 1;
    PrintToConsole { text: "cooperative fighter slot %d received A"; params: PlayerNo }
}
""")


def check_matches(output):
    for role in ("host", "guest"):
        log = (output / f"{role}.log").read_text()
        observed = set(tuple(map(int, match)) for match in re.findall(
            r"survival-open match=(\d+) slot=(\d+) life=(\d+) x=(-?\d+)", log))
        assert len(observed) == 6, (role, observed)
        openings = {(match, slot): (life, pos) for match, slot, life, pos in observed}
        assert openings[2, 1][0] == 77 and openings[2, 3][0] == 61, (role, openings)
        assert all(openings[1, slot][1] == openings[2, slot][1] for slot in (1, 2, 3)), (role, openings)
        assert openings[2, 1][1] == -29, (role, openings)
        assert openings[1, 2][0] == openings[2, 2][0] and openings[2, 2][0] > 1, (role, openings)
        assert "survival-rules life=1 music=1 rounds=1" in log, role
        assert "cooperative fighter slot 1 received A" in log and "cooperative fighter slot 3 received A" in log, role
        assert "cooperative fighter slot 2 received A" not in log, role
    print("PASS distinct P1/P3 inputs, 77/61 life and the selected stage carry into the second encounter")


def check_recordings(output, rollback):
    (host_header, host), (guest_header, guest) = (read_replay(output / role) for role in ("host", "guest"))
    assert host_header == guest_header
    assert len(host) == len(guest) == 5, (len(host), len(guest))
    for phase, ((host_timing, host_frames), (guest_timing, guest_frames)) in enumerate(zip(host, guest)):
        assert host_timing == guest_timing, (phase, host_timing, guest_timing)
        common = min(len(host_frames), len(guest_frames))
        assert host_frames[:common] == guest_frames[:common], phase
        if phase == 2:
            assert not host_frames and not guest_frames, "The two between-encounter markers must be adjacent."
        else:
            assert common > 0, phase
        if phase < 4:
            assert len(host_frames) == len(guest_frames), phase
        else:
            assert not any(any(frame) for frame in host_frames[common:] + guest_frames[common:]), phase
        print(f"Replay phase {phase}: {common} shared frames, seed={host_timing[0]}, pmTime={host_timing[1]}")
    between_match_delta = host[3][0][1] - host[2][0][1]
    if rollback:
        assert between_match_delta == 0, "Between-encounter rollback markers must share the same pre-match time."
    else:
        assert between_match_delta in (0, 1), between_match_delta
        print(f"Delay control between-encounter pre-match time delta: {between_match_delta}")

    first_battle = list(map(controllers, host[1][1]))
    second_battle = list(map(controllers, host[3][1]))
    assert any(first[0] == CONFIRM and second[0] == 0 for first, second in first_battle), "P1 battle sample missing"
    assert any(not any(first) and second[0] == CONFIRM and second[3] == 63
               for first, second in first_battle), "P2 battle sample/axis missing"
    unbound = next(i for i, (first, second) in enumerate(second_battle) if first[0] == 0 and second[0] == CONFIRM)
    cancel = next(i for i, (first, second) in enumerate(second_battle) if first[0] == 0 and second[0] == B)
    assert cancel - unbound > 20 and 1 < len(second_battle) - cancel < 90, (unbound, cancel, len(second_battle))
    assert any(first[0] == 0 and second[0] == DOWN for first, second in map(controllers, host[4][1]))
    print(f"PASS the guest's unbound action at {unbound} and Results cancel at {cancel} are recorded in the terminal fight")
    print("PASS one shared TCP recording carries two battles and the resumed server input, with adjacent middle markers")

    if rollback:
        host_trace, guest_trace = ([json.loads(line) for line in (output / f"{role}.jsonl").read_text().splitlines()]
                                   for role in ("host", "guest"))
        assert host_trace == guest_trace and len(host_trace) == len(first_battle) + len(second_battle)
        offset = 0
        for number, battle in enumerate((first_battle, second_battle), 1):
            trace = host_trace[offset:offset + len(battle)]
            assert [frame["frame"] for frame in trace] == list(range(len(battle)))
            assert [frame["input"] for frame in trace] == [[first[0], second[0]] for first, second in battle]
            assert [frame["ended"] for frame in trace] == [False] * (len(battle) - 1) + [True]
            offset += len(battle)
            print(f"PASS Survival match {number}: {len(battle)} equal UDP inputs and CRCs, one terminal frame")


def check_stats(output):
    receipts = [json.loads((output / role / "save/stats.json").read_text()) for role in ("host", "guest")]
    assert receipts[0] == receipts[1], receipts
    stats = receipts[0]
    assert stats["playtime"] == 8, stats
    assert set(stats["modes"]) == {"netplaysurvivalcoop"}, stats
    mode = stats["modes"]["netplaysurvivalcoop"]
    assert mode["playtime"] == 8 and mode["clear"] == 0, mode
    ranking, = mode["ranking"]
    assert (ranking["win"], ranking["lose"], ranking["consecutive"], ranking["time"]) == (1, 1, 0, 8), ranking
    assert ranking["tmode"] == 1 and ranking["chars"] == ["grove", "rider"], ranking
    assert ranking["score"] == 7000, ("The score from the first encounter must survive the scoreless second encounter", ranking)
    print("PASS the two completed matches and 7000 cumulative points are written once to Survival Co-op statistics")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--delay", action="store_true", help="Run the existing delay route as a driver control.")
    args = parser.parse_args()
    output = args.output.resolve()
    run_pair(args.godot, output, not args.delay, prepare_survival, ["--coop-check-survival"])
    check_matches(output)
    check_recordings(output, rollback=not args.delay)
    if not args.delay:
        check_stats(output)


if __name__ == "__main__":
    main()
