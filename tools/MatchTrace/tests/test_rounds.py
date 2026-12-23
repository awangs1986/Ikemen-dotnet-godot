"""Round outcomes, action probes and reset state through the public headless match host."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
MODULE = importlib.util.spec_from_file_location("sprite_round_cases", ROOT / "tools/ikemen-reference/rounds/cases.py")
CASES = importlib.util.module_from_spec(MODULE)
MODULE.loader.exec_module(CASES)


ROUND_HOLDER = "chars/hit-confirm/round-holder.def"
ROUND_REFERENCE_BUILD = os.environ.get("IKEMEN_ROUND_REFERENCE_BUILD")


def prepare_round_hold(game, asserting_player, animated_fade):
    tape, limit = CASES.prepare(game, "draw")
    tape["inputs"].extend([[0, 0]] * 12)
    first, other = (game / CASES.FIGHTER), (game / ROUND_HOLDER)
    first_text = first.read_text()
    values = first_text + "\n[Map]\nroundhold = 1\n"
    first.write_text(values if asserting_player == 1 else first_text)
    other.write_text(values if asserting_player == 2 else first_text)
    state = first.with_name("round.cns")
    with state.open("a") as target:
        target.write("""
[State 175, hold round]
type = AssertSpecial
trigger1 = Time < 12
flag = RoundNotOver
enabled = map(roundhold)
""")
    fight = game / "reference/fight.def"
    fade = "fadeout.time = 2\nfadeout.anim = 19002" if animated_fade else "fadeout.time = 5"
    fight.write_text(fight.read_text().replace("fadeout.time = 30", fade)
                     + ("\n[Begin Action 19002]\n0,0,0,0,4\n0,0,0,0,-1\n" if animated_fade else ""))
    lua = game / "reference/match.lua"
    script = lua.read_text().replace('assert(addStage(', 'assert(addChar("hit-confirm/round-holder.def"))\nassert(addStage(')
    lua.write_text(script.replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    return tape, limit


def prepare_round_variable_banks(game, name):
    tape, limit = CASES.prepare(game, name)
    tape["inputs"].extend([[0, 0]] * 30)
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = round-variables.zss"))
    body = fighter.with_name("body.cns")
    body.write_text(body.read_text().replace("[Data]", "[Data]\nintpersistindex = 4\nfloatpersistindex = 4", 1))
    fighter.with_name("round-variables.zss").write_text("""[StateDef -2]
if RoundState = 2 && var(0) = 0 {
    let retained = var(5) + fVar(5) + sysVar(1) + sysFVar(1) + fVar(0);
    var(0) := 1;
    fVar(0) := 32;
    var(5) := 4;
    fVar(5) := 8;
    sysVar(1) := 2;
    sysFVar(1) := 16;
    ChangeAnim{value: 700 + $retained}
}
""")
    with fighter.with_name("moves.air").open("a") as animation:
        animation.write("\n[Begin Action 700]\n0,0,0,0,-1\n\n[Begin Action 712]\n0,0,0,0,-1\n")
    return tape, limit


def prepare_match_clock(game, name, pre_match_time):
    tape, limit = CASES.prepare(game, name)
    tape["inputs"].extend([[0, 0]] * 36)
    tape["preMatchTime"] = pre_match_time
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = clock.zss"))
    fighter.with_name("clock.zss").write_text("""[StateDef -2]
if RoundState = 2 {
    ChangeAnim { value: 700 + GameTime }
}
""")
    with fighter.with_name("moves.air").open("a") as animation:
        for number in range(700, 850):
            animation.write(f"\n[Begin Action {number}]\n0,0,0,0,-1\n")
    launch = game / "reference/match.lua"
    launch.write_text(launch.read_text().replace("\ngame()", f"\nfor i = 1, {pre_match_time} do refresh() end\ngame()"))
    return tape, limit


def prepare_match_over(game, name):
    tape, limit = CASES.prepare(game, name)
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = match-over.zss"))
    fighter.with_name("match-over.zss").write_text("""[StateDef -2]
