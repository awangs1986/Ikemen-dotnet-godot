"""Walk two Godot peers through a cooperative Survival match against CPU Turns."""
import argparse
import json
import os
from pathlib import Path
import re

from check_rollback_arcade_coop import CONFIRM, controllers, read_replay, run_pair
from check_rollback_survival_coop import B, DOWN, prepare_survival


def prepare_turns(game, port, rollback):
    prepare_survival(game, port, rollback)
    motif = game / "reference/system.def"
    text = motif.read_text().replace(
        "teammenu.itemname.netplaysurvivalcoop.single = Single",
        "teammenu.itemname.netplaysurvivalcoop.single = Single\nteammenu.itemname.netplaysurvivalcoop.turns = Turns")
    # A score-ranked theme saves this score even when the team wins a round but loses the match.
    motif.write_text(text.replace("ranking.netplaysurvivalcoop = win", "ranking.netplaysurvivalcoop = score")
                     .replace("Rounds survived: %i", "Survival score: %i"))
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("[Config]", "[Config]\nTurnsLoading = 0")
                      .replace("[Options]", "[Options]\nTurns.Min = 2\nTurns.Max = 2\nRedLife = 1\nTeam.LifeShare = 0"))
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace("ordersurvival=2", "ordersurvival=1")
                      .replace("survival.maxmatches = 1,1", "survival.maxmatches = 1"))
    fighters = game / "chars/hit-confirm"
    rules = """[StateDef -4]
if PlayerNo = 2 && RoundNo = 2 && Var(55) = 0 {
    Var(55) := 1;
    PrintToConsole { text: "turns-reserve first clock=%d"; params: GameTime }
}

[StateDef -2]
if RoundState = 2 && Var(54) != RoundNo {
    Var(54) := RoundNo;
    PrintToConsole { text: "turns-open match=%d round=%d slot=%d member=%d life=%d red=%d x=%d"; params: MatchNo, RoundNo, PlayerNo, MemberNo, Life, RedLife, Floor(Pos X) }
    if RoundNo = 1 {
        if PlayerNo = 1 {
            LifeSet { value: 77 }
            RedLifeSet { value: 101 }
            PrintToConsole { text: "turns-carry-in slot=%d life=%d red=%d"; params: PlayerNo, Life, RedLife }
            ScoreAdd { value: 7000 }
        }
        if PlayerNo = 3 {
            LifeSet { value: 61 }
            RedLifeSet { value: 89 }
            PrintToConsole { text: "turns-carry-in slot=%d life=%d red=%d"; params: PlayerNo, Life, RedLife }
        }
        if PlayerNo = 2 { LifeSet { value: 1 } }
    } else if TeamSide = 1 {
        LifeSet { value: 1 }
    }
}
if RoundState = 2 && Command = "tap_a" && Var(53) != RoundNo {
    Var(53) := RoundNo;
    PrintToConsole { text: "turns-attack round=%d slot=%d"; params: RoundNo, PlayerNo }
}
"""
    (fighters / "arcade-mode.zss").write_text(rules)
    for name in ("warden", "keeper"):
        definition = fighters / (name + ".def")
        rules_path = f"turns-{name}.zss"
        definition.write_text(definition.read_text().replace("st5 = arcade-mode.zss", "st5 = " + rules_path))
        (fighters / rules_path).write_text(rules.replace(
            "    Var(54) := RoundNo;", f"""
    Var(54) := RoundNo;
    PrintToConsole {{ text: "turns-cpu {name} active round=%d"; params: RoundNo }}
"""))


def check_rounds(output, reserve_clock):
    for role in ("host", "guest"):
        log = (output / f"{role}.log").read_text()
        openings = set(tuple(map(int, values)) for values in re.findall(
            r"turns-open match=(\d+) round=(\d+) slot=(\d+) member=(\d+) life=(\d+) red=(\d+) x=(-?\d+)", log))
        expected = {(1, round_no, slot) for round_no in (1, 2) for slot in (1, 2, 3)}
        assert len(openings) == 6 and {values[:3] for values in openings} == expected, (role, openings)
        profiles = {(round_no, slot): (member, life, red, x)
                    for _, round_no, slot, member, life, red, x in openings}
        assert profiles[2, 2][0] == profiles[1, 2][0] + 1, profiles
        assert profiles[2, 2][1:3] == profiles[1, 2][1:3] and profiles[2, 2][1] > 1, profiles
        assert all(profiles[2, slot][3] == profiles[1, slot][3] for slot in (1, 2, 3)), profiles
        assert profiles[2, 1][3] == -29, profiles
        carried = {1: (77, 101), 3: (61, 89)}
        for slot, (life, red) in carried.items():
            assert f"turns-carry-in slot={slot} life={life} red={red}" in log, (role, slot)
            assert profiles[2, slot][1:3] == (life, red), (role, slot, profiles[2, slot][1:3], (life, red))
        active_cpus = set(re.findall(r"turns-cpu (\w+) active round=(\d+)", log))
        assert active_cpus in ({("warden", "1"), ("keeper", "2")}, {("keeper", "1"), ("warden", "2")}), active_cpus
        attacks = set(re.findall(r"turns-attack round=(\d+) slot=(\d+)", log))
        assert {("1", "1"), ("1", "3"), ("2", "3")} <= attacks and all(slot != "2" for _, slot in attacks), attacks
        clocks = {int(tick) for tick in re.findall(r"turns-reserve first clock=(\d+)", log)}
        assert clocks == {reserve_clock}, (role, reserve_clock, clocks)
    print(f"PASS a different CPU takes slot 2 in round 2 of match 1 on the same stage, at GameTime={reserve_clock}")
    print("PASS P1 retains life/red life 77/101 and P3 retains 61/89 across the CPU replacement")
    print("PASS both controllers reach their own fighters before replacement and the guest keeps P3 afterward")