ignoreHitPause if TeamSide = 1 && RoundState >= 3 {
    if var(52) = 0 {
        var(52) := 1;
        PrintToConsole { text: "[round-script] outro %d at %d"; params: MatchOver, GameTime }
    }
    if MatchOver && var(53) = 0 {
        var(53) := 1;
        PrintToConsole { text: "[round-script] wins reached at %d"; params: GameTime }
    }
}
""")
    return tape, limit


def prepare_round_counters(game, name):
    tape, limit = CASES.prepare(game, name)
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = round-counters.zss"))
    fighter.with_name("round-counters.zss").write_text("""[StateDef 5900; type: S;]
PrintToConsole { text: "[round-script] player %d round %d existed %d"; params: TeamSide, RoundNo, RoundsExisted }
ChangeState { value: 0 }
""")
    return tape, limit


def prepare_win_streaks(game, name, streaks, split):
    tape, limit = CASES.prepare(game, name)
    if split:
        tape["inputs"][61] = [0, 64]
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = streaks.zss"))
    fighter.with_name("streaks.zss").write_text("""[StateDef -2]
ignoreHitPause if RoundState >= 2 && (var(55) = 0 || var(56) != ConsecutiveWins) {
    var(55) := 1;
    var(56) := ConsecutiveWins;
    PrintToConsole { text: "[round-script] side %d round %d streak %d at %d";
                     params: TeamSide, RoundNo, ConsecutiveWins, GameTime }
}
""")
    launch = game / "reference/match.lua"
    launch.write_text(launch.read_text().replace("setMatchNo(1)",
        f"setMatchNo(1)\nsetConsecutiveWins(1, {streaks[0]})\nsetConsecutiveWins(2, {streaks[1]})"))
    return tape, limit


def prepare_match_mode(game, name, match_number, home_team):
    tape, limit = CASES.prepare(game, name)
    fighter = game / CASES.FIGHTER
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = match-mode.zss"))
    fighter.with_name("match-mode.zss").write_text("""[StateDef -2]
if RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    PrintToConsole { text: "[round-script] side %d round %d match %d home %d enemy home %d at %d";
                     params: TeamSide, RoundNo, MatchNo, IsHomeTeam, Enemy, IsHomeTeam, GameTime }
}
""")
    launch = game / "reference/match.lua"
    content = launch.read_text().replace("setMatchNo(1)", f"setMatchNo({match_number})\nsetHomeTeam({home_team})")
    if match_number < 0:
        content = content.replace('setGameMode("quickvs")', 'setGameMode("demo")')
    launch.write_text(content)
    return tape, limit


class SpriteRoundTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(ROOT / "tools/MatchTrace"), "-c", "Release"],
                       check=True, capture_output=True)

    def play(self, name, prepare=CASES.prepare, opponent=None, replay_check=False, console_lines=None,
             initial_streaks=None, match_context=None, compare_reference=False):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            game = folder / "game"
            tape, limit = prepare(game, name)
            (folder / "input.json").write_text(json.dumps(tape))
            fighter, stage = (CASES.ROBOT, CASES.ROBOT_STAGE) if name == "keyboard" else (CASES.FIGHTER, CASES.STAGE)
            cmd = ["dotnet", str(ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll"), "--root", str(game),
                   "--p1", fighter, "--p2", opponent or fighter, "--stage", stage, "--fight", "reference/fight.def",
                   "--config", "reference/config.ini", "--wins", "2", "--input", str(folder / "input.json"),
                   "--output", str(folder / "trace.json"), "--rounds", str(folder / "rounds.json")]
            if limit is not None:
                cmd += ["--round-ticks", str(limit)]
            if initial_streaks is not None:
                cmd += ["--initial-streaks", ",".join(map(str, initial_streaks))]
            if match_context is not None:
                cmd += ["--match-no", str(match_context[0]), "--home-team", str(match_context[1])]
            if replay_check:
                replay = folder / "match.json"
                cmd += ["--record", str(replay)]
            run = subprocess.run(cmd, capture_output=True, text=True)
            self.assertEqual(run.returncode, 0, run.stderr)
            if console_lines is not None:
                self.assertEqual([line for line in run.stdout.splitlines() if line.startswith("[round-script]")], console_lines)
            if replay_check:
                playback = folder / "playback.json"
                run = subprocess.run(cmd[:4] + ["--replay", str(replay), "--output", str(playback)],
                                     capture_output=True, text=True)
                self.assertEqual(run.returncode, 0, run.stderr)
                self.assertEqual(playback.read_bytes(), (folder / "trace.json").read_bytes())
                if console_lines is not None:
                    self.assertEqual([line for line in run.stdout.splitlines() if line.startswith("[round-script]")],
                                     console_lines)
            if compare_reference and ROUND_REFERENCE_BUILD:
                reference = ROOT / "tools/ikemen-reference/reference.py"
                original = folder / "original.json"
                recorded = subprocess.run([sys.executable, str(reference), "record", "--build", ROUND_REFERENCE_BUILD,
                    "--fixture", str(game), "--input", str(folder / "input.json"), "--output", str(original)],
                    capture_output=True, text=True, timeout=40)
                self.assertEqual(recorded.returncode, 0, recorded.stdout + recorded.stderr)
                self.assertEqual([line for line in recorded.stdout.splitlines() if line.startswith("[round-script]")],
                                 console_lines)
                compared = subprocess.run([sys.executable, str(reference), "compare",
                    str(original), str(folder / "trace.json")], capture_output=True, text=True, timeout=15)
                self.assertEqual(compared.returncode, 0, compared.stdout + compared.stderr)
            return json.loads((folder / "trace.json").read_bytes())["frames"], json.loads((folder / "rounds.json").read_bytes())

    def test_first_action_is_one_tick_after_standing_and_a_pressed_button_advances_original_rng(self):
        late, _ = self.play("fall-probe-43")
        early, _ = self.play("fall-probe-42")
        self.assertEqual((early[42]["players"][1]["state"], early[43]["players"][1]["state"]), (0, 0))
        self.assertEqual(late[43]["players"][1]["state"], 210)
        self.assertEqual(self.play("fall-probe-41")[0][41]["rng_state"], 13159881)

    def test_ko_scores_once_and_clears_the_winners_loop_on_the_real_next_round(self):
        battle, rounds = self.play("ko-reset")
        self.assertEqual([battle[i]["players"][1]["life"] for i in (5, 6, 53, 54)], [60, 0, 0, 60])
        self.assertEqual([rounds[i]["wins"] for i in (7, 9, 53, 54)], [[0, 0], [1, 0], [1, 0], [1, 0]])
        self.assertEqual((rounds[53]["round_over"], rounds[54]["round"], battle[54]["tick"]), (True, 2, 0))
        self.assertTrue(rounds[53]["players"][0]["victory_sound"])
        self.assertFalse(rounds[54]["players"][0]["victory_sound"])
        self.assertEqual(rounds[54]["players"][0]["power"], 45)

    def test_preserved_helper_keeps_its_identity_and_state_but_releases_round_effects(self):
        def prepare(game, name):
            tape, limit = CASES.prepare(game, name)
            definition = game / CASES.FIGHTER
            definition.write_text(definition.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = preserve.zss"))
            definition.with_name("preserve.zss").write_text("""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(53) := RoundNo;
    if NumHelper(51) = 0 { Helper { id: 51; stateno: 345; preserve: 1 } }
    if NumHelper(52) = 0 { Helper { id: 52; stateno: 345; preserve: 0 } }
}
[Statedef 345]
if Time = 0 { Explod { id: 2; anim: 0; removetime: -1 } }
if RoundState = 2 && var(54) != RoundNo {
    var(54) := RoundNo;
    PrintToConsole { text: "[round-script] helper %d %d %d %d %d %d %d %d";
        params: RoundNo, ifElse(IsHelper(51),51,52), ID, (Parent,ID), Time, NumExplod(2), (Parent,var(53)), RoundsExisted }
}
""")
            return tape, limit

        _, rounds = self.play("two-kos", prepare=prepare, compare_reference=True, console_lines=[
            "[round-script] helper 1 51 58 56 0 1 1 0",
            "[round-script] helper 1 52 59 56 0 1 1 0",
            "[round-script] helper 2 51 58 56 58 0 2 1",
            "[round-script] helper 2 52 60 56 0 1 2 1",
        ])
        self.assertEqual((rounds[-1]["round"], rounds[-1]["wins"], rounds[-1]["match_over"]), (2, [2, 0], True))

    def test_game_time_tracks_the_screenpack_offset_and_survives_the_round_reset(self):
        for pre_match_time in (0, 19):
            with self.subTest(pre_match_time=pre_match_time):
                frames, rounds = self.play("draw", lambda game, name: prepare_match_clock(game, name, pre_match_time),
                                           replay_check=True)
                active = [(r["round"], f["tick"], [p["action"] for p in f["players"]])
                          for f, r in zip(frames, rounds) if f["round_state"] == 2]
                # Pinned Go before and after 19 calls to refresh(), taking the two actors' actual AIR actions.
                self.assertEqual(active, [(round_number, tick, [action + pre_match_time] * 2)
                                          for round_number, first_action in ((1, 704), (2, 756))
                                          for tick, action in enumerate(range(first_action, first_action + 7), 4)])

    def test_round_time_uses_the_original_tick_and_resets_for_each_new_round(self):
        def prepare(game, name):
            tape, limit = prepare_match_clock(game, name, 19)
            (game / CASES.FIGHTER).with_name("clock.zss").write_text("""