def check_recordings(output, rollback):
    (host_header, host), (guest_header, guest) = (read_replay(output / role) for role in ("host", "guest"))
    assert host_header == guest_header
    assert len(host) == len(guest) == 4, (len(host), len(guest))
    for phase, ((host_timing, host_frames), (guest_timing, guest_frames)) in enumerate(zip(host, guest)):
        assert host_timing == guest_timing, (phase, host_timing, guest_timing)
        common = min(len(host_frames), len(guest_frames))
        assert common > 0 and host_frames[:common] == guest_frames[:common], phase
        if phase < 3:
            assert len(host_frames) == len(guest_frames), phase
        else:
            assert not any(any(frame) for frame in host_frames[common:] + guest_frames[common:]), phase
        print(f"Replay phase {phase}: {common} shared frames, seed={host_timing[0]}, pmTime={host_timing[1]}")
    assert host[1][0][1] == host[2][0][1], "CPU replacement must keep the original pre-match time."
    # Initial handshake and the first battle each consume one unrecorded TCP sample.
    reserve_connection_time = len(host[0][1]) + 2 if rollback else 0
    check_rounds(output, reserve_clock=host[2][0][1] + reserve_connection_time)

    first_battle = list(map(controllers, host[1][1]))
    second_battle = list(map(controllers, host[2][1]))
    assert any(first[0] == CONFIRM and second[0] == 0 for first, second in first_battle), "P1 battle sample missing"
    assert any(not any(first) and second[0] == CONFIRM and second[3] == 63 for first, second in first_battle)
    assert any(not any(first) and second[0] == CONFIRM and second[3] == -64 for first, second in second_battle)
    assert all(not (second[0] & B) for _, second in first_battle)
    cancel = next(i for i, (first, second) in enumerate(second_battle) if first[0] == 0 and second[0] == B)
    assert 1 < len(second_battle) - cancel < 90, (cancel, len(second_battle))
    assert any(first[0] == 0 and second[0] == DOWN for first, second in map(controllers, host[3][1]))
    print(f"PASS guest dismisses terminal Results in the second fight segment at {cancel} and then moves both TCP menus")

    if rollback:
        host_trace, guest_trace = ([json.loads(line) for line in (output / f"{role}.jsonl").read_text().splitlines()]
                                   for role in ("host", "guest"))
        assert host_trace == guest_trace and len(host_trace) == len(first_battle) + len(second_battle)
        segments = host_trace[:len(first_battle)], host_trace[len(first_battle):]
        for trace, battle in zip(segments, (first_battle, second_battle)):
            assert [frame["frame"] for frame in trace] == list(range(len(battle)))
            assert [frame["input"] for frame in trace] == [[first[0], second[0]] for first, second in battle]
            assert [frame["ended"] for frame in trace] == [False] * (len(battle) - 1) + [True]
        # Go records the input that exits runNextRound before action(), so its CRC stays unchanged.
        assert segments[0][-1]["checksum"] == segments[0][-2]["checksum"], "The outgoing terminal frame must not advance combat."
        # Both rounds end by timeout at 60 Hz. The final Go synchronization adds only the final segment's matchTime.
        expected_end = host[2][0][1] + reserve_connection_time + len(second_battle)
        assert host[3][0][1] == expected_end, (host[3][0][1], expected_end)
        print(f"PASS {len(first_battle)}+{len(second_battle)} CRCs match; old terminal CRC is frozen and reserve UDP restarts at frame 0")


def check_stats(output):
    host, guest = (json.loads((output / role / "save/stats.json").read_text()) for role in ("host", "guest"))
    assert host == guest and host["playtime"] == 8, (host, guest)
    mode = host["modes"]["netplaysurvivalcoop"]
    ranking, = mode["ranking"]
    assert (mode["clear"], ranking["win"], ranking["lose"], ranking["score"]) == (0, 0, 1, 7000), mode
    assert mode["playtime"] == ranking["time"] == 8 and ranking["chars"] == ["grove", "rider"], mode
    print("PASS both rounds produce one losing Survival match in the saved statistics")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--delay", action="store_true", help="Use the existing native delay route as a control.")
    args = parser.parse_args()
    output = args.output.resolve()
    run_pair(args.godot, output, not args.delay, prepare_turns, ["--coop-check-survival", "--coop-check-turns"])
    check_recordings(output, rollback=not args.delay)
    if not args.delay:
        check_stats(output)


if __name__ == "__main__":
    main()