[StateDef -2]
if TeamSide = 1 && (RoundTime = 0 || RoundTime = 4) {
    PrintToConsole { text: "[round-script] round %d tick %d game %d"; params: RoundNo, RoundTime, GameTime }
}
if RoundState = 2 {
    ChangeAnim { value: 700 + RoundTime }
}
""")
            return tape, limit

        frames, rounds = self.play("draw", prepare, compare_reference=True, replay_check=True, console_lines=[
            "[round-script] round 1 tick 0 game 19",
            "[round-script] round 1 tick 4 game 23",
            "[round-script] round 2 tick 0 game 71",
            "[round-script] round 2 tick 4 game 75",
        ])
        self.assertEqual([(r["round"], f["tick"], [p["action"] for p in f["players"]])
                          for f, r in zip(frames, rounds) if f["round_state"] == 2],
                         [(number, tick, [700 + tick] * 2) for number in (1, 2) for tick in range(4, 11)])

    def test_match_over_is_visible_on_the_tick_the_deciding_win_is_awarded(self):
        _, rounds = self.play("two-kos", prepare_match_over, console_lines=[
            "[round-script] outro 0 at 11",
            "[round-script] outro 0 at 69",
            "[round-script] wins reached at 71",
        ])
        first_score = next(i for i, row in enumerate(rounds) if row["wins"] == [1, 0])
        deciding_score = next(i for i, row in enumerate(rounds) if row["wins"] == [2, 0])
        self.assertFalse(rounds[first_score]["match_over"])
        self.assertFalse(rounds[deciding_score - 1]["match_over"])
        self.assertTrue(rounds[deciding_score]["match_over"])
        self.assertFalse(rounds[deciding_score]["round_over"])

    def test_consecutive_wins_use_prior_matches_and_change_on_awarded_rounds(self):
        for split, last in ((False, "side 1 round 2 streak 4 at 71"), (True, "side 1 round 2 streak 0 at 71")):
            with self.subTest(split_rounds=split):
                streaks = (3, 2)
                self.play("two-kos", lambda game, name: prepare_win_streaks(game, name, streaks, split),
                          initial_streaks=streaks, replay_check=True, compare_reference=True, console_lines=[
                    "[round-script] side 1 round 1 streak 3 at 4",
                    "[round-script] side 2 round 1 streak 2 at 4",
                    "[round-script] side 2 round 1 streak 0 at 13",
                    "[round-script] side 1 round 2 streak 3 at 62",
                    "[round-script] side 2 round 2 streak 0 at 62",
                    "[round-script] " + last,
                ])

    def test_match_number_and_home_team_remain_available_across_rounds_and_replay(self):
        for match_number, home_team in ((1, 1), (2, 2), (-1, 2)):
            with self.subTest(match_number=match_number, home_team=home_team):
                def prepare(game, name):
                    return prepare_match_mode(game, name, match_number, home_team)

                lines = [
                    f"[round-script] side {side} round {round} match {match_number} home {int(side == home_team)}"
                    f" enemy home {int(side != home_team)} at {tick}"
                    for round, tick in ((1, 4), (2, 62))
                    for side in (1, 2)
                ]
                self.play("two-kos", prepare, match_context=(match_number, home_team), replay_check=True,
                          compare_reference=True, console_lines=lines)

    def test_round_counters_are_already_available_in_initial_state_5900(self):
        self.play("two-kos", prepare_round_counters, console_lines=[
            "[round-script] player 1 round 1 existed 0",
            "[round-script] player 2 round 1 existed 0",
            "[round-script] player 1 round 2 existed 1",
            "[round-script] player 2 round 2 existed 1",
        ])

    def test_combo_and_received_damage_history_reset_before_the_next_round(self):
        def prepare(game, name):
            tape, limit = CASES.prepare(game, name)
            fighter = game / CASES.FIGHTER
            fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = combo-reset.zss"))
            fighter.with_name("combo-reset.zss").write_text("""[StateDef -2]
if RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    PrintToConsole { text: "[round-script] side %d round %d combo %d received %d damage %d source %d";
                     params: TeamSide, RoundNo, ComboCount, ReceivedHits, ReceivedDamage, GetHitVar(TeamSide) }
}
""")
            return tape, limit

        self.play("two-kos", prepare, compare_reference=True, console_lines=[
            f"[round-script] side {side} round {round} combo 0 received 0 damage 0 source -1"
            for round in (1, 2) for side in (1, 2)
        ])

    def test_lethal_punch_selects_its_ground_hit_timer_before_adding_ko_velocity(self):
        battle, _ = self.play("normal-ko")
        self.assertEqual([battle[f]["players"][1]["state"] for f in (5, 11, 21, 47)], [5000, 5030, 5050, 5150])

    def test_sweep_contact_selects_the_original_back_fall_animation_type(self):
        _, rounds = self.play("fall")
        self.assertEqual(rounds[5]["players"][1]["hit_animation_type"], 3)

    def test_live_two_player_tape_locks_held_inputs_after_ko_and_ends_the_second_round(self):
        battle, rounds = self.play("keyboard")
        self.assertEqual(battle[151]["input"], [8, 0])
        self.assertEqual(battle[151]["players"][0]["state"], 0)
        self.assertEqual((rounds[-1]["round"], rounds[-1]["wins"], rounds[-1]["round_over"],
                          rounds[-1]["match_over"]), (2, [2, 0], True, True))

    def test_global_round_not_over_holds_only_at_fade_start_and_resets_before_next_round(self):
        for asserting_player, animated_fade in [(2, False), (2, True), (1, False)]:
            with self.subTest(asserting_player=asserting_player, animated_fade=animated_fade):
                def setup(game, _):
                    return prepare_round_hold(game, asserting_player, animated_fade)
                battle, rounds = self.play("draw", setup, ROUND_HOLDER)
                start = 28
                held = 4 if asserting_player == 2 else 0
                self.assertEqual([row["intro"] for row in rounds[start-1:start+held+2]],
                                 [-21] * (held + 1) + [-22, -23])
                end = 32 + held
                self.assertTrue(rounds[end]["round_over"])
                self.assertEqual(rounds[end+1]["round"], 2)
                self.assertEqual(rounds[end+1]["wins"], [1, 1])
                self.assertEqual(battle[end+1]["tick"], 0)

    def test_round_reset_clears_system_banks_and_preserves_configured_ordinary_indices(self):
        battle, rounds = self.play("draw", prepare_round_variable_banks)
        for number, value in ((1, 700), (2, 712)):
            frame = next(row for row, timing in zip(battle, rounds, strict=True)
                         if row["round_state"] == 2 and timing["round"] == number)
            self.assertEqual([player["action"] for player in frame["players"]], [value, value])

    def test_input_past_the_final_round_is_rejected_before_writing_over_a_previous_trace(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            tape, _ = CASES.prepare(folder / "game", "two-kos")
            tape["inputs"].append([0, 0])
            (folder / "tape.json").write_text(json.dumps(tape))
            trace = folder / "trace.json"
            trace.write_text("already saved")
            run = subprocess.run(["dotnet", str(ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll"),
                "--root", str(folder / "game"), "--p1", CASES.FIGHTER, "--p2", CASES.FIGHTER, "--stage", CASES.STAGE,
                "--fight", "reference/fight.def", "--config", "reference/config.ini", "--wins", "2",
                "--input", str(folder / "tape.json"), "--output", str(trace)], capture_output=True, text=True)
            self.assertEqual(run.returncode, 1)
            self.assertIn("The match is over", run.stderr)
            self.assertEqual(trace.read_text(), "already saved")
