"""Standing HitDef tests through the normal, two-player MatchTrace entry point."""
import importlib.util
import io
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
import wave

ROOT = Path(__file__).resolve().parents[3]
HITS = ROOT / "tools/ikemen-reference/hits"
def from_hits(name, folder=HITS):
    spec = importlib.util.spec_from_file_location("hit_" + name, folder / (name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


cases = from_hits("cases")
verify = from_hits("verify")
DOTNET = os.environ.get("DOTNET", "dotnet")
PROJECT = ROOT / "tools/MatchTrace/MatchTrace.csproj"
ASSEMBLY = os.environ.get("HIT_MATCH_TRACE_DLL")
REFERENCE_BUILD = os.environ.get("IKEMEN_REFERENCE_BUILD")
# The original active-round observer stops sampling when the outro starts.
ROUND_REFERENCE_BUILD = os.environ.get("IKEMEN_ROUND_REFERENCE_BUILD")


def prepare_juggle(directory):
    tape = cases.prepare(directory, "near")
    tape["inputs"] = [[{3: 16, 13: 32, 24: 64, 48: 32}.get(frame, 0), 0] for frame in range(62)]
    fighter = (directory / cases.FIGHTER).parent
    command = fighter / "walker.cmd"
    command.write_text(
        '[Command]\nname = "tap_b"\ncommand = b\ntime = 1\n'
        '[Command]\nname = "tap_c"\ncommand = c\ntime = 1\n' + command.read_text() +
        '\n[State -1, two point follow-up]\ntype = ChangeState\ntriggerall = Ctrl\n'
        'trigger1 = Command = "tap_b"\nvalue = 201\n'
        '[State -1, one point follow-up]\ntype = ChangeState\ntriggerall = Ctrl\n'
        'trigger1 = Command = "tap_c"\nvalue = 202\n')
    cns = fighter / "walker.cns"
    text = cns.read_text().split("[Statedef 200]", 1)[0].replace("[Data]", "[Data]\nairjuggle = 3")
    strike = (HITS / "fighter/strike.cns").read_text().split("[Statedef 5000]", 1)[0]
    for state, cost in ((200, 2), (201, 2), (202, 1)):
        attack = (strike.replace("[Statedef 200]", f"[Statedef {state}]")
                  .replace("movetype = A", f"movetype = A\njuggle = {cost}")
                  .replace("pausetime = 3,5", "pausetime = 0,0\nfall = 1")
                  .replace("ground.velocity = 0,0", "ground.velocity = 0,-1"))
        if state == 202:
            attack = attack.replace("trigger1 = Time = 0", "trigger1 = Time = 0\ntrigger2 = Time = 3")
        text += attack
    for state, recovery in ((5000, 35), (5020, 16)):
        text += f"""
[Statedef {state}]
type = A
movetype = H
physics = N
anim = 5000
ctrl = 0
velset = 0,0

[State {state}, stay in range while falling]
type = PosSet
trigger1 = Time = 0
y = -4

[State {state}, return to idle]
type = ChangeState
trigger1 = Time >= {recovery}
value = 0
"""
    text = text.replace("[Statedef 20]", """[State 0, reset the training height]
type = PosSet
trigger1 = Time = 0
y = 0

[Statedef 20]""", 1)
    cns.write_text(text)
    return tape


SCROLLING_PAUSE_ZSS = """[Statedef -3]
if TeamSide = 1 && RoundState = 2 && StateNo = 0 && Time = 7 {
    Pause { time: 6; movetime: 2; pausebg: 0; endcmdbuftime: 4 }
}
"""


def prepare_pause(directory, variant):
    tape = cases.prepare(directory, "near")
    for frame in tape["inputs"]:
        frame[0] = 0
    tape["inputs"][5 if variant == "early" else 6][1] = 32
    fighter = (directory / cases.FIGHTER).parent
    command = fighter / "walker.cmd"
    command.write_text('''[Command]
name = "pause_response"
command = b
time = 1
buffer.time = 1

''' + command.read_text() + '''
[State -1, respond to a buffered button]
type = ChangeState
trigger1 = Ctrl && Command = "pause_response"
value = 218
''')
    states = fighter / "walker.cns"
    pause_cns = """
[Statedef -3]
[State -3, pause once in the active round]
type = Pause
trigger1 = TeamSide = 1 && RoundState = 2 && StateNo = 0 && Time = 7
time = 6
movetime = 2
pausebg = 1
endcmdbuftime = 4
"""
    states.write_text(states.read_text() + (pause_cns if variant != "scrolling" else "") + """
[Statedef -4]
[State -4, active during global pause]
type = ChangeAnim
trigger1 = PauseTime = 4 && TeamSide = 2
value = 218

[Statedef 218]
type = S
movetype = I
physics = N
ctrl = 0
anim = 218
""")
    actions = fighter / "walker.air"
    actions.write_text(actions.read_text() + """
[Begin Action 218]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1
""")
    return tape


def prepare_super_pause(directory, scenario):
    tape = prepare_pause(directory, "window")
    fighter = (directory / cases.FIGHTER).parent
    states = fighter / "walker.cns"
    source = states.read_text()
    states.write_text(source.replace("[Statedef 218]", """
[State -4, suspend a running regular pause]
type = SuperPause
trigger1 = TeamSide = 1 && PauseTime = 4
time = 3
movetime = 1
endcmdbuftime = 3
pausebg = 0
brightness = 192
anim = s220
pos = 12,-18
sound = s3,0
poweradd = -100

[State -4, make the real playback observable to the reference trace]
type = ChangeAnim
trigger1 = TeamSide = 1 && SoundVar(-1, isplaying) && Anim != 219
value = 219

[Statedef 218]
""".strip()))
    common = fighter / "common.cns"
    common.write_text(common.read_text().replace("[Statedef 5900]", "[Statedef 5900]\npoweradd = 130"))
    air = fighter / "walker.air"
    air.write_text(air.read_text() + """
[Begin Action 219]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1

[Begin Action 220]
0,0,0,0,3
0,0,1,0,3
""")

    # A short synthetic PCM clip provides a local bank without reference art or sound.
    pcm = io.BytesIO()
    with wave.open(pcm, "wb") as audio:
        audio.setparams((1, 1, 6000, 0, "NONE", "not compressed"))
        audio.writeframes(bytes([128, 160, 128, 96]) * 300)
    waveform = pcm.getvalue()
    bank = b"ElecbyteSnd\0" + struct.pack("<HHIIIIii", 4, 0, 1, 24, 0, len(waveform), 3, 0)
    (fighter / "probe.snd").write_bytes(bank + waveform)
    definition = directory / cases.FIGHTER
    definition.write_text(definition.read_text().replace("anim = walker.air", "anim = walker.air\nsound = probe.snd"))
    return tape


def prepare_super_defense(directory, scenario):
    tape = cases.prepare(directory, "near")
    fighter = (directory / cases.FIGHTER).parent
    states = fighter / "walker.cns"
    text = states.read_text().replace("pausetime = 3,5", "pausetime = 0,0")
    text = text.replace("trigger1 = Time = 0\nattr = S, NA", "trigger1 = Time = 0\ntrigger2 = Time = 4\nattr = S, NA")
    super_time = 0 if scenario == "opening" else 3
    text = text.replace("[State 200, release]", f"""[State 200, apply the combo defense factor]
type = SuperPause
trigger1 = Time = {super_time}
time = 2
movetime = 2
anim = -1
p2defmul = 2

[State 200, release]""")
    states.write_text(text)
    air = fighter / "walker.air"
    before, rest = air.read_text().split("[Begin Action 200]", 1)
    _, after = rest.split("[Begin Action 5000]", 1)
    air.write_text(before + """[Begin Action 200]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,2
Clsn1: 1
Clsn1[0] = 12,-20,32,-5
0,0,0,0,6
0,0,0,0,3

[Begin Action 5000]""" + after)
    return tape


FIRST_ATTACK_ROUND_TIME = 24


def prepare_first_attack(directory, scenario):
    if scenario == "guard":
        tape = from_hits("cases", HITS.parent / "guard").prepare(directory, "guard")
        tape["inputs"][23][1] = 16
    else:
        tape = cases.prepare(directory, "trade" if scenario == "trade" else "near")
    fighter = (directory / cases.FIGHTER).parent
    cns = fighter / "walker.cns"
    source = (cns.read_text().replace("guard.velocity = -2", "guard.velocity = 0")
              .replace("pausetime = 3,5", "pausetime = 0,0"))
    if scenario == "near":
        source = source.replace("damage = 45,0", "damage = 0,0")
    cns.write_text(source + """
[Statedef -3]
[State -3, Observe when the first attack is visible to triggers]
type = ChangeAnim
trigger1 = FirstAttack && Anim != 901
value = 901
ignorehitpause = 1
""")
    air = fighter / "walker.air"
    air.write_text(air.read_text() + """
[Begin Action 901]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1
""")
    if scenario == "reset":
        tape["inputs"] += [[0, 0]] * 65
        fight = directory / "reference/fight.def"
        fight.write_text(fight.read_text().replace("match.wins = 1", """match.wins = 2
slow.time = 0
over.hittime = 3
over.waittime = 10
over.wintime = 3
over.forcewintime = 16
over.time = 15
fadeout.time = 30"""))
        launcher = directory / "reference/match.lua"
        launcher.write_text(launcher.read_text().replace("setRoundTime(99 * 60)", f"setRoundTime({FIRST_ATTACK_ROUND_TIME})")
                            .replace("setTeamMode(player, 0, 1)", "setTeamMode(player, 0, 1)\n    setMatchWins(player, 2)"))
    return tape


POWER_ROUND_TIME = 14


def prepare_power(directory, name):
    tape = cases.prepare(directory, name)
    fighter = (directory / cases.FIGHTER).parent
    common = fighter / "common.cns"
    common.write_text(common.read_text().replace("[Statedef 5900]\n", "[Statedef 5900]\npoweradd = 35\n"))
    cns = fighter / "walker.cns"
    text = (cns.read_text().replace("power = 3000", "power = 50")
            .replace("[Statedef 200]\n", "[Statedef 200]\npoweradd = IfElse(Ctrl, -100, 25)\n")
            .replace("type = HitDef\ntrigger1", "type = HitDef\ntriggerall = Power = 50 && PowerMax = 50\ntrigger1")
            .replace("damage = 45,0", "damage = 45,0\ngetpower = 20\ngivepower = 12")
            .replace("[Statedef 5000]\n", "[Statedef 5000]\npoweradd = -40\n")
            .replace("[State 5000, recover]", """[State 5000, check power before the buffered hit award]
type = ChangeAnim
trigger1 = Time = 0 && Power = 0
value = 20

[State 5000, recover]"""))
    cns.write_text(text + """
[Statedef -3]
[State -3, after round]
type = ChangeState
triggerall = StateNo != 203
trigger1 = RoundState = 3
value = 203

[Statedef 203]
type = S
movetype = I
physics = N
poweradd = 100
""")
    launcher = directory / "reference/match.lua"
    launcher.write_text(launcher.read_text().replace("setRoundTime(99 * 60)", f"setRoundTime({POWER_ROUND_TIME})"))
    return tape


def prepare_air_reaction(directory, name):
    mirrored = name == "mirror"
    tape = cases.prepare(directory, "mirror" if mirrored else "near")
    back = (4 if mirrored else 8) if name not in ("hit", "no-reaction") else 0
    for index, bits in enumerate(tape["inputs"]):
        bits[1] = 32 if index == 0 else back
    fighter = (directory / cases.FIGHTER).parent
    command = fighter / "walker.cmd"
    command.write_text('[Command]\nname = "airborne"\ncommand = b\ntime = 1\n' + command.read_text() + """
[State -1, adopt airborne posture]
type = ChangeState
triggerall = Ctrl && StateNo = 0
trigger1 = Command = "airborne"
value = 204
""")
    cns = fighter / "walker.cns"
    air_type = "None" if name == "no-reaction" else "High"
    fields = (f"air.type = {air_type}\nair.velocity = -2.5,-6\nair.hittime = 6\n"
              "guard.hittime = 8\nguard.ctrltime = 1\n"
              "guard.pausetime = 2,3\nguard.velocity = -15\n")
    if mirrored:
        fields += "airguard.velocity = -4,-2\nairguard.ctrltime = 4\n"
    elif name == "partial":
        fields += "airguard.velocity = -4\n"
    text = (cns.read_text().replace("[Size]\n", "[Size]\nattack.dist = 0\n")
            .replace("damage = 45,0", "damage = 45,7")
            .replace("guardflag = MA\n", "guardflag = MA\n" + fields))
    cns.write_text(text + """
[Statedef 204]
type = A
movetype = I
physics = N
anim = 0
ctrl = 1
velset = 0,0

[State 204, fix the initial altitude]
type = PosSet
trigger1 = Time = 0
y = -4

[Statedef 154]
type = A
movetype = H
physics = N
anim = 5000
ctrl = 0
velset = 0,0

[State 154, end guard shake]
type = ChangeState
trigger1 = HitShakeOver
value = 155

[Statedef 155]
type = A
movetype = H
physics = N
anim = 5000

[State 155, apply air guard pushback]
type = HitVelSet
trigger1 = Time = 0
x = 1
y = 1

[State 155, return control]
type = CtrlSet
trigger1 = Time = GetHitVar(CtrlTime)
value = 1

[Statedef 5020]
type = A
movetype = H
physics = N
anim = 5000

[State 5020, apply airborne hit velocity]
type = HitVelSet
trigger1 = Time = 0
x = 1
y = 1
""")
    return tape


def prepare_fall_override(directory, name):
    tape = prepare_juggle(directory)
    tape["inputs"] = [[{3: 16, 13: 32}.get(frame, 0), 0] for frame in range(23)]
    cns = (directory / cases.FIGHTER).with_name("walker.cns")
    before, follow_up = cns.read_text().replace("airjuggle = 3", "airjuggle = 15").split("[Statedef 201]", 1)
    grounded = name.startswith("ground")
    force = 0 if name.endswith("keep") else 1
    parameters = f"forcenofall = {force}\nfall = {0 if grounded else 1}"
    if grounded or name != "air-reapply":
        parameters += f"\nair.fall = {1 if grounded else 0}"
    after = follow_up.replace("fall = 1", parameters, 1).replace("ground.velocity = 0,-1", "ground.velocity = 0,0", 1)
    if grounded:
        after = after.replace("[Statedef 5000]\ntype = A", "[Statedef 5000]\ntype = S", 1)
        after = after.replace("[State 5000, stay in range while falling]\ntype = PosSet\ntrigger1 = Time = 0\ny = -4",
                              "[State 5000, hold ground height]\ntype = PosSet\ntrigger1 = Time = 0\ny = 0", 1)
    for state in (5000, 5020):
        exit_state = f"[State {state}, return to idle]"
        after = after.replace(exit_state, f"""[State {state}, use the non-falling reaction]
type = ChangeAnim
trigger1 = Time = 0 && !HitFall
value = 20

""" + exit_state, 1)
    cns.write_text(before + "[Statedef 201]" + after)
    return tape


def prepare_hitpause_animation(directory, name):
    tape = cases.prepare(directory, "near")
    cns = (directory / cases.FIGHTER).with_name("walker.cns")
    seek = ("elem = 900\nelemtime = 2" if name == "invalid" else
            "elem = 4\nelemtime = 4 - HitPauseTime")
    fields = "value = 20" if name == "backup" else f"value = 200\n{seek}"
    override = 0 if name == "blocked" else 1
    cns.write_text(cns.read_text().replace("[State 200, release]", f"""[State 200, use recovery art during hitpause]
type = ChangeAnim
trigger1 = MoveContact && HitPauseTime > 0
ignorehitpause = {override}
persistent = 0
{fields}

[State 200, release]""", 1))
    return tape


def prepare_zss_hitpause(directory, name):
    tape = cases.prepare(directory, name)
    cns = (directory / cases.FIGHTER).with_name("walker.cns")
    before, old_state = cns.read_text().split("[Statedef 200]", 1)
    cns.write_text(before + "[Statedef 5000]" + old_state.split("[Statedef 5000]", 1)[1])
    return tape


def prepare_downed_hit(directory, name):
    tape = cases.prepare(directory, "near")
    cns = (directory / cases.FIGHTER).with_name("walker.cns")
    authored = "air.velocity = -1,-2,0\nfall.yvelocity = -4\n"
    if name != "inherited":
        authored += f"down.velocity = -2,{0 if name == 'flat' else -1}\ndown.hittime = 14\n"
    if name == "bounce":
        authored += "down.bounce = 1\n"
    cns.write_text(cns.read_text().replace("hitflag = MAF", "hitflag = MAFD", 1)
                   .replace("ground.type = High\n", "ground.type = High\n" + authored, 1))
    return tape


def prepare_hit_envshake(game, name, guarded=False):
    tape = (from_hits("cases", HITS.parent / "guard").prepare(game, "guard") if guarded else cases.prepare(game, name))
    tape["inputs"] = [[p1, 0 if name == "priority" else p2] for p1, p2 in tape["inputs"]]
    fighter = game / cases.FIGHTER
    if name == "priority":
        fighter.write_text(fighter.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
        stage = game / "stages/reference-flat.def"
        stage.write_text(stage.read_text().replace("p1startx = -18", "p1startx = -9").replace("p2startx = 18", "p2startx = 9"))

    for script in (fighter.with_name("walker.cns"), *game.glob("chars/second/walker.cns")):
        text = script.read_text().replace("ground.velocity = 0,0", """ground.velocity = 0,-2
fall = 1
envshake.time = 3
envshake.ampl = 7
envshake.freq = 180
envshake.diradd = 123
envshake.decay = 4
fall.envshake.time = 3
fall.envshake.ampl = 5
fall.envshake.freq = 180""", 1)
        text = text.replace("[State 5000, recover]", """[State 5000, launch from the hit]
type = HitVelSet
trigger1 = Time = 0
y = 1

[State 5000, land on the stage]
type = ChangeState
trigger1 = Time > 0 && Pos Y >= 0
value = 5100

[State 5000, accelerate down]
type = VelAdd
trigger1 = Time > 0
y = 1

[State 5000, recover]""", 1)
        script.write_text(text + """
[Statedef 5100]
type = L
movetype = H
physics = N
anim = 5000
velset = 0,0

[State 5100, consume the recorded fall effect only once]
type = FallEnvShake
trigger1 = 1
""")
    return tape


ZSS_HITPAUSE_STRIKE = """
[Function RecoveryElement() result]
let result = 4;

[Statedef 200; type: S; movetype: A; physics: N; anim: 200; ctrl: 0; velset: 0,0;]
if Time = 0 {
    HitDef {attr: S,NA; damage: 45,0; animtype: Light; hitflag: MAF; guardflag: MA;
        pausetime: 3,5; ground.type: High; ground.slidetime: 0; ground.hittime: 9; ground.velocity: 0,0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1;}
}
if AnimTime = 0 {
    ChangeState {value: 0}
}
"""


def set_corner_stage(game, corner=True, mirrored=False):
    direction = -1 if mirrored else 1
    stage = game / "stages/reference-flat.def"
    left, right = ((110, 145) if corner else (-18, 18))
    stage.write_text(stage.read_text()
                     .replace("p1startx = -18", f"p1startx = {left * direction}")
                     .replace("p2startx = 18", f"p2startx = {right * direction}")
                     .replace("p1facing = 1", f"p1facing = {direction}")
                     .replace("p2facing = -1", f"p2facing = {-direction}")
                     .replace("boundleft = -160", "boundleft = 0")
                     .replace("boundright = 160", "boundright = 0"))


def prepare_corner_push(game, name, *, corner=True, mirrored=False):
    tape = cases.prepare(game, name)
    set_corner_stage(game, corner, mirrored)
    fighter = (game / cases.FIGHTER).with_name("walker.cns")
    fighter.write_text(fighter.read_text().replace(
        "ground.velocity = 0,0", "ground.velocity = 0,0\nground.cornerpush.veloff = -12"))
    return tape


def prepare_corner_push_rules(game, name, rule):
    tape = prepare_corner_push(game, name)
    character = game / cases.FIGHTER
    script = character.with_name("walker.cns")
    text = script.read_text()
    if rule in ("modern", "default-modern"):
        character.write_text(character.read_text().replace(
            "mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0"))
    if rule in ("default-legacy", "default-modern"):
        text = text.replace("ground.velocity = 0,0\nground.cornerpush.veloff = -12", "ground.velocity = -5,0")
    if rule in ("unconfined", "camera-off", "assertion"):
        config = game / "reference/config.ini"
        config.write_text(config.read_text().replace("[Config]\n", "[Config]\nHelperMax = 56\n"))
        # With HelperMax 56, the reference allocates the second root ID as 57.
        fields = ("type = AssertSpecial\nflag = NoCornerPush"
                  if rule == "assertion" else
                  "type = ScreenBound\nredirectid = 57\n"
                  f"value = {0 if rule == 'unconfined' else 1}\nstagebound = 1\nmovecamera = 0,0")
        text = text.replace("[State 200, release]", f"""
[State 200, vary corner push eligibility on the first live tick]
{fields}
trigger1 = Time = 3

[State 200, release]""")
    script.write_text(text)
    return tape


def prepare_corner_push_posture(game, name, posture, guarded):
    tape = prepare_corner_push(game, name)
    if guarded:
        for pair in tape["inputs"][1:]:
            pair[1] = 8
    player_state = 132 if guarded and posture == "A" else 130 if guarded else 215
    hit_state = (154 if posture == "A" else 150) if guarded else (5020 if posture == "A" else 5080)
    script = (game / cases.FIGHTER).with_name("walker.cns")
    text = script.read_text().replace("hitflag = MAF", "hitflag = MAFD")
    text = text.replace("ground.cornerpush.veloff = -12", """
ground.cornerpush.veloff = -12
air.cornerpush.veloff = -3
down.cornerpush.veloff = -5
guard.cornerpush.veloff = -7
airguard.cornerpush.veloff = -9""")
    text += f"""
[Statedef -3]
[State -3, assume the target posture]
type = ChangeState
trigger1 = RoundState = 2 && StateNo = 0 && TeamSide = 2
value = {player_state}

[Statedef {player_state}]
type = {posture}
movetype = I
physics = N
anim = 0
ctrl = 0

[State {player_state}, hold the contact height]
type = PosSet
trigger1 = Time = 0
y = {-4 if posture == 'A' else 0}

[Statedef {hit_state}]
type = {posture}
movetype = H
physics = N
anim = 5000
ctrl = 0
"""
    script.write_text(text)
    return tape


def prepare_reversal(game, name, mode):
    tape = cases.prepare(game, name)
    fighter = (game / cases.FIGHTER).with_name("walker.cns")
    text = fighter.read_text().replace("[State 200, release]", """
[State 200, observe the counter]
type = ChangeAnim
trigger1 = MoveReversed = 1 && MoveContact = 0
value = 20

[State 200, release]""")
    mask = "C,AA" if mode == "different-posture" else "SA,AT" if mode == "different-attack" else "SA,AA"
    text += f"""
[Statedef -3]
[State -3, assume a countering stance]
type = ChangeState
trigger1 = RoundState = 2 && StateNo = 0 && TeamSide = 2
value = 215

[Statedef 215]
type = S
movetype = I
physics = N
anim = 215
ctrl = 0

[State 215, arm counter]
type = ReversalDef
trigger1 = Time = 0
reversal.attr = {mask}
pausetime = 2,6
p1stateno = 216
sparkno = -1
hitsound = -1
getpower = 50
"""
    if mode == "clear":
        text += """
[State 215, clear counter before the incoming attack]
type = ReversalDef
trigger1 = Time = 5
reversal.attr =
"""
    if mode == "ignore":
        text = text.replace("attr = S, NA", "attr = S, NA\nignorereversaldef = 1")
    if mode == "custom-state":
        text += "p2stateno = 217\n"
    text += """
[Statedef 216]
type = S
movetype = I
physics = N
anim = 0
ctrl = 0

[State 216, observe the reversal power]
type = ChangeAnim
trigger1 = Time = 0 && Power = 50
value = 20

[Statedef 217]
type = S
movetype = H
physics = N
ctrl = 0
movehitpersist = 1
"""
    fighter.write_text(text)
    extent = "82,-20,100,-5" if mode == "boxes-miss" else "12,-20,32,-5"
    with fighter.with_suffix(".air").open("a") as animation:
        animation.write(f"""
[Begin Action 215]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
Clsn1Default: 1
Clsn1[0] = {extent}
0,0,0,0,-1
""")
    return tape


def prepare_hit_override(game, name, mode):
    tape = cases.prepare(game, name)
    fighter = (game / cases.FIGHTER).with_name("walker.cns")
    text = fighter.read_text()
    mask = "S,AP" if mode == "different-attack" else "C,AA" if mode == "different-stance" else "S,AA"
    duration = 5 if mode in ("expired", "fallback-slot") else 6
    if mode == "actual-stance":
        text = text.replace("attr = S, NA", "attr = A, NA")
    if mode in ("custom-miss", "custom-hit"):
        text = text.replace("attr = S, NA", "attr = S, NA\np1stateno = 218\np2stateno = 218" +
                            ("\nmissonoverride = 0" if mode == "custom-hit" else ""))
    text += """
[Statedef -3]
[State -3, enter the override stance]
type = ChangeState
trigger1 = RoundState = 2 && StateNo = 0 && TeamSide = 2
value = 215

[Statedef 215]
type = S
movetype = I
physics = N
anim = 0
ctrl = 0
"""
    if mode in ("first-slot", "fallback-slot"):
        text += """
[State 215, set the higher slot first]
type = HitOverride
trigger1 = Time = 0
attr = S,AA
stateno = 219
slot = 5
time = 6
"""
    text += f"""
[State 215, set the primary slot]
type = HitOverride
trigger1 = Time = 0
attr = {mask}
stateno = 216
time = {duration}
"""
    if mode == "clear":
        text += """
[State 215, clear the slot]
type = HitOverride
trigger1 = Time = 5
attr =
time = 0
"""
    for state in (216, 218, 219):
        movement = "I" if mode == "parry-idle" and state == 216 else "H"
        text += f"""
[Statedef {state}]
type = S
movetype = {movement}
physics = N
anim = 0
ctrl = 0

[State {state}, observe the previous hit reaction]
type = ChangeAnim
trigger1 = Time = 0 && PrevStateNo = 5000
value = 20
"""
    fighter.write_text(text)
    return tape


def prepare_hit_override_effect(game, name, mode):
    tape = prepare_hit_override(game, name, mode)
    fighter = (game / cases.FIGHTER).with_name("walker.cns")
    text = fighter.read_text()
    if mode in ("force-air", "air-none", "ground-none"):
        text = text.replace("stateno = 216\ntime = 6", "stateno = 216\ntime = 6\nforceair = 1")
        text = text.replace("ground.velocity = 0,0", "ground.velocity = 0,0\nair.velocity = -3,-2")
        if mode == "air-none":
            text = text.replace("ground.type = High", "ground.type = High\nair.type = None")
        elif mode == "ground-none":
            text = text.replace("ground.type = High", "ground.type = None\nair.type = High")
        text = text.replace("[Statedef 216]\ntype = S", "[Statedef 216]\ntype = U")
        text = text.replace("PrevStateNo = 5000", "PrevStateNo = 5020 && StateType = A")
        text = text.replace("[Statedef 218]", """
[State 216, apply stored air velocity]
type = HitVelSet
trigger1 = Time = 0 && PrevStateNo = 5020
y = 1

[Statedef 218]""", 1)
    elif mode == "force-guard":
        text = text.replace("stateno = 216\ntime = 6", "stateno = 216\ntime = 6\nforceguard = 1")
        text = text.replace("damage = 45,0", "damage = 45,7\nguard.pausetime = 1,2")
        text = text.replace("PrevStateNo = 5000", "PrevStateNo = 150 && GetHitVar(Guarded)")
    elif mode == "keep-state":
        text = text.replace("stateno = 216\ntime = 6", "stateno = 216\ntime = 6\nkeepstate = 1")
    else:
        text = text.replace("type = HitDef\ntrigger1 = Time = 0\nattr = S, NA",
                            "type = Projectile\ntrigger1 = Time = 0\nattr = A, NP\n"
                            "projanim = 930\nprojremovetime = 5\noffset = 30,0,0")
        mask = "A,AP" if mode == "projectile-matches" else "S,AP"
        text = text.replace("attr = S,AA", f"attr = {mask}")
        with fighter.with_suffix(".air").open("a") as art:
            art.write("\n[Begin Action 930]\nClsn1Default: 1\nClsn1[0] = -4,-20,12,-5\n0,0,0,0,1\n")
    fighter.write_text(text)
    return tape


def prepare_hit_override_during_hitpause(game, name, armed_on_contact):
    tape = prepare_hit_override(game, name, "active")
    tape["inputs"] = [[16 if frame == 6 else 0, 0] for frame in range(21)]
    fighter = (game / cases.FIGHTER).with_name("walker.cns")
    text = fighter.read_text().replace("trigger1 = Time >= 9", "trigger1 = Time >= 1")
    start = text.index("[Statedef 215]")
    text = text[:start] + text[start:].replace("movetype = I\nphysics = N\nanim = 0",
                                              "movetype = A\nphysics = N\nanim = 200", 1)
    text = text.replace("type = HitOverride\ntrigger1 = Time = 0",
                        f"type = HitOverride\ntrigger1 = Time = {2 if armed_on_contact else 1}", 1)
    text = text.replace("stateno = 216\ntime = 6", "stateno = 216\ntime = 1", 1)
    text = text.replace("[Statedef 216]", """
[State 215, cause attacker hitpause before the counterattack]
type = HitDef
trigger1 = Time = 0
attr = S,NA
damage = 0
pausetime = 12,0
ground.velocity = 0,0
sparkno = -1
hitsound = -1

[Statedef 216]""", 1)
    fighter.write_text(text)
    return tape


def prepare_move_countered(game, scenario):
    tape = cases.prepare(game, scenario)
    for fighter in (game / cases.FIGHTER, *game.glob("chars/second/reference-walker.def")):
        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = counter.zss"))
        fighter.with_name("counter.zss").write_text("""[Statedef -3]
ignoreHitPause if RoundState = 2 {
    PosSet { y: -MoveCountered }
}
""")
    return tape


def prepare_resolution_constants(game, borrowed):
    tape = cases.prepare(game, "priority")
    tape["inputs"] = [[16 if borrowed and frame == 3 else 0, 0] for frame in range(14)]
    first = game / cases.FIGHTER
    second = game / "chars/second/reference-walker.def"
    second.write_text(second.read_text().replace("320,240", "1280,720"))
    if borrowed:
        stage = game / "stages/reference-flat.def"
        stage.write_text(stage.read_text().replace("p2startx = 18", "p2startx = 14"))
        cns = first.with_name("walker.cns")
        cns.write_text(cns.read_text().replace("pausetime = 3,5", "pausetime = 0,0\np2stateno = 823\np2getp1state = 1") + """
[Statedef 823]
type = A
movetype = H
physics = N
anim = 5000

[State 823, scale in the coordinates of the state owner]
type = PosSet
trigger1 = 1
y = Const240p(-2.375)
""")
    else:
        first.write_text(first.read_text().replace("320,240", "853,480"))
        for fighter in (first, second):
            cns = fighter.with_name("walker.cns")
            cns.write_text(cns.read_text() + """
[Statedef -3]
[State -3, sample each authored resolution in its own frame]
type = PosSet
trigger1 = RoundState = 2
y = Cond(GameTime % 4 = 0, Const240p(-2.375), Cond(GameTime % 4 = 1, Const480p(-2.375), Cond(GameTime % 4 = 2, Const720p(-2.375), Const1080p(-2.375))))
""")
    return tape


def prepare_hit_overridden_trigger(game, mode):
    prepare = prepare_hit_override if mode in ("active", "expired", "custom-miss") else prepare_hit_override_effect
    tape = prepare(game, "near", mode)
    fighter = game / cases.FIGHTER
    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = receiver.zss"))
    fighter.with_name("receiver.zss").write_text("""[Statedef -2]
ignoreHitPause if RoundState = 2 {
    PosSet { y: -2 * HitOverridden }
}
""")
    return tape


def prepare_make_dust(game, authored_effects=None):
    tape = cases.prepare(game, "near")
    tape["inputs"] = [[0, 0]] * 40
    assets = game / "reference"
    fight = assets / "fight.def"
    fight.write_text(fight.read_text().replace("[Files]", "[Files]\nfightfx.sff = fixture-fx.sff\nfightfx.air = fixture-fx.air"))
    first = game / cases.FIGHTER
    first.write_text(first.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = dust.zss"))
    cns = first.with_name("walker.cns")
    cns.write_text(cns.read_text().replace("[Size]", "[Size]\ndraw.offset = 8,-4"))
    first.with_name("dust.zss").write_text("""[Statedef -3]
if RoundState = 2 && TeamSide = 1 {
    if GameTime = 7 {
        AssertSpecial { flag: NoMakeDust }
    }
    if GameTime <= 8 {
        MakeDust { pos: 3,-5; pos2: 100,-40 }
    }
    if GameTime = 9 {
        MakeDust { spacing: 0 }
    }
}
if RoundState = 2 && TeamSide = 2 && GameTime = 5 {
    MakeDust { pos: 6,-2; spacing: 1 }
}
""")
    sprite = first.with_name("walker.sff")
    if authored_effects is not None:
        sprite = authored_effects / "fightfx.sff"
        art = (authored_effects / "fightfx.air").read_bytes()
    else:
        art = b"[Begin Action 120]\n0,0,0,0,1\n0,0,0,0,1\n0,0,0,0,2\n0,0,0,0,3\n"
    (assets / "fixture-fx.air").write_bytes(art)
    (assets / "fixture-fx.sff").write_bytes(sprite.read_bytes())
    return tape


def prepare_game_make_anim(game, name):
    tape = cases.prepare(game, name)
    tape["inputs"] = [[0, 0]] * 12
    assets = game / "reference"
    fight = assets / "fight.def"
    fight.write_text(fight.read_text().replace("[Files]", "[Files]\nfightfx.sff = fixture-fx.sff\nfightfx.air = fixture-fx.air"))
    first = game / cases.FIGHTER
    second = game / "chars/second/reference-walker.def"
    second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
    for definition, draw_offset in ((first, "8,-4"), (second, "6,7")):
        definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = effect.zss"))
        cns = definition.with_name("walker.cns")
        cns.write_text(cns.read_text().replace("[Size]", f"[Size]\ndraw.offset = {draw_offset}"))
        definition.with_name("effect.zss").write_text("""
[Statedef -3]
if RoundState = 2 && TeamSide = 1 && Time = 5 {
    GameMakeAnim { value: 60; pos: 5,-2; random: 4,0 }
    GameMakeAnim { redirectid: 57; value: S(930); pos: 4,-2; under: 1 }
}
if RoundState = 2 && NumExplod(0) = 1 {
    ChangeAnim { value: 901 }
}
""")
        with definition.with_name("walker.air").open("a") as air:
            air.write("\n[Begin Action 901]\n0,0,0,0,-1\n[Begin Action 930]\n0,0,0,0,2\n0,0,0,0,2\n")
    (assets / "fixture-fx.air").write_text("[Begin Action 60]\n0,0,0,0,2\n0,0,0,0,2\n")
    (assets / "fixture-fx.sff").write_bytes(first.with_name("walker.sff").read_bytes())
    return tape


def prepare_in_custom_state(game):
    tape = prepare_resolution_constants(game, True)
    first = game / cases.FIGHTER
    second = game / "chars/second/reference-walker.def"
    for fighter in (first, second):
        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = state-owner.zss"))
        fighter.with_name("state-owner.zss").write_text("""[Statedef -2]
if RoundState = 2 {
    PosSet { y: -9 * InCustomState }
}
""")
    first_cns = first.with_name("walker.cns")
    first_cns.write_text(first_cns.read_text().replace("y = Const240p(-2.375)", "y = -9 * InCustomState") + """
[State 823, return to the defender script]
type = SelfState
trigger1 = Time = 2
value = 824
""")
    second_cns = second.with_name("walker.cns")
    second_cns.write_text(second_cns.read_text() + """
[Statedef 824]
type = A
movetype = H
physics = N
anim = 5000

[State 824, check ownership immediately on return]
type = PosSet
trigger1 = 1
y = -9 * InCustomState
""")
    return tape


def prepare_state_owner(game, direction):
    tape = prepare_in_custom_state(game)
    first = game / cases.FIGHTER
    second = game / "chars/second/reference-walker.def"
    for fighter, choice in ((first, direction), (second, -direction)):
        with fighter.open("a") as definition:
            definition.write(f"\n[Map]\nthrow_up_down = {choice}\n")
        fighter.with_name("state-owner.zss").write_text("""[Statedef -2]
if RoundState = 2 && TeamSide = 2 && StateNo = 823 {
    var(17) := (StateOwner, TeamSide);
}
if RoundState = 2 && TeamSide = 1 && P2, StateNo = 823 {
    PosSet { y: Cond((P2, StateOwner, ID) = ID, -1, -50) }
}
""")
    first_states = first.with_name("walker.cns")
    first_states.write_text(first_states.read_text().replace("y = -9 * InCustomState",
        "y = Cond(var(17) = 1 && (StateOwner, ID) != ID, IfElse(StateOwner, Map(throw_up_down) > 0, -9, -15), -30)"))
    second_states = second.with_name("walker.cns")
    second_states.write_text(second_states.read_text().replace("y = -9 * InCustomState",
        "y = Cond((StateOwner, ID) = ID, IfElse(StateOwner, Map(throw_up_down) > 0, -6, -12), -40)"))
    return tape


def prepare_depth_bound_triggers(game, name):
    tape = cases.prepare(game, name)
    tape["inputs"] = [[0, 0]] * 8
    stage = game / "stages/reference-flat.def"
    stage.write_text(stage.read_text().replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -10.25\nbotbound = 20.125"))
    first, second = game / cases.FIGHTER, game / "chars/second/reference-walker.def"
    second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
    for fighter in (first, second):
        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = depth-bounds.zss"))
    first.with_name("depth-bounds.zss").write_text("""[Statedef -3]
if RoundState = 2 && Time = 5 && (P2, TopBoundDist) = 3.125 && (P2, BotBoundDist) = 27.25 &&
   (P2, TopBoundBodyDist) = 0 && (P2, BotBoundBodyDist) = 21.125 { PosSet { y: -3 } }
if RoundState = 2 && Time = 6 && (P2, TopBoundDist) = 24.25 && (P2, BotBoundDist) = 6.125 &&
   (P2, TopBoundBodyDist) = 21.125 && (P2, BotBoundBodyDist) = 0 { PosSet { y: -4 } }
if RoundState = 2 && Time = 7 && (P2, TopBoundBodyDist) = 24.25 &&
   (P2, BotBoundBodyDist) = 6.125 { PosSet { y: -5 } }
if RoundState = 2 && Time = 9 && (P2, TopBoundDist) = -1 &&
   (P2, BotBoundDist) = 31.375 { PosSet { y: -6 } }
""")
    second.with_name("depth-bounds.zss").write_text("""[Statedef -3]
if RoundState = 2 && Time = 4 {
    Depth { edge: 6.25,12.25; player: 30,30 }
    PosSet { z: -14.25 }
    if TopBoundDist = 6.25 && BotBoundDist = 54.5 && TopBoundBodyDist = 0 && BotBoundBodyDist = 42.25 {
        ChangeAnim { value: 901 }
    }
}
if RoundState = 2 && Time = 5 {
    Depth { edge: 6.25,12.25 }
    PosSet { z: 28 }
    if TopBoundDist = 48.5 && BotBoundDist = 12.25 && TopBoundBodyDist = 42.25 && BotBoundBodyDist = 0 {
        ChangeAnim { value: 902 }
    }
}
if RoundState = 2 && Time = 8 {
    ScreenBound { value: 1; stagebound: 0 }
    PosSet { z: -22.5 }
    if TopBoundDist = -2 && TopBoundBodyDist = -2 { ChangeAnim { value: 903 } }
}
""")
    with second.with_name("walker.air").open("a") as animation:
        for action in (901, 902, 903):
            animation.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
    return tape


def prepare_size_position_constants(game, name, width):
    tape = cases.prepare(game, name)
    tape["inputs"] = [[0, 0]] * 6
    config = game / "reference/config.ini"
    config.write_text(config.read_text().replace("GameWidth = 320", f"GameWidth = {width}")
                      .replace("GameHeight = 240", f"GameHeight = {width * 3 // 4}"))
    first, second = game / cases.FIGHTER, game / "chars/second/reference-walker.def"
    second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
    first_cns, second_cns = first.with_name("walker.cns"), second.with_name("walker.cns")
    first_cns.write_text(first_cns.read_text().replace("[Size]", "[Size]\nhead.pos = 7.25\nmid.pos = -9.125,-12.5"))
    second_cns.write_text(second_cns.read_text().replace("[Size]", "[Size]\nmid.pos = -2.5,-34.5"))
    for fighter in (first, second):
        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = size-anchors.zss"))
    first.with_name("size-anchors.zss").write_text("""[Statedef -3]
if RoundState = 2 && Time = 4 &&
   Const(size.head.pos.x) = 7.25 && Const(size.head.pos.y) = -90 &&
   Const(size.mid.pos.x) = -9.125 && Const(size.mid.pos.y) = -12.5 &&
   (P2, Const(size.head.pos.x)) = -5 && (P2, Const(size.head.pos.y)) = -90 &&
   (P2, Const(size.mid.pos.x)) = -1.25 && (P2, Const(size.mid.pos.y)) = -17.25 {
    Explod { id: 901; anim: 901; postype: p1; pos: Const(size.mid.pos.x), Const(size.mid.pos.y), 0 }
    if NumExplod(901) = 1 { PosSet { y: -3 } }
}
""")
    second.with_name("size-anchors.zss").write_text("""[Statedef -3]
if RoundState = 2 && Time = 4 && Const(size.head.pos.x) = -10 &&
   Const(size.head.pos.y) = -180 && Const(size.mid.pos.y) = -34.5 {
    PosSet { y: -6 }
}
""")
    with first.with_name("walker.air").open("a") as animation:
        animation.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
    return tape


def prepare_get_hit_animtype(game, mode):
    if mode in ("active", "expired"):
        tape = prepare_hit_override(game, "near", mode)
    elif mode in ("force-guard", "keep-state", "air-none"):
        tape = prepare_hit_override_effect(game, "near", mode)
    elif mode == "reversal":
        tape = prepare_reversal(game, "near", "matching")
        tape["inputs"] = [[16 if frame == 24 else 0, 16 if frame == 3 else 0] for frame in range(36)]
        cns = (game / cases.FIGHTER).with_name("walker.cns")
        cns.write_text(cns.read_text().replace("StateNo = 0 && TeamSide = 2",
                                               "StateNo = 0 && TeamSide = 2 && GameTime >= 22"))
    else:
        tape = prepare_first_attack(game, mode)
    fighter = game / cases.FIGHTER
    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = animation-reaction.zss"))
    cns = fighter.with_name("walker.cns")
    cns.write_text(cns.read_text().replace("animtype = Light", "animtype = Medium", 1))
    fighter.with_name("animation-reaction.zss").write_text("""[Statedef -2]
ignoreHitPause if RoundState = 2 {
    PosSet { y: -3 * GetHitVar(animType) }
}
""")
    return tape


def configure_stun_options(game, dizzy, guard):
    config = game / "reference/config.ini"
    config.write_text(config.read_text().replace("[Options]", f"[Options]\nDizzy = {int(dizzy)}\nGuardBreak = {int(guard)}"))
    launcher = game / "reference/match.lua"
    launcher.write_text(launcher.read_text().replace('loadStart("pausemenu=false")',
        'setFightScreenElements({ stunbar = ' + str(dizzy).lower() +
        ', guardbar = ' + str(guard).lower() + ' })\nloadStart("pausemenu=false")'))


def prepare_sprite_depth(game, _):
    tape = cases.prepare(game, "near")
    tape["inputs"] = [[0, 0] for _ in range(5)]
    stage = game / "stages/reference-flat.def"
    stage.write_text(stage.read_text().replace("mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0")
                     .replace("startx = 0", "startx = 8")
                     .replace("p2starty = 0", "p2starty = 0\np2startz = 8\ntopbound = -80\nbotbound = 80") +
                     "\n[Scaling]\ntopz = 0\nbotz = 32\ntopscale = .5\nbotscale = 1.5\ndepthtoscreen = 2\n")
    fighter = game / cases.FIGHTER
    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = sprite-depth.zss"))
    cns = fighter.with_name("walker.cns")
    cns.write_text(cns.read_text().replace("[Size]", "[Size]\ndraw.offset = 4,-5"))
    fighter.with_name("sprite-depth.zss").write_text("""[Statedef -2]
if TeamSide = 1 && RoundState = 2 {
    PosSet { y: -7; z: ifElse(var(0) = 0, 24, 40) }
    var(0) := var(0) + 1;
}
""")
    return tape


def prepare_projectile_collision_transform(game, name, mode, before_spawn="", after_spawn="", trace_prefix="[trace-console]"):
    tape = cases.prepare(game, name)
    tape["inputs"] = [[0, 0]] * 10
    definition = game / cases.FIGHTER
    definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = projectile-clsn.zss"))
    shape = "5,-24,18,-8" if mode.startswith("scale-") else "7,24,14,36"
    box = "Clsn2" if mode == "clash" else "Clsn1"
    with definition.with_name("walker.air").open("a") as air:
        air.write(f"""
[Begin Action 930]
{box}Default: 1
{box}[0] = {shape}
0,0,0,0,-1

[Begin Action 931]
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1
""")
    spawn = ("Projectile { projid: 8; projanim: 930; projremovetime: 20; "
             "attr: S, NP; damage: 45, 0; hitflag: MAF; pausetime: 0, 0")
    if mode.startswith("scale-"):
        spawn += "; offset: 0, 8; projclsnscale: " + ("2" if mode == "scale-spawn" else "1")
    else:
        angle = 90 if mode in ("hit", "mirror", "clash") else 0
        spawn += f"; projclsnangle: {angle}"
    spawn += " }"
    extra = {
        "modify": """if var(55) = 2 { """ + spawn + """ }
        if var(55) = 4 { ModifyProjectile { id: 8; index: 1; projclsnangle: 90 } }""",
        "scale-modify": """if var(55) = 4 { ModifyProjectile { id: 8; projclsnscale: 2 } }
        if var(55) = 6 { ModifyProjectile { id: 8; projclsnscale: 2, 1 } }""",
    }.get(mode, "")
    opponent = """if TeamSide = 2 && var(55) = 2 {
        Projectile { projid: 9; projanim: 931; projremovetime: 20; attr: S, NP }
    }""" if mode == "clash" else ""
    definition.with_name("projectile-clsn.zss").write_text(f"""[Statedef -3]
if RoundState = 2 {{
    PlayerPush {{ value: 0 }}
    var(55) := var(55) + 1;
    if TeamSide = 1 {{
        if var(55) = 2 {{ {before_spawn}
            {spawn}
            {after_spawn}
        }}
        {extra}
        if var(55) <= 10 {{
            PrintToConsole {{ text: "{trace_prefix} projectile-clsn %d %d %d %d";
                params: var(55), (Player(2), Life), NumProj, (Player(2), NumProj) }}
        }}
    }}
    {opponent}
}}
""")
    return tape


class HitTimingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not ASSEMBLY:
            subprocess.run([DOTNET, "build", str(PROJECT), "--nologo"], check=True, capture_output=True)
        cls.cli = [DOTNET, ASSEMBLY or str(PROJECT.parent / "bin/Debug/net8.0/MatchTrace.dll")]

    def match(self, name, bad_damage=False, zss=None, prepare=cases.prepare, round_ticks=None, compare_reference=False,
              wins=None, console_lines=None, capture_clipboard=False, reference_build=REFERENCE_BUILD, game_mode=None):
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            tape = base / "input.json"
            scenario = prepare(base / "game", name)
            if capture_clipboard:
                scenario["capture_clipboard"] = True
            tape.write_text(json.dumps(scenario) + "\n")
            if zss is not None:
                definition = base / "game" / cases.FIGHTER
                definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = filter.zss"))
                definition.with_name("filter.zss").write_text(zss)
            if bad_damage:
                path = base / "game/chars/reference-walker/walker.cns"
                content = path.read_text().replace("damage = 45,0", "damage = bogusvalue,0")
                path.write_text(content)
                line = content[:content.index("damage = bogusvalue")].count("\n") + 1
            trace, detail = base / "trace.json", base / "details.json"
            p2 = "chars/second/reference-walker.def" if name == "priority" else cases.FIGHTER
            command = [*self.cli,
                "--root", str(base / "game"), "--p1", cases.FIGHTER, "--p2", p2,
                "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def",
                "--config", "reference/config.ini", "--input", str(tape), "--output", str(trace),
                "--details", str(detail)]
            if round_ticks is not None:
                command += ["--round-ticks", str(round_ticks)]
            if wins is not None:
                command += ["--wins", str(wins)]
            if game_mode is not None:
                command += ["--game-mode", game_mode]
            run = subprocess.run(command, capture_output=True, text=True)
            if bad_damage:
                self.assertEqual(1, run.returncode, run.stderr)
                self.assertIn(f"chars/reference-walker/walker.cns:{line}: hitdef damage", run.stderr)
                self.assertIn("bogusvalue", run.stderr)
                return
            self.assertEqual(0, run.returncode, run.stderr)
            if console_lines is not None:
                self.assertEqual([line for line in run.stdout.splitlines() if line.startswith("[trace-console]")], console_lines)
            build = verify.read(Path(reference_build) / "build.json") if reference_build else {}
            if (zss is not None or compare_reference) and build and (
                "analog" not in scenario or "analog_axes" in build.get("observer_features", ())
            ):
                original = base / "go.json"
                reference = HITS.parent / "reference.py"
                recorded = subprocess.run([sys.executable, str(reference), "record", "--build", reference_build,
                    "--fixture", str(base / "game"), "--input", str(tape), "--output", str(original)],
                    capture_output=True, text=True, timeout=40)
                self.assertEqual(0, recorded.returncode, recorded.stdout + recorded.stderr)
                if console_lines is not None:
                    self.assertEqual([line for line in recorded.stdout.splitlines() if line.startswith("[trace-console]")],
                                     console_lines)
                compared = subprocess.run([sys.executable, str(reference), "compare", str(original), str(trace)],
                    capture_output=True, text=True, timeout=15)
                self.assertEqual(0, compared.returncode, compared.stdout + compared.stderr)
                if capture_clipboard:
                    clipboard = verify.read(original).get("debug_clipboard")
                    if "debug_clipboard" in build.get("observer_features", ()):
                        self.assertIsNotNone(clipboard)
                        self.assertEqual(clipboard, [[row[side].get("debug_clipboard")
                            for side in ("player1", "player2")] for row in verify.read(detail)])
            return verify.read(trace)["frames"], verify.read(detail)

    def test_helper_keyctrl_selects_input_and_negative_states_independently(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[b, 0] for b in (32, 32, 0, 32, 32, 0)]
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace(
                "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0.0"))
            command = fighter.with_name("walker.cmd")
            command.write_text('[Command]\nname = "probe-key"\ncommand = b\ntime = 1\n\n' + command.read_text())
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] key 71,0 : 1,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,0 : 1,1,1,1 ; 0,(Undefined)",
            "[trace-console] key 73,0 : 1,0,1,0 ; 0,(Undefined)",
            "[trace-console] key 71,1 : 2,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,1 : 2,2,2,2 ; 1,1",
            "[trace-console] key 73,1 : 2,0,2,0 ; 0,(Undefined)",
            "[trace-console] key 71,2 : 3,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,2 : 3,3,3,3 ; 0,-1",
            "[trace-console] key 73,2 : 3,0,3,0 ; 0,(Undefined)",
            "[trace-console] key 71,3 : 4,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,3 : 4,4,4,4 ; 1,1",
            "[trace-console] key 73,3 : 4,0,4,0 ; 0,(Undefined)",
            "[trace-console] key 71,4 : 5,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,4 : 5,5,5,5 ; 0,2",
            "[trace-console] key 73,4 : 5,0,5,0 ; 0,(Undefined)",
            "[trace-console] key 71,5 : 6,0,0,0 ; 0,(Undefined)",
            "[trace-console] key 72,5 : 6,6,6,6 ; 0,-1",
            "[trace-console] key 73,5 : 6,0,6,0 ; 0,(Undefined)",
        ], zss="""[Statedef -4]
if IsHelper { Map(four) := Map(four) + 1; }
[Statedef -3]
if TeamSide = 1 && !IsHelper && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    Helper { id: 71; stateno: 346; keyctrl: 0 }
    Helper { id: 72; stateno: 346; keyctrl: 1, 2, 3 }
    Helper { id: 73; stateno: 346; keyctrl: 2, 4 }
}
if IsHelper { Map(three) := Map(three) + 1; }
[Statedef -2]
if IsHelper { Map(two) := Map(two) + 1; }
[Statedef -1]
if IsHelper { Map(one) := Map(one) + 1; }
[Statedef 346]
PrintToConsole { text: "[trace-console] key %d,%d : %.0f,%.0f,%.0f,%.0f ; %d,%d";
    params: ifElse(IsHelper(71),71,ifElse(IsHelper(72),72,73)), Time,
        Map(four), Map(three), Map(two), Map(one), ifElse(Command = "probe-key", 1, 0), InputTime(b) }
""")

    def test_helper_dimensions_standby_and_immortal_life_are_instance_properties(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        _, details = self.match("near", prepare=prepare, console_lines=[
            "[trace-console] helper 41 0 1 1000 3.00,5.00,7.00",
            "[trace-console] helper 42 1 0 1000 11.00,13.00,17.00",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    Helper { id: 41; stateno: 345; pos: 0,-10; size.ground.back: 3; size.ground.front: 5; size.height: 7;
             standby: 1; immortal: 1 }
    Helper { id: 42; stateno: 345; pos: 0,-10; size.ground.back: 11; size.ground.front: 13; size.height: 17;
             standby: 0; immortal: 0 }
}
[Statedef 345]
if Time = 0 {
    CtrlSet { value: 1 }
    LifeSet { value: 0 }
    PrintToConsole { text: "[trace-console] helper %d %d %d %d %.2f,%.2f,%.2f";
        params: ifElse(IsHelper(41), 41, 42), ifElse(Ctrl, 1, 0), Life, (Parent,Life),
            Const(size.ground.back), Const(size.ground.front), Const(size.height) }
}
""")
        self.assertEqual([(-3, -7, 5, 0), (-11, -17, 13, 0)], [
            tuple(helper["fighter"]["size_box"][axis] for axis in ("left", "top", "right", "bottom"))
            for helper in details[0]["helpers"]
        ])

    def test_helper_type_selects_negative_states_and_p2_independently_of_enemynear(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 3
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] root (Undefined)",
            "[trace-console] lookup 1 1 1",
            "[trace-console] helper 81 1 0 0 0",
            "[trace-console] helper 82 2 1 1 0",
            "[trace-console] helper 83 3 0 0 0",
        ], zss="""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    PrintToConsole { text: "[trace-console] root %d"; params: HelperVar(id) }
    Helper { id: 81; helpertype: normal; stateno: 345; keyctrl: 0 }
    Helper { id: 82; helpertype: player; stateno: 345; keyctrl: 0; postype: p2; pos: 0,-100 }
    Helper { id: 83; helpertype: projectile; stateno: 345; keyctrl: 0; postype: p2 }
    PrintToConsole { text: "[trace-console] lookup %d %d %d";
        params: (Player(2), P2, ID) = (Helper(82), ID), (Player(2), EnemyNear, ID) = ID, (Player(2), NumEnemy) }
}
if IsHelper { var(53) := var(53) + 1; }
[Statedef -2]
if IsHelper { var(52) := var(52) + 1; }
[Statedef 345; type: S; movetype: I; physics: N;]
if Time = 0 {
    PrintToConsole { text: "[trace-console] helper %d %d %d %d %d";
        params: HelperVar(id), HelperVar(helpertype), var(53), var(52), HelperVar(keyctrl) }
}
""")

    def test_redirected_height_and_width_set_independent_live_size_box_axes(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0"))
            return tape

        _, rows = self.match("near", prepare=prepare, console_lines=[
            "[trace-console] box gap 68", "[trace-console] box gap 100",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    PosSet { y: -100 }
    if var(55) = 1 {
        Height { redirectID: (Player(2),ID); value: 8, -2 }
        Width { redirectID: (Player(2),ID); player: 5, 3 }
    } else if var(55) = 2 {
        Height { redirectID: (Player(2),ID); value: -40 }
    }
    if var(55) <= 2 { PrintToConsole { text: "[trace-console] box gap %g"; params: P2BodyDist Y } }
}
""")
        def box(fighter):
            return tuple(fighter["size_box"][axis] for axis in ("left", "top", "right", "bottom"))
        self.assertEqual([(-15, -32, 17, -2), (-12, 0, 12, 16), (-12, -24, 12, 0), (-12, -24, 12, 0)],
                         [box(row["player2"]) for row in rows])
        self.assertTrue(all(box(row["player1"]) == (-12, -24, 12, 0) for row in rows))

    def test_target_power_and_score_filter_player_type_among_owned_helpers(self):
        self.match("near", console_lines=["[trace-console] meters 37 2.75"], zss="""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    Helper { id: 81; stateno: 345 }
    Helper { id: 82; stateno: 345; helpertype: player }
    Helper { id: 83; stateno: 345; helpertype: projectile }
    TargetAdd { playerid: (Helper(81),ID) }
    TargetAdd { playerid: (Helper(82),ID) }
    TargetAdd { playerid: (Helper(83),ID) }
    let startpower = Power;
    let startscore = Score;
    TargetPowerAdd { value: 30 }
    TargetPowerAdd { index: 1; value: 7 }
    TargetPowerAdd { index: 2; value: 90 }
    TargetScoreAdd { value: 2.75 }
    PrintToConsole { text: "[trace-console] meters %d %.2f"; params: Power - $startpower, Score - $startscore }
}
[Statedef 345; type: S; movetype: I; physics: N;]
""")

    def test_nested_helper_binds_to_parent_or_root_in_the_update_phase(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        for control, y, facing in (("BindToParent", -34, 1), ("BindToRoot", -6, -1)):
            with self.subTest(control=control):
                _, rows = self.match("near", prepare=prepare, console_lines=[
                    f"[trace-console] bound helper {y} {facing} 0",
                ], zss=f"""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && !NumHelper(81) {{
    Helper {{ id: 81; stateno: 345; pos: 0,-28; facing: -1 }}
}}
[Statedef 345; type: S; movetype: I; physics: N;]
if Time = 0 {{ Helper {{ id: 82; stateno: 346 }} }}
[Statedef 346; type: S; movetype: I; physics: N;]
if Time = 0 {{ {control} {{ time: 1; facing: -1; pos: 3,-6 }} }}
if Time = 1 {{
    PrintToConsole {{ text: "[trace-console] bound helper %g %d %d"; params: Pos Y, Facing, GetHitVar(isbound) }}
}}
""")
                child = next(h["fighter"] for h in rows[0]["helpers"] if h["helper_id"] == 82)
                self.assertEqual(y, child["position"]["y"])

    def test_bind_to_target_moves_caller_then_binds_the_victim(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            cns = (game / cases.FIGHTER).with_name("walker.cns")
            cns.write_text(cns.read_text().replace("[Size]", "[Size]\nhead.pos = 5,-20"))
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] head -8 -16 1", "[trace-console] foot 3 -16 0",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    TargetAdd { playerid: (Player(2),ID) }
    BindToTarget { time: 3; pos: 3,4,head }
    PrintToConsole { text: "[trace-console] head %g %g %d";
        params: Pos X - (Target, Pos X), Pos Y - (Target, Pos Y), (Target, GetHitVar(isbound)) }
    BindToTarget { time: 0; pos: -3 }
    PrintToConsole { text: "[trace-console] foot %g %g %d";
        params: Pos X - (Target, Pos X), Pos Y - (Target, Pos Y), (Target, GetHitVar(isbound)) }
}
""")

    def test_nested_helper_sends_juggle_cost_to_its_selected_ancestor(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 12
            cns = (game / cases.FIGHTER).with_name("walker.cns")
            cns.write_text(cns.read_text().replace("[Data]", "[Data]\nairjuggle = 5")
                           .replace("[Statedef 200]", "[Statedef 200]\njuggle = 2")
                           .replace("ground.type = High", "ground.type = High\nfall = 1"))
            return tape

        for inherit, parent, root in ((0, 5, 5), (1, 3, 5), (2, 5, 3)):
            with self.subTest(inherit=inherit):
                self.match("near", prepare=prepare, console_lines=[f"[trace-console] juggle 3 {parent} {root}"],
                    zss=f"""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && !NumHelper(81) {{
    Helper {{ id: 81; stateno: 345 }}
}}
[Statedef 345; type: S; movetype: I; physics: N;]
if Time = 0 {{ Helper {{ id: 82; stateno: 200; inheritjuggle: {inherit} }} }}
[Statedef -4]
ignoreHitPause if IsHelper(82) && NumTarget && var(55) = 0 {{
    var(55) := 1;
    let victim = Target, ID;
    PrintToConsole {{ text: "[trace-console] juggle %d %d %d";
        params: JugglePoints($victim), (Parent,JugglePoints($victim)), (Root,JugglePoints($victim)) }}
}}
""")

    def test_same_tick_position_write_keeps_the_active_target_bind(self):
        for label, controller, depth, changed in (
            ("untouched", "", False, [-3, -40, 0]),
            ("set", "PosSet { redirectid: (Player(2),ID); x: 3; y: -7 }", False, [0, -47, 0]),
            ("add", "PosAdd { redirectid: (Player(2),ID); x: 3; y: -7 }", False, [0, -47, 0]),
            ("depth-set", "PosSet { redirectid: (Player(2),ID); z: 6 }", True, [-3, -40, 15]),
            ("depth-add", "PosAdd { redirectid: (Player(2),ID); x: 2; z: 6 }", True, [3, -40, 9]),
        ):
            with self.subTest(case=label):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 8
                    fighter = game / cases.FIGHTER
                    states = fighter.with_name("walker.cns")
                    states.write_text(states.read_text() + """
[Statedef 5011]
type = A
movetype = H
physics = N
anim = 5000
ctrl = 0
""")
                    if depth:
                        stage = game / "stages/reference-flat.def"
                        stage.write_text(stage.read_text().replace(
                            "[PlayerInfo]", "[PlayerInfo]\ntopbound = -20\nbotbound = 20"))
                    return tape

                base = [-3, -40, 9 if depth else 0]
                bind_depth = ",9" if depth else ""
                action = f"if var(56) = 2 {{ {controller} }}" if controller else ""
                rows, _ = self.match("near", prepare=prepare, game_mode="quickvs", zss=f"""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {{
    var(56) := var(56) + 1;
    TargetAdd {{ playerid: (Player(2),ID) }}
    if var(56) = 1 {{ TargetBind {{ time: -1; pos: 15,-40{bind_depth} }} }}
    {action}
}}
[Statedef -2]
if TeamSide = 2 && RoundState = 2 && var(57) = 0 {{
    var(57) := 1;
    ChangeState {{ value: 5011 }}
}}
""")
                self.assertEqual([row["players"][1]["position"] for row in rows],
                                 [base, changed, *([base] * 6)])

    def test_helper_juggle_budget_distinguishes_guard_and_hit_override(self):
        for label, rule, override_miss, expected in (
            ("hit", "", False, "1 3 3 5000"),
            ("guard", "AssertSpecial { flag: AutoGuard }", False, "1 5 3 150"),
            ("override", "HitOverride { attr: S, NA; time: -1; stateno: 5030 }", False, "0 5 5 5030"),
            ("miss-on-override", "HitOverride { attr: S, NA; time: -1; stateno: 5030 }", True, "0 5 5 0"),
        ):
            with self.subTest(branch=label):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 12
                    cns = (game / cases.FIGHTER).with_name("walker.cns")
                    states = (cns.read_text().replace("[Data]", "[Data]\nairjuggle = 5")
                              .replace("[Statedef 200]", "[Statedef 200]\njuggle = 2")
                              .replace("ground.type = High", "ground.type = High\nfall = 1"))
                    if override_miss:
                        states = states.replace("hitflag = MAF", "hitflag = MAF\nmissonoverride = 1")
                    cns.write_text(states + """
[Statedef 5030]
type = A
movetype = H
physics = N
anim = 5000
ctrl = 0
""")
                    return tape

                defender = f"if TeamSide = 2 && RoundState = 2 {{ {rule} }}" if rule else ""
                self.match("near", prepare=prepare, game_mode="quickvs",
                    console_lines=[f"[trace-console] branch {tick} {expected}" for tick in (4, 8)],
                    zss=f"""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && !NumHelper(81) {{
    Helper {{ id: 81; stateno: 345 }}
}}
{defender}
[Statedef 345; type: S; movetype: I; physics: N;]
if Time = 0 {{ Helper {{ id: 82; stateno: 200; inheritjuggle: 1 }} }}
[Statedef -4]
ignoreHitPause if IsHelper(82) {{
    var(55) := var(55) + 1;
    if var(55) = 4 || var(55) = 8 {{
        let victim = Player(2),ID;
        PrintToConsole {{ text: "[trace-console] branch %d %d %d %d %d";
            params: var(55), NumTarget, JugglePoints($victim), (Parent,JugglePoints($victim)), (Player(2),StateNo) }}
    }}
}}
""")

    def headless_fixture(self, game, scenario, trace, p2=cases.FIGHTER):
        command = [*self.cli, "--root", str(game), "--p1", cases.FIGHTER, "--p2", p2,
                   "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def",
                   "--config", "reference/config.ini", "--scenario", str(scenario), "--output", str(trace)]
        run = subprocess.run(command, capture_output=True, text=True, timeout=30)
        self.assertEqual(0, run.returncode, run.stdout + run.stderr)
        result = verify.read(trace)
        self.assertEqual("complete", result["completion"])
        return result["observations"]

    def near_scenario(self, name):
        fixture = HITS.parent / "headless"
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            game = base / "game"
            cases.prepare(game, "near")
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", f"st = walker.cns\nst1 = {name}.zss"))
            fighter.with_name(name + ".zss").write_bytes((fixture / (name + ".zss")).read_bytes())
            return self.headless_fixture(game, fixture / (name + ".json"), base / "trace.json")

    def test_damage_flags_and_life_commit_across_one_collision_tick(self):
        fixtures = from_hits("damage_cases", HITS.parent / "headless")
        for case in fixtures.CASES:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as folder:
                base = Path(folder)
                game, scene = fixtures.prepare(base, case)
                required = verify.read(base / "check.json")["damage_contact"]
                rows = self.headless_fixture(game, scene, base / "trace.json")
                damage = {r["tick"]: r["values"]["players"][1] for r in rows if r["phase"] == "damage"}
                self.assertEqual(list(damage), list(range(8)))
                (tick, hits), = [(r["tick"], r["values"]["resolved_contacts"]) for r in rows
                                 if r["phase"] == "collision" and r["values"]["resolved_contacts"]]
                self.assertEqual(len(hits), required["count"])
                self.assertTrue(all(hit["target"] == 2 for hit in hits))
                if case.startswith("stack-"):
                    contacts = next(r["values"]["contacts"] for r in rows if r["phase"] == "object-contacts" and r["tick"] == tick)
                    self.assertEqual(2, len({c["attacker_id"] for c in contacts}))
                for at, fields in ((tick, required["at_contact"]), (tick + 1, required["after_contact"])):
                    self.assertEqual({key: damage[at][key] for key in fields}, fields)

    def test_scripts_see_redirected_ko_flags_and_life_controller_writes_immediately(self):
        for ikemen, local, shared in ((False, 0, 1), (True, 1, 0)):
            with self.subTest(ikemen=ikemen):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 4
                    if ikemen:
                        definition = game / cases.FIGHTER
                        definition.write_bytes(definition.read_text().replace(
                            "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0").encode())
                    return tape

                self.match("near", prepare=prepare, console_lines=[
                    f"[trace-console] local 0 {local} global {shared} {shared}",
                    "[trace-console] cleared 0 0",
                    "[trace-console] lifeadd 1 1000",
                    "[trace-console] target 0 990",
                    "[trace-console] zero 0 990",
                ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && !var(55) {
    var(55) := 1;
    let other = Player(2), ID;
    AssertSpecial { redirectid: $other; flag: NoKO }
    PrintToConsole { text: "[trace-console] local %d %d global %d %d";
        params: IsAsserted(NoKO), (Player(2), IsAsserted(NoKO)), IsAsserted(GlobalNoKO), (Player(2), IsAsserted(GlobalNoKO)) }
    AssertSpecial { redirectid: $other; flag: NoKO; enabled: 0 }
    PrintToConsole { text: "[trace-console] cleared %d %d"; params: (Player(2), IsAsserted(NoKO)), IsAsserted(GlobalNoKO) }
    LifeAdd { redirectid: $other; value: 0; kill: 1 }
    PrintToConsole { text: "[trace-console] lifeadd %d %d"; params: (Player(2), GetHitVar(kill)), (Player(2), Life) }
    TargetAdd { playerid: $other }
    TargetLifeAdd { value: -10; kill: 0; absolute: 1 }
    PrintToConsole { text: "[trace-console] target %d %d"; params: (Player(2), GetHitVar(kill)), (Player(2), Life) }
    TargetLifeAdd { value: 0; kill: 1 }
    PrintToConsole { text: "[trace-console] zero %d %d"; params: (Player(2), GetHitVar(kill)), (Player(2), Life) }
}
""")

    def test_headless_capture_identifies_both_defenders_even_with_the_same_helper_id(self):
        rows = self.near_scenario("helper-siblings")
        helpers = [r for r in rows if r["phase"] == "helpers"]
        contacts = [r for r in rows if r["phase"] == "object-contacts"]
        self.assertEqual(list(range(12)), [r["tick"] for r in helpers])
        self.assertEqual(list(range(12)), [r["tick"] for r in contacts])
        first = helpers[0]["values"]["helpers"]
        defenders = [h["id"] for h in first if h["slot"] == 2 and h["helper_id"] == 81]
        self.assertEqual(2, len(set(defenders)))
        attacker, = [h["id"] for h in first if h["slot"] == 1]
        hits = [(row["tick"], c) for row in contacts for c in row["values"]["contacts"]]
        self.assertEqual(defenders, [c["target_id"] for _, c in hits])
        self.assertLess(hits[0][0], hits[1][0])
        self.assertTrue(all(c["attacker_id"] == attacker and (c["attacker"], c["target"]) == (1, 2)
                            for _, c in hits))

    def test_destroying_binder_during_its_action_does_not_force_fall(self):
        fixture = HITS.parent / "headless"
        for own_action, expected_state, expected_time in ((True, 5000, 2), (False, 5050, 0)):
            with self.subTest(own_action=own_action), tempfile.TemporaryDirectory() as folder:
                base = Path(folder)
                game = base / "game"
                cases.prepare(game, "near")
                fighter = game / cases.FIGHTER
                fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = destroy.zss"))
                zss = (fixture / "helper-siblings.zss").read_text()
                if not own_action:
                    zss = zss.replace("[Statedef 380;", """
if TeamSide = 1 && RoundState = 2 && !IsHelper && InputTime(x) = 1 && NumHelper(80) = 1 {
    let binder = Helper(80),ID;
    DestroySelf { redirectid: $binder }
}
[Statedef 380;""")
                controllers = """
if Time = 1 && NumTarget > 0 { TargetBind { time: 4; pos: 19,2 } }
"""
                if own_action:
                    controllers += "if Time = 2 && (Root, InputTime(x)) = 1 { DestroySelf {} }\n"
                zss = zss.replace("ChangeAnim { value: 200; elem: 2 }", controllers + "ChangeAnim { value: 200; elem: 2 }")
                fighter.with_name("destroy.zss").write_text(zss)
                scenario = verify.read(fixture / "helper-siblings.json")
                scenario["input"] = [{"domain": "battle", "tick": 2, "players": [128, 0]}]
                scene = base / "scene.json"
                scene.write_text(json.dumps(scenario))
                rows = self.headless_fixture(game, scene, base / "trace.json")
                helpers = {r["tick"]: r["values"]["helpers"] for r in rows if r["phase"] == "helpers"}
                before = next(h for h in helpers[1] if h["id"] == 59)
                self.assertEqual((58, 3, True), (before["binder_id"], before["bind_time"], before["target_bound"]))
                surviving = {h["id"]: h for h in helpers[2]}
                self.assertNotIn(58, surviving)
                target = surviving[59]
                self.assertEqual((expected_state, expected_time, -1, False),
                                 (target["state"], target["state_time"], target["binder_id"], target["target_bound"]))

    def test_removing_bound_helper_does_not_leave_stale_target_id(self):
        fixture = HITS.parent / "headless"
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            game = base / "game"
            cases.prepare(game, "near")
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = remove-target.zss"))
            zss = (fixture / "helper-siblings.zss").read_text().replace("[Statedef 380;", """
if TeamSide = 2 && RoundState = 2 && !IsHelper && InputTime(x) = 1 && NumHelper(81) > 0 {
    let removed = Helper(81),ID;
    DestroySelf { redirectid: $removed }
}
[Statedef 380;""").replace("ChangeAnim { value: 200; elem: 2 }", """
if Time = 1 && NumTarget > 0 { TargetBind { time: 4; pos: 19,2 } }
ChangeAnim { value: 200; elem: 2 }
""")
            fighter.with_name("remove-target.zss").write_text(zss)
            scenario = verify.read(fixture / "helper-siblings.json")
            scenario["input"] = [{"domain": "battle", "tick": 2, "players": [0, 128]}]
            scene = base / "scene.json"
            scene.write_text(json.dumps(scenario))
            rows = self.headless_fixture(game, scene, base / "trace.json")
            helpers = {r["tick"]: {h["id"]: h for h in r["values"]["helpers"]}
                       for r in rows if r["phase"] == "helpers"}
            self.assertEqual([59], helpers[1][58]["target_ids"])
            self.assertEqual((58, 3), (helpers[1][59]["binder_id"], helpers[1][59]["bind_time"]))
            self.assertNotIn(59, helpers[2])
            self.assertEqual([], helpers[2][58]["target_ids"])
            self.assertEqual([60], helpers[3][58]["target_ids"])

    def test_follow_up_p2_state_respects_pending_hit_author(self):
        fixture = from_hits("helper_same_tick_state_owner_cases", HITS.parent / "headless")
        for case in fixture.VARIANTS:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as folder:
                base = Path(folder)
                game = base / "game"
                scenario = base / "scenario.json"
                scenario.write_text(json.dumps(fixture.prepare(game, case)))
                rows = self.headless_fixture(game, scenario, base / "trace.json", p2=fixture.SECOND)
                contacts = [(r["tick"], c["attacker_id"], c["target_id"])
                            for r in rows if r["phase"] == "object-contacts" for c in r["values"]["contacts"]]
                deferred = case == "different-owner"
                self.assertEqual([(0, 58, 57), (int(deferred), 59, 57)], contacts)
                defender = [r["values"]["players"][1] for r in rows if r["phase"] == "end"]
                self.assertEqual((1000, 983 if deferred else 976, 976),
                                 tuple(p["life"] for p in defender[:3]))
                self.assertEqual((880, 880), (defender[0]["state"], defender[1]["state"]))
                self.assertEqual(0 if deferred else 1, defender[1]["state_time"])

    def test_helper_spawn_in_foreign_state_uses_home_scale_for_negative_controller(self):
        fixture = from_hits("helper_throw_cases", HITS.parent / "headless")
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            game = base / "game"
            scenario = base / "scenario.json"
            scenario.write_text(json.dumps(fixture.prepare(game, "interrupt")))
            rows = self.headless_fixture(game, scenario, base / "trace.json", p2=fixture.RECEIVER)
            helpers = {r["tick"]: {h["id"]: h for h in r["values"]["helpers"]}
                       for r in rows if r["phase"] == "helpers"}
            hits = {r["tick"]: r["values"]["contacts"] for r in rows if r["phase"] == "object-contacts"}
            players = {r["tick"]: r["values"]["players"] for r in rows if r["phase"] == "end"}
            self.assertEqual((58, 57), (hits[0][0]["attacker_id"], hits[0][0]["target_id"]))
            self.assertEqual((880, 881), (players[1][1]["state"], players[1][1]["action"]))
            self.assertEqual(([26, 0, 0], 57), (helpers[3][59]["position"], helpers[3][59]["parent_id"]))
            self.assertEqual((59, 58), (hits[3][0]["attacker_id"], hits[3][0]["target_id"]))
            self.assertEqual(5050, players[3][1]["state"])

    def test_helper_custom_state_finishes_after_round_ends_during_binding(self):
        fixture = from_hits("helper_throw_cases", HITS.parent / "headless")
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            game = base / "game"
            scenario = base / "scenario.json"
            scenario.write_text(json.dumps(fixture.prepare(game, "round-bound")))
            rows = self.headless_fixture(game, scenario, base / "trace.json", p2=fixture.RECEIVER)
            end = {row["tick"]: row["values"] for row in rows if row["phase"] == "end"}
            self.assertEqual((2, 880, 0), (end[3]["round_state"], end[3]["players"][1]["state"],
                                          end[3]["players"][1]["life"]))
            self.assertEqual((3, 880, 881), (end[4]["round_state"], end[4]["players"][1]["state"],
                                            end[4]["players"][1]["action"]))
            self.assertEqual((3, 0, 0), (end[6]["round_state"], end[6]["players"][1]["state"],
                                         end[6]["players"][1]["action"]))

    def test_headless_proxy_contact_uses_grandchild_geometry_and_parent_hitdef(self):
        rows = self.near_scenario("helper-proxy")
        end = [r["values"] for r in rows if r["phase"] == "end"]
        self.assertEqual(983, end[-1]["players"][1]["life"])
        (tick, contact), = [(r["tick"], c) for r in rows if r["phase"] == "object-contacts" for c in r["values"]["contacts"]]
        helpers = next(r["values"]["helpers"] for r in rows if r["phase"] == "helpers" and r["tick"] == tick)
        parent, child = helpers
        self.assertTrue(parent["clsn_proxy"] and child["clsn_proxy"] and child["own_clsn_scale"])
        self.assertEqual((parent["root_id"], parent["id"]), (contact["attacker_id"], child["parent_id"]))
        sample = next(r["values"] for r in rows if r["phase"] == "hit-check" and r["tick"] == tick)
        self.assertEqual([], sample["players"][0]["world_attack"])
        checked = {h["id"]: h["sample"] for h in sample["helpers"]}
        box, = checked[child["id"]]["world_attack"]
        self.assertEqual(8, box["right"] - box["left"])
        self.assertEqual(5, box["bottom"] - box["top"])

    def test_headless_run_order_and_air_clock_flags_take_effect_at_their_own_stages(self):
        rows = self.near_scenario("character-clocks")
        ends = [r["values"]["players"] for r in rows if r["phase"] == "end"]
        self.assertEqual(len(ends), 12)
        self.assertEqual([(p1["power"], p2["power"]) for p1, p2 in ends[:5]],
                         [(1, 2), (2, 1), (1, 2), (2, 1), (1, 2)])
        p1 = [players[0] for players in ends]
        cursors = [(p["air_element"], p["air_element_time"]) for p in p1]
        self.assertEqual(cursors[1:5], [cursors[1]] * 4)
        self.assertEqual(p1[3]["state_time"], p1[1]["state_time"] + 2)
        self.assertEqual([p["hit_pause_time"] for p in p1[4:9]], [4, 3, 2, 1, 0])
        self.assertNotEqual(cursors[5], cursors[4])
        self.assertEqual(cursors[5:9], [cursors[5]] * 4)
        self.assertEqual([p["state_time"] for p in p1[4:9]], [p1[3]["state_time"]] * 5)
        self.assertNotEqual(cursors[8], cursors[9])

    def test_falling_target_requires_f_and_uses_the_attackers_no_fall_hit_flag(self):
        for hitflag, suppress_on, counts, connects in (
            ("MAF", 0, True, True), ("MA", 0, True, False), ("MAF", 1, True, False),
            ("MAF", 2, False, True),
        ):
            with self.subTest(hitflag=hitflag, suppress_on=suppress_on):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = tape["inputs"][:8]
                    cns = (game / cases.FIGHTER).with_name("walker.cns")
                    cns.write_bytes(cns.read_text().replace("hitflag = MAF", f"hitflag = {hitflag}").encode())
                    return tape

                rows, detail = self.match("near", prepare=prepare, zss=f"""[Statedef -3]
if TeamSide = {suppress_on} {{ AssertSpecial {{ flag: NoFallHitFlag }} }}
if TeamSide = 2 && RoundState = 2 && !var(55) {{
    var(55) := 1;
    ChangeState {{ value: 5070 }}
}}
[Statedef 5070; type: S; movetype: H; physics: N; anim: 0; ctrl: 0;]
if Time = 0 {{
    HitFallSet {{ value: 1 }}
    if {int(not counts)} {{ AssertSpecial {{ flag: NoFallCount }} }}
}}
""")
                self.assertEqual(int(counts), detail[0]["player2"]["recovery"]["fall_count"])
                self.assertEqual(connects, any(frame["contacts"] for frame in detail))
                self.assertEqual(connects, rows[-1]["players"][1]["life"] < 1000)

    def test_collision_overrides_accumulate_on_the_recipient_and_expire_each_tick(self):
        self.match("near", console_lines=[
            "[trace-console] edges -5 -9 10 7 original 1",
            "[trace-console] size (Undefined) hurt (Undefined)",
            "[trace-console] cleared -10 -24",
            "[trace-console] expired -10",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        let other = Player(2), ID;
        OverrideClsn { redirectid: $other; group: clsn2; index: 99; rect: 10,7,-5,-9 }
        OverrideClsn { redirectid: $other; group: clsn2; index: 0 }
        PrintToConsole { text: "[trace-console] edges %.0f %.0f %.0f %.0f original %d";
            params: (Player(2), ClsnVar(clsn2,0,back)), (Player(2), ClsnVar(clsn2,0,top)),
                (Player(2), ClsnVar(clsn2,0,front)), (Player(2), ClsnVar(clsn2,0,bottom)), (Player(2), AnimElemVar(numclsn2)) }
        OverrideClsn { redirectid: $other; group: size; index: -1 }
        OverrideClsn { redirectid: $other; group: clsn2; index: -1 }
        PrintToConsole { text: "[trace-console] size %f hurt %f";
            params: (Player(2), ClsnVar(size,0,back)), (Player(2), ClsnVar(clsn2,0,back)) }
        OverrideClsn { redirectid: $other }
        PrintToConsole { text: "[trace-console] cleared %.0f %.0f";
            params: (Player(2), ClsnVar(clsn2,0,back)), (Player(2), ClsnVar(size,0,top)) }
        OverrideClsn { redirectid: $other; group: clsn2; index: -1; rect: -70,-70,70,70 }
    } else if var(55) = 2 {
        PrintToConsole { text: "[trace-console] expired %.0f"; params: (Player(2), ClsnVar(clsn2,0,back)) }
    }
}
""")

    def test_projectile_overlap_trigger_reads_both_box_groups_on_the_specified_instance(self):
        def prepare(game, name):
            return prepare_projectile_collision_transform(game, name, "scale-spawn", trace_prefix="[fixture]", after_spawn="""
                PrintToConsole { text: "[trace-console] overlap %d %d %d";
                    params: ProjClsnOverlap(0,(Player(2),ID),clsn2), ProjClsnOverlap(0,(Player(2),ID),clsn1),
                        ProjClsnOverlap(1,(Player(2),ID),clsn2) }""")

        self.match("near", prepare=prepare, compare_reference=True, console_lines=["[trace-console] overlap 1 0 0"])

    def test_target_meters_scale_once_and_respect_target_immunity(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            configure_stun_options(game, True, True)
            cfg = game / "reference/config.ini"
            cfg.write_text(cfg.read_text().replace("[Options]", "[Options]\nRedLife = 1"))
            lua = game / "reference/match.lua"
            lua.write_text(lua.read_text().replace("stunbar = true", "redlifebar = true, stunbar = true"))
            cns = (game / cases.FIGHTER).with_name("walker.cns")
            cns.write_text(cns.read_text().replace("defence = 100", "defence = 200"))
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] scaled 980 995 990",
            "[trace-console] immune 980 995 990",
        ], zss="""[Statedef -3]
if TeamSide = 2 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    LifeSet { value: 500 }
    RedLifeSet { value: 1000 }
    TargetAdd { playerid: ID }
    TargetRedLifeAdd { value: -40 }
    TargetDizzyPointsAdd { value: -10 }
    TargetGuardPointsAdd { absolute: 1; value: -10 }
    PrintToConsole { text: "[trace-console] scaled %d %d %d"; params: RedLife, DizzyPoints, GuardPoints }
    AssertSpecial { flag: NoRedLifeDamage; flag2: NoGuardPointsDamage }
    DizzySet { value: 1 }
    TargetRedLifeAdd { value: -50 }
    TargetDizzyPointsAdd { value: -50 }
    TargetGuardPointsAdd { value: -50 }
    PrintToConsole { text: "[trace-console] immune %d %d %d"; params: RedLife, DizzyPoints, GuardPoints }
}
""")

    def test_projectile_keeps_attack_multiplier_at_spawn(self):
        def prepare(game, name):
            return prepare_projectile_collision_transform(game, name, "scale-spawn",
                before_spawn="AttackMulSet { value: 2; damage: AttackMul + 1 }",
                after_spawn="AttackMulSet { value: 0 }")

        frames, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual(865, frames[-1]["players"][1]["life"])

    def test_normal_helpers_spawn_run_and_destroy_on_their_original_ticks(self):
        for removal in ("direct", "recursive", "orphan"):
            with self.subTest(removal=removal):
                parent_destroy = ("if Time = 3 { DestroySelf { recursive: 1 } }" if removal == "recursive"
                                  else "if Time = 3 { DestroySelf {} }" if removal == "orphan" else "")
                root_destroy = """
if !IsHelper && TeamSide = 1 && RoundState = 2 && Time = 12 {
    let target = Helper(11),ID;
    DestroySelf { redirectID: $target; recursive: 1 }
    if !PlayerIDExist($target) && !NumHelper {
        ChangeAnim { value: 20 }
    }
}
""" if removal == "direct" else ""
                script = f"""
[Statedef +1]
if !IsHelper && TeamSide = 1 && RoundState = 2 && Time = 8 {{
    Helper {{ id: 10 + NumHelper; stateno: 300; name: "Signal"; pos: 6,-4 }}
}}
{root_destroy}
[Statedef 300; type: A; physics: N; anim: -2; ctrl: 0;]
if Time = 0 && IsHelper(11,0) && ParentExist && Root,IsHelper = 0 && Parent,TeamSide = 1 {{
    Helper {{ id: 20; stateno: 301; facing: -1; pos: 5,-3 }}
}}
if Time = 2 {{
    AssertSpecial {{ flag: NoDestroySelf }}
    DestroySelf {{}}
}}
{parent_destroy}
[Statedef 301; type: A; physics: N; anim: -2; ctrl: 0;]
if Time = 0 && NumHelper = 2 {{ VelSet {{ x: 1 }} }}
if !ParentExist && Time >= 6 {{ DestroySelf {{}} }}
"""
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0] for _ in tape["inputs"]]
                    return tape

                rows, details = self.match("near", zss=script, prepare=prepare)
                self.assertNotIn("helpers", details[3])
                self.assertEqual([(h["id"], h["parent_id"], h["helper_id"], h["fighter"]["state_time"],
                                  h["fighter"]["position"], h["fighter"]["facing"]) for h in details[4]["helpers"]], [
                    (58, 56, 11, 1, {"x": -12, "y": -4, "z": 0}, 1),
                    (59, 58, 20, 1, {"x": -8, "y": -7, "z": 0}, -1),
                ])
                self.assertEqual(len(details[6]["helpers"]), 2)
                if removal == "orphan":
                    self.assertEqual(details[7]["helpers"][0]["parent_id"], -1)
                    self.assertNotIn("helpers", details[10])
                elif removal == "recursive":
                    self.assertNotIn("helpers", details[7])
                else:
                    self.assertNotIn("helpers", details[8])
                    self.assertEqual(rows[8]["players"][0]["action"], 20)

    def test_play_snd_pan_and_abspan_use_the_performers_facing_and_relative_scale(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            first, second = game / cases.FIGHTER, game / "chars/second/reference-walker.def"
            pcm = io.BytesIO()
            with wave.open(pcm, "wb") as audio:
                audio.setparams((2, 2, 48000, 0, "NONE", "not compressed"))
                audio.writeframes(struct.pack("<hh", 8192, 4096) * 4800)
            waveform = pcm.getvalue()
            bank = b"ElecbyteSnd\0" + struct.pack("<HHIIIIii", 4, 0, 1, 24, 0, len(waveform), 10, 0)
            for fighter in (first, second):
                fighter.with_name("pan.snd").write_bytes(bank + waveform)
                definition = fighter.read_text().replace("anim = walker.air", "anim = walker.air\nsound = pan.snd")
                if fighter == second:
                    definition = definition.replace("localcoord = 320,240", "localcoord = 640,480")
                fighter.write_text(definition)
            return tape

        self.match("priority", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        PlaySnd { value: 10,0; channel: 1; loop: 1; pan: -48 }
        PlaySnd { redirectid: Player(2),ID; value: 10,0; channel: 1; loop: 1; pan: -48 }
        PlaySnd { redirectid: Player(2),ID; value: 10,0; channel: 2; loop: 1; pan: 31; abspan: 120 }
    }
    if var(55) = 2 {
        PrintToConsole { text: "[trace-console] play pan %.1f %.1f %.1f %.1f";
            params: SoundVar(1,pan), (Player(2),SoundVar(1,pan)), (Player(2),SoundVar(2,pan)), SoundVar(99,pan) }
    }
}
""", console_lines=["[trace-console] play pan -48.0 24.0 -120.0 0.0"])

    def test_helper_sounds_share_slot_capacity_and_keep_the_character_owner(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 16
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("[Info]", "[Info]\nikemenversion = 1.0.0")
                               .replace("anim = walker.air", "anim = walker.air\nsound = ownership.snd"))
            config = game / "reference/config.ini"
            config.write_text(config.read_text() + "\n[Sound]\nWavChannels = 4\n")
            pcm = io.BytesIO()
            with wave.open(pcm, "wb") as audio:
                audio.setparams((1, 1, 8000, 0, "NONE", "not compressed"))
                audio.writeframes(bytes([128, 160, 128, 96]) * 1000)
            waveform = pcm.getvalue()
            groups = [10, 20, 30, 40, 50, 60]
            chunks = [b"ElecbyteSnd\0" + struct.pack("<HHII", 4, 0, len(groups), 24)]
            for index, group in enumerate(groups):
                next_offset = 24 + (index + 1) * (16 + len(waveform)) if index + 1 < len(groups) else 0
                chunks.extend((struct.pack("<IIii", next_offset, len(waveform), group, 0), waveform))
            fighter.with_name("ownership.snd").write_bytes(b"".join(chunks))
            return tape

        script = """
[Statedef +1]
if !IsHelper && RoundState = 2 && Time = 8 {
    PlaySnd { value: 10,0; channel: 1; loop: 1 }
    if TeamSide = 1 {
        Helper { id: 500; stateno: 300 }
    }
}
if !IsHelper && TeamSide = 1 && RoundState = 2 {
    if Time = 9 {
        let helperChannel = Helper(500),SoundVar(1,group);
        let helperChild = Helper(500),SoundVar(2,group);
        let rootChild = SoundVar(3,group);
        PrintToConsole { text: "[trace-console] named %d,%d,%d,%d"; params: SoundVar(1,group), $helperChannel, $helperChild, $rootChild }
        PlaySnd { value: 50,0; channel: 0; lowpriority: 1; loop: 1 }
        StopSnd { channel: 1 }
        let firstInSlot = SoundVar(-2,group);
        let firstOnOtherSide = Enemy,SoundVar(-2,group);
        PrintToConsole { text: "[trace-console] slot %d,%d,%d"; params: SoundVar(1,group), $firstInSlot, $firstOnOtherSide }
    }
    if Time = 10 {
        let helperOwner = Helper(500),ID;
        ModifySnd { redirectid: $helperOwner; channel: -2; volumescale: 50 }
        let helperGain = Helper(500),SoundVar(2,volumescale);
        PrintToConsole { text: "[trace-console] gain %.2f,%.2f"; params: $helperGain, SoundVar(3,volumescale) }
        StopSnd { redirectid: $helperOwner; channel: 1 }
    }
    if Time = 12 {
        let orphan = SoundVar(-2,group);
        let child = Helper(501),SoundVar(2,group);
        PrintToConsole { text: "[trace-console] orphan %d,%d,%d"; params: NumHelper(500), $orphan, $child }
    }
    if Time = 13 {
        let orphanChild = Helper(501),ID;
        PlaySnd { redirectid: $orphanChild; value: 60,0; channel: 2; loop: 1 }
        let ownChannel = Helper(501),SoundVar(2,group);
        PrintToConsole { text: "[trace-console] fallback %d"; params: $ownChannel }
    }
    if Time = 14 {
        StopSnd { channel: -1 }
        let otherSide = Enemy,SoundVar(-1,group);
        PrintToConsole { text: "[trace-console] cleared %d,%d"; params: SoundVar(-1,group), $otherSide }
    }
}
[Statedef 300; type: A; physics: N; anim: -2; ctrl: 0;]
if Time = 0 {
    PlaySnd { value: 20,0; channel: 1; loop: 1 }
    Helper { id: 501; stateno: 301; inheritchannels: 1 }
    Helper { id: 502; stateno: 302; inheritchannels: 2 }
}
if Time = 3 { DestroySelf {} }
[Statedef 301; type: A; physics: N; anim: -2; ctrl: 0;]
if Time = 0 {
    PlaySnd { value: 30,0; channel: 2; loop: 1 }
    StopSnd { channel: 2 }
    ModifySnd { channel: -2; volumescale: 10 }
    PrintToConsole { text: "[trace-console] inherited owner %d,%d"; params: SoundVar(2,group), SoundVar(-1,group) }
}
[Statedef 302; type: A; physics: N; anim: -2; ctrl: 0;]
if Time = 0 { PlaySnd { value: 40,0; channel: 3; loop: 1 } }
"""
        _, frames = self.match("near", zss=script, prepare=prepare, console_lines=[
            "[trace-console] inherited owner -1,10",
            "[trace-console] named 10,20,30,40",
            "[trace-console] slot -1,20,10",
            "[trace-console] gain 50.00,100.00",
            "[trace-console] orphan 0,30,-1",
            "[trace-console] fallback 60",
            "[trace-console] cleared -1,-1",
        ])
        self.assertEqual([(1, 0, 10), (2, 0, 10), (1, 1, 20), (1, 2, 30), (1, 3, 40)],
                         [(event["slot"], event["voice"], event["group"]) for event in frames[4]["sound_events"]])
        self.assertEqual([(1, 20, False), (2, 30, False), (1, 20, True)],
                         [(event["voice"], event["group"], event["stopped"])
                          for event in frames[6]["sound_events"]])
        self.assertEqual([(0, 60), (2, 30), (3, 40)],
                         [(event["voice"], event["group"]) for event in frames[10]["sound_events"] if event["slot"] == 1])

    def test_game_mode_compares_names_and_is_shared_by_both_roots(self):
        script = '''
[Statedef -2]
if RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    let current = GameMode = "QuIcKvS";
    let other = GameMode != "demo";
    let redirected = Enemy, GameMode = "quickvs";
    let empty = GameMode = "";
    PrintToConsole { text: "[trace-console] side %d mode %d,%d,%d,%d";
                    params: TeamSide, $current, $other, $redirected, $empty }
}
'''
        self.match("near", zss=script, game_mode="QuIcKvS", console_lines=[
            "[trace-console] side 1 mode 1,1,1,0", "[trace-console] side 2 mode 1,1,1,0",
        ])
        self.match("near", zss=script, game_mode="demo", reference_build=None, console_lines=[
            "[trace-console] side 1 mode 0,0,0,0", "[trace-console] side 2 mode 0,0,0,0",
        ])

    def test_single_match_team_triggers_use_registered_player_slots_and_ids(self):
        script = """
[Statedef -3]
if RoundState = 2 && StateNo = 0 && TeamMode = Single && TeamMode != Simul
    && TeamMode != Turns && TeamMode != Tag && TeamSize = 1 && NumPartner = 0
    && PlayerNo = TeamLeader && PlayerNo = TeamSide
    && Player(TeamLeader), ID = ID && PlayerID(ID), PlayerNo = PlayerNo
    && Player(3 - PlayerNo), PlayerNo + PlayerNo = 3
    && PlayerIDExist(ID) && !PlayerIDExist(-1) && Cond(Player(3), Alive, 0, 1)
    && NumEnemy = 1 && Enemy, TeamMode = Single && Enemy(0), Name = "Reference Walker"
    && Enemy, TeamSide != TeamSide && Cond(Partner, Alive, 0, 1) && Cond(Partner(-1), Alive, 0, 1)
{
    ChangeState{value: 931}
}

[Statedef 931; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
"""
        rows, _ = self.match("near", zss=script)
        self.assertTrue(rows)
        for row in rows:
            self.assertEqual([931, 931], [player["state"] for player in row["players"]])

    def test_player_no_exist_checks_live_root_slots_from_a_script_loop(self):
        rows, _ = self.match("near", zss="""
[Statedef -3]
if RoundState = 2 && StateNo = 0 {
    var(55) := 0;
    for i = 1; 8; 1 {
        if PlayerNoExist($i) { var(55) := var(55) + $i; }
    }
    if var(55) = 3 && PlayerNoExist(PlayerNo) && !PlayerNoExist(0) && !PlayerNoExist(-1)
       && Player(3 - PlayerNo), PlayerNoExist(PlayerNo) && !PlayerNoExist(ID) {
        ChangeState { value: 931 }
    }
}

[Statedef 931; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
""", compare_reference=True)
        self.assertTrue(rows)
        self.assertEqual([[player["state"] for player in row["players"]] for row in rows], [[931, 931]] * len(rows))

    def test_ishelper_recognizes_registered_roots_and_evaluates_redirected_arguments(self):
        script = """
[Statedef -2]
if RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    let bare = IsHelper;
    let named = IsHelper(-1);
    let indexed = IsHelper(Random, Random);
    let opponent = Enemy, IsHelper(Cond(TeamSide = 1, Random, 0), Random);
    PrintToConsole { text: "[trace-console] side %d root flags %d,%d,%d,%d";
                     params: TeamSide, $bare, $named, $indexed, $opponent }
}
"""
        rows, _ = self.match("near", zss=script, console_lines=[
            "[trace-console] side 1 root flags 0,0,0,0",
            "[trace-console] side 2 root flags 0,0,0,0",
        ])
        # Even when every root's check is false, both index expressions and the caller-side branch consume RNG.
        self.assertEqual(1795155660, rows[0]["rng_state"])

    def test_win_quality_uses_the_round_decision_and_authored_life_threshold(self):
        script = """
[Statedef -3]
ignoreHitPause if (Win || WinClutch || WinPerfect || WinKO || WinTime) && Var(55) = 0 {
    var(55) := 1;
    PrintToConsole { text: "[trace-console] %d won=%d clutch=%d perfect=%d ko=%d time=%d tick=%d";
                     params: TeamSide, Win, WinClutch, WinPerfect, WinKO, WinTime, GameTime }
}
"""
        for time_limit, damage_dealt, damage_taken, expected in (
            (None, 1000, 0, (0, 1, 1, 0, 11)), (None, 1000, 900, (1, 0, 1, 0, 11)),
            (None, 1000, 899, (0, 0, 1, 0, 11)), (14, 950, 900, (1, 0, 0, 1, 17)),
        ):
            def prepare(directory, scenario):
                tape = cases.prepare(directory, scenario)
                folder = (directory / cases.FIGHTER).parent
                cns = folder / "walker.cns"
                cns.write_text(cns.read_text().replace("damage = 45,0",
                    f"damage = cond(TeamSide = 1, {damage_dealt}, {damage_taken}),0"))
                fight = directory / "reference/fight.def"
                fight.write_text(fight.read_text().replace("[Round]", "[Round]\nslow.time = 0"))
                if time_limit is not None:
                    launch = directory / "reference/match.lua"
                    launch.write_text(launch.read_text().replace("setRoundTime(99 * 60)", f"setRoundTime({time_limit})"))
                return tape

            with self.subTest(time_limit=time_limit, damage_dealt=damage_dealt, damage_taken=damage_taken):
                clutch, perfect, ko, timeout, tick = expected
                self.match("trade", zss=script, prepare=prepare, round_ticks=time_limit,
                           reference_build=ROUND_REFERENCE_BUILD, console_lines=[
                    f"[trace-console] 1 won=1 clutch={clutch} perfect={perfect} ko={ko} time={timeout} tick={tick}",
                ])

    def test_win_attack_triggers_sample_the_live_targets_when_the_finish_changes(self):
        script = """
[Statedef -2]
ignoreHitPause if (Win || WinSpecial || WinHyper) && Var(55) = 0 {
    var(55) := 1;
    PrintToConsole { text: "[trace-console] %d won=%d special=%d hyper=%d ko=%d tick=%d";
                     params: TeamSide, Win, WinSpecial, WinHyper, WinKO, GameTime }
}
"""
        for kind, attribute, expected in (
            ("strike", "NA", (0, 0, 1, 11)), ("strike", "SA", (1, 0, 1, 11)),
            ("strike", "ST", (1, 0, 1, 11)), ("strike", "HA", (0, 1, 1, 11)),
            ("strike", "HT", (0, 1, 1, 11)), ("projectile", "SP", (1, 0, 1, 9)),
            ("projectile", "HP", (0, 1, 1, 9)), ("override", "HA", (0, 0, 1, 11)),
            ("timeout", "SA", (0, 0, 0, 17)),
        ):
            time_limit = 14 if kind == "timeout" else None

            def prepare(directory, scenario):
                tape = (prepare_hit_override(directory, scenario, "active") if kind == "override"
                        else cases.prepare(directory, scenario))
                cns = (directory / cases.FIGHTER).with_name("walker.cns")
                source = cns.read_text()
                if kind == "projectile":
                    source = source.replace("type = HitDef\ntrigger1 = Time = 0\nattr = S, NA",
                        "type = Projectile\ntrigger1 = Time = 0\nattr = S, NA\n"
                        "projanim = 930\nprojremovetime = 5\noffset = 30,0,0")
                    with cns.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 930]\nClsn1Default: 1\nClsn1[0] = -4,-20,12,-5\n0,0,0,0,1\n")
                source = source.replace("attr = S, NA", f"attr = S, {attribute}")
                if time_limit is None:
                    source = source.replace("damage = 45,0", "damage = 1000,0")
                else:
                    launch = directory / "reference/match.lua"
                    launch.write_text(launch.read_text().replace("setRoundTime(99 * 60)", f"setRoundTime({time_limit})"))
                cns.write_text(source)
                fight = directory / "reference/fight.def"
                fight.write_text(fight.read_text().replace("[Round]", "[Round]\nslow.time = 0"))
                return tape

            with self.subTest(kind=kind, attribute=attribute):
                special, hyper, ko, tick = expected
                self.match("near", zss=script, prepare=prepare, round_ticks=time_limit,
                           reference_build=ROUND_REFERENCE_BUILD, console_lines=[
                    f"[trace-console] 1 won=1 special={special} hyper={hyper} ko={ko} tick={tick}",
                ])

    def test_first_attack_is_visible_two_frames_after_a_zero_damage_hit_or_trade(self):
        for scenario, expected in (("near", [7, None]), ("trade", [7, 7])):
            with self.subTest(scenario=scenario):
                rows, _ = self.match(scenario, prepare=prepare_first_attack, compare_reference=True)
                for slot, first_frame in enumerate(expected):
                    observed = next((row["frame"] for row in rows if row["players"][slot]["action"] == 901), None)
                    self.assertEqual(first_frame, observed)
                if scenario == "near":
                    self.assertEqual(1000, rows[6]["players"][1]["life"])

    def test_move_countered_counts_the_attackers_contact_age_and_resets_on_state_entry(self):
        neutral = [0] * 21
        for scenario, expected in (
            ("near", [neutral, neutral]),
            ("trade", [neutral[:6] + [-1] + neutral[7:]] * 2),
            ("priority", [neutral, [0] * 6 + [-1] * 4 + [-2, -3, -4, -5] + [0] * 7]),
        ):
            with self.subTest(scenario=scenario):
                rows, _ = self.match(scenario, prepare=prepare_move_countered, compare_reference=True)
                self.assertEqual([[row["players"][slot]["position"][1] for row in rows] for slot in (0, 1)], expected)

    def test_team_combo_counts_authored_hits_and_resets_after_recovery(self):
        script = """
[Statedef -2]
ignoreHitPause if RoundState = 2 && (ComboCount != var(50) || ReceivedHits != var(51)) {
    var(50) := ComboCount;
    var(51) := ReceivedHits;
    PrintToConsole { text: "[trace-console] side %d combo %d received %d at %d";
                     params: TeamSide, ComboCount, ReceivedHits, GameTime }
}
"""
        guard_cases = from_hits("cases", HITS.parent / "guard")
        for scenario, observations in (
            ("rearmed", [(1, 2, 0, 10), (2, 0, 2, 10), (1, 5, 0, 14), (2, 0, 5, 14), (1, 0, 0, 24), (2, 0, 0, 24)]),
            ("guard", []),
            ("trade", [(1, 2, 2, 10), (2, 2, 2, 10), (1, 0, 0, 20), (2, 0, 0, 20)]),
            ("projectile", [(1, 2, 0, 8), (2, 0, 2, 8), (1, 0, 0, 18), (2, 0, 0, 18)]),
            ("reversal", [(2, 2, 0, 10), (1, 0, 2, 10)]),
            ("override", []),
        ):
            def prepare(directory, name):
                if scenario == "guard":
                    tape = guard_cases.prepare(directory, "guard")
                elif scenario == "projectile":
                    tape = prepare_hit_override_effect(directory, name, "projectile-different")
                elif scenario == "reversal":
                    tape = prepare_reversal(directory, name, "custom-state")
                elif scenario == "override":
                    tape = prepare_hit_override(directory, name, "active")
                else:
                    tape = cases.prepare(directory, scenario)
                path = (directory / cases.FIGHTER).with_name("walker.cns")
                source = path.read_text().replace("damage = 45,", "numhits = Cond(Time = 0, 2, 3)\ndamage = 45,")
                if scenario == "reversal":
                    source = source.replace("reversal.attr = SA,AA", "reversal.attr = SA,AA\nnumhits = 2")
                path.write_text(source)
                return tape

            with self.subTest(scenario=scenario):
                self.match("near", zss=script, prepare=prepare, console_lines=[
                    f"[trace-console] side {side} combo {combo} received {received} at {tick}"
                    for side, combo, received, tick in observations
                ])

    def test_received_damage_tracks_life_losses_and_originating_team_through_recovery(self):
        script = """
[Statedef -2]
ignoreHitPause if RoundState = 2 && (ReceivedDamage != var(50) || GetHitVar(TeamSide) != var(51)) {
    var(50) := ReceivedDamage;
    var(51) := GetHitVar(TeamSide);
    PrintToConsole { text: "[trace-console] side %d damage %d source %d at %d";
                     params: TeamSide, ReceivedDamage, GetHitVar(TeamSide), GameTime }
}
"""
        guard_cases = from_hits("cases", HITS.parent / "guard")
        for scenario, observations in (
            ("rearmed", [(2, 0, 1, 10), (2, 45, 1, 11), (2, 90, 1, 15), (2, 0, 1, 24)]),
            ("guard", [(2, 0, 1, 10)]),
            ("trade", [(1, 0, 2, 10), (2, 0, 1, 10), (1, 45, 2, 11), (2, 45, 1, 11), (1, 0, 2, 20), (2, 0, 1, 20)]),
            ("projectile", [(2, 0, 1, 8), (2, 45, 1, 9), (2, 0, 1, 18)]),
            ("target-add", [(2, 0, 1, 10), (2, 45, 1, 11), (2, 60, 1, 13), (2, 0, 1, 20)]),
            ("fall-damage", [(2, 0, 1, 10), (2, 45, 1, 11), (2, 115, 1, 16)]),
        ):
            def prepare(directory, name):
                if scenario == "guard":
                    return guard_cases.prepare(directory, scenario)
                if scenario == "projectile":
                    return prepare_hit_override_effect(directory, name, "projectile-different")
                if scenario == "fall-damage":
                    tape = prepare_hit_envshake(directory, name)
                    cns = (directory / cases.FIGHTER).with_name("walker.cns")
                    cns.write_text(cns.read_text().replace("fall = 1\n", "fall = 1\nfall.damage = 70\n", 1) + """
[State 5100, apply fall damage]
type = HitFallDamage
trigger1 = 1
""")
                    return tape
                tape = cases.prepare(directory, name if scenario == "target-add" else scenario)
                if scenario == "target-add":
                    cns = (directory / cases.FIGHTER).with_name("walker.cns")
                    cns.write_text(cns.read_text().replace("[State 200, release]", """
[State 200, add damage to the hit target]
type = TargetLifeAdd
trigger1 = Time = 3
absolute = 1
value = -15

[State 200, heal the hit target without reducing its damage counter]
type = TargetLifeAdd
trigger1 = Time = 4
absolute = 1
value = 5

[State 200, release]"""))
                return tape

            with self.subTest(scenario=scenario):
                self.match("near", zss=script, prepare=prepare, console_lines=[
                    f"[trace-console] side {side} damage {damage} source {source} at {tick}"
                    for side, damage, source, tick in [(1, 0, -1, 4), (2, 0, -1, 4), *observations]
                ])

    def test_move_hit_var_frame_is_visible_to_both_scripts_after_a_contact(self):
        for scenario, flags in (("near", [-1, -2]), ("outside", [0, 0]), ("reversal", [-3, -3])):
            with self.subTest(scenario=scenario):
                def prepare(game, name):
                    tape = (prepare_reversal(game, name, "custom-state") if scenario == "reversal"
                            else cases.prepare(game, name))
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = contact.zss"))
                    fighter.with_name("contact.zss").write_text("""[Statedef -4]
ignoreHitPause if RoundState = 2 {
    PosSet { y: -MoveHitVar(frame) - 2 * (P2, MoveHitVar(frame)) }
}
""")
                    return tape

                rows, _ = self.match("near" if scenario == "reversal" else scenario, prepare=prepare,
                                     compare_reference=True)
                observed = [[p["position"][1] for p in row["players"]] for row in rows]
                self.assertEqual(observed, [[0, 0]] * 6 + [flags] + [[0, 0]] * 14)

    def test_get_hit_var_frame_tracks_reacting_contacts_including_projectiles(self):
        for kind, next_frame in (("hit", 6), ("guard", 6), ("no-reaction", None),
                                 ("reversal", None), ("projectile", 4)):
            with self.subTest(kind=kind):
                def prepare(game, name):
                    if kind == "guard":
                        tape = from_hits("cases", HITS.parent / "guard").prepare(game, kind)
                    elif kind == "reversal":
                        tape = prepare_reversal(game, name, "custom-state")
                    elif kind == "projectile":
                        tape = prepare_hit_override_effect(game, name, "projectile-different")
                    else:
                        tape = cases.prepare(game, name)
                    if kind == "no-reaction":
                        script = (game / cases.FIGHTER).with_name("walker.cns")
                        script.write_text(script.read_text().replace("ground.type = High", "ground.type = None", 1))
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True, zss="""[Statedef -4]
ignoreHitPause if RoundState = 2 {
    PosSet { y: -GetHitVar(frame) - 2 * (P2, GetHitVar(frame)) }
}
""")
                self.assertTrue(any(row["contacts"] for row in details))
                for row in rows:
                    self.assertEqual([p["position"][1] for p in row["players"]],
                                     [-2, -1] if row["frame"] == next_frame else [0, 0])

    def test_input_time_reads_signed_input_ages_and_distinguishes_direction_from_button(self):
        for scenario, back, forward in (("near", 4, 8), ("mirror", 8, 4)):
            with self.subTest(scenario=scenario):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0], [64 | 2 | back, 0], [64 | 2 | back, 0], [0, 0],
                                      [2048 | forward, 0], [2048 | forward, 0], [0, 0]]
                    return tape

                rows, _ = self.match(scenario, prepare=prepare, compare_reference=True, zss="""[Statedef -4]
if RoundState = 2 {
    if TeamSide = 1 {
        PosSet { y: -(InputTime(c) = 2) - 2 * (InputTime(D) = 1) - 4 * (InputTime(d) = 1)
            - 8 * (InputTime(B) = 2) - 16 * (InputTime(c) = -1) - 32 * (InputTime(F) = 1 && InputTime(N) < 0) }
    } else {
        PosSet { y: -((P2, InputTime(c)) = 2) - 2 * ((P2, InputTime(L)) = 2) }
    }
}
""")
                observed = [[p["position"][1] for p in row["players"]] for row in rows]
                self.assertEqual(observed, [[0, 0], [-2, 0], [-9, -3 if back == 4 else -1],
                                            [-16, 0], [-36, 0], [0, -2 if forward == 4 else 0], [0, 0]])

    def test_no_input_clears_command_history_from_the_next_tick_without_affecting_the_opponent(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0], [4096, 4096], [4096, 4096], [4096, 4096], [4096, 4096], [0, 0]]
            fighter = (game / cases.FIGHTER).parent
            with (fighter / "walker.cmd").open("a") as commands:
                commands.write('\n[Command]\nname = "watched"\ncommand = w\ntime = 1\nbuffer.time = 5\n')
            return tape

        self.match("near", prepare=prepare, zss="""[Statedef -4]
if RoundState = 2 && TeamSide = 1 {
    if var(52) = [1,2] { AssertSpecial { flag: NoInput } }
    PrintToConsole { text: "[trace-console] noinput %d %d %d %d";
        params: var(52), InputTime(w), Command = "watched", (P2, InputTime(w)) }
    var(52) := var(52) + 1;
}
""", console_lines=[
            "[trace-console] noinput 0 -5 0 -5",
            "[trace-console] noinput 1 1 1 1",
            "[trace-console] noinput 2 0 0 2",
            "[trace-console] noinput 3 0 0 3",
            "[trace-console] noinput 4 1 1 4",
            "[trace-console] noinput 5 -1 1 -1",
        ])

    def test_zss_switch_uses_original_case_order_default_and_expression_side_effects(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = switch.zss"))
            definition.with_name("switch.zss").write_text("""
[Statedef +1]
if RoundState = 2 && TeamSide = 1 {
    Var(51) := 0;
    Var(54) := 0;
    switch 2 {
        case 1:
            Var(50) := 99;
        default:
            Var(50) := 90;
        case 2:
            switch 2 {
                case 1; 2:
                    Var(50) := 12;
                default:
                    Var(50) := 80;
            }
        case 2:
            Var(50) := 98;
    }
    switch (Var(51) := Var(51) + 1) {
        case 0; 2:
            Var(52) := 42;
        case 3:
            Var(52) := 98;
    }
    switch 1 {
        case 1:
        default:
            Var(53) := 80;
    }
    switch 9 {
        case 1:
            Var(53) := 81;
    }
    for i = 1; 3; 1 {
        switch $i {
            case 2:
                break;
            default:
                Var(54) := Var(54) + 1;
        }
    }
    switch (Var(56) := Var(56) + 1) {
        default:
            Var(55) := 33;
    }
    switch 2 {
        case (Var(57) := 1); 2:
            Var(52) := Var(52) + 1;
    }
    DisplayToClipboard { text: "%d %d %d %d %d %d %d %d";
        params: Var(50), Var(51), Var(52), Var(53), Var(54), Var(55), Var(56), Var(57) }
}
""")
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual([row["player1"]["debug_clipboard"] for row in details], [["12 2 43 0 1 33 0 1"]] * 4)

    def test_zss_while_rechecks_condition_and_stops_at_the_upstream_limit(self):
        self.match("near", console_lines=["[trace-console] while 5 8 2500"], zss="""[Statedef -4]
if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    while (var(50) := var(50) + 1) < 5 {
        if var(50) = 2 { continue; }
        for i = 0; 2 {
            if $i = 1 { break; }
            var(51) := var(51) + var(50);
        }
    }
    while 0 { var(51) := 99; }
    while 1 { var(52) := var(52) + 1; }
    PrintToConsole { text: "[trace-console] while %d %d %d"; params: var(50), var(51), var(52) }
}
""")

    def test_zss_for_loop_keeps_original_bounds_control_variables_and_control_flow(self):
        rows, _ = self.match("near", zss="""[Statedef -4]
if TeamSide = 1 && RoundState = 2 {
    let total = 0;
    for i = 1; 5 {
        if $i = 2 { continue; }
        if $i = 5 { break; }
        let total = $total + $i;
    }
    for j = 4; 0; -2 {
        let total = $total + $j;
    }
    for 0; 0 {
        let total = $total + 1;
    }
    for empty = 2; 1 {
        let total = 99;
    }
    for step = 1; 5 {
        let step = $step + 2;
        let total = $total + $step;
    }
    for fixed = 1; 0; 0 {
        let total = $total + $fixed;
        break;
    }
    PosSet { y: -($total + ($i - 5) * 10 + $j * 10 + ($step - 6) * 10 + ($empty - 2) * 10) }
}
""")
        self.assertTrue(all(row["players"][0]["position"][1] == -25 for row in rows))
        self.assertTrue(all(row["players"][1]["position"][1] == 0 for row in rows))

    def test_velocity_controllers_redirect_in_the_callers_coordinate_space(self):
        for scenario, scale in (("near", 1), ("priority", 2)):
            with self.subTest(scenario=scenario):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 8
                    if name == "priority":
                        other = game / "chars/second/reference-walker.def"
                        other.write_text(other.read_text().replace("320,240", "640,480"))
                    return tape

                _, details = self.match(scenario, prepare=prepare, zss="""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && Time = 4 {
    VelSet { redirectID: -10000; x: map(skipped) := 20 }
    VelSet { redirectID: P2, ID; x: 2; y: -2; z: 3 }
    VelAdd { redirectID: P2, ID; x: 1 + map(skipped); y: -1; z: 1 }
    VelMul { redirectID: P2, ID; x: 2; y: .5; z: 2 }
}
""")
                original_velocity = {"x": 6 * scale, "y": -1.5 * scale, "z": 8 * scale}
                self.assertTrue(any(frame["player2"]["velocity"] == original_velocity for frame in details))
                self.assertTrue(all(frame["player1"]["velocity"]["x"] == 0 for frame in details))

    def test_no_stand_blocks_the_crouch_release_until_the_assertion_expires(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[2 if frame in (1, 2) else 0, 0] for frame in range(7)]
            return tape

        rows, _ = self.match("near", prepare=prepare, zss="""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && StateNo = 10 && Time < 2 {
    AssertSpecial { flag: NoWalk; flag4: NoAirJump; flag8: NoStand }
}

[Statedef 10; type: C; movetype: I; physics: N; anim: 0; ctrl: 1;]
[Statedef 12; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
""")
        self.assertEqual([row["players"][0]["state"] for row in rows], [0, 10, 10, 10, 12, 12, 12])

    def test_post_state_runs_after_the_current_state_and_applies_its_transition_that_tick(self):
        for language in ("zss", "cns"):
            with self.subTest(language=language):
                states = """[Statedef -3]
if RoundState = 2 && TeamSide = 1 && StateNo = 0 && Time = 4 {
    ChangeState { value: 210 }
}

[Statedef 210; type: S; movetype: I; physics: N; ctrl: 0;]
MapSet { map: "post"; value: 2 }

[Statedef 211; type: S; movetype: I; physics: N; ctrl: 0;]
VelSet { x: 3 }
"""
                post = """[Statedef +1]
if StateNo = 210 && map(post) = 2 {
    ChangeState { value: 211 }
}
"""
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 9
                    if language == "cns":
                        with (game / cases.FIGHTER).with_name("walker.cns").open("a") as script:
                            script.write("""
[Statedef +1]
[State +1, check the current state output]
type = ChangeState
trigger1 = StateNo = 210 && map(post) = 2
value = 211
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, zss=states + (post if language == "zss" else ""))
                self.assertNotIn(210, [row["players"][0]["state"] for row in rows])
                frame = next(row for row in rows if row["players"][0]["state"] == 211)
                self.assertEqual(frame["players"][0]["position"][0], -15)

    def test_float_cast_preserves_original_precision_and_the_callers_argument_context(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            return tape

        rows, _ = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && Float(Life) / 2000 = .5 &&
   (P2, Float(TeamSide)) = 1 && Float(16777217) = 16777216 && Float(Target, ID) = 0 {
    PosSet { y: -3 }
}
""")
        self.assertTrue(all(row["players"][0]["position"][1] == -3 for row in rows))

    def test_resolution_constants_use_the_authored_width_and_borrowed_state_owner(self):
        own, _ = self.match("priority", prepare=lambda game, _: prepare_resolution_constants(game, False),
                            compare_reference=True)
        self.assertEqual([-6.3308597, -3.1654298, -1.5827149, -1.0551432],
                         [frame["players"][0]["position"][1] for frame in own[:4]])
        self.assertEqual([-9.5, -4.75, -2.375, -1.5833334],
                         [frame["players"][1]["position"][1] for frame in own[:4]])
        borrowed, _ = self.match("priority", prepare=lambda game, _: prepare_resolution_constants(game, True),
                                 compare_reference=True)
        self.assertTrue(any(f["players"][1]["state"] == 823 and f["players"][1]["position"][1] == -2.375
                            for f in borrowed))

    def test_make_dust_uses_fightfx_and_each_fighters_spacing(self):
        _, details = self.match("near", prepare=lambda game, _: prepare_make_dust(game))
        spawned = [(row["tick"], f["owner_slot"], f["position"], f["facing"]) for row in details
                   for f in row["explods"] if f["age"] == 0]
        self.assertEqual(spawned, [
            (4, 1, {"x": -15, "y": -5, "z": 0}, 1),
            (5, 2, {"x": 12, "y": -2, "z": 0}, -1),
            (8, 1, {"x": -15, "y": -5, "z": 0}, 1),
            (9, 1, {"x": -18, "y": 0, "z": 0}, 1),
        ])
        self.assertTrue(all(f["action"] == 120 and f["fight_effects"] and f["id"] == -1 and
                            f["priority"] == 2**31 - 1 and f["layer"] == 0
                            for row in details for f in row["explods"]))
        self.assertFalse(details[-1]["explods"])

    def test_game_make_anim_creates_counted_owner_effects_with_original_layers_and_random(self):
        rows, details = self.match("priority", prepare=prepare_game_make_anim, compare_reference=True)
        self.assertEqual([p["action"] for p in rows[1]["players"]], [901, 901])
        spawned = [effect for row in details for effect in row["explods"] if effect["age"] == 0]
        self.assertEqual([(e["owner_slot"], e["id"], e["action"], e["fight_effects"], e["layer"], e["facing"], e["priority"])
                          for e in spawned],
                         [(1, 0, 60, True, 1, 1, -2**31), (2, 0, 930, False, 0, -1, -2**31)])
        self.assertEqual(spawned[0]["position"], {"x": -14.975488, "y": -2, "z": 0})
        self.assertEqual(spawned[1]["position"], {"x": 28, "y": -4, "z": 0})
        self.assertFalse(details[-1]["explods"])

    def test_modify_explod_preserves_instances_and_applies_authored_axes_on_the_same_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 7
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("[Info]", "[Info]\nikemenversion = 1.0.0"))
            animation = fighter.with_name("walker.air")
            with animation.open("a") as out:
                out.write("\n[Begin Action 901]\n0,0,0,0,1\n0,0,0,0,-1\n"
                          "[Begin Action 902]\n0,0,0,0,2\n0,0,0,0,-1\n")
            return tape

        _, details = self.match("near", prepare=prepare, zss="""[Statedef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 72; anim: 901; postype: p1; pos: 4,-11; scale: 1.5,.5; removetime: 5 }
        Explod { id: 62; anim: 901; postype: p1; pos: 6,-13; scale: 1,1; removetime: 5 }
        Explod { id: 72; anim: 901; postype: p1; pos: 8,-15; scale: 2,.75; removetime: 5 }
    }
    if var(55) = 2 && TeamSide = 1 {
        ModifyExplod { id: 72; index: 1; pos: 14; angle: 90; sprpriority: 4; scale: 3;
                       trans: AddAlpha; alpha: 192,64; anim: 902 }
    }
    if var(55) = 3 && TeamSide = 2 {
        ModifyExplod { index: 0; postype: p1; pos: 9,-23; angle: 45 }
    }
    if var(55) = 4 && TeamSide = 1 {
        ModifyExplod { id: 72; index: -2; sprpriority: -8 }
        ModifyExplod { index: 20; pos: 61,12; angle: 10 }
    }
    if var(55) = 5 && TeamSide = 1 {
        ModifyExplod { id: 62; anim: 999 }
    }
}
""")
        first, updated, rebound, group, invalidated, expired, _ = [row["explods"] for row in details]
        self.assertEqual([(1, 72), (1, 62), (1, 72), (2, 72), (2, 62), (2, 72)],
                         [(e["owner_slot"], e["id"]) for e in first])
        self.assertEqual([(e["owner_slot"], e["instance"], e["spawn_tick"]) for e in first],
                         [(e["owner_slot"], e["instance"], e["spawn_tick"]) for e in updated])
        effect = updated[2]
        self.assertEqual((1, 902, 0, 90, 4), (effect["age"], effect["action"], effect["presented"]["element_index"],
                                              effect["angle"], effect["priority"]))
        self.assertEqual({"x": 3, "y": .75, "z": 1}, effect["scale"])
        self.assertEqual({"x": -4, "y": -15, "z": 0}, effect["position"])
        self.assertEqual((192, 64), (effect["transparency"]["source_alpha"], effect["transparency"]["destination_alpha"]))
        for unchanged in [0, 1, 3, 4, 5]:
            self.assertEqual((0, 901), (updated[unchanged]["priority"], updated[unchanged]["action"]))
            self.assertEqual(first[unchanged]["position"], updated[unchanged]["position"])
        self.assertEqual((45, {"x": 9, "y": -23, "z": 0}), (rebound[3]["angle"], rebound[3]["position"]))
        self.assertEqual(1, group[2]["presented"]["element_index"])
        self.assertEqual([-8, 0, -8, 0, 0, 0], [e["priority"] for e in group])
        self.assertEqual([(1, 72), (1, 72), (2, 72), (2, 62), (2, 72)],
                         [(e["owner_slot"], e["id"]) for e in invalidated])
        self.assertFalse(expired)

    def test_modify_explod_resolves_screen_edges_per_owner_and_instance(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            return tape

        _, details = self.match("near", prepare=prepare, capture_clipboard=True, zss="""[Statedef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 80; anim: 0; postype: none; space: screen; pos: 10,11; bindtime: 0; removetime: -1 }
        Explod { id: 80; anim: 0; postype: none; space: screen; pos: 15,16; bindtime: 0; removetime: -1 }
    }
    if var(55) = 2 { ModifyExplod { id: 80; index: 1; postype: front; pos: 3,7 } }
    if var(55) = 3 { ModifyExplod { id: 80; index: 1; postype: back; pos: 3,7 } }
    if var(55) = 4 { ModifyExplod { id: 80; index: 1; postype: right; pos: 3,7 } }
    if var(55) = 5 { ModifyExplod { id: 80; index: 1; postype: left; pos: 3,7 } }
    DisplayToClipboard { text: "%g %g"; params: ExplodVar(80,0,pos x), ExplodVar(80,1,pos x) }
}
""")
        for row, expected in zip(details, [(15, 15), (323, 3), (3, 317), (323, 323), (3, 3)], strict=True):
            for slot, changed_x in enumerate(expected, 1):
                first, changed = [e for e in row["explods"] if e["owner_slot"] == slot and e["id"] == 80]
                self.assertEqual((10, 11), (first["position"]["x"], first["position"]["y"]))
                self.assertEqual(changed_x, changed["position"]["x"])
                self.assertEqual([f"-150 {changed_x - 160}"], row[f"player{slot}"]["debug_clipboard"])

    def test_explod_bind_time_and_removal_follow_the_redirected_owner(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] bound 6 6 -1 -1",
            "[trace-console] remaining 1 5 2",
            "[trace-console] release 0 0 -1",
        ], zss="""[Statedef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 80; anim: 0; postype: p1; bindtime: -1; removetime: -1 }
        Explod { id: 80; anim: 0; postype: p1; bindtime: -1; removetime: -1 }
        Explod { id: 81; anim: 0; postype: p1; bindtime: -1; removetime: -1 }
    }
    if TeamSide = 2 && var(55) = 2 {
        ExplodBindTime { redirectid: (Player(1),ID); id: 80; value: 6 }
        PrintToConsole { text: "[trace-console] bound %d %d %d %d";
            params: (Player(1),ExplodVar(80,0,bindtime)), (Player(1),ExplodVar(80,1,bindtime)),
                    (Player(1),ExplodVar(81,0,bindtime)), ExplodVar(80,0,bindtime) }
    }
    if TeamSide = 2 && var(55) = 3 {
        RemoveExplod { redirectid: (Player(1),ID); id: 80; index: 1 }
        PrintToConsole { text: "[trace-console] remaining %d %d %d";
            params: (Player(1),NumExplod(80)), (Player(1),ExplodVar(80,0,bindtime)), NumExplod(80) }
    }
    if TeamSide = 2 && var(55) = 4 {
        ExplodBindTime { redirectid: (Player(1),ID) }
        PrintToConsole { text: "[trace-console] release %d %d %d";
            params: (Player(1),ExplodVar(80,0,bindtime)), (Player(1),ExplodVar(81,0,bindtime)), ExplodVar(80,0,bindtime) }
    }
}
""")

    def test_modify_explod_motion_keeps_unspecified_axes_and_applies_legacy_postype_rules(self):
        # Go samples ExplodVar(pos) in the next -2 state, so skip the spawn-time read.
        expected = {
            True: [(8,-12,2), (10,-15,3), (14,-17,6), (17,-21,11),
                   (15,-21,18), (15,-21,18), (15,-21,18), (15,-21,18)],
            False: [(8,-12,2), (10,-15,3), (13,-17,6), (17,-18,11),
                    (22,-18,18), (28,-17,27), (35,-15,38), (43,-12,51)],
        }

        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            if modern:
                fighter = game / cases.FIGHTER
                fighter.write_text(fighter.read_text().replace(
                    "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0.0"))
            return tape

        for modern, positions in expected.items():
            with self.subTest(modern=modern):
                _, details = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 80; anim: 0; space: stage; postype: none; pos: 8,-12,2;
                 vel: 2,-3,1; accel: 1,1,2; bindtime: 0; removetime: -1 }
        Explod { id: 81; anim: 0; space: stage; postype: none; pos: -8,-17,0;
                 vel: -2,0,0; bindtime: 0; removetime: -1 }
    }
    if var(55) = 2 {
        ModifyExplod { id: 80; vel: 4; accel: -1,-2 }
    }
    if var(55) = 4 { ModifyExplod { id: 80; velocity: -2,0; accel: 0 } }
    if var(55) = 5 { ModifyExplod { id: 80; vel: 0,0,0; accel: 0,0,0 } }
}
""")
                effects = [{effect["id"]: effect["position"] for effect in row["explods"]} for row in details]
                self.assertEqual(positions, [tuple(frame[80][axis] for axis in "xyz") for frame in effects])
                self.assertEqual([-8,-10,-12,-14,-16,-18,-20,-22], [frame[81]["x"] for frame in effects])

    def test_explod_bindid_follows_changes_and_expires_without_changing_facing(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace(
                "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0.0"))
            return tape

        _, details = self.match("near", prepare=prepare, zss="""[Statedef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if TeamSide = 1 {
        PosSet { x: -80 - var(55) * 2 }
        if var(55) = 1 {
            Explod { id: 80; anim: 0; space: stage; pos: 4,-9; vel: 2,0;
                     bindtime: 3; bindid: (Player(2),ID); removetime: -1 }
            Explod { id: 81; anim: 0; space: stage; postype: p1; pos: 6,-13; vel: 2,0;
                     bindtime: -1; bindid: (Player(2),ID); removetime: -1 }
        }
        if var(55) = 2 { ModifyExplod { id: 81; bindid: (Player(2),ID) } }
        if var(55) = 4 { ModifyExplod { id: 81; bindid: -2 } }
        if var(55) = 6 { ModifyExplod { id: 81; bindid: -1 } }
    } else {
        PosSet { x: 80 + var(55) * 4 }
    }
}
""")
        # Pinned Go ExplodVar observes the previous presented position in the next -2 state.
        self.assertEqual([(88, -76), (92, 94), (96, 98), (98, 98),
                          (100, 98), (102, -86), (104, -88), (106, -90)],
                         [tuple(effect["position"]["x"] for effect in row["explods"]) for row in details])
        self.assertTrue(all([(80, 1, 1), (81, 1, 1)] ==
                            [(effect["id"], effect["owner_slot"], effect["facing"]) for effect in row["explods"]]
                            for row in details))

    def test_explod_var_reads_the_owned_instance_on_the_controller_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace(
                "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0.0"))
            with fighter.with_name("walker.air").open("a") as air:
                air.write("""
[Begin Action 900]
0,0,0,0,2
0,0,0,0,2
0,0,0,0,-1

[Begin Action 901]
0,0,0,0,-1

[Begin Action 902]
0,0,0,0,-1
""")
            return tape

        # From the pinned Go script console, before the first effect advances each tick.
        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] status 1 : 900,1,0,1,0,15.00,901,0",
            "[trace-console] motion 2.00,-20.00,6.00 ; 3.00,2.00,-1.00 ; 1.00,0.50,0.00 ; 0.50,1.00,1.00",
            "[trace-console] status 2 : 900,1,1,2,1,15.00,901,902",
            "[trace-console] motion 2.00,-20.00,6.00 ; 2.50,2.50,-1.00 ; 1.00,0.50,0.00 ; 0.50,1.00,1.00",
            "[trace-console] parameters 88,-2,0,-1,0,-1,8,3,-1,2.00,3.00",
            "[trace-console] absent 0,0,0.00",
            "[trace-console] status 3 : 900,2,0,3,2,15.00,900,902",
            "[trace-console] motion 5.00,-18.00,5.00 ; 2.25,3.00,-1.00 ; 1.00,0.50,0.00 ; 0.50,1.00,1.00",
            "[trace-console] modified 900,1,-8.00,-25.00",
            "[trace-console] status 4 : 900,1,1,2,3,-25.00,0,902",
            "[trace-console] motion 5.00,-7.00,0.00 ; 0.00,1.00,0.00 ; 0.00,0.00,0.00 ; 1.00,1.00,1.00",
            "[trace-console] status 5 : 900,2,0,3,4,-25.00,0,902",
            "[trace-console] motion 5.00,-6.00,0.00 ; 0.00,1.00,0.00 ; 0.00,0.00,0.00 ; 1.00,1.00,1.00",
        ], zss="""[Statedef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        if TeamSide = 1 {
            var(44) := 88;
            Explod { id: 88; anim: 900; space: stage; pos: 2,-20,6; vel: 3,2,-1; accel: 1,0.5,0;
                     friction: 0.5,1,1; bindtime: 0; scale: 2,3; removetime: -1; facing: -1;
                     layerNo: -1; sprPriority: 8; pauseMoveTime: 3; ignoreHitPause: 0; angle: 15 }
            Explod { id: 88; anim: 901; space: stage; pos: 0,-10; vel: 0,1; bindtime: 0; removetime: -1 }
        } else {
            var(44) := 99;
            Explod { id: 88; anim: 902; bindtime: 0; removetime: -1 }
        }
    }
    if TeamSide = 1 {
        if var(55) = 3 { ModifyExplod { id: 88; index: 1; anim: 900; angle: -25; pos: 5,-9 } }
        if var(55) = 4 { RemoveExplod { id: 88; index: 0 } }
        PrintToConsole { text: "[trace-console] status %d : %d,%d,%d,%d,%d,%.2f,%d,%d";
            params: var(55), ExplodVar(88, 0, anim), ExplodVar(88, 0, animElem), ExplodVar(88, 0, animElemTime),
                ExplodVar(88, 0, animTime), ExplodVar(88, 0, time), ExplodVar(88, 0, angle),
                ExplodVar(88, 1, anim), (Player(2),ExplodVar(var(44), 0, anim)) }
        PrintToConsole { text: "[trace-console] motion %.2f,%.2f,%.2f ; %.2f,%.2f,%.2f ; %.2f,%.2f,%.2f ; %.2f,%.2f,%.2f";
            params: ExplodVar(88, 0, pos x), ExplodVar(88, 0, pos y), ExplodVar(88, 0, pos z),
                ExplodVar(88, 0, vel x), ExplodVar(88, 0, vel y), ExplodVar(88, 0, vel z),
                ExplodVar(88, 0, accel x), ExplodVar(88, 0, accel y), ExplodVar(88, 0, accel z),
                ExplodVar(88, 0, friction x), ExplodVar(88, 0, friction y), ExplodVar(88, 0, friction z) }
        if var(55) = 2 {
            PrintToConsole { text: "[trace-console] parameters %d,%d,%d,%d,%d,%d,%d,%d,%d,%.2f,%.2f";
                params: ExplodVar(-1,0,id), ExplodVar(88,0,bindid), ExplodVar(88,0,bindtime), ExplodVar(88,0,facing),
                    ifElse(ExplodVar(88,0,ignoreHitPause),1,0), ExplodVar(88,0,layerNo), ExplodVar(88,0,sprPriority),
                    ExplodVar(88,0,pauseMoveTime), ExplodVar(88,0,removeTime), ExplodVar(88,0,scale x), ExplodVar(88,0,scale y) }
            PrintToConsole { text: "[trace-console] absent %d,%d,%.2f";
                params: ExplodVar(900,0,anim), ExplodVar(88,-1,anim), ExplodVar(900,0,pos y) }
        }
        if var(55) = 3 {
            PrintToConsole { text: "[trace-console] modified %d,%d,%.2f,%.2f";
                params: ExplodVar(88,1,anim), ExplodVar(88,1,animElem), ExplodVar(88,1,pos y), ExplodVar(88,1,angle) }
        }
    }
}
""")

    def test_explod_var_reads_screen_positions_from_the_original_center_origin(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace(
                "mugenversion = 1.0", "mugenversion = 1.1\nikemenversion = 1.0.0"))
            with fighter.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] screen 1 -155.00 10.00 | -13.00 220.00 | -13.00 220.00",
            "[trace-console] screen 2 -155.00 10.00 | -31.00 220.00 | -13.00 220.00",
            "[trace-console] screen 3 -153.00 11.00 | -31.00 220.00 | -11.00 221.00",
            "[trace-console] screen 4 -151.00 12.00 | -31.00 220.00 | -9.00 222.00",
            "[trace-console] screen 5 -149.00 13.00 | -31.00 220.00 | -7.00 223.00",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 81; anim: 901; space: screen; postype: none; pos: 5,10; vel: 2,1; bindtime: 0; removetime: -1 }
        Explod { id: 82; anim: 901; space: screen; postype: p1; pos: 5,10; vel: 2,1; bindtime: -1; removetime: -1 }
        Explod { id: 83; anim: 901; space: screen; postype: p1; pos: 5,10; vel: 2,1; bindtime: 0; removetime: -1 }
    }
    PrintToConsole { text: "[trace-console] screen %d %.2f %.2f | %.2f %.2f | %.2f %.2f";
      params: var(55), ExplodVar(81,0,pos x), ExplodVar(81,0,pos y),
      ExplodVar(82,0,pos x), ExplodVar(82,0,pos y), ExplodVar(83,0,pos x), ExplodVar(83,0,pos y) }
}
""")

    def test_named_fight_fx_selects_the_authored_animation_and_sound_bank(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("[Info]", "[Info]\nikemenversion = 1.0.0"))
            reference = game / "reference"
            config = reference / "config.ini"
            config.write_text(config.read_text().replace("Fx =\n", "Fx = go.def\n"))
            fight = reference / "fight.def"
            fight.write_text(fight.read_text().replace("[Files]", "[Files]\nfx1 = goo.def", 1))
            (reference / "effect.sff").write_bytes(fighter.with_name("walker.sff").read_bytes())

            for prefix, scale, width, offset, samples in (("go", 3, 640, 4, 1200), ("goo", 2, 320, 8, 1800)):
                (reference / f"{prefix}.def").write_text(
                    f"[Info]\nprefix = {prefix.upper()}\nfx.scale = {scale}\nlocalcoord = {width},240\n"
                    f"[Files]\nair = {prefix}.air\nsff = effect.sff\nsnd = {prefix}.snd\n")
                (reference / f"{prefix}.air").write_text(f"[Begin Action 900]\n0,0,{offset},0,-1\n")
                pcm = io.BytesIO()
                with wave.open(pcm, "wb") as audio:
                    audio.setparams((1, 1, 6000, 0, "NONE", "not compressed"))
                    audio.writeframes(bytes([128, 160, 128, 96]) * (samples // 4))
                waveform = pcm.getvalue()
                header = b"ElecbyteSnd\0" + struct.pack("<HHIIIIii", 4, 0, 1, 24, 0, len(waveform), 3, 0)
                (reference / f"{prefix}.snd").write_bytes(header + waveform)
            return tape

        _, frames = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 73; anim: Go 900; postype: p1; removetime: -1 }
        Explod { id: 74; anim: GOO900; postype: p1; removetime: -1 }
        PlaySnd { value: go 3,0; channel: 1 }
        PlaySnd { value: Goo 3,0; channel: 2 }
    }
    if var(55) = 2 {
        let action = 900;
        ModifyExplod { id: 73; anim: Goo$action }
    }
    if NumExplod = 2 && SoundVar(1, isplaying) && SoundVar(2, isplaying) {
        PosSet { y: -5 }
    }
}
""")
        first, changed = frames[:2]
        self.assertEqual([("go", 1.5, 4), ("goo", 2, 8)], [
            (effect["effect_library"], effect["scale"]["x"], effect["presented"]["element"]["offset_x"])
            for effect in first["explods"]])
        self.assertEqual([(1, "go"), (2, "goo")],
                         [(event["channel"], event["effect_library"]) for event in first["sound_events"]])
        self.assertEqual([1200, 1800], [channel["samples"] for channel in first["player1"]["sound_channels"]])
        self.assertEqual([("goo", 2), ("goo", 2)], [
            (effect["effect_library"], effect["scale"]["x"]) for effect in changed["explods"]])

    def test_explod_random_uses_pinned_draw_order_and_one_offset_per_modified_axis(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("[Info]", "[Info]\nikemenversion = 1.0.0"))
            with fighter.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 900]\n0,0,0,0,-1\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, frames = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 70; anim: 900 + random % 2; postype: p1; pos: 10,-30;
                 random: 8 + random % 4, 4, 0; scale: 1 + random % 2, 1; removetime: -1 }
        Explod { id: 70; anim: 900; postype: p1; pos: 14,-25; removetime: -1 }
    }
    if var(55) = 2 {
        ModifyExplod { id: 70; random: -10,6 }
    }
    if var(55) = 3 {
        Explod { id: 71; anim: -1; random: 2,0; angle: random }
    }
    PosSet { y: -(random % 100) }
}
""")
        first = frames[0]["explods"][0]
        self.assertEqual((901, 1), (first["action"], first["scale"]["x"]))
        # ExplodVar observations from the pinned executable, in the first two draw frames.
        expected = [[(-3.0591192, -64.44413), (-4, -60)],
                    [(-3.5698528, -62.109615), (-4.5107327, -57.665485)]]
        self.assertEqual(expected, [[(effect["position"]["x"], effect["position"]["y"])
                                     for effect in frame["explods"]] for frame in frames[:2]])
        self.assertNotIn(71, [effect["id"] for frame in frames for effect in frame["explods"]])
        self.assertEqual([-35, -64, -69, -60, -55], [row["players"][0]["position"][1] for row in rows])

    def test_explod_remove_on_get_hit_expires_on_the_contact_tick_and_survives_guard(self):
        def prepare(game, name):
            tape = (from_hits("cases", HITS.parent / "guard").prepare(game, "guard") if guarded
                    else cases.prepare(game, name))
            tape["inputs"] = tape["inputs"][:12]
            return tape

        for guarded in (False, True):
            with self.subTest(guarded=guarded):
                _, frames = self.match("near", prepare=prepare, zss="""[Statedef -3]
if RoundState = 2 && TeamSide = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Explod { id: 72; anim: 0; postype: p1; removetime: -1; removeongethit: 1 }
        Explod { id: 73; anim: 0; postype: p1; removetime: -1; removeongethit: 1 }
        Explod { id: 74; anim: 0; postype: p1; removetime: -1 }
    }
    if var(55) = 2 {
        ModifyExplod { id: 73; removeongethit: 0 }
        ModifyExplod { id: 74; removeongethit: 1 }
    }
    if NumExplod(73) = 1 && NumExplod(72) = 0 {
        PosSet { y: -2 }
    }
}
""")
                contact = next(i for i, frame in enumerate(frames) if frame["contacts"])
                self.assertEqual(guarded, frames[contact]["contacts"][0]["guarded"])
                self.assertEqual([72, 73, 74], [effect["id"] for effect in frames[contact - 1]["explods"]])
                expected = [72, 73, 74] if guarded else [73]
                self.assertEqual(expected, [effect["id"] for effect in frames[contact]["explods"]])

    def test_background_palette_global_clock_continues_while_indexed_layers_pause(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 7
            stage = game / "stages/reference-flat.def"
            with stage.open("a") as definition:
                definition.write("""
[BG first]
type = normal
id = 6

[BG second]
type = dummy
id = 6

[BG third]
type = normal
id = 6
""")
            return tape

        rows, frames = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    PosSet { y: -PalFXVar(bg.time) - PalFXVar(bg.mul.g) / 512.0 }
    if var(55) = 1 {
        BgPalFX { time: 4; sinmul: 0,-128,0,4 }
        BgPalFX { id: 6; index: 2; time: 2; add: 12,0,0 }
        BgPalFX { id: 999; time: -1; add: 0,80,0 }
        Pause { time: 2; movetime: 2; pausebg: 1 }
    }
}
""")
        self.assertEqual([-0.5, -3.5, -2.25, -1.5, -.75, -.5, -.5],
                         [row["players"][0]["position"][1] for row in rows])
        palettes = [frame.get("stage_palette") for frame in frames]
        self.assertEqual([256, 128, 256, 384], [palette["global"]["multiply"]["green"] for palette in palettes[:4]])
        self.assertEqual([["2"]] * 4, [list(palette["layers"]) for palette in palettes[:4]])
        self.assertEqual([12] * 4, [palette["layers"]["2"]["add"]["red"] for palette in palettes[:4]])
        self.assertFalse(any(palettes[4:]))

    def test_offset_uses_caller_units_keeps_world_axes_and_survives_system_pause(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 7
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("320,240", "640,480"))
            return tape

        rows, details = self.match("priority", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        Offset { x: Const240p(9); y: Const240p(-7) }
    }
    if var(55) = 2 {
        Offset { x: Const240p(-9); y: Const240p(1) }
        Offset { y: Const240p(-3) }
        Offset { redirectid: Enemy, ID; x: -12; y: 6 }
        Explod { id: 72; anim: -2; postype: p2; pos: 0,0; bindtime: -1; removetime: -1 }
        Pause { time: 2; movetime: 0; pausebg: 1 }
    }
}
""")
        def offset(frame, player):
            sprite_offset = frame[player].get("sprite_offset", {})
            return (sprite_offset.get("x", 0), sprite_offset.get("y", 0))

        self.assertEqual([(9, -7), (-9, -3), (-9, -3), (-9, -3), (0, 0), (0, 0), (0, 0)],
                         [offset(frame, "player1") for frame in details])
        self.assertEqual([(0, 0), (-6, 3), (-6, 3), (-6, 3), (0, 0), (0, 0), (0, 0)],
                         [offset(frame, "player2") for frame in details])
        self.assertTrue(all(row["players"][1]["facing"] == -1 for row in rows))
        self.assertTrue(all([player["position"][:2] for player in row["players"]] == [[-36, 0], [18, 0]]
                            for row in rows))
        self.assertEqual({"x": 24, "y": 6, "z": 0}, details[1]["explods"][0]["position"])

    def test_offset_moves_hurt_boxes_without_moving_the_physical_fighter(self):
        for displaced in (False, True):
            with self.subTest(displaced=displaced):
                _, frames = self.match("near", zss=f"""[Statedef -3]
if TeamSide = 2 && RoundState = 2 {{
    Offset {{ x: {100 if displaced else 0} }}
}}
""")
                self.assertEqual(not displaced, any(row["contacts"] for row in frames))
                self.assertEqual(18, frames[5]["player2"]["position"]["x"])
                self.assertEqual(118 if displaced else 18, frames[5]["player2"]["collision_transform"]["x"])

    def test_offset_hit_pause_expiry_keeps_the_winmugen_flag_compatibility(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            if legacy:
                fighter = game / cases.FIGHTER
                fighter.write_text(fighter.read_text().replace("mugenversion = 1.0", "mugenversion = 04,14,2001"))
            return tape

        for legacy in (False, True):
            with self.subTest(legacy=legacy):
                _, frames = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 1 && StateNo = 200 && Time = 2 {
    Offset { y: -3 }
}
""")
                contact = next(i for i, frame in enumerate(frames) if frame["contacts"])
                self.assertEqual(-3, frames[contact]["player1"]["sprite_offset"]["y"])
                for frame in frames[contact + 1:contact + 3]:
                    self.assertEqual(-3 if legacy else 0, frame["player1"].get("sprite_offset", {}).get("y", 0))
                self.assertNotIn("sprite_offset", frames[contact + 5]["player1"])

    def test_score_add_uses_the_recipient_team_and_shares_the_hit_definition_score(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = score.zss"))
            cns = definition.with_name("walker.cns")
            cns.write_text(cns.read_text().replace("damage = 45,0", "damage = 45,0\nscore = 10.5,-0.25"))
            definition.with_name("score.zss").write_text("""
[Statedef 910; type: S; movetype: I; physics: N;]
ScoreAdd { value: 2.5 }
DestroySelf {}

[Statedef +1]
if RoundState = 2 && !IsHelper {
    if TeamSide = 1 {
        if Var(55) = 0 {
            ScoreAdd { value: 5.25 }
            ScoreAdd { redirectid: P2,ID; value: -1.75 }
            Helper { stateno: 910 }
        } else if Var(55) = 1 {
            AssertSpecial { flag: NoScore }
            ScoreAdd { value: 500 }
        }
        Var(55) := Var(55) + 1;
    }
    DisplayToClipboard { text: "%.2f %.2f %.2f"; params: Score, ScoreTotal, GetHitVar(score) }
}
""")
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual(details[1]["player1"]["debug_clipboard"], ["7.75 7.75 0.00"])
        self.assertEqual(details[-1]["player1"]["debug_clipboard"], ["18.25 18.25 0.00"])
        self.assertIn(["-2.00 -2.00 10.50"], [row["player2"]["debug_clipboard"] for row in details])
        self.assertEqual(details[-1]["player2"]["debug_clipboard"], ["-2.00 -2.00 0.00"])

    def test_get_hit_vars_identify_attack_attributes_and_redirect_score_to_the_attacker(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = hit-source.zss"))
            definition.with_name("hit-source.zss").write_text("""
[Statedef +1]
if RoundState = 2 {
    if TeamSide = 2 {
        let source = GetHitVar(playerId);
        let number = GetHitVar(playerNo);
        let exists = PlayerIDExist($source);
        let normal = Cond(GetHitVar(attr) = SCA, HA, NA, 1, 0);
        let wrongPosture = Cond(GetHitVar(attr) = A, NA, 1, 0);
        let wrongClass = Cond(GetHitVar(attr) = S, SA, 1, 0);
        DisplayToClipboard { text: "%d %d %d %d %d %d";
            params: $number, $exists, $normal, $wrongPosture, $wrongClass, GetHitVar(id) = (Enemy,ID) }
        if StateNo = 5000 && Time = 0 && GetHitVar(attr) != SCA, SA {
            ScoreAdd { value: 17; redirectid: Cond(PlayerIDExist($source), $source, Player($number),ID) }
        }
    } else {
        DisplayToClipboard { text: "%.0f"; params: Score }
    }
}
""")
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual(details[0]["player2"]["debug_clipboard"], ["-1 0 0 0 0 0"])
        self.assertEqual(details[-1]["player2"]["debug_clipboard"], ["1 1 1 0 0 1"])
        self.assertEqual(details[-1]["player1"]["debug_clipboard"], ["17"])

    def test_hitdef_acceleration_scales_at_contact_and_on_redirect(self):
        for attacker, expected_x in ((1, -1.25), (2, 1.25)):
            with self.subTest(attacker=attacker):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[16 if frame == 3 and slot == attacker else 0 for slot in (1, 2)]
                                      for frame in range(15)]
                    second = game / "chars/second/reference-walker.def"
                    second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("p1startx = -18", "p1startx = -9").replace(
                        "p2startx = 18", "p2startx = 9"))
                    for fighter in (game / cases.FIGHTER, second):
                        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = hit-acceleration.zss"))
                        fighter.with_name("hit-acceleration.zss").write_text(f"""[Statedef +1]
ignorehitpause if RoundState = 2 {{
    if TeamSide = {3 - attacker} {{
        DisplayToClipboard {{ text: "%.2f %.2f %.2f"; params:
            GetHitVar(xAccel), GetHitVar(yAccel), GetHitVar(zAccel) }}
        if StateNo = 5000 && GetHitVar(hitshaketime) = 0 {{
            VelAdd {{ x: GetHitVar(xAccel); z: GetHitVar(zAccel) }}
        }}
    }} else {{
        DisplayToClipboard {{ text: "%.2f %.2f %.2f"; params:
            Enemy,GetHitVar(xAccel), Enemy,GetHitVar(yAccel), Enemy,GetHitVar(zAccel) }}
    }}
}}
""")
                        cns = fighter.with_name("walker.cns")
                        cns.write_text(cns.read_text().replace("ground.hittime = 9",
                            "ground.hittime = 9\nxaccel = 1.25\nyaccel = .75\nzaccel = -.5"))
                    return tape

                _, details = self.match("priority", prepare=prepare, compare_reference=True, capture_clipboard=True)
                contact = next(i for i, frame in enumerate(details) if frame["contacts"])
                local = 2 if attacker == 1 else .5
                defender_read = f"{expected_x * local:.2f} {.75 * local:.2f} {-.5 * local:.2f}"
                source_read = f"{expected_x:.2f} {.75:.2f} {-.5:.2f}"
                self.assertEqual(details[contact + 1][f"player{3 - attacker}"]["debug_clipboard"], [defender_read])
                self.assertEqual(details[contact + 1][f"player{attacker}"]["debug_clipboard"], [source_read])
                self.assertTrue(any(frame[f"player{3 - attacker}"]["velocity"]["x"] != 0
                                    for frame in details[contact + 1:]))

    def test_keepstate_records_one_action_of_shake_and_preserves_reaction_data(self):
        for mode, damage, duration in (("hit", 45, 5), ("guard", 7, 3), ("override", 0, 0)):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    tape = (from_hits("cases", HITS.parent / "guard").prepare(game, "guard")
                            if mode == "guard" else cases.prepare(game, name))
                    tape["inputs"] = tape["inputs"][:15]
                    scripted_override = (
                        "HitOverride { attr: S, NA; time: -1; keepstate: 1 }" if mode == "override" else ""
                    )
                    cns = (game / cases.FIGHTER).with_name("walker.cns")
                    cns.write_text(cns.read_text().replace(
                        "pausetime = 3,5", "pausetime = 3,5\nkeepstate = 1\n"
                        "p2stateno = 5000\nmissonoverride = 0\nxaccel = 8\nyaccel = -2\nzaccel = 9"))
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = keep-hit-state.zss"))
                    fighter.with_name("keep-hit-state.zss").write_text(f"""[Statedef -2]
if RoundState = 2 && TeamSide = 1 && var(55) = 0 {{
    var(55) := 1;
    GetHitVarSet {{ redirectid: Enemy,ID; zaccel: (Enemy,GetHitVar(yAccel)) + 1;
        yaccel: (Enemy,GetHitVar(xAccel)) + 1; xaccel: 1.5; xvel: -2.5; }}
}}
ignorehitpause if RoundState = 2 && TeamSide = 2 {{
    {scripted_override}
    DisplayToClipboard {{ text: "%d %d %d %.1f %.1f %.1f %.1f";
        params: GetHitVar(keepstate), GetHitVar(hitshaketime), HitOverridden,
        GetHitVar(xAccel), GetHitVar(yAccel), GetHitVar(zAccel), GetHitVar(xVel) }}
    if GetHitVar(keepstate) && GetHitVar(hitshaketime) > 0 && HitPauseTime = 0 && !HitOverridden {{
        ModifyPlayer {{ hitpausetime: GetHitVar(hitshaketime) }}
        GetHitVarSet {{ hitshaketime: 0 }}
    }}
}}
""")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
                contact = next(i for i, frame in enumerate(details) if frame["contacts"])
                self.assertEqual(details[contact]["contacts"][0]["guarded"], mode == "guard")
                defender = [frame["players"][1] for frame in rows]
                self.assertEqual(defender[contact]["life"], 1000)
                self.assertTrue(all(frame["life"] == 1000 - damage for frame in defender[contact + 1:]))
                self.assertTrue(all(frame["state"] != 5000 for frame in defender))
                self.assertEqual(defender[contact]["state"], defender[contact + 1]["state"])
                self.assertEqual(defender[contact]["action"], defender[contact + 1]["action"])
                self.assertEqual(defender[contact + 1]["hit_pause_time"], max(0, duration - 1))
                shake = duration if mode != "override" else 5
                self.assertEqual(details[contact + 1]["player2"]["debug_clipboard"],
                                 [f"1 {shake} {int(mode == 'override')} 1.5 2.5 3.5 -2.5"])
                self.assertEqual(details[contact + 2]["player2"]["debug_clipboard"], ["0 0 0 1.5 2.5 3.5 -2.5"])

    def test_modify_player_hit_pause_stops_air_and_state_clocks_and_buffers_command(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[16 if frame == 2 else 0, 0] for frame in range(8)]
            fighter = (game / cases.FIGHTER).with_name("walker.air")
            with fighter.open("a") as animation:
                animation.write("\n[Begin Action 990]\n0,0,0,0,2\n0,0,0,0,3\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("near", prepare=prepare, zss="""[Statedef -4]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        ChangeAnim { value: 990 }
    }
    if var(55) = 2 {
        ModifyPlayer { hitpausetime: 4.9 }
        PosSet { y: -70 }
        ignorehitpause if HitPauseTime = 4 {
            PrintToConsole { text: "[trace-console] authored hit pause %d"; params: HitPauseTime }
        }
    }
}
""", console_lines=["[trace-console] authored hit pause 4"])
        players = [frame["players"][0] for frame in rows]
        self.assertEqual([0, 3, 2, 1, 0, 0], [p["hit_pause_time"] for p in players[:6]])
        self.assertEqual(1, len({(p["state_time"], p["air_element"], p["air_element_time"], p["draw_element"])
                                 for p in players[:5]}))
        self.assertEqual([0, 0, 0, 0, 0, 200], [p["state"] for p in players[:6]])
        self.assertEqual([0] * 6, [p["position"][1] for p in players[:6]])
        self.assertIn("tap_a", details[2]["player1"]["script_start"]["completed_commands"])
        self.assertIn("tap_a", details[5]["player1"]["script_start"]["commands"])

    def test_modify_player_redirect_respects_which_fighter_already_ran_and_clamps_the_timer(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            return tape

        for sender in (1, 2):
            with self.subTest(sender=sender):
                rows, _ = self.match("near", prepare=prepare, zss=f"""[Statedef -4]
if RoundState = 2 && TeamSide = {sender} {{
    var(55) := var(55) + 1;
    if var(55) = 1 {{
        ModifyPlayer {{ redirectid: Enemy, ID; hitpausetime: 5.75 }}
        ModifyPlayer {{ redirectid: -1; hitpausetime: Random }}
    }}
    if var(55) = 2 {{
        ModifyPlayer {{ redirectid: Enemy, ID; hitpausetime: -7.75 }}
    }}
}}
""")
                target = [frame["players"][2 - sender] for frame in rows]
                origin = [frame["players"][sender - 1] for frame in rows]
                self.assertEqual([4, 0, 0, 0, 0], [p["hit_pause_time"] for p in target])
                self.assertTrue(all(p["hit_pause_time"] == 0 for p in origin))
                self.assertEqual(1 if sender == 1 else 0, target[1]["state_time"] - target[0]["state_time"])
                self.assertEqual(1, target[2]["state_time"] - target[1]["state_time"])
                self.assertEqual(origin[0]["state_time"] + (0 if sender == 2 else -1), target[0]["state_time"])

    def test_modify_player_holds_the_hit_pause_timer_under_system_pause(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            return tape

        rows, frames = self.match("near", prepare=prepare, zss="""[Statedef -4]
ignorehitpause if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    GetHitVarSet { hitshaketime: 4 }
    ModifyPlayer { hitpausetime: GetHitVar(hitshaketime) }
    GetHitVarSet { hitshaketime: 0 }
    Pause { time: 2; movetime: 0; pausebg: 1 }
}
""")
        first = [frame["players"][0] for frame in rows]
        self.assertEqual([3, 3, 3, 2, 1, 0, 0], [p["hit_pause_time"] for p in first[:7]])
        self.assertTrue(all(p["state_time"] == first[0]["state_time"] for p in first[:6]))
        self.assertEqual(first[0]["state_time"] + 1, first[6]["state_time"])
        self.assertEqual(0, frames[0]["player1"]["hit"]["shake"])

    def test_round_music_selection_consumes_original_rng_at_match_start(self):
        for fields, expected in (
            ("bgm.volume = 40,60", 783),
            ("bgmusic = missing.wav", 13159881),
            ("bgmusic = missingA.wav,missingB.wav", 2134787973),
            ("round1.bgm = missing.wav\nbgmusic = missingA.wav,missingB.wav", 13159881),
            ("round1.bgm = ,\nbgmusic = missingA.wav,missingB.wav", 2134787973),
        ):
            with self.subTest(fields=fields):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    stage = game / "stages/reference-flat.def"
                    with stage.open("a") as source:
                        source.write("\n[Music]\n" + fields + "\n")
                    return tape

                frames, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual([expected] * len(frames), [frame["rng_state"] for frame in frames])

    def test_red_life_tracks_contact_and_script_changes_at_the_original_ticks(self):
        for enabled, authored, pending, after_hit in ((True, False, 33, 967), (True, True, 20, 980), (False, True, 20, 955)):
            with self.subTest(enabled=enabled, authored=authored):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    setting = str(enabled).lower()
                    config = game / "reference/config.ini"
                    config.write_text(config.read_text().replace("[Options]", f"[Options]\nRedLife = {int(enabled)}"))
                    lua = game / "reference/match.lua"
                    lua.write_text(lua.read_text().replace('loadStart("pausemenu=false")',
                        'setFightScreenElements({ redlifebar = ' + setting + ' })\nloadStart("pausemenu=false")'))
                    if authored:
                        script = (game / cases.FIGHTER).with_name("walker.cns")
                        script.write_text(script.read_text().replace("damage = 45,0", "damage = 45,0\nredlife = 20,3"))
                    return tape

                _, details = self.match("near", prepare=prepare, capture_clipboard=True, zss="""
[Statedef -4]
if RoundState = 2 && TeamSide = 2 {
    Var(55) := Var(55) + 1;
    if Var(55) = 10 { RedLifeAdd { value: -3; absolute: 1 } }
    if Var(55) = 11 { RedLifeSet { value: 300 } }
    if Var(55) = 12 { LifeAdd { value: 10; absolute: 1 } }
    if Var(55) = 13 { RedLifeSet { value: 1015 } }
    DisplayToClipboard { text: "%d %d %d"; params: Life, RedLife, GetHitVar(redlife) }
}
""")
                defender = [row["player2"]["debug_clipboard"][0] for row in details]
                self.assertEqual(defender[0], "1000 1000 0")
                self.assertEqual(defender[6:8], [f"1000 1000 {pending}", f"955 {after_hit} 0"])
                self.assertEqual(defender[9:13], ([f"955 {after_hit - 3} 0", "955 955 0", "965 955 0", "965 1000 0"]
                    if enabled else ["955 955 0", "955 955 0", "965 965 0", "965 965 0"]))

    def test_hit_fall_vel_preserves_unset_axes_and_applies_authored_zero(self):
        for mode, authored, x, z, read_x, read_z, target in (
            ("omitted", "", 7, 0, -32760, 0, 57),
            ("zero", "fall.xvelocity = 0\nfall.zvelocity = 0", 0, 0, 0, 0, 57),
            ("signed", "fall.xvelocity = 1.25\nfall.zvelocity = -.25", 2.5, -.5, 2.5, -.5, 57),
            ("unknown-id", "", 7, 1.25, -32760, 0, 999),
        ):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[16 if frame == 3 else 0, 0] for frame in range(21)]
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -100\nbotbound = 100"))
                    p1 = (game / cases.FIGHTER).with_name("walker.cns")
                    p1.write_text(p1.read_text().replace("ground.type = High",
                        f"ground.type = High\nfall = 1\nfall.yvelocity = -3\n{authored}"))
                    p2 = game / "chars/second/reference-walker.def"
                    p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    script = p2.with_name("walker.cns")
                    script.write_text(script.read_text().replace("[Statedef 20]", """
[State 0, This controller requires hit move type]
type = HitFallVel
trigger1 = RoundState = 2

[Statedef 20]
""", 1).replace("[State 5000, recover]", f"""
[State 5000, Give each unchanged axis a visible value]
type = VelSet
trigger1 = Time = 2
x = 7
y = -1
z = 1.25

[State 5000, Apply the remembered bounce]
type = HitFallVel
trigger1 = Time = 2
redirectid = {target}

[State 5000, Observe absent or scaled remembered axes]
type = ChangeAnim
triggerall = Time = 2
trigger1 = GetHitVar(fall.xvel) = {read_x} && GetHitVar(fall.yvel) = -6 && GetHitVar(fall.zvel) = {read_z}
value = 901

[State 5000, recover]
""", 1))
                    with script.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
                    return tape

                rows, details = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual(rows[1]["players"][1]["position"][1], 0)
                applied = next(row["frame"] for row in rows if row["players"][1]["action"] == 901)
                self.assertEqual(details[applied]["player2"]["velocity"], {"x": x, "y": -1 if target == 999 else -6, "z": z})

    def test_hit_fall_vel_preserves_both_optional_axes_before_the_first_hit(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            definition = game / "chars/second/reference-walker.def"
            definition.write_text(definition.read_text().replace("localcoord = 320,240", "localcoord = 640,480")
                                  .replace("st = walker.cns", "st = walker.cns\nst1 = bounce.zss"))
            definition.with_name("bounce.zss").write_text("""
[Statedef -3]
if RoundState = 2 && Time = 6 {
    StateTypeSet { movetype: H }
    VelSet { x: 7; y: -1; z: 1.25 }
    HitFallVel {}
    if GetHitVar(fall.xvel) = -32760 && GetHitVar(fall.yvel) = -9 && GetHitVar(fall.zvel) = -32760 {
        ChangeAnim { value: 901 }
    }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual(rows[2]["players"][1]["action"], 901)
        self.assertEqual(details[2]["player2"]["velocity"], {"x": 7, "y": -9, "z": 1.25})

    def test_get_hit_var_set_updates_the_received_hit_and_recovery_without_overwriting_air_velocity(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = get-hit-var-set.zss"))
            script = definition.with_name("walker.cns")
            script.write_text(script.read_text().replace("ground.velocity = 0,0",
                "ground.velocity = 0,0\nair.velocity = -2.5,-3.5\nfall.recover = 1\ndown.recover = 1"))
            definition.with_name("get-hit-var-set.zss").write_text("""
[Statedef +1]
if RoundState = 2 && TeamSide = 2 && Var(55) = 0 {
    Var(55) := 1;
    DisplayToClipboard { text: "before contact %d %d"; params: GetHitVar(down.recover), GetHitVar(fall.recover) }
}
if RoundState = 2 && TeamSide = 2 && StateNo = 5000 && Time = 0 {
    let before = GetHitVar(hitshaketime);
    GetHitVarSet {
        yvel: GetHitVar(xvel) - 4;
        hitshaketime: 0;
        down.recovertime: 30;
        fall.recover: 0;
        down.recover: 0;
        xvel: GetHitVar(air.velocity.x);
    }
    HitVelSet { x: 1; y: 1 }
    DisplayToClipboard { text: "%d %d %.1f %.1f %.1f %.1f %d %d %d";
        params: $before, GetHitVar(hitshaketime), GetHitVar(xvel), GetHitVar(yvel),
            GetHitVar(air.velocity.x), GetHitVar(air.velocity.y), GetHitVar(down.recovertime),
            GetHitVar(down.recover), GetHitVar(fall.recover) }
}
""")
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual(details[0]["player2"]["debug_clipboard"], ["before contact 0 0"])
        self.assertIn(["5 0 2.5 -1.5 2.5 -3.5 30 0 0"],
                      [row["player2"].get("debug_clipboard") for row in details])

    def test_hit_fall_set_updates_fall_without_an_attacker_but_leaves_velocities_unset(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            definition = game / "chars/second/reference-walker.def"
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = bounce.zss"))
            definition.with_name("bounce.zss").write_text("""
[Statedef -3]
if RoundState = 2 && Time = 6 {
    StateTypeSet { movetype: H }
    HitFallSet { value: 1; xvel: 0; yvel: -2 }
    HitFallSet { value: -1 }
    if GetHitVar(fall) && GetHitVar(fall.xvel) = -32760 && GetHitVar(fall.yvel) = -4.5 {
        ChangeAnim { value: 901 }
    }
}
if RoundState = 2 && Time = 7 {
    HitFallSet { value: 0 }
    if !GetHitVar(fall) { ChangeAnim { value: 902 } }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n[Begin Action 902]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][1]["action"] for row in rows[2:4]], [901, 902])

    def test_hit_fall_set_replaces_only_requested_velocity_on_an_existing_target(self):
        for redirected_id, edits, x, y, fallen in (
            (57, "xvel = TeamSide - 1", 0, -3, 0),
            (57, "yvel = TeamSide - 3", 2, -2, 0),
            (999, "xvel = TeamSide - 1", 2, -3, 1),
            (None, "xvel = GetHitVar(fall)", 1, -3, 0),
        ):
            with self.subTest(redirected_id=redirected_id, edits=edits):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[16 if tick == 3 else 0, 0] for tick in range(21)]
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -100\nbotbound = 100"))
                    p1 = (game / cases.FIGHTER).with_name("walker.cns")
                    strike = p1.read_text().replace("ground.type = High",
                        "ground.type = High\nfall = 1\nfall.xvelocity = 2\nfall.yvelocity = -3\nfall.zvelocity = .25")
                    if redirected_id is not None:
                        strike = strike.replace("[State 200, release]", f"""
[State 200, edit only the requested part of the target's stored bounce]
type = HitFallSet
trigger1 = MoveHit > 0
ignorehitpause = 1
redirectid = {redirected_id}
value = 0
{edits}

[State 200, release]
""")
                    p1.write_text(strike)
                    p2 = game / "chars/second/walker.cns"
                    self_edit = "" if redirected_id is not None else f"""
[State 5000, Read the previous flag before changing it]
type = HitFallSet
trigger1 = Time = 2
value = 0
{edits}
"""
                    p2.write_text(p2.read_text().replace("[State 5000, recover]", f"""
{self_edit}
[State 5000, Apply the partially edited bounce]
type = HitFallVel
trigger1 = Time = 2

[State 5000, Observe edited and retained values]
type = ChangeAnim
triggerall = Time = 2
trigger1 = GetHitVar(fall) = {fallen} && GetHitVar(fall.xvel) = {x}
trigger1 = GetHitVar(fall.yvel) = {y} && GetHitVar(fall.zvel) = .25
value = 901

[State 5000, recover]
"""))
                    with p2.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
                    return tape

                rows, details = self.match("priority", prepare=prepare, compare_reference=True)
                applied = next(row["frame"] for row in rows if row["players"][1]["action"] == 901)
                self.assertEqual(details[applied]["player2"]["velocity"], {"x": x, "y": y, "z": .25})

    def test_stage_camera_clamp_uses_fight_aspect_at_a_wide_window_resolution(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 42
            config = game / "reference/config.ini"
            config.write_text(config.read_text()
                              .replace("GameWidth = 320", "GameWidth = 1280")
                              .replace("GameHeight = 240", "GameHeight = 720")
                              .replace("WindowWidth = 320", "WindowWidth = 1280")
                              .replace("WindowHeight = 240", "WindowHeight = 720")
                              + "\nFightAspectWidth = -1\nFightAspectHeight = -1\n")
            stage = game / "stages/reference-flat.def"
            stage.write_text(stage.read_text()
                             .replace("p1startx = -18", "p1startx = -160")
                             .replace("p2startx = 18", "p2startx = 70")
                             .replace("tension = 50", "tension = 60"))
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True, zss="""
[Statedef -3]
if RoundState = 2 && TeamSide = 1 { PosAdd { x: -2.55 } }
""")
        actual = [row["players"][0]["position"][0] for row in rows[17:21]]
        self.assertEqual(actual, [-205.50006, -206.75006, -208.00006, -209.25006])

    def test_camera_position_and_zoom_read_the_live_view_in_the_original_units(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 24
            p1 = game / cases.FIGHTER
            p2 = game / "chars/second/reference-walker.def"
            p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            for fighter in (p1, p2):
                fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = camera.zss"))
                fighter.with_name("camera.zss").write_text("""
[Statedef -3]
if RoundState = 2 {
    VelSet { x: Cond(Time < 18, 12 * TeamSide * Facing, 0) }
    DisplayToClipboard { text: "%.9f %.9f"; params: CameraZoom, (P2,CameraZoom) }
    if CameraPos X = (P2,CameraPos X) {
        PosSet { y: -Abs(CameraPos X) }
    }
}
""")
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True, capture_clipboard=True)
        measurements = [(row["players"][0]["position"][1], row["players"][1]["position"][1]) for row in rows]
        self.assertEqual(measurements[0], (0, 0))
        self.assertEqual([entry[side]["debug_clipboard"] for entry in details for side in ("player1", "player2")],
                         [["1.000000000 1.000000000"]] * 48)
        self.assertTrue(any(first < -20 for first, _ in measurements))
        self.assertTrue(all(second == 2 * first for first, second in measurements))

    def test_in_custom_state_tracks_the_owner_in_borrowed_and_self_state(self):
        rows, _ = self.match("priority", prepare=lambda game, _: prepare_in_custom_state(game), compare_reference=True)
        self.assertTrue(all(row["players"][0]["position"][1] == 0 for row in rows))
        target = [row["players"][1] for row in rows]
        self.assertEqual([(823, 0), (823, -9), (823, -9), (824, 0)],
                         [(f["state"], f["position"][1]) for f in target[5:9]])

    def test_state_owner_reads_the_borrowed_root_in_negative_and_current_states(self):
        for direction, released, restored in ((1, -9, -12), (-1, -15, -6)):
            with self.subTest(direction=direction):
                rows, _ = self.match("priority", prepare=lambda game, _: prepare_state_owner(game, direction),
                                     compare_reference=True)
                self.assertEqual(rows[6]["players"][0]["position"][1], -1)
                self.assertEqual([(823, 0), (823, released), (823, released), (824, restored)],
                                 [(row["players"][1]["state"], row["players"][1]["position"][1]) for row in rows[5:9]])

    def test_size_position_constants_use_authored_defaults_and_original_reader_units(self):
        for width in (320, 640):
            with self.subTest(game_width=width):
                def prepare(game, name):
                    return prepare_size_position_constants(game, name, width)
                rows, details = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual([player["position"][1] for player in rows[0]["players"]], [-3, -6])
                self.assertEqual([effect["action"] for effect in details[0]["explods"]], [901])

    def test_get_hit_animtype_observes_default_get_hit_and_override_reactions(self):
        for mode, y in (("near", -3), ("active", -3), ("expired", -3), ("force-guard", -3), ("keep-state", -3), ("air-none", 0)):
            with self.subTest(mode=mode):
                rows, _ = self.match("near", prepare=lambda game, _: prepare_get_hit_animtype(game, mode),
                                     compare_reference=True)
                self.assertTrue(all(row["players"][0]["position"][1] == 0 for row in rows))
                self.assertEqual([0] * 6 + [y] * 15, [row["players"][1]["position"][1] for row in rows])

    def test_get_hit_animtype_resets_to_light_on_a_reversal(self):
        rows, details = self.match("near", prepare=lambda game, _: prepare_get_hit_animtype(game, "reversal"),
                                   compare_reference=True)
        reversal = next(index for index, frame in enumerate(details)
                        if any(contact.get("reversed") for contact in frame["contacts"]))
        self.assertLess(reversal + 1, len(rows))
        self.assertEqual(-3, rows[reversal]["players"][0]["position"][1])
        self.assertEqual(0, rows[reversal + 1]["players"][0]["position"][1])

    def test_get_hit_animtype_resets_to_light_before_next_round(self):
        rows, _ = self.match("reset", prepare=lambda game, _: prepare_get_hit_animtype(game, "reset"),
                             round_ticks=FIRST_ATTACK_ROUND_TIME, wins=2)
        next_round = next(index for index, frame in enumerate(rows) if frame["tick"] == 0)
        self.assertIn(-3, [f["players"][1]["position"][1] for f in rows[:next_round]])
        self.assertTrue(all(f["players"][1]["position"][1] == 0 for f in rows[next_round:]))

    def test_get_hit_var_reads_reaction_types_velocity_and_fall_after_contact(self):
        for scenario, marker in (
            ("front", -37.1875), ("rear", -24.875), ("none", -32), ("fall", -101.0625),
            ("air", -44.0625),
        ):
            with self.subTest(scenario=scenario):
                def prepare(game, _):
                    tape = prepare_air_reaction(game, "hit") if scenario == "air" else cases.prepare(game, "near")
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = reaction.zss"))
                    cns = fighter.with_name("walker.cns")
                    fields = ["ground.type = None" if scenario == "none" else "ground.type = High", "air.type = Low"]
                    if scenario == "rear":
                        fields.append("p1getp2facing = 1")
                    velocity = {"front": "-2,0,.5", "fall": "-2,-4,0"}.get(scenario, "-2,0,0")
                    if scenario == "fall":
                        fields.append("fall = 1")
                    cns.write_text(cns.read_text().replace("air.type = High\n", "")
                                   .replace("ground.type = High", "\n".join(fields))
                                   .replace("ground.velocity = 0,0", f"ground.velocity = {velocity}"))
                    fighter.with_name("reaction.zss").write_text("""[Statedef -2]
ignoreHitPause if RoundState = 2 && TeamSide = 2 && GetHitVar(airType) {
    PosSet { y: -(GetHitVar(type) + 4 * GetHitVar(groundType) + 16 * GetHitVar(airType)
                   + 64 * GetHitVar(fall) + GetHitVar(xVel) / 16 + GetHitVar(yVel) / 64
                   + GetHitVar(zVel) / 8) }
}
""")
                    return tape

                rows, _ = self.match(scenario, prepare=prepare, compare_reference=True)
                self.assertEqual(rows[5]["players"][1]["position"][1], -4 if scenario == "air" else 0)
                self.assertEqual(rows[6]["players"][1]["position"][1], marker)

    def test_recovery_constants_read_defaults_authored_components_and_caller_units(self):
        fields = (
            "movement.air.gethit.groundlevel", "movement.air.gethit.groundrecover.ground.threshold",
            "movement.air.gethit.groundrecover.groundlevel", "movement.air.gethit.airrecover.threshold",
            "movement.air.gethit.airrecover.yaccel", "movement.air.gethit.trip.groundlevel",
            "movement.down.bounce.offset.x", "movement.down.bounce.offset.y",
            "movement.down.bounce.yaccel", "movement.down.bounce.groundlevel",
            "velocity.air.gethit.groundrecover.x", "velocity.air.gethit.groundrecover.y",
            "velocity.air.gethit.airrecover.mul.x", "velocity.air.gethit.airrecover.mul.y",
            "velocity.air.gethit.airrecover.add.x", "velocity.air.gethit.airrecover.add.y",
            "velocity.air.gethit.airrecover.back", "velocity.air.gethit.airrecover.fwd",
            "velocity.air.gethit.airrecover.up", "velocity.air.gethit.airrecover.down",
        )

        def prepare(game, _):
            tape = cases.prepare(game, "priority")
            tape["inputs"] = [[0, 0] for _ in range(len(fields) + 1)]
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = recovery.zss"))
            other = game / "chars/second"
            definition = other / "reference-walker.def"
            definition.write_text(definition.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            cns = other / "walker.cns"
            cns.write_text(cns.read_text().replace("[Movement]", """[Movement]
air.gethit.groundlevel = 60
air.gethit.groundrecover.ground.threshold = -48
air.gethit.groundrecover.groundlevel = 28
air.gethit.airrecover.threshold = -4
air.gethit.airrecover.yaccel = .875
air.gethit.trip.groundlevel = 36
down.bounce.offset = ,44
down.bounce.yaccel = .875
down.bounce.groundlevel = 26""").replace("[Velocity]", """[Velocity]
air.gethit.groundrecover = -.5,
air.gethit.airrecover.mul = .75,
air.gethit.airrecover.add = 4,-12
air.gethit.airrecover.back = -3
air.gethit.airrecover.fwd = 2
air.gethit.airrecover.up = -6
air.gethit.airrecover.down = 4"""))
            probes = "\n".join(
                f"    if var(0) = {index} {{ PosSet {{ y: -100 + (p2, Const({key})) + Const({key}) }} }}"
                for index, key in enumerate(fields))
            fighter.with_name("recovery.zss").write_text(f"""[Statedef -2]
if RoundState = 2 && TeamSide = 1 {{
{probes}
    var(0) := var(0) + 1;
}}
""")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        positions = [row["players"][0]["position"][1] for row in rows]
        self.assertIn(-45, positions)  # 25 default plus 60 converted from P2's coordinate system.
        self.assertIn(-98.75, positions)  # Recovery velocity multipliers are dimensionless.

    def test_character_version_triggers_use_normalized_def_versions(self):
        for mugen, ikemen, observed in (
            ("", "", -5), ("1", "", -10), ("1.invalid", "", -5), ("1.11", "", -5),
            ("0.5", "0.7.4", -11.46875), ("0.5", "2.invalid.9", -11.5), ("1.0", "0.0.7", -10.0546875),
        ):
            with self.subTest(mugen=mugen, ikemen=ikemen):
                def prepare(game, _):
                    tape = cases.prepare(game, "near")
                    tape["inputs"] = [[0, 0] for _ in range(4)]
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text()
                        .replace("mugenversion = 1.0", f"mugenversion = {mugen}\nikemenversion = {ikemen}")
                        .replace("st = walker.cns", "st = walker.cns\nst1 = versions.zss"))
                    fighter.with_name("versions.zss").write_text("""[Statedef -2]
if RoundState = 2 && TeamSide = 1 {
    PosSet { y: -(10 * MugenVersion(major) + MugenVersion(minor) + IkemenVersion(major) / 4.0
                   + IkemenVersion(minor) / 16.0 + IkemenVersion(patch) / 128.0) }
}
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(rows[0]["players"][0]["position"][1], observed)

    def test_dizzy_and_guard_break_flags_independently_disable_character_control(self):
        def prepare(game, _):
            tape = cases.prepare(game, "near")
            tape["inputs"] = [[0, 16 if frame in (1, 4, 6, 8) else 0] for frame in range(11)]
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = stun.zss"))
            fighter.with_name("stun.zss").write_text("""[Statedef -2]
if TeamSide = 1 && RoundState = 2 {
    if var(0) = 0 || var(0) = 5 {
        DizzySet { redirectID: ID + 1; value: var(0) = 0 }
    }
    if var(0) = 3 || var(0) = 7 {
        GuardBreakSet { redirectID: ID + 1; value: var(0) = 3 }
    }
    var(0) := var(0) + 1;
}
if TeamSide = 2 && RoundState = 2 {
    PosSet { y: -16 + 4 * Dizzy + 8 * GuardBreak }
}
""")
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        target = [row["players"][1] for row in rows]
        self.assertEqual([player["position"][1] for player in target[:8]],
                         [-12, -12, -12, -4, -4, -8, -8, -16])
        self.assertEqual([frame["player2"]["control"] for frame in details[:8]], [False] * 7 + [True])
        self.assertEqual([player["state"] for player in target[:9]], [0] * 8 + [200])

    def test_stun_meter_controllers_use_authored_limits_options_and_effective_defence(self):
        for enable_dizzy, enable_guard in ((True, True), (False, True), (True, False)):
            with self.subTest(dizzy=enable_dizzy, guard=enable_guard):
                def prepare(game, _):
                    tape = cases.prepare(game, "near")
                    tape["inputs"] = [[0, 0] for _ in range(7)]
                    configure_stun_options(game, enable_dizzy, enable_guard)
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = meters.zss"))
                    cns = fighter.with_name("walker.cns")
                    cns.write_text(cns.read_text().replace("[Data]", "[Data]\ndizzypoints = 300\nguardpoints = 200")
                                   .replace("defence = 100", "defence = 200"))
                    fighter.with_name("meters.zss").write_text("""[Statedef -2]
if TeamSide = 1 && RoundState = 2 {
    if var(0) = 0 {
        DefenceMulSet { redirectID: ID + 1; value: 2; mulType: 1; onHit: 0 }
    } else if var(0) = 1 {
        DizzyPointsSet { redirectID: ID + 1; value: 48 }
        GuardPointsSet { redirectID: ID + 1; value: 32 }
    } else if var(0) = 2 {
        DizzyPointsAdd { redirectID: ID + 1; value: -10 }
        GuardPointsAdd { redirectID: ID + 1; value: -10 }
    } else if var(0) = 3 {
        DizzyPointsAdd { redirectID: ID + 1; value: -6; absolute: 1 }
        GuardPointsAdd { redirectID: ID + 1; value: -6; absolute: 1 }
    } else if var(0) = 4 || var(0) = 5 {
        DizzyPointsSet { redirectID: ID + 1; value: IfElse(var(0) = 4, -1, 900) }
        GuardPointsSet { redirectID: ID + 1; value: IfElse(var(0) = 4, -1, 900) }
    }
    var(0) := var(0) + 1;
}
if TeamSide = 2 && RoundState = 2 {
    PosSet { y: -1 - (DizzyPoints + 2 * GuardPoints) / 16.0 }
    if !Dizzy && DizzyPoints = 0 {
        DizzySet { value: 1 }
        ChangeState { value: 250 }
    }
}

[StateDef 250; type: S; movetype: I; physics: N; anim: 5000;]
""")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                stun = [300, 48, 45, 39, 0, 300, 300] if enable_dizzy else [300] * 7
                guard = [200, 32, 29, 23, 0, 200, 200] if enable_guard else [200] * 7
                meters = [frame["player2"]["hit"] for frame in details]
                self.assertEqual([frame["dizzy_points"] for frame in meters], stun)
                self.assertEqual([frame["guard_points"] for frame in meters], guard)
                self.assertEqual(rows[4]["players"][1]["state"], 250 if enable_dizzy else 0)

    def test_hit_and_guard_points_apply_after_the_reaction_script_reads_pending_damage(self):
        for outcome, mode, loss in (("hit", "default", 41), ("hit", "authored", 21), ("hit", "asserted", 0),
                                    ("guard", "default", 34), ("guard", "authored", 18), ("guard", "asserted", 0)):
            with self.subTest(outcome=outcome, mode=mode):
                def prepare(game, _):
                    tape = from_hits("cases", HITS.parent / "guard").prepare(game, outcome)
                    tape["inputs"] = tape["inputs"][:9]
                    configure_stun_options(game, True, True)
                    fighter = game / cases.FIGHTER
                    fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = contact-meters.zss"))
                    cns = fighter.with_name("walker.cns")
                    text = cns.read_text().replace("defence = 100", "defence = 200")
                    if mode == "authored":
                        text = text.replace("damage = 45,7", "damage = 45,7\ndizzypoints = 41\nguardpoints = 35")
                    cns.write_text(text)
                    assertion = ""
                    if mode == "asserted":
                        flag = "NoDizzyPointsDamage" if outcome == "hit" else "NoGuardPointsDamage"
                        assertion = f"    AssertSpecial {{ flag: {flag} }}\n"
                    fighter.with_name("contact-meters.zss").write_text(f"""[Statedef -2]
ignoreHitPause if RoundState = 2 && TeamSide = 2 {{
{assertion}    let pending = GetHitVar(dizzyPoints) + GetHitVar(guardPoints);
    if $pending {{
        PosSet {{ y: -$pending / 16.0 }}
    }}
}}
""")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                key = "dizzy_points" if outcome == "hit" else "guard_points"
                other = "guard_points" if outcome == "hit" else "dizzy_points"
                self.assertEqual(rows[5]["players"][1]["position"][1], 0)
                self.assertEqual(rows[6]["players"][1]["position"][1], -loss / 16)
                self.assertEqual(details[5]["player2"]["hit"][key], 1000)
                self.assertEqual(details[6]["player2"]["hit"][key], 1000 - loss)
                self.assertEqual(details[6]["player2"]["hit"][other], 1000)

    def test_guarded_contact_does_not_consume_first_attack(self):
        rows, details = self.match("guard", prepare=prepare_first_attack, compare_reference=True)
        self.assertTrue(details[5]["player2"]["hit"]["get_hit_guarded"])
        self.assertTrue(all(row["players"][0]["action"] != 901 for row in rows))
        self.assertEqual(27, next(row["frame"] for row in rows if row["players"][1]["action"] == 901))

    def test_decisive_round_resolves_the_selected_side_from_the_required_wins(self):
        for wins in (1, 2):
            with self.subTest(wins=wins):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 4
                    launcher = game / "reference/match.lua"
                    launcher.write_text(launcher.read_text().replace("setTeamMode(player, 0, 1)",
                        f"setTeamMode(player, 0, 1)\n    setMatchWins(player, {wins})"))
                    return tape

                rows, _ = self.match("near", prepare=prepare, wins=wins, compare_reference=True, zss="""
[Statedef -3]
if RoundState = 2 {
    PosSet { y: -10 * DecisiveRound - (Player(3 - PlayerNo), DecisiveRound) }
}
""")
                expected = -11 if wins == 1 else 0
                self.assertEqual([[player["position"][1] for player in frame["players"]] for frame in rows],
                                 [[expected, expected]] * 4)

    def test_first_attack_resets_before_the_next_round_intro(self):
        rows, _ = self.match("reset", prepare=prepare_first_attack, round_ticks=FIRST_ATTACK_ROUND_TIME, wins=2)
        next_round = next(index for index, row in enumerate(rows) if row["tick"] == 0)
        self.assertEqual(901, rows[next_round - 1]["players"][0]["action"])
        self.assertTrue(all(row["players"][0]["action"] != 901 for row in rows[next_round:]))

    def test_pause_freezes_state_animation_and_round_timer_on_original_ticks(self):
        for variant, buffered in (("early", False), ("window", True), ("scrolling", True)):
            with self.subTest(variant=variant):
                zss = SCROLLING_PAUSE_ZSS if variant == "scrolling" else None
                rows, details = self.match(variant, prepare=prepare_pause, compare_reference=True, zss=zss)
                self.assertEqual([8, 9, 10, 10, 10, 10, 10, 11],
                                 [row["players"][0]["state_time"] for row in rows[3:11]])
                self.assertEqual([8, 8, 8, 8, 8, 8, 8],
                                 [row["players"][1]["state_time"] for row in rows[3:10]])
                self.assertEqual([rows[4]["time"]] * 7, [row["time"] for row in rows[4:11]])
                stage_ticks = [row.get("stage_tick", row["tick"]) for row in details[4:11]]
                expected_ticks = [row["tick"] for row in rows[4:11]] if variant == "scrolling" else [rows[4]["tick"]] * 7
                self.assertEqual(expected_ticks, stage_ticks)
                self.assertEqual(218, rows[6]["players"][1]["action"])
                self.assertEqual(218 if buffered else 0, rows[10]["players"][1]["state"])

    def test_super_pause_suspends_the_regular_countdown_and_emits_the_flash(self):
        rows, details = self.match("super", prepare=prepare_super_pause, compare_reference=True)
        self.assertEqual([10, 11, 11, 11, 11, 11, 11, 12],
                         [row["players"][0]["state_time"] for row in rows[6:14]])
        self.assertEqual(218, rows[13]["players"][1]["state"])
        self.assertEqual(219, rows[6]["players"][0]["action"])
        self.assertEqual(30, details[6]["player1"]["hit"]["power"])
        self.assertEqual([(7, 0.75), (8, 0.75), (9, 0.75)], [
            (index, row["super_pause_brightness"])
            for index, row in enumerate(details) if "super_pause_brightness" in row])
        self.assertTrue(details[7]["player1"]["ignore_super_pause_darkening"])
        self.assertFalse(details[7]["player2"].get("ignore_super_pause_darkening", False))
        sound = details[6]["sound_events"][0]
        self.assertEqual((1, 3, 0, 100), (sound["slot"], sound["group"], sound["number"], sound["volume_scale"]))
        flash = details[6]["explods"][0]
        self.assertEqual((220, -6, -18), (flash["action"], flash["position"]["x"], flash["position"]["y"]))
        self.assertEqual(1, details[9]["explods"][0]["presented"]["element_index"])

    def test_game_var_reads_global_pause_clocks_and_the_default_mode(self):
        _, details = self.match("super", prepare=prepare_super_pause, capture_clipboard=True, zss="""
[StateDef -4]
if RoundState = 2 && TeamSide = 1 {
    DisplayToClipboard { text: "%d %d %d %d";
        params: GameVar(pausetime), GameVar(superpausetime), PauseTime, GameVar(persistlife) }
}
""")
        sample = [list(map(int, row["player1"]["debug_clipboard"][0].split())) for row in details]
        self.assertEqual([frame[:2] for frame in sample[6:11]], [[4, 0], [3, 3], [3, 2], [3, 1], [3, 0]])
        self.assertEqual({frame[3] for frame in sample}, {0})
        self.assertTrue(any(regular != local for regular, _, local, _ in sample))

    def test_super_pause_defense_factor_applies_only_to_the_existing_combo(self):
        for scenario, expected_life in (("opening", 910), ("combo", 932)):
            with self.subTest(scenario=scenario):
                rows, _ = self.match(scenario, prepare=prepare_super_defense, compare_reference=True)
                self.assertEqual(expected_life, rows[-1]["players"][1]["life"])

    def test_defence_multiplier_is_committed_after_scripts_before_each_collision(self):
        for scenario, damage in (
            ("legacy", (45, 90)), ("ikemen", (23, 23)), ("multiply-when-hit", (45, 23)),
            ("redirect", (90, 90)), ("invalid-redirect", (45, 45)),
        ):
            with self.subTest(scenario=scenario):
                def prepare(game, _):
                    tape = prepare_super_defense(game, "combo")
                    fighter = game / cases.FIGHTER
                    if scenario == "ikemen":
                        fighter.write_text(fighter.read_text().replace("[Info]", "[Info]\nikemenversion = 1.0.0"))
                    cns = fighter.with_name("walker.cns")
                    text, tail = cns.read_text().split("[State 200, apply the combo defense factor]", 1)
                    text += "[State 200, release]" + tail.split("[State 200, release]", 1)[1]
                    if scenario in ("redirect", "invalid-redirect"):
                        redirect = "ID + 1" if scenario == "redirect" else "ID + 99"
                        fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = defence.zss"))
                        fighter.with_name("defence.zss").write_text(f"""[Statedef -2]
if TeamSide = 1 && RoundState = 2 {{
    DefenceMulSet {{ redirectID: {redirect}; value: IfElse(TeamSide = 1, .5, 2); mulType: 1; onHit: 0 }}
}}
""")
                    else:
                        options = "mulType = 1\nonHit = 1\n" if scenario == "multiply-when-hit" else ""
                        text += f"""
[Statedef -2]
[State -2, set defence while idle]
type = DefenceMulSet
trigger1 = TeamSide = 2 && RoundState = 2 && StateNo = 0
value = 2
{options}"""
                    cns.write_text(text)
                    return tape

                rows, _ = self.match(scenario, prepare=prepare, compare_reference=True)
                lives = [row["players"][1]["life"] for row in rows]
                self.assertEqual(tuple(before - after for before, after in zip(lives, lives[1:]) if before != after),
                                 damage)

    def test_contact_installs_hurt_state_before_life_is_debited(self):
        rows, _ = self.match("near")
        self.assertEqual([(5, 5000, 1000, 3), (6, 5000, 955, 2)], [
            (f["frame"], f["players"][1]["state"], f["players"][1]["life"], f["players"][0]["hit_pause_time"])
            for f in rows[5:7]])

    def test_throw_borrows_states_and_air_then_returns_to_defenders_character(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            for entry in tape["inputs"]:
                entry[1] = 0
            tape["inputs"].extend([[0, 0]] * 14)
            attacker = (game / cases.FIGHTER).parent
            defender = game / "chars/second"
            definition = defender / "reference-walker.def"
            definition.write_text(definition.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            state = attacker / "walker.cns"
            text = state.read_text().replace("attr = S, NA", "attr = S, NT\np1stateno = 810\np2stateno = 820")
            state.write_text(text.replace("pausetime = 3,5", "pausetime = 0,0") + """
[Statedef 810]
type = S
movetype = A
physics = N
anim = 200
velset = 0,0

[Statedef 820]
type = A
movetype = H
physics = N
velset = 0,0

[State 820, Defence reacts using attacker AIR and its own sprites]
type = ChangeAnim2
trigger1 = Time = 0 && PrevStateNo = 5000
value = 820

[State 820, The next state is still owned by the attacker]
type = ChangeState
trigger1 = Time = 3
value = 821

[Statedef 821]
type = A
movetype = H
physics = N
velset = 1,-2

[State 821, Return to own states, AIR and coordinate scale]
type = SelfState
trigger1 = Time = 4
value = 0
""")
            with (attacker / "walker.air").open("a") as air:
                air.write("\n[Begin Action 820]\n0,0,5,-2,1\n0,0,11,0,1\n0,0,0,8,-1\n")
            return tape

        brief, detailed = self.match("priority", prepare=prepare)
        contact = next(i for i, f in enumerate(brief) if f["players"][0]["state"] == 810)
        defender = [row["player2"] for row in detailed]
        self.assertEqual((defender[contact]["state"], defender[contact]["state_time"], defender[contact]["local_scale"]),
                         (820, 0, 1))
        self.assertEqual((defender[contact]["position"]["x"], defender[contact - 1]["position"]["x"]),
                         (18, 36))
        self.assertEqual((defender[contact + 1]["action"], defender[contact + 1]["foreign_animation_slot"]),
                         (820, 1))
        self.assertEqual(defender[contact + 4]["state"], 821)
        self.assertEqual((defender[contact + 8]["state"], defender[contact + 8]["local_scale"]), (0, 0.5))
        self.assertNotIn("foreign_animation_slot", defender[contact + 8])

    def test_hitdef_guard_distance_applies_the_legacy_and_axis_specific_ranges_in_order(self):
        for fields, in_guard_distance in (("guard.dist = 0", False),
                                          ("guard.dist = 60,0\nguard.dist.width = -1,0", True),
                                          ("guard.dist = 60,0\nguard.dist.width = 0,0", False)):
            with self.subTest(fields=fields):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    for entry in tape["inputs"][4:]:
                        entry[1] = 8
                    state = (game / cases.FIGHTER).with_name("walker.cns")
                    state.write_text(state.read_text().replace("guardflag = MA", f"guardflag = MA\n{fields}") + """
[Statedef -2]
[State -2, Expose proximity guard in the position trace]
type = PosAdd
trigger1 = TeamSide = 2 && InGuardDist
x = 0.25
""")
                    return tape
                _, detailed = self.match("near", prepare=prepare, compare_reference=True)
                contact = next(frame for frame in detailed if frame["contacts"])
                self.assertEqual(contact["player2"]["hit"]["in_guard_distance"], in_guard_distance)

    def test_attack_dist_updates_the_active_guard_range_and_width_overrides_value(self):
        for distance, expected in (("value = 70,12", True), ("value = 70,12\nwidth = -1", False)):
            with self.subTest(distance=distance):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    for entry in tape["inputs"][4:]:
                        entry[1] = 8
                    state = (game / cases.FIGHTER).with_name("walker.cns")
                    script = state.read_text().replace("[State 200, release]", f"""
[State 200, change the range after declaring HitDef]
type = AttackDist
trigger1 = Time = 0
{distance}

[State 200, release]""")
                    state.write_text(script + """
[Statedef -2]
[State -2, expose InGuardDist in the Go and C# position traces]
type = PosAdd
trigger1 = TeamSide = 2 && InGuardDist
x = 0.25
""")
                    return tape
                _, frames = self.match("near", prepare=prepare, compare_reference=True)
                contact = next(frame for frame in frames if frame["contacts"])
                self.assertEqual(expected, contact["player2"]["hit"]["in_guard_distance"])

    def test_can_recover_uses_elapsed_fall_frames_and_the_hitdef_permission(self):
        for recover in (0, 1):
            with self.subTest(recover=recover):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    state = (game / cases.FIGHTER).with_name("walker.cns")
                    text = state.read_text().replace("ground.velocity = 0,0",
                        f"ground.velocity = 0,-2\nfall = 1\nfall.recover = {recover}\nfall.recovertime = 3")
                    text = text.replace("[State 5000, recover]", """[State 5000, Eligible to recover]
type = ChangeState
trigger1 = CanRecover
value = 206

[State 5000, recover]""")
                    state.write_text(text + """
[Statedef 206]
type = S
movetype = I
physics = N
anim = 0
ctrl = 1
velset = 0,0
""")
                    return tape
                _, detailed = self.match("near", prepare=prepare, compare_reference=True)
                contact = next(i for i, frame in enumerate(detailed) if frame["contacts"])
                eligible = next((i for i, row in enumerate(detailed) if row["player2"]["state"] == 206), None)
                self.assertEqual(eligible, contact + 4 if recover else None)

    def test_bad_damage_expression_reports_original_cns_location(self):
        self.match("near", bad_damage=True)

    def test_hit_filters_take_effect_and_expire_on_upstream_ticks(self):
        for controller, contact in (
            ("NotHitBy{value: S, NA; time: 1}", 5),
            ("NotHitBy{value: S, NA; time: 2}", 6),
            ("NotHitBy{value: C, NA; time: -1}", None),
            ("NotHitBy{attr: C, SA; slot: 1; time: -1}", 5),
            ("HitBy{value2: C, NA; time: -1}", None),
            ("HitBy{attr: C, SA; slot: 3; stack: 1; time: -1}\n"
             "  HitBy{attr: S, NA; slot: 4; stack: 1; time: -1}", 5),
            ("HitBy{playerno: 2; slot: 0; time: -1}", None),
        ):
            with self.subTest(controller=controller):
                script = "[StateDef -2]\nif RoundState = 2 && StateNo = 0 && Time = 8 {\n  " + controller + "\n}\n"
                trace, details = self.match("near", zss=script)
                hits = [frame["frame"] for frame, detail in zip(trace, details, strict=True) if detail["contacts"]]
                self.assertEqual(hits, [] if contact is None else [contact])
                self.assertEqual(trace[-1]["players"][1]["life"], 1000 if contact is None else 955)

    def test_juggle_spends_points_rejects_an_expensive_move_and_resets_on_recovery(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            tape = root / "input.json"
            tape.write_text(json.dumps(prepare_juggle(root / "game")))
            details = root / "details.json"
            run = subprocess.run([*self.cli, "--root", str(root / "game"), "--p1", cases.FIGHTER,
                "--p2", cases.FIGHTER, "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def",
                "--config", "reference/config.ini", "--input", str(tape), "--output", str(root / "trace.json"),
                "--details", str(details)], capture_output=True, text=True, timeout=30)
            self.assertEqual(0, run.returncode, run.stderr)
            frames = verify.read(details)
            contacts = [(index, frame["player1"]["state"]) for index, frame in enumerate(frames) if frame["contacts"]]
            self.assertEqual(contacts, [(5, 200), (26, 202), (27, 202), (50, 201)])
            self.assertEqual(frames[-1]["player2"]["life"], 820)

    def test_hitdef_air_juggle_replaces_the_state_cost_for_ikemen_characters(self):
        for ikemen, contacts in ((False, [5]), (True, [5, 15])):
            with self.subTest(ikemen=ikemen):
                def prepare(game, name):
                    tape = prepare_juggle(game)
                    tape["inputs"] = tape["inputs"][:20]
                    definition = game / cases.FIGHTER
                    if ikemen:
                        definition.write_text(definition.read_text().replace("mugenversion = 1.0",
                            "mugenversion = 1.0\nikemenversion = 1.0"))
                    fighter = definition.with_name("walker.cns")
                    before, follow_up = fighter.read_text().split("[Statedef 201]", 1)
                    follow_up = follow_up.replace("attr = S, NA", "attr = S, NA\nair.juggle = 1", 1)
                    fighter.write_text(before + "[Statedef 201]" + follow_up)
                    return tape

                _, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual([index for index, frame in enumerate(details) if frame["contacts"]], contacts)

    def test_projectile_air_juggle_checks_and_spends_the_authored_cost(self):
        for cost, contacts in ((1, [5, 13]), (2, [5, 26, 27])):
            with self.subTest(cost=cost):
                def prepare(game, name):
                    tape = prepare_juggle(game)
                    tape["inputs"] = tape["inputs"][:31]
                    fighter = (game / cases.FIGHTER).with_name("walker.cns")
                    before, follow_up = fighter.read_text().split("[Statedef 201]", 1)
                    follow_up = follow_up.replace(
                        "type = HitDef\ntrigger1 = Time = 0\nattr = S, NA",
                        f"type = Projectile\ntrigger1 = Time = 0\nattr = A, NP\n"
                        f"projanim = 930\nprojremovetime = 5\noffset = 30,-4,0\nair.juggle = {cost}", 1)
                    fighter.write_text(before + "[Statedef 201]" + follow_up)
                    with fighter.with_suffix(".air").open("a") as art:
                        art.write("\n[Begin Action 930]\nClsn1Default: 1\nClsn1[0] = -4,-20,12,-5\n0,0,0,0,1\n")
                    return tape

                _, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual([index for index, frame in enumerate(details) if frame["contacts"]], contacts)

    def test_state_entry_changes_the_live_power_bar_before_hit_awards(self):
        trace, details = self.match("near", prepare=prepare_power, round_ticks=POWER_ROUND_TIME)
        def powers(frame):
            return [frame[player]["hit"]["power"] for player in ("player1", "player2")]

        self.assertEqual([powers(details[index]) for index in (0, 3, 5, 6)], [[35, 35], [50, 35], [50, 35], [50, 12]])
        self.assertEqual(trace[6]["players"][1]["action"], 20)
        self.assertEqual(trace[6]["players"][1]["life"], 955)
        outro = next(index for index, frame in enumerate(trace) if frame["round_state"] == 3)
        self.assertEqual([fighter["state"] for fighter in trace[outro]["players"]], [203, 203])
        self.assertEqual(powers(details[outro]), [50, 12])

    def test_air_guard_uses_authored_or_inherited_velocity_and_control_time(self):
        for name, dx, dy, control in (("mirror", -4, -2, 4), ("partial", 4, -3, 1), ("default", 3.75, -3, 1)):
            with self.subTest(case=name):
                trace, detail = self.match(name, prepare=prepare_air_reaction)
                p2 = [row["players"][1] for row in trace]
                self.assertEqual((p2[5]["state"], p2[6]["life"]), (154, 993))
                self.assertEqual(detail[5]["player2"]["hit"]["control_time"], control)
                self.assertEqual(detail[5]["player2"]["hit"]["hit_time"], 8)
                self.assertEqual(p2[9]["state"], 155)
                lx, ly, _ = p2[8]["position"]
                self.assertEqual(p2[9]["position"], [lx + dx, ly + dy, 0])
                self.assertFalse(detail[9 + control - 1]["player2"]["control"])
                self.assertTrue(detail[9 + control]["player2"]["control"])

    def test_unguarded_air_hit_selects_its_own_reaction_and_duration(self):
        trace, detail = self.match("hit", prepare=prepare_air_reaction)
        p2 = [row["players"][1] for row in trace]
        self.assertEqual((p2[5]["state"], p2[6]["life"]), (5020, 955))
        self.assertEqual(p2[6]["position"], [20.5, -10, 0])
        self.assertEqual(detail[5]["player2"]["hit"]["hit_time"], 7)
        self.assertEqual(detail[5]["player2"]["hit"]["control_time"], 6)

        trace, detail = self.match("no-reaction", prepare=prepare_air_reaction)
        self.assertTrue(detail[5]["contacts"])
        self.assertEqual((trace[5]["players"][1]["state"], trace[6]["players"][1]["life"]), (204, 1000))
        self.assertEqual(trace[5]["players"][0]["hit_pause_time"], 0)

    def test_force_no_fall_clears_only_inherited_fall_before_applying_the_new_hit(self):
        cases_expected = (
            ("ground-clear", False, 0), ("ground-keep", True, -.001),
            ("air-clear", False, 0), ("air-keep", True, 0), ("air-reapply", True, 0),
        )
        for name, falling, velocity_y in cases_expected:
            with self.subTest(case=name):
                trace, detail = self.match(name, prepare=prepare_fall_override)
                contacts = [index for index, frame in enumerate(detail) if frame["contacts"]]
                self.assertEqual(contacts, [5, 15])
                self.assertTrue(detail[5]["player2"]["recovery"]["falling"])
                defender = detail[15]["player2"]
                self.assertEqual(defender["recovery"]["falling"], falling)
                self.assertEqual(defender["hit"]["hit_velocity"]["y"], velocity_y)
                self.assertEqual(trace[16]["players"][1]["action"], 5000 if falling else 20)
                self.assertEqual(trace[16]["players"][1]["life"], 910)

    def test_anim_elem_no_reads_relative_ticks_across_zero_frames_loops_and_hold_frames(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 12
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = anim-element.zss"))
            definition.with_name("anim-element.zss").write_text("""
[Statedef +1]
if RoundState = 2 && TeamSide = 1 {
    if Var(55) = 0 {
        ChangeAnim { value: 910 }
    } else if Var(55) = 9 {
        ChangeAnim { value: 911 }
    }
    Var(55) := Var(55) + 1;
    DisplayToClipboard { text: "%d %d %d %d";
        params: AnimElemNo(-1), AnimElemNo(0), AnimElemNo(2), AnimElemNo(7) }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("""
[Begin Action 910]
0,0,0,0,2
0,0,0,0,0
LoopStart
0,0,0,0,3
0,0,0,0,2
[Begin Action 911]
0,0,0,0,2
0,0,0,0,-1
""")
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, capture_clipboard=True)
        observed = [row["player1"]["debug_clipboard"][0] for row in details]
        self.assertEqual(observed[0], "(Undefined) 1 3 4")
        self.assertEqual(observed[9], "(Undefined) 1 2 2")
        self.assertEqual(observed[11], "1 2 2 2")

    def test_change_animation_seeks_while_the_hitpause_clock_stays_frozen(self):
        for name, action, element, elapsed, shown, backup in (
            ("seek", 200, 3, 1, 3, None),
            ("blocked", 200, 2, 0, 1, None),
            ("backup", 20, 0, 0, 1, 200),
            ("invalid", 200, 0, 0, 0, None),
        ):
            with self.subTest(case=name):
                trace, detail = self.match(name, prepare=prepare_hitpause_animation)
                rows = [frame["players"][0] for frame in trace]
                for i in range(6, 9):
                    player = rows[i]
                    self.assertEqual(player["state_time"], rows[5]["state_time"])
                    self.assertEqual((player["action"], player["air_element"], player["air_element_time"],
                                      player["draw_element"]), (action, element, elapsed, shown))
                    self.assertEqual(detail[i]["player1"].get("paused_draw_action"), backup)
                self.assertEqual([rows[i]["hit_pause_time"] for i in (5, 6, 7, 8)], [3, 2, 1, 0])
                self.assertEqual(rows[9]["state_time"], rows[8]["state_time"] + 1)
                self.assertNotIn("paused_draw_action", detail[9]["player1"])

    def test_downed_hitdef_keeps_down_time_and_selects_floor_or_air_velocity(self):
        for name, height, duration, velocity, fall_y in (
            ("floor", 0, 14, (-2, -1), 0), ("bounce", 0, 14, (-2, -1), -4),
            ("inherited", 0, 20, (-1, -2), 0), ("off-floor", -2, 14, (-1, -2), -4),
            ("flat", 0, 14, (-2, 0), -4),
        ):
            with self.subTest(case=name):
                reaction = 5080 if height == 0 else 5020
                zss = f"""[StateDef -2]
if TeamSide = 2 && RoundState = 2 && StateNo = 0 {{
    ChangeState {{value: 215}}
}}

[StateDef 215; type: L; movetype: I; physics: N; anim: 0; ctrl: 0;]
if Time = 0 {{
    PosSet {{y: {height}}}
}}

[StateDef {reaction}; type: L; movetype: H; physics: N; anim: 0; ctrl: 0;]
if Time = 0 && GetHitVar(ctrltime) = {duration} && GetHitVar(fall.yvel) = {fall_y} {{
    ChangeAnim {{value: 20}}
}}
if HitShakeOver {{
    HitVelSet {{x: 1; y: 1; z: 1}}
}}
"""
                rows, detail = self.match(name, prepare=prepare_downed_hit, zss=zss)
                target = [frame["players"][1] for frame in rows]
                self.assertEqual((target[5]["state"], target[6]["action"], target[6]["life"]), (reaction, 20, 955))
                self.assertEqual(detail[5]["player2"]["hit"]["hit_time"], duration + 1)
                self.assertEqual(detail[5]["player2"]["hit"]["control_time"], duration)
                self.assertEqual(target[6]["position"][1], 15 if height == 0 and velocity[1] != 0 else height)
                self.assertEqual(detail[12]["player2"]["velocity"], dict(zip(("x", "y", "z"), (*velocity, 0))))

    def test_zss_hitpause_allows_only_the_decorated_branch_and_its_function(self):
        recovery = """
        let element = call RecoveryElement();
        ChangeAnim {value: 200; elem: $element; elemtime: 4 - HitPauseTime}
"""
        variants = (
            """
if MoveContact && HitPauseTime > 0 {
    ignoreHitPause persistent(0) {
%s
    }
    ChangeAnim {value: 20}
}
""",
            """
if HitPauseTime = 0 {
    Null {}
} else persistent(0) ignoreHitPause if MoveContact {
%s
}
""",
        )
        for variant in variants:
            with self.subTest(variant=variant):
                rows, _ = self.match("near", prepare=prepare_zss_hitpause, zss=ZSS_HITPAUSE_STRIKE + variant % recovery)
                attacker = [frame["players"][0] for frame in rows]
                self.assertEqual([(p["action"], p["air_element"], p["air_element_time"], p["draw_element"])
                                  for p in attacker[6:9]], [(200, 3, 1, 3)] * 3)
                self.assertEqual([p["state_time"] for p in attacker[6:9]], [attacker[5]["state_time"]] * 3)

    def test_zss_hitpause_enters_the_new_state_before_its_statedef_applies(self):
        jump = """
ignoreHitPause if MoveContact && HitPauseTime > 0 {
    ChangeState {value: 201}
}

[Statedef 201; type: S; movetype: I; physics: N; anim: 0; ctrl: 1;]
ignoreHitPause {
    if HitPauseTime = 3 {
        ChangeAnim {value: 200; elem: 4; elemtime: 1}
    }
}
"""
        rows, detail = self.match("near", prepare=prepare_zss_hitpause, zss=ZSS_HITPAUSE_STRIKE + jump)
        attacker = [frame["players"][0] for frame in rows]
        self.assertEqual([(p["state"], p["state_time"], p["action"]) for p in attacker[5:10]],
                         [(200, 3, 200), (201, 0, 200), (201, 0, 200), (201, 0, 200), (201, 1, 0)])
        self.assertEqual([frame["player1"]["control"] for frame in detail[6:10]], [False] * 3 + [True])

    def test_statedef_facep2_waits_for_state_entry_after_hitpause(self):
        jump = """
ignoreHitPause if MoveContact && HitPauseTime > 0 {
    PosSet {x: 64}
    ChangeState {value: 201}
}

[Statedef 201; type: S; movetype: A; physics: N; ctrl: 0; facep2: 1;]
"""
        rows, _ = self.match("near", prepare=prepare_zss_hitpause, zss=ZSS_HITPAUSE_STRIKE + jump)
        attacker = [frame["players"][0] for frame in rows]
        self.assertEqual([p["facing"] for p in attacker[5:10]], [1, 1, 1, 1, -1])
        self.assertEqual([p["state"] for p in attacker[5:10]], [200, 201, 201, 201, 201])

    def test_force_stand_uses_the_authored_value_before_the_reaction_state(self):
        for settings, velocity, reaction, observed_action in (
            ("", 0, 5010, 20),
            ("forcestand = Time = 0", 0, 5000, 20),
            ("", -2, 5000, 20),
            ("forcestand = 0", -2, 5010, 20),
            ("fall = 1", 0, 5010, 20),
            ("forcestand = 1", 0, 5070, 0),
            ("forcestand = 1\np2stateno = 216", 0, 216, 20),
        ):
            with self.subTest(settings=settings, velocity=velocity, reaction=reaction):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    original = script.read_text().replace(
                        "ground.velocity = 0,0", f"ground.velocity = 0,{velocity}\n{settings}")
                    if reaction == 5070:
                        original = original.replace("ground.type = High", "ground.type = Trip")
                    original = original.split("[Statedef 5000]", 1)[0]
                    original += """
[Statedef -3]
[State -3, crouch before contact]
type = ChangeState
trigger1 = RoundState = 2 && StateNo = 0 && TeamSide = 2
value = 215

[Statedef 215]
type = C
movetype = I
physics = N
anim = 0
ctrl = 0
"""
                    for state, condition in ((5000, "StateType = S"), (5010, "StateType = C"),
                                             (5070, "0"), (216, "StateType = C && PrevStateNo = 5010")):
                        original += f"""
[Statedef {state}]
type = U
movetype = H
physics = N
anim = 0
ctrl = 0

[State {state}, observe live posture]
type = ChangeAnim
trigger1 = Time = 0 && ({condition})
value = 20
"""
                    script.write_text(original)
                    return tape

                rows, detail = self.match("near", prepare=prepare, compare_reference=True)
                p2 = [frame["players"][1] for frame in rows]
                self.assertEqual((p2[5]["state"], p2[6]["action"], p2[6]["life"]), (reaction, observed_action, 955))
                self.assertFalse(detail[5]["contacts"][0]["guarded"])

    def test_envshake_starts_on_the_controller_tick_and_expires_after_its_duration(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            script = (game / cases.FIGHTER).with_name("walker.cns")
            with script.open("a") as stream:
                stream.write("""
[Statedef -3]
[State -3, shake the environment]
type = EnvShake
trigger1 = RoundState = 2 && Time = 5 && TeamSide = 1
time = 4
ampl = 2
freq = 180
""")
            return tape

        _, detail = self.match("near", prepare=prepare, compare_reference=True)
        offsets = [frame.get("shake", {}) for frame in detail]
        self.assertEqual([offset.get("y", 0) for offset in offsets], [0, 2, -2, 2, -2, 0, 0, 0])
        self.assertTrue(all(offset.get("x", 0) == 0 for offset in offsets))

    def test_hitdef_envshake_and_fallenvshake_sample_at_their_original_tick_boundaries(self):
        for case, contact_amplitude, fall_amplitude in (("near", 7, 5), ("priority", 3, 2)):
            with self.subTest(case=case):
                rows, detail = self.match(case, prepare=prepare_hit_envshake, compare_reference=True)
                contact = next(i for i, frame in enumerate(detail) if frame["contacts"])
                landing = next(i for i, frame in enumerate(rows) if frame["players"][1]["state"] == 5100)
                offsets = [frame.get("shake", {}).get("y", 0) for frame in detail]
                self.assertEqual(offsets[contact:contact + 2], [0, contact_amplitude])
                self.assertAlmostEqual(offsets[contact + 2], -2 * contact_amplitude / 3, places=6)
                self.assertEqual(offsets.index(fall_amplitude), landing)
                self.assertEqual(offsets[landing:landing + 4], [fall_amplitude, -fall_amplitude, fall_amplitude, 0])

        def prepare_guard(game, name):
            return prepare_hit_envshake(game, name, guarded=True)

        _, detail = self.match("near", prepare=prepare_guard, compare_reference=True)
        self.assertTrue(any(contact["guarded"] for row in detail for contact in row["contacts"]))
        self.assertTrue(all("shake" not in row for row in detail))

    def test_envshakevar_reads_the_match_timer_and_authored_values_before_the_offset_advances(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = shake.zss"))
            fighter.with_name("shake.zss").write_text("""[StateDef -3]
if RoundState = 2 && TeamSide = 1 {
    if Time = 5 { EnvShake { time: 4; ampl: -2; freq: 180; dir: 15; diradd: 5 } }
    let authored = Time = [5,9] && EnvShakeVar(freq) = 180 && EnvShakeVar(ampl) = 2 && EnvShakeVar(dir) = 15;
    let idle = Time != [5,9] && EnvShakeVar(freq) = 60 && EnvShakeVar(ampl) = 4 && EnvShakeVar(dir) = 0;
    PosSet { y: ifElse($authored || $idle, -EnvShakeVar(time), -99) }
}
""")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([frame["players"][0]["position"][1] for frame in rows], [0, -4, -3, -2, -1, 0, 0, 0])

    def test_angle_draw_multiplies_each_axis_then_resets_on_the_next_active_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = angle-draw.zss"))
            fighter.with_name("angle-draw.zss").write_text("""[StateDef -3]
if RoundState = 2 {
    if TeamSide = 1 {
        if Time = 4 {
            AngleDraw { scale: 2, 3 }
            AngleDraw { scale: .5, 2 }
        }
        if Time = 5 { AngleDraw { scale: .5 } }
        if Time = 6 { AngleDraw { redirectID: (Player(2), ID); scale: 3, .5 } }
    }
    PosSet { y: -4 * Scale X - 2 * Scale Y }
}
""")
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([[player["position"][1] for player in frame["players"]] for frame in rows],
                         [[-16, -6], [-4, -6], [-6, -13], [-6, -6], [-6, -6]])
        self.assertEqual([[frame[side].get("draw_scale") for side in ("player1", "player2")] for frame in details],
                         [[{"x": 1, "y": 6}, None], [{"x": .5, "y": 1}, None],
                          [None, {"x": 3, "y": .5}], [None, None], [None, None]])

    def test_ground_level_offset_changes_relative_y_then_resets_after_the_recipients_action(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True, zss="""
[StateDef -3]
if RoundState = 2 {
    if TeamSide = 1 && Time = 4 {
        GroundLevelOffset { redirectID: (Player(2), ID); value: 14 }
        PosSet { y: (Player(2), Pos Y) + (Player(2), GroundLevel) - 2 }
    }
    if TeamSide = 1 && Time = 5 {
        GroundLevelOffset { value: 5 }
        PosSet { y: -7 }
    }
    if TeamSide = 2 && Time = 4 {
        PosSet { y: GroundLevel + Pos Y - 5 }
    }
    if TeamSide = 2 && Time = 5 {
        PosSet { y: GroundLevel - 1 }
    }
}
""")
        self.assertEqual([[player["position"][1] for player in frame["players"]] for frame in rows],
                         [[-2, 9], [-2, -1], [-2, -1], [-2, -1]])

    def test_ground_level_offset_delays_aerial_landing_until_the_next_ground_is_reached(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        for offset, expected in ((0, [52, 52, 52, 52]), (12, [932, 932, 52, 52])):
            with self.subTest(offset=offset):
                rows, _ = self.match("near", prepare=prepare, compare_reference=True, zss=f"""
[StateDef -3]
if RoundState = 2 && TeamSide = 1 && StateNo = 0 && Time = 4 {{
    PosSet {{ y: -2 }}
    ChangeState {{ value: 932 }}
}}

[StateDef 932; type: A; movetype: I; physics: A; anim: 0; ctrl: 0; velset: 0, 3;]
if Time < 2 {{ GroundLevelOffset {{ value: {offset} }} }}

[StateDef 52; type: S; movetype: I; physics: N; anim: 0; ctrl: 0; velset: 0, 0;]
""")
                self.assertEqual([frame["players"][0]["state"] for frame in rows], expected)

    def test_shadow_and_reflection_styles_are_independent_and_reset_on_the_next_action(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        _, details = self.match("near", prepare=prepare, compare_reference=True, zss="""
[StateDef -3]
if TeamSide = 1 && RoundState = 2 {
    if Time = 4 {
        ModifyShadow { redirectID: (Player(2), ID); color: 12, 400, -2; intensity: -1 }
        ModifyReflection { intensity: 0 }
    }
    if Time = 5 {
        ModifyShadow { color: 20 }
        ModifyShadow { intensity: 256 }
        ModifyReflection { color: 1, 2, 3 }
    }
}
""")
        self.assertEqual([frame["player1"].get("shadow_style") for frame in details],
                         [None, {"color": 0x140000, "intensity": 255}, None, None])
        self.assertEqual([frame["player2"].get("shadow_style") for frame in details],
                         [{"color": 0x0cff00, "intensity": 0}, None, None, None])
        self.assertEqual([frame["player1"].get("reflection_style") for frame in details],
                         [{"intensity": 0}, {"color": 0x010203}, None, None])
        self.assertTrue(all("reflection_style" not in frame["player2"] for frame in details))

    def test_lifeadd_observes_redirection_healing_and_lethality_in_compiler_order(self):
        for modern, expected in (
            (False, [950, 1000, 983, 1, 1000, 999, 1000]),
            (True, [950, 975, 958, 1, 1000, 999, 999]),
        ):
            with self.subTest(modern=modern):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 7
                    fighter = game / cases.FIGHTER
                    if modern:
                        fighter.write_text(fighter.read_text().replace(
                            "mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0"))
                    cns = fighter.with_name("walker.cns")
                    cns.write_text(cns.read_text().replace("defence = 100", "defence = 400"))
                    return tape

                rows, _ = self.match("near", prepare=prepare, zss="""[Statedef -4]
if RoundState = 2 && TeamSide = 1 {
    let opponent = Enemy,ID;
    Var(55) := Var(55) + 1;
    switch Var(55) {
    case 1:
        LifeAdd { redirectid: -1000; absolute: Var(54) := 99; value: Var(54) := 200 }
        LifeAdd { redirectid: $opponent; value: -200 + Var(54) }
    case 2:
        LifeAdd { redirectid: $opponent; value: 100; absolute: 0 }
    case 3:
        LifeAdd { redirectid: $opponent; value: -(Var(54) + 16); absolute: Var(54) := 1 }
    case 4:
        LifeAdd { redirectid: $opponent; value: -4000 + (Var(54) * 100); kill: Var(54) := 0 }
    case 5:
        LifeAdd { redirectid: $opponent; value: 2000; absolute: 1 }
    case 6:
        LifeAdd { redirectid: $opponent; value: -1 }
    case 7:
        LifeAdd { redirectid: $opponent; value: 1 }
    }
}
""")
                self.assertEqual([frame["players"][1]["life"] for frame in rows], expected)
                self.assertTrue(all(frame["players"][0]["life"] == 1000 for frame in rows))

    def test_hitfalldamage_consumes_the_authored_damage_on_the_landing_tick(self):
        for defence, fall_damage, fall_kill, life in (
            (100, 70, None, 885), (200, 70, None, 942), (100, -30, None, 985),
            (100, 1300, 0, 1), (100, 1300, None, 0),
        ):
            with self.subTest(defence=defence, fall_damage=fall_damage, fall_kill=fall_kill):
                def prepare(game, name):
                    tape = prepare_hit_envshake(game, name)
                    if life == 0:
                        tape["inputs"] = tape["inputs"][:12]
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    text = script.read_text().replace("defence = 100", f"defence = {defence}")
                    fields = f"fall.damage = {fall_damage}\n"
                    if fall_kill is not None:
                        fields += f"fall.kill = {fall_kill}\n"
                    script.write_text(text.replace("fall = 1\n", "fall = 1\n" + fields, 1) + """
[State 5100, apply the fall damage on contact with the ground]
type = HitFallDamage
trigger1 = 1

[State 5100, read the consumed value in the same script tick]
type = ChangeAnim
trigger1 = GetHitVar(fall.damage) = 0
value = 20
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                target = [frame["players"][1] for frame in rows]
                landing = next(i for i, player in enumerate(target) if player["state"] == 5100)
                self.assertEqual(target[landing - 1]["life"], 955 if defence == 100 else 977)
                self.assertEqual(target[landing]["action"], 20)
                self.assertTrue(all(player["life"] == life for player in target[landing:]))

    def test_stage_edge_distances_include_camera_limit_facing_and_redirected_scale(self):
        expected = {
            0: ["1 1 49 404 49 404 319 134", "2 1 -36 490 -36 490 319 134",
                "3 -1 490 -36 490 -36 319 134", "4 -1 490 -36 490 -36 319 134", "5 -1 490 -36 490 -36 319 134"],
            1: ["1 1 49 351 49 351 266 134", "2 1 -36 437 -36 437 266 134",
                "3 -1 437 -36 437 -36 266 134", "4 -1 437 -36 437 -36 266 134", "5 -1 437 -36 437 -36 266 134"],
        }

        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 5
            stage = game / "stages/reference-flat.def"
            stage.write_text(stage.read_text().replace("mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0")
                .replace("startx = 0", "startx = 26").replace("boundleft = -160", "boundleft = -220")
                .replace("boundright = 160", "boundright = 260").replace("zoomout = 1", f"zoomout = .75\nautozoom = {autozoom}")
                .replace("p1startx = -18", "p1startx = -80").replace("p2startx = 18", "p2startx = 90")
                .replace("leftbound = -1000", "leftbound = -178.5").replace("rightbound = 1000", "rightbound = 850")
                .replace("screenleft = 15", "screenleft = 26").replace("screenright = 15", "screenright = 37")
                .replace("autoturn = 1", "autoturn = 0").replace("localcoord = 320,240", "localcoord = 640,480")
                + "\n[Scaling]\ntopscale = .8\n")
            second = game / "chars/second/reference-walker.def"
            second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            return tape

        for autozoom, samples in expected.items():
            with self.subTest(autozoom=autozoom):
                self.match("priority", prepare=prepare, console_lines=[f"[trace-console] edges {row}" for row in samples],
                           zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    ScreenBound { value: 0; movecamera: 0,0; stagebound: 0 }
    if var(55) = 2 { PosAdd { x: -85.5 } }
    if var(55) = 3 { Turn {} }
    PrintToConsole { text: "[trace-console] edges %d %d %d %d %d %d %d %d";
        params: var(55), Facing, StageBackEdgeDist, StageFrontEdgeDist, StageBackEdge, StageFrontEdge,
            (P2, StageBackEdgeDist), (P2, StageFrontEdgeDist) }
}
""")

    def test_depth_controller_limits_stage_edges_and_expires_on_the_next_active_tick(self):
        for direction, z, edge, clamped in (("top", -19, "7", -13), ("bottom", 19, "0,6", 14)):
            with self.subTest(edge=direction):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 21
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -20\nbotbound = 20"))
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    with script.open("a") as target:
                        target.write(f"""
[Statedef -3]
[State -3, Set the scripted position]
type = PosSet
trigger1 = TeamSide = 1 && RoundState = 2
z = {z}

[State -3, Apply the edge offsets during one tick]
type = Depth
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 8
edge = {edge}
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                positions = [row["players"][0]["position"][2] for row in rows]
                tick = positions.index(clamped)
                self.assertEqual(positions[tick:tick + 2], [clamped, z])

    def test_depth_bound_triggers_read_live_offsets_and_scale_redirected_distances(self):
        rows, _ = self.match("priority", prepare=prepare_depth_bound_triggers, compare_reference=True)
        players = [row["players"] for row in rows]
        self.assertEqual([p1["position"][1] for p1, _ in players], [0, -3, -4, -5, -5, -6, -6, -6])
        self.assertEqual([p2["action"] for _, p2 in players], [901] + [902] * 3 + [903] * 4)
        self.assertEqual([p2["position"][2] for _, p2 in players], [-14.25, 28, 28, 28, -22.5, -20.5, -20.5, -20.5])

    def test_depth_player_offsets_affect_hit_boxes_until_the_controller_expires(self):
        for controller_time, connects in ((8, False), (9, True)):
            with self.subTest(controller_time=controller_time):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -20\nbotbound = 20\np2startz = 8"))
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    text = script.read_text().replace("[Size]", "[Size]\ndepth = 2,3", 1)
                    text = text.replace("damage = 45,0", "damage = 45,0\nattack.depth = 0,5", 1)
                    script.write_text(text + f"""
[Statedef -3]
[State -3, Enlarge the body depth for one tick]
type = Depth
trigger1 = TeamSide = 2 && RoundState = 2 && Time = {controller_time}
player = 1
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(rows[-1]["players"][1]["life"], 955 if connects else 1000)

    def test_scale_z_reads_the_previous_action_finish_with_original_stage_versions(self):
        for mode in ("legacy", "mugen-one", "ikemen-old", "ikemen-one", "coincident",
                     "localized", "wide-stage", "wide-characters"):
            with self.subTest(mode=mode):
                def prepare(game, _):
                    tape = cases.prepare(game, "near")
                    tape["inputs"] = [[0, 0] for _ in range(6)]
                    stage = game / "stages/reference-flat.def"
                    version = {
                        "legacy": "mugenversion = 2002.04.14",
                        "mugen-one": "mugenversion = 1.1",
                        "ikemen-old": "mugenversion = 1.0\nikemenversion = 0.99",
                    }.get(mode, "mugenversion = 1.0\nikemenversion = 1.0")
                    if mode == "localized":
                        version = "mugenversion = 1.1\n\n[en.Info]\nikemenversion = 1.0"
                    stage_text = stage.read_text().replace("mugenversion = 1.0", version)
                    if mode == "wide-stage":
                        stage_text = stage_text.replace("320,240", "640,480")
                    spawn_z = 20 if mode == "wide-stage" else 10
                    stage_text = stage_text.replace("p1starty = 0", f"p1starty = 0\np1startz = {spawn_z}"
                                                                       "\ntopbound = -200\nbotbound = 200")
                    bottom = 10 if mode == "coincident" else 30
                    section = "en.Scaling" if mode == "localized" else "Scaling"
                    stage.write_text(stage_text + f"\n[{section}]\ntopz = 10\nbotz = {bottom}\ntopscale = .5\nbotscale = 1.5\n")
                    fighter = game / cases.FIGHTER
                    text = fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = scale-z.zss")
                    scale = 2 if mode == "wide-characters" else 1
                    if scale == 2:
                        text = text.replace("320,240", "640,480")
                    fighter.write_text(text)
                    fighter.with_name("scale-z.zss").write_text(f"""[Statedef -2]
if TeamSide = 1 && RoundState = 2 {{
    PosSet {{ y: -1 - 16 * Scale Z }}
    if var(0) = 0 {{
        PosSet {{ z: {20 * scale} }}
    }} else if var(0) = 1 {{
        PosSet {{ z: {60 * scale} }}
    }} else if var(0) = 2 {{
        PosSet {{ z: {-10 * scale} }}
    }} else {{
        PosSet {{ z: {10 * scale} }}
    }}
    var(0) := var(0) + 1;
}}
""")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                depths = [frame["players"][0]["position"][1] for frame in rows]
                expected = [-17] * 6 if mode in ("mugen-one", "ikemen-old", "coincident") else [-9, -17, -49, -1, -9, -9]
                self.assertEqual(depths, expected)

    def test_depth_projection_keeps_logical_position_separate_from_sprite_origin(self):
        rows, details = self.match("near", prepare=prepare_sprite_depth, compare_reference=True)
        self.assertEqual([frame["players"][0]["position"] for frame in rows[:2]],
                         [[-18, -7, 24], [-18, -7, 40]])
        for frame, depth, scale, y in ((details[0], 24, 1.25, 33), (details[1], 40, 1.75, 59)):
            center = (frame["view_left"] + frame["view_right"]) / 2
            self.assertEqual(frame["player1"]["depth_projection"],
                             {"x": (-14 - center) * scale + center, "y": y, "scale": scale, "priority": depth})
            self.assertEqual(frame["player2"]["depth_projection"],
                             {"x": (14 - center) * .75 + center, "y": 12.25, "scale": .75, "priority": 8})

    def test_stage_depth_pushes_overlapping_players_on_the_original_axis(self):
        for target_z, expected in ((4, ([-5, 0, -1], [5, 0, 5])), (7, ([-5, 0, 0], [5, 0, 7]))):
            with self.subTest(target_z=target_z):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 21
                    stage = game / "stages/reference-flat.def"
                    text = stage.read_text().replace("[PlayerInfo]",
                        f"[PlayerInfo]\ntopbound = -20\nbotbound = 20\np2startz = {target_z}")
                    stage.write_text(text.replace("p1startx = -18", "p1startx = -5")
                        .replace("p2startx = 18", "p2startx = 5"))
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(tuple(actor["position"] for actor in rows[-1]["players"]), expected)

    def test_depth_extension_preserves_flat_fight_and_respects_stage_bounds(self):
        def play(z, bound=None):
            def prepare(game, name):
                tape = cases.prepare(game, name)
                tape["seed"] = 1729
                tape["inputs"] = [[16 if i == 3 else 0, 0] for i in range(12)]
                if bound is not None:
                    stage = game / "stages/reference-flat.def"
                    st = stage.read_text().replace("[PlayerInfo]", f"[PlayerInfo]\ntopbound = -20\nbotbound = {bound}")
                    stage.write_text(st)
                return tape
            script = None if z is None else f"""[Statedef -2]
if TeamSide = 2 && RoundState = 2 {{
    Depth {{ value: 3,3 }}
    PosSet {{ z: {z} }}
}}
"""
            return self.match("near", prepare=prepare, zss=script, game_mode="quickvs")

        def planar(rows):
            return [dict(row, players=[dict(p, position=p["position"][:2]) for p in row["players"]])
                    for row in rows]

        default, _ = play(None)
        flat_extension, _ = play(16)
        self.assertEqual(planar(default), planar(flat_extension))
        for z, bound, expected_z, life in ((16, 20, 16, 1000), (0, 20, 0, 955), (30, 12, 9, 955)):
            with self.subTest(z=z, bound=bound):
                rows, details = play(z, bound)
                self.assertEqual(rows[-1]["players"][1]["position"][2], expected_z)
                self.assertEqual(rows[-1]["players"][1]["life"], life)
                self.assertEqual(any(frame["contacts"] for frame in details), life < 1000)

    def test_hitdef_attack_depth_uses_stage_and_asymmetric_character_extents(self):
        cases_to_check = [
            ("disabled-stage", False, 0, "-5,-5", True),
            ("separated-front", True, 8, "12,5", False),
            ("touching-front", True, 8, "0,2 + 4", True),
            ("separated-back", True, -9, "5,12", False),
            ("touching-back", True, -9, "6", True),
            ("default-character-depth", True, 8, None, True),
        ]
        for case, stage_has_depth, target_z, attack_depth, connects in cases_to_check:
            with self.subTest(case=case):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    stage = game / "stages/reference-flat.def"
                    if stage_has_depth:
                        stage.write_text(stage.read_text().replace("[PlayerInfo]", (
                            f"[PlayerInfo]\ntopbound = -20\nbotbound = 20\np2startz = {target_z}")))
                    character = (game / cases.FIGHTER).with_name("walker.cns")
                    text = character.read_text().replace("[Size]", "[Size]\ndepth = 2,3\nattack.depth = 1,6", 1)
                    if attack_depth is not None:
                        text = text.replace("damage = 45,0", f"damage = 45,0\nattack.depth = {attack_depth}", 1)
                    character.write_text(text)
                    return tape

                rows, detail = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(any(frame["contacts"] for frame in detail), connects)
                self.assertEqual(rows[-1]["players"][1]["life"], 955 if connects else 1000)

    def test_hitdef_depth_is_used_by_projectiles_and_compares_two_attacks_for_reversals(self):
        for use, bottom, counter_top, reversed_hit, life in (
            ("projectile", 5, 0, False, 1000), ("projectile", 6, 0, False, 955),
            ("reversal", 7, 1, False, 955), ("reversal", 2, 5, False, 1000),
            ("reversal", 3, 5, True, 1000), ("reversal", 6, 5, True, 1000),
        ):
            with self.subTest(use=use, bottom=bottom, counter_top=counter_top):
                def prepare(game, name):
                    tape = (prepare_reversal(game, name, "reversed") if use == "reversal"
                            else prepare_hit_override_effect(game, name, "projectile-different"))
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -20\nbotbound = 20\np2startz = 8"))
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    text = script.read_text().replace("[Size]", "[Size]\ndepth = 2,3", 1)
                    text = text.replace("damage = 45,0", f"damage = 45,0\nattack.depth = 0,{bottom}", 1)
                    text = text.replace("reversal.attr = SA,AA", f"reversal.attr = SA,AA\nattack.depth = {counter_top},0", 1)
                    script.write_text(text)
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(any(hit.get("reversed") for frame in details for hit in frame["contacts"]), reversed_hit)
                self.assertEqual(rows[-1]["players"][1]["life"], life)

    def test_hitdef_mindist_moves_the_defender_on_the_recovery_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            script = (game / cases.FIGHTER).with_name("walker.cns")
            script.write_text(script.read_text().replace("damage = 45,0", "damage = 45,0\nmindist = 50", 1))
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if frame["contacts"])
        self.assertEqual([row["players"][1]["position"][0] for row in rows[contact:contact + 3]], [18, 32, 32])

    def test_hitdef_maxdist_and_snap_use_the_authored_axis_bounds(self):
        for fields, result in (("maxdist = 34,-7", [16, -7]),
                               ("mindist = 50,-1\nmaxdist = 52,-2\nsnap = 46,-8", [28, -8])):
            with self.subTest(fields=fields):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    script.write_text(script.read_text().replace("damage = 45,0", f"damage = 45,0\n{fields}", 1))
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                contact = next(i for i, frame in enumerate(details) if frame["contacts"])
                self.assertEqual(rows[contact]["players"][1]["position"][:2], [18, 0])
                self.assertEqual(rows[contact + 1]["players"][1]["position"][:2], result)

    def test_hitdef_snap_follows_the_attacker_until_the_authored_release_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            script = (game / cases.FIGHTER).with_name("walker.cns")
            text = script.read_text().replace("pausetime = 3,5", "pausetime = 0,5\nsnap = 40,-8,0,3", 1)
            text = text.replace("[State 200, release]", """[State 200, move after the hit]
type = VelSet
trigger1 = MoveHit
x = 2

[State 200, release]""", 1)
            text = text.replace("[State 5000, recover]", """[State 5000, mark the end of the snap]
type = ChangeAnim
trigger1 = !GetHitVar(isbound)
value = 20

[State 5000, recover]""", 1)
            script.write_text(text)
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if frame["contacts"])
        snapshots = [row["player2"].get("target_binding") for row in details[contact:contact + 5]]
        self.assertEqual([snapshot and snapshot["remaining"] for snapshot in snapshots], [3, 2, 1, 0, None])
        self.assertEqual([row["players"][1]["action"] for row in rows[contact + 1:contact + 5]], [5000, 5000, 5000, 20])

    def test_hitdef_snap_keeps_horizontal_distance_reads_when_only_y_is_bound(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            script = (game / cases.FIGHTER).with_name("walker.cns")
            text = script.read_text().replace("pausetime = 3,5", "pausetime = 0,5\nsnap = 36,-8,0,3", 1)
            script.write_text(text.replace("[State 5000, recover]", """[State 5000, read P2BodyDist with only the Y axis bound]
type = ChangeAnim
trigger1 = Time = 0 && GetHitVar(isbound) && P2BodyDist X = 12
value = 20

[State 5000, recover]""", 1))
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if frame["contacts"])
        defender = rows[contact + 1]["players"][1]
        self.assertEqual((defender["position"][:2], defender["action"]), ([18, -8], 20))

    def test_hitdef_distance_offsets_are_visible_to_scripts_until_applied(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            script = (game / cases.FIGHTER).with_name("walker.cns")
            text = script.read_text().replace("damage = 45,0", "damage = 45,0\nsnap = 50,-6", 1)
            script.write_text(text.replace("[State 5000, recover]", """[State 5000, read the queued offsets]
type = ChangeAnim
trigger1 = Time = 0 && GetHitVar(xoff) = 14 && GetHitVar(yoff) = -6 && GetHitVar(zoff) = 0
value = 20

[State 5000, the applied offsets are no longer pending]
type = ChangeAnim
trigger1 = Time = 1 && GetHitVar(xoff) = 0 && GetHitVar(yoff) = 0
value = 5000

[State 5000, recover]""", 1))
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if frame["contacts"])
        self.assertEqual([row["players"][1]["action"] for row in rows[contact + 1:contact + 3]], [20, 5000])

    def test_hitdef_mindist_uses_the_original_comparison_before_coordinate_conversion(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            for frame in tape["inputs"]:
                frame[1] = 0
            file = game / cases.FIGHTER
            file.write_text(file.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            stage = game / "stages/reference-flat.def"
            stage.write_text(stage.read_text().replace("p1startx = -18", "p1startx = -9").replace("p2startx = 18", "p2startx = 9"))
            for script in game.glob("chars/*/walker.cns"):
                text = script.read_text().replace("ground.back = 12", "ground.back = 2").replace("ground.front = 12", "ground.front = 2")
                script.write_text(text.replace("damage = 45,0", "damage = 45,0\nmindist = 32", 1))
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if frame["contacts"])
        self.assertEqual([frame["players"][1]["position"][0] for frame in rows[contact:contact + 2]], [9, 7])

    def test_hitdef_maxdist_ignores_vertical_limits_on_standing_guard(self):
        def prepare(game, name):
            tape = from_hits("cases", HITS.parent / "guard").prepare(game, "guard")
            script = (game / cases.FIGHTER).with_name("walker.cns")
            script.write_text(script.read_text().replace("damage = 45,7", "damage = 45,7\nmaxdist = 34,-7", 1))
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        contact = next(i for i, frame in enumerate(details) if any(event["guarded"] for event in frame["contacts"]))
        self.assertEqual([frame["players"][1]["position"][:2] for frame in rows[contact:contact + 2]], [[18, 0], [16, 0]])

    def test_hitdefattr_uses_the_active_attack_and_both_attribute_groups(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            script = (game / cases.FIGHTER).with_name("walker.cns")
            text = script.read_text().replace("[State 200, release]", """[State 200, match the active normal]
type = ChangeAnim
trigger1 = Time = 1 && HitDefAttr != SC, HA && HitDefAttr != A, NA && HitDefAttr != S
value = Cond(HitDefAttr = SC, NT, NA, HA, 901, 0)

[State 200, stop being an attacking move]
type = StateTypeSet
trigger1 = Time = 2
movetype = I

[State 200, the retained attack no longer matches]
type = ChangeAnim
trigger1 = Time = 2 && HitDefAttr != SC, NA
value = 902

[State 200, release]""", 1)
            script.write_text(text)
            with script.with_suffix(".air").open("a") as air:
                for action in (901, 902):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("outside", prepare=prepare, compare_reference=True)
        attacker = [frame["players"][0] for frame in rows]
        first_attack = next(i for i, player in enumerate(attacker) if player["state"] == 200)
        self.assertEqual([player["action"] for player in attacker[first_attack:first_attack + 4]], [200, 901, 902, 902])

    def test_hitdefattr_uses_the_contact_posture_of_a_consumed_single_hit(self):
        for category, single_hit, switches in (("NT", None, True), ("NT", 0, False), ("NA", 1, True), ("NA", None, False)):
            with self.subTest(category=category, single_hit=single_hit):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    script = (game / cases.FIGHTER).with_name("walker.cns")
                    fields = f"attr = A, {category}"
                    if single_hit is not None:
                        fields += f"\nhitonce = {single_hit}"
                    text = script.read_text().replace("attr = S, NA", fields, 1).replace("pausetime = 3,5", "pausetime = 0,5", 1)
                    script.write_text(text.replace("[State 200, release]", f"""[State 200, remember the declared posture]
type = VarSet
trigger1 = Time = 0 && HitDefAttr = A, {category}
var(0) = 1

[State 200, observe the contact posture in the next script tick]
type = ChangeAnim
trigger1 = MoveHit && Var(0) && HitDefAttr = S, {category} && HitDefAttr != A, {category}
value = 901
persistent = 0

[State 200, release]""", 1))
                    with script.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                contact = next(i for i, frame in enumerate(details) if frame["contacts"])
                self.assertEqual(rows[contact + 1]["players"][0]["action"], 901 if switches else 200)

    def test_p2_state_and_move_types_read_the_opponent_in_character_update_order(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0] for _ in range(9)]
            script = (game / cases.FIGHTER).with_name("walker.cns")
            with script.open("a") as cns:
                cns.write("""
[Statedef -3]
[State -3, P2 crouches after the first playable tick]
type = ChangeState
trigger1 = TeamSide = 2 && RoundState = 2 && StateNo = 0 && Time = 5
value = 215

[State -3, P1 reads P2 crouching and idle]
type = ChangeAnim
trigger1 = TeamSide = 1 && P2StateType = C && P2MoveType != H
value = 901

[State -3, P1 reads P2 crouching in hit state]
type = ChangeAnim
trigger1 = TeamSide = 1 && P2StateType != A && P2MoveType = H
value = 902

[Statedef 215]
type = C
movetype = I
physics = N
anim = 0
ctrl = 0

[State 215, change P2 move type while keeping posture]
type = StateTypeSet
trigger1 = Time = 2
movetype = H
""")
            with script.with_suffix(".air").open("a") as air:
                for action in (901, 902):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows[:6]], [0, 0, 901, 901, 902, 902])

    def test_p2_redirection_uses_caller_units_and_only_redirects_one_operand(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            p2 = game / "chars/second/reference-walker.def"
            p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
            for script in game.glob("chars/*/walker.cns"):
                with script.open("a") as cns:
                    cns.write("""
[Statedef -3]
[State -3, read with a different index on each player]
type = VarSet
trigger1 = RoundState = 2
var(0) = TeamSide

[State -3, give P2 a distinguishable variable]
type = VarSet
trigger1 = RoundState = 2 && TeamSide = 2
var(1) = 77

[State -3, set P2 local position and velocity]
type = PosSet
trigger1 = RoundState = 2 && TeamSide = 2
y = -8

[State -3, set P2 local velocity]
type = VelSet
trigger1 = RoundState = 2 && TeamSide = 2
x = 2
y = -4

[State -3, keep the position fixed while retaining velocity]
type = PosFreeze
trigger1 = RoundState = 2 && TeamSide = 2

[State -3, observe the redirected values]
type = ChangeAnim
triggerall = RoundState = 2 && TeamSide = 1
triggerall = P2,Pos X + Pos X = 0 && P2,Pos Y = -4
triggerall = P2,Vel X = 1 && P2,Vel Y = -2 && Vel X = 0
trigger1 = P2,Var(Var(0)) = 77 && P2,P2,TeamSide = 1
trigger1 = P2,Cond(TeamSide = 2, Pos X, 0) = 36 && P2,Abs(Pos Y) = 0
trigger1 = P2StateNo = 931 && P2,P2StateNo = StateNo
value = 901

[State -3, give P2 a distinct live state number]
type = ChangeState
trigger1 = RoundState = 2 && TeamSide = 2 && StateNo = 0
value = 931

[Statedef 931]
type = A
movetype = I
physics = N
anim = 0
ctrl = 1

""")
                with script.with_suffix(".air").open("a") as air:
                    air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows[:4]], [0, 901, 901, 901])

    def test_p2_redirection_keeps_an_unavailable_operand_undefined(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            script = (game / cases.FIGHTER).with_name("walker.cns")
            with script.open("a") as cns:
                cns.write("""
[Statedef -3]
[State -3, remove P2 from the opponent query]
type = ChangeState
trigger1 = TeamSide = 2 && RoundState = 2 && StateNo = 0 && Time = 5
value = 5150

[State -3, report when no opponent is available]
type = ChangeAnim
trigger1 = TeamSide = 1 && RoundState = 2
value = Cond(P2,TeamSide, 0, 901)

[State -3, negation must not erase undefined]
type = ChangeAnim
triggerall = TeamSide = 1 && RoundState = 2
trigger1 = !P2,TeamSide
trigger2 = !Cond(P2,TeamSide, 1, 0) && !P2StateNo
value = 902

[Statedef 5150]
type = L
movetype = H
physics = N
anim = 0
ctrl = 0
""")
            with script.with_suffix(".air").open("a") as air:
                for action in (901, 902):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows[:4]], [0, 0, 901, 901])

    def test_standby_follows_tag_controllers_without_stopping_character_scripts(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            for script in game.glob("chars/*/walker.cns"):
                with script.open("a") as cns:
                    cns.write("""
[Statedef -3]
[State -3, setting self false keeps an active fighter active]
type = TagOut
trigger1 = TeamSide = 2 && RoundState = 2 && Time = 4
self = 0

[State -3, tag the second fighter out]
type = TagOut
trigger1 = TeamSide = 2 && RoundState = 2 && Time = 5

[State -3, setting self false keeps a standby fighter on standby]
type = TagIn
trigger1 = TeamSide = 2 && RoundState = 2 && Time = 6
self = 0

[State -3, tag the second fighter back in]
type = TagIn
trigger1 = TeamSide = 2 && RoundState = 2 && Time = 8

[State -3, observe the still-running P2 script and temporary loss of control]
type = ChangeAnim
triggerall = TeamSide = 2 && RoundState = 2
trigger1 = Standby && !Ctrl
value = 901

[State -3, observe the restored control when coming back in]
type = ChangeAnim
trigger1 = TeamSide = 2 && RoundState = 2 && !Standby && Ctrl
value = 902

[State -3, observe the nearest eligible opponent]
type = ChangeAnim
trigger1 = TeamSide = 1 && RoundState = 2
value = 900 + NumEnemy + Cond(P2,TeamSide, 1, 0)
""")
                with script.with_suffix(".air").open("a") as air:
                    for action in (900, 901, 902):
                        air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows[:7]], [902, 902, 900, 900, 900, 902, 902])
        self.assertEqual([row["players"][1]["action"] for row in rows[:7]], [902, 901, 901, 901, 902, 902, 902])

    def test_tag_controllers_apply_authored_states_to_the_redirected_fighter(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 12
            for script in game.glob("chars/*/walker.cns"):
                with script.open("a") as cns:
                    cns.write("""
[Statedef -3]
[State -3, tag out the second fighter into its own state]
type = TagOut
trigger1 = TeamSide = 2 && RoundState = 2 && StateNo = 0 && Time = 5
stateno = 930

[State -3, tag the standby fighter back in without changing the Single team leader]
type = TagIn
trigger1 = TeamSide = 1 && RoundState = 2 && StateNo = 0 && Time = 8
redirectid = Player(2),ID
stateno = 931
leader = PlayerNo

[State -3, record the current state and leader]
type = ChangeAnim
trigger1 = TeamSide = 2 && StateNo = 931 && Ctrl && TeamLeader = 2
value = 902

[Statedef 930]
type = S
movetype = I
physics = N
anim = 901
ctrl = 0

[Statedef 931]
type = S
movetype = I
physics = N
anim = 903
ctrl = 1
""")
                with script.with_suffix(".air").open("a") as air:
                    for action in (901, 902, 903):
                        air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertIn(901, [row["players"][1]["action"] for row in rows])
        self.assertEqual(rows[-1]["players"][1]["action"], 902)

    def test_helper_map_and_variable_writes_and_selective_reset(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            with (game / cases.FIGHTER).open("a") as definition:
                definition.write("\n[Map]\nbase = 5\n")
            return tape

        self.match("near", prepare=prepare, console_lines=[
            "[trace-console] helper 0 root 5",
            "[trace-console] owners 13 6 4",
            "[trace-console] reset 5 13 0 4",
        ], zss="""[Statedef -3]
if !IsHelper && TeamSide = 1 && RoundState = 2 && NumHelper(721) = 0 {
    Helper { id: 721; stateno: 721 }
}
[Statedef 721; type: S; movetype: I; physics: N;]
if Time = 0 {
    PrintToConsole { text: "[trace-console] helper %g root %g"; params: Map(base), (Root,Map(base)) }
    ParentMapSet { map: "keep_meter"; value: 10 }
    RootMapAdd { map: "keep_meter"; value: 3 }
    ParentVarSet { v: 51; value: 2 }
    RootVarAdd { v: 51; value: 4 }
    TeamMapSet { redirectid: (Player(2),ID); map: "cross"; value: 3 }
    TeamMapAdd { redirectid: (Player(2),ID); map: "cross"; value: TeamSide }
    PrintToConsole { text: "[trace-console] owners %g %d %g";
        params: (Root,Map(keep_meter)), (Root,var(51)), (Player(2),Map(cross)) }
    ParentMapSet { map: "base"; value: 99 }
    RootMapSet { map: "discard"; value: 2 }
    MapReset { redirectid: (Root,ID); exclude2: "KEEP" }
    PrintToConsole { text: "[trace-console] reset %g %g %g %g";
        params: (Root,Map(base)), (Root,Map(keep_meter)), (Root,Map(discard)), (Player(2),Map(cross)) }
}
""")

    def test_gravity_target_velocity_and_move_hit_reset_on_controller_tick(self):
        self.match("near", console_lines=[
            "[trace-console] gravity 1",
            "[trace-console] velocity 4 -2 movehit 0 count 3 unique 3 received 3",
        ], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    if var(55) = 0 {
        var(55) := 1;
        VelSet { redirectid: (Player(2),ID); y: 0 }
        Gravity { redirectid: (Player(2),ID) }
        PrintToConsole { text: "[trace-console] gravity %d";
            params: ifElse((Player(2),Vel Y) = Const(Movement.YAccel), 1, 0) }
        VelSet { redirectid: (Player(2),ID); y: 0 }
    }
    if MoveHit && NumTarget && var(56) = 0 {
        var(56) := 1;
        TargetVelSet { index: 0; x: 4; y: -3 }
        TargetVelAdd { index: 0; y: 1 }
        HitAdd { value: 2 }
        MoveHitReset {}
        PrintToConsole { text: "[trace-console] velocity %g %g movehit %d count %d unique %d received %d";
            params: (Target,Vel X), (Target,Vel Y), MoveHit, HitCount, UniqHitCount, (Target,ReceivedHits) }
    }
}
""")

    def test_var_random_uses_match_rng_and_the_redirected_integer_bank(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 4
            return tape

        _, frames = self.match("near", prepare=prepare, capture_clipboard=True, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    VarRandom { redirectid: (Player(2),ID); v: 55; range: 7,7 }
    VarRandom { v: 55; range: -1 }
    VarRandom { v: 56 }
    DisplayToClipboard { text: "%d %d %d"; params: (Player(2),var(55)), var(55), var(56) }
}
""")
        for frame in frames:
            other, own, default_range = map(int, frame["player1"]["debug_clipboard"][0].split())
            self.assertEqual(7, other)
            self.assertIn(own, (-1, 0))
            self.assertLessEqual(0, default_range)
            self.assertLessEqual(default_range, 1000)

    def test_script_target_list_adds_unique_ids_and_drops_by_hit_id(self):
        self.match("near", console_lines=["[trace-console] targets 2 1 0 0"], zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    TargetAdd { playerid: (Player(2),ID) }
    TargetAdd { playerid: (Player(2),ID) }
    TargetAdd { playerid: ID }
    let count = NumTarget;
    let first = (Target,ID) = (Player(2),ID);
    TargetDrop { excludeid: 42; keepone: 0 }
    let filtered = NumTarget;
    TargetAdd { playerid: (Player(2),ID) }
    TargetDrop {}
    PrintToConsole { text: "[trace-console] targets %d %d %d %d"; params: $count, $first, $filtered, NumTarget }
}
""")

    def test_redirected_map_writes_and_body_push_use_the_target(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            for script in game.glob("chars/*/walker.cns"):
                with script.open("a") as cns:
                    cns.write("""
[Statedef -3]
[State -3, overlap the characters before push detection]
type = PosSet
trigger1 = RoundState = 2
x = IfElse(TeamSide = 1, -4, 4)

[State -3, explicitly use the overlapping body sizes for push]
type = AssertSpecial
trigger1 = RoundState = 2
flag = SizePushOnly

[State -3, turn off P2 pushing for the first playable tick]
type = PlayerPush
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 4
redirectid = Player(2),ID
value = 0

[State -3, store a value on the other fighter]
type = MapSet
trigger1 = TeamSide = 1 && RoundState = 2
redirectid = Player(2),ID
map = "test_meter"
value = 3 * TeamSide

[State -3, add a second value to the same other fighter]
type = MapAdd
trigger1 = TeamSide = 1 && RoundState = 2
redirectid = Player(2),ID
map = "test_meter"
value = 1.5

[State -3, an invalid redirect leaves both maps alone]
type = MapSet
trigger1 = TeamSide = 1 && RoundState = 2
redirectid = -999
map = "test_meter"
value = 99

[State -3, observe the redirected writes without touching the caller's map]
type = ChangeAnim
trigger1 = TeamSide = 2 && Map(test_meter) = 4.5 && Player(1),Map(test_meter) = 0
value = 901
""")
                with script.with_suffix(".air").open("a") as air:
                    air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([p["position"][0] for p in rows[0]["players"]], [-4, 4])
        self.assertGreater(rows[1]["players"][1]["position"][0], 4)
        self.assertEqual(rows[-1]["players"][1]["action"], 901)

    def test_scripted_life_and_power_set_clamp_the_redirected_values(self):
        zss = """[Statedef -2]
if TeamSide = 1 && RoundState = 2 {
    if Time = 4 {
        LifeSet {redirectid: Player(2),ID; value: 247}
        PowerSet {redirectid: Player(2),ID; value: PowerMax + 500}
    } else if Time = 5 {
        PowerAdd {redirectid: Player(2),ID; value: -250}
    } else if Time = 6 {
        LifeSet {redirectid: Player(2),ID; value: LifeMax + 100}
        PowerSet {redirectid: Player(2),ID; value: -1}
    }
} else if TeamSide = 2 && RoundState = 2 {
    ChangeAnim {value: ifElse(Power = 3000, 901, ifElse(Power = 2750, 902, 903))}
}
"""

        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            with (game / cases.FIGHTER).with_name("walker.air").open("a") as air:
                for action in (901, 902, 903):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("near", prepare=prepare, zss=zss)
        self.assertEqual([row["players"][1]["life"] for row in rows[:4]], [247, 247, 1000, 1000])
        self.assertEqual([row["player2"]["hit"]["power"] for row in details[:4]], [3000, 2750, 0, 0])
        self.assertEqual([row["player1"]["hit"]["power"] for row in details[:4]], [0] * 4)
        self.assertEqual([row["players"][1]["action"] for row in rows[:4]], [901, 902, 903, 903])

    def test_asserted_command_and_input_reach_their_target_on_original_ticks(self):
        zss = """[Statedef -2]
if TeamSide = 1 && RoundState = 2 && Time = 4 {
    AssertCommand {name: "probe-only"; buffer.time: 3; redirectID: Player(2),HelperIndex(0),ID}
    AssertInput {flag: m; redirectID: Player(2),HelperIndex(0),ID}
}
if TeamSide = 2 && RoundState = 2 {
    ChangeAnim {value: 900 + ifElse(Command = "probe-only", 1, 0) + ifElse(InputTime(m) > 0, 2, 0)}
}
"""

        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            fighter = game / cases.FIGHTER
            command = fighter.with_name("walker.cmd")
            command.write_text('[Command]\nname = "probe-only"\ncommand = D,DF,F,a\n\n' + command.read_text())
            with fighter.with_name("walker.air").open("a") as air:
                for action in (900, 901, 902, 903):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, zss=zss)
        self.assertEqual([row["players"][1]["action"] for row in rows[:5]], [901, 903, 901, 900, 900])

    def test_air_jump_requires_a_fresh_press_height_allowance_and_no_assertion(self):
        for block in (False, True):
            with self.subTest(no_air_jump=block):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[1 if frame in (3, 5, 6, 8, 10, 16, 20) else 0, 0]
                                      for frame in range(22)]
                    definition = game / cases.FIGHTER
                    script = definition.with_name("walker.cns")
                    script.write_text(script.read_text().replace(
                        "[Movement]", "[Movement]\nairjump.num = 1\nairjump.height = 10") + """
[Statedef 40]
type = A
movetype = I
physics = N
anim = 0
ctrl = 1

[State 40, begin controlled ascent]
type = ChangeState
trigger1 = 1
value = 50

[Statedef 50]
type = A
movetype = I
physics = N
anim = 0
ctrl = 1

[State 50, start below the minimum]
type = PosSet
trigger1 = Time = 0
y = -3

[State 50, then reach exactly the minimum]
type = PosSet
trigger1 = Time = 2
y = -10

[Statedef 45]
type = A
movetype = I
physics = N
anim = 0
ctrl = 1

[State 45, observe each successful air jump]
type = PosAdd
trigger1 = Time = 0
y = -6
""")
                    definition.write_text(definition.read_text().replace("st = walker.cns",
                                                                         "st = walker.cns\nst1 = airjump.zss"))
                    definition.with_name("airjump.zss").write_text("""
[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    VarAdd { v: 0; value: 1 }
    if var(0) = 15 {
        PosSet { y: 0 }
        ChangeState { value: 0 }
    }
}
""" + ("""
if TeamSide = 1 && RoundState = 2 && var(0) = 8 {
    AssertSpecial { flag: noairjump }
}
""" if block else ""))
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                observed = [(row["frame"], player["position"][1]) for row in rows
                            if (player := row["players"][0])["state"] == 45 and player["state_time"] == 1]
                self.assertEqual(observed, [(10 if block else 8, -16), (20, -16)])
                self.assertEqual([rows[frame]["players"][0]["state"] for frame in (5, 6, 14)], [50, 50, 0])

    def test_target_expressions_read_live_hit_ids_and_return_undefined_after_recovery(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] += [[0, 0]] * 10
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = targets.zss"))
            script = definition.with_name("walker.cns")
            script.write_text(script.read_text().replace("damage = 45,0", "damage = 45,0\nid = 7\nfall.recovertime = 13"))
            definition.with_name("targets.zss").write_text("""
[Statedef -3]
ignoreHitPause if RoundState = 2 && TeamSide = 1 && StateNo != 200 {
    if NumTarget = 0 && !Cond(Target,TeamSide, 1, 0) {
        ChangeAnim { value: 902 }
    } else if NumTarget = 1 && NumTarget(7) = 1 && NumTarget(8) = 0 &&
               Target(7, 0),TeamSide = 2 && Target,GetHitVar(fall.recovertime) = 13 &&
               !Cond(Target(7, 1),TeamSide, 1, 0) &&
               !Cond(Target(7, -1),TeamSide, 1, 0) &&
               !Cond(!NumTarget(Target(8),TeamSide), 1, 0) {
        ChangeAnim { value: 901 }
    }
}
ignoreHitPause if RoundState = 2 && TeamSide = 2 && MoveType = H &&
                 P2,Target(TeamSide + 5),TeamSide = 2 && P2,NumTarget(TeamSide + 5) = 1 {
    ChangeAnim { value: 903 }
}
""")
            with script.with_suffix(".air").open("a") as air:
                for action in (901, 902, 903):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        actions = [[player["action"] for player in row["players"]] for row in rows]
        self.assertEqual(actions[0], [902, 0])
        self.assertIn(901, [attacker for attacker, _ in actions])
        self.assertIn(903, [defender for _, defender in actions])
        self.assertEqual(actions[-1], [902, 0])

    def test_guarded_contact_exposes_no_air_recovery_delay(self):
        def prepare(game, name):
            tape = from_hits("cases", HITS.parent / "guard").prepare(game, "guard")
            tape["inputs"] = tape["inputs"][:8]
            script = (game / cases.FIGHTER).with_name("walker.cns")
            guard_shake = "[State 150, guard shake]\ntype = ChangeAnim\ntrigger1 = 1\nvalue = "
            script.write_text(script.read_text().replace("ground.type = High", "ground.type = High\nfall.recovertime = 13")
                              .replace(guard_shake + "150", guard_shake + "Cond(GetHitVar(fall.recovertime) = 0, 901, 150)"))
            with script.with_suffix(".air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        self.assertTrue(details[5]["player2"]["hit"]["get_hit_guarded"])
        self.assertEqual([row["players"][1]["action"] for row in rows[6:]], [901, 901])

    def test_common_palette_remaps_are_sampled_on_the_controller_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            fighter = game / cases.FIGHTER
            fighter.write_text(fighter.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = colors.zss")
                               .replace("anim = walker.air", "anim = walker.air\npal1 = one.act\npal2 = two.act"))
            for filename, color in (("one.act", b"\xf0\x14\x40"), ("two.act", b"\x10\xde\x60")):
                fighter.with_name(filename).write_bytes(bytes(762) + color + bytes(3))
            fighter.with_name("colors.zss").write_text("""[StateDef -3]
if RoundState = 2 && Time = 4 {
    if PalNo = 1 && P2,PalNo = 1 { ChangeAnim { value: 901 } }
    RemapPal { source: 1,1; dest: 1,2 }
    RemapPal { redirectid: 999; source: 1,1; dest: 1,1 }
}
if RoundState = 2 && Time = 5 { RemapPal { source: 1,1; dest: 1,99 } }
if RoundState = 2 && Time = 6 { RemapPal { source: 1,1; dest: -1 } }
if RoundState = 2 && Time = 7 { RemapPal { dest: 1,2 } }
if RoundState = 2 && Time = 8 { RemapPal { dest: -1 } }
""")
            with fighter.with_name("walker.air").open("a") as animation:
                animation.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)
        self.assertEqual([row["player1"]["palette_remap"]["indices"] for row in details],
                         [[2, 2, 2], [2, 2, 2], [1, 1, 2], [2, 2, 2], [], []])
        self.assertEqual([row["player2"]["palette_remap"]["indices"] for row in details], [[]] * 6)

    def test_var_range_set_preserves_bank_boundaries_redirection_and_the_original_write_limit(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            first = game / cases.FIGHTER
            first.write_text(first.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = range.zss"))
            first.with_name("range.zss").write_text("""[StateDef -3]
if RoundState = 2 && Time = 4 {
    var(60) := 9;
    fvar(60) := 9.25;
    sysvar(0) := 13;
    VarRangeSet { value: 7 }
    VarRangeSet { fvalue: .25 }
    VarRangeSet { first: 58; last: 60; value: 0 }
    VarRangeSet { first: -1; last: 60; fvalue: 0 }
    VarRangeSet { first: 2147483646; last: 2147483647; value: 6 }
    VarRangeSet { first: 100; last: 3000; value: 8 }
    VarRangeSet { redirectid: 57; first: 2; last: 2; value: var(0) }
    VarRangeSet { redirectid: 999; value: (var(0) := 123) }
    if var(0) = 7 && var(57) = 7 && var(58) = 0 && var(60) = 0 &&
       fvar(59) = .25 && fvar(60) = 9.25 && sysvar(0) = 13 &&
       var(2147483647) = 6 && var(2599) = 8 && var(2600) = 0 && P2,var(2) = 7 {
        ChangeAnim { value: 901 }
    }
}
if RoundState = 2 && Time = 5 {
    VarRangeSet { last: 2147483647; value: 0 }
    if var(0) = 0 && var(2599) = 0 && var(2147483647) = 0 && fvar(0) = .25 && sysvar(0) = 13 {
        ChangeAnim { value: 902 }
    }
}
""")
            with first.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n[Begin Action 902]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows], [901, 902, 902, 902, 902, 902])

    def test_p2_distance_uses_facing_reader_scale_and_legacy_truncation(self):
        for legacy in (False, True):
            with self.subTest(legacy=legacy):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 6
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -100\nbotbound = 100")
                        .replace("autoturn = 1", "autoturn = 0"))
                    first, second = game / cases.FIGHTER, game / "chars/second/reference-walker.def"
                    if legacy:
                        first.write_text(first.read_text().replace("mugenversion = 1.0", "mugenversion = 2002,04,14"))
                    second.write_text(second.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    first_states = first.with_name("walker.cns")
                    dx, dy = (58, -1) if legacy else (58.75, -1.75)
                    behind = -62 if legacy else -62.25
                    with first_states.open("a") as states:
                        states.write(f"""
[Statedef -3]
[State -3, Observe foot-to-foot distance and the redirected subject's facing]
type = ChangeAnim
triggerall = RoundState = 2
trigger1 = P2Dist X = {dx} && P2Dist Y = {dy} && P2Dist Z = -2.75
trigger1 = P2,P2Dist X = 58.75 && P2,P2Dist Y = 1.75 && P2,P2Dist Z = 2.75
value = 901

[State -3, The horizontal distance becomes negative behind both fighters]
type = ChangeAnim
triggerall = RoundState = 2
trigger1 = P2Dist X = {behind} && P2Dist Y = {dy} && P2Dist Z = -2.75
trigger1 = P2,P2Dist X = -62.25
value = 902
""")
                    with second.with_name("walker.cns").open("a") as states:
                        states.write("""
[Statedef -3]
[State -3, Move to a fractional position in 640 coordinate units]
type = PosSet
trigger1 = RoundState = 2 && Time = 4
x = 81.5
y = -3.5
z = -5.5

[State -3, Move behind the reader while retaining facing]
type = PosSet
trigger1 = RoundState = 2 && Time = 5
x = -160.5
""")
                    with first.with_name("walker.air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n[Begin Action 902]\n0,0,0,0,-1\n")
                    return tape

                rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual([row["players"][0]["action"] for row in rows], [0, 901, 902, 902, 902, 902])

    def test_p2_body_distance_reads_vertical_and_depth_edges_in_caller_units(self):
        for axis, version, expected in (
            ("y", "ikemen", [1000, 1000, 1000, 981, 1013, 1000, 1000, 1000]),
            ("y", "mugen1", [1000, 976, 952, 933, 1053, 1000, 1000, 1000]),
            ("y", "legacy", [1000, 976, 952, 934, 1052, 1000, 1000, 1000]),
            ("z", "mugen1", [1000, 1000, 1000, 1001, 1001, 1005, 992, 1000]),
        ):
            with self.subTest(axis=axis, version=version):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * len(expected)
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("[PlayerInfo]",
                        "[PlayerInfo]\ntopbound = -100\nbotbound = 100"))
                    p1 = game / cases.FIGHTER
                    p2 = game / "chars/second/reference-walker.def"
                    p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    if version != "mugen1":
                        edition = ("mugenversion = 1.0\nikemenversion = 1.0" if version == "ikemen"
                                   else "mugenversion = 2002,04,14")
                        p1.write_text(p1.read_text().replace("mugenversion = 1.0", edition))
                    p1_script = p1.with_name("walker.cns")
                    p2_script = p2.with_name("walker.cns")
                    expression = f"1000 + Floor(2 * P2BodyDist {axis})"
                    if version == "ikemen":
                        expression = f"Cond(P2,P2BodyDist Y = -P2BodyDist Y, {expression}, 900)"
                    p1_script.write_text(p1_script.read_text().replace("[Size]", "[Size]\ndepth = 2,3") + f"""
[Statedef -3]
[State -3, Enlarge the front depth for one tick]
type = Depth
trigger1 = RoundState = 2 && Time = 7
player = 0,2

[State -3, Observe the current distance in local units]
type = ChangeAnim
trigger1 = RoundState = 2
value = {expression}
""")
                    positions = (-24, -48, -67, 53) if axis == "y" else (3, 8, 13, 13, 13, -17)
                    movement = "\n".join(
                        f"[State -3, Set local position]\ntype = PosSet\ntrigger1 = RoundState = 2 && Time = {i + 4}\n{axis} = {pos}\n"
                        for i, pos in enumerate((*positions, 0)))
                    p2_script.write_text(p2_script.read_text().replace("[Size]", "[Size]\ndepth = 2,5")
                        .replace("height = 24", "height = 40") + "\n[Statedef -3]\n" + movement)
                    with p1_script.with_suffix(".air").open("a") as air:
                        for action in sorted(set(expected) | {900}):
                            air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
                    return tape

                rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual([row["players"][0]["action"] for row in rows], expected)

    def test_min_and_max_promote_selectors_to_float_and_read_both_original_operands(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            p2 = game / "chars/second/reference-walker.def"
            p2_script = p2.with_name("walker.cns")
            p2_script.write_text(p2_script.read_text().replace("life = 1000", "life = 1234"))
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = extremum.zss"))
            definition.with_name("extremum.zss").write_text("""
[Statedef +1]
if RoundState = 2 && TeamSide = 1 {
    let low = Min(5,2) / 4;
    let high = Max(-3,-2.5);
    let reordered = Min((var(10) := 7), (var(10) := var(10) + 3));
    let missing = Max(Parent,Life, 4);
    let redirected = P2,Max(Life, 0);
    DisplayToClipboard { text: "undefined=%f"; params: $missing }
    if $low = 0.5 && $high = -2.5 && $reordered = 7 && var(10) = 10 && $redirected = 1000
        && (Max(16777217, 16777216) & 1) = 0 {
        ChangeAnim { value: 901 }
    }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual(details[0]["player1"]["debug_clipboard"], ["undefined=(Undefined)"])
        self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)

    def test_round_timer_reports_play_time_in_timed_and_unlimited_rounds(self):
        for unlimited in (False, True):
            with self.subTest(unlimited=unlimited):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 6
                    if unlimited:
                        setup = game / "reference/config.ini"
                        setup.write_text(setup.read_text().replace("Time = 99", "Time = -1"))
                        script = game / "reference/match.lua"
                        script.write_text(script.read_text().replace("setRoundTime(99 * 60)", "setRoundTime(-1)"))
                    return tape

                _, details = self.match("near", prepare=prepare, capture_clipboard=True, zss="""[Statedef -4]
if RoundState = 2 && TeamSide = 1 {
    if Var(58) = 1 { Pause { time: 2; movetime: 2 } }
    DisplayToClipboard { text: "%d %d"; params: TimeRemaining, TimeElapsed }
    Var(58) := Var(58) + 1;
}
""")
                expected = [1, 2, 3, 3, 3, 4]
                self.assertEqual([row["player1"]["debug_clipboard"] for row in details],
                    [[f"{-1 if unlimited else 5940 - ticks} {ticks}"] for ticks in expected])

    def test_round_time_controllers_clamp_shared_clock_and_skip_values_when_unlimited(self):
        for unlimited in (False, True):
            with self.subTest(unlimited=unlimited):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 4
                    if unlimited:
                        config = game / "reference/config.ini"
                        config.write_text(config.read_text().replace("Time = 99", "Time = -1"))
                        script = game / "reference/match.lua"
                        script.write_text(script.read_text().replace("setRoundTime(99 * 60)", "setRoundTime(-1)"))
                    return tape

                expected = "-1 -1 -1 0 0" if unlimited else "5940 0 11 0 8"
                self.match("near", prepare=prepare, console_lines=[f"[trace-console] clock {expected}"],
                           zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && var(55) = 0 {
    var(55) := 1;
    RoundTimeSet { value: 9999 }
    var(49) := TimeRemaining;
    RoundTimeAdd { value: -9999 }
    var(50) := TimeRemaining;
    RoundTimeSet { redirectid: (var(51) := 7); value: (var(52) := 8) }
    RoundTimeAdd { value: 3 }
    PrintToConsole { text: "[trace-console] clock %d %d %d %d %d";
        params: var(49), var(50), (Player(2),TimeRemaining), var(51), var(52) }
}
""")

    def test_round_uses_the_original_decimal_shift_and_midpoint_rule(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            return tape

        _, details = self.match("near", prepare=prepare, capture_clipboard=True, zss="""[Statedef +1]
if RoundState = 2 && TeamSide = 1 && Time = 4 {
    let evaluated = Round((var(51) := 155), (var(51) := var(51) - 157));
    var(52) := 9;
    DisplayToClipboard { text: "%.0f %.0f %.0f %.0f %d %.0f %.0f %d %.0f %f";
        params: Round(12.5,0), Round(-12.5,0), Round(235,-1), Round(-235,-1),
                Round(1.25,1) = 1.3 && Round(5,0) / 2 = 2.5,
                Round(Round(1.2,0.5) * 1000,0), $evaluated, var(51),
                (P2,Round(var(52),0)), Round(Parent,Life,2) }
}
""")
        self.assertEqual(details[0]["player1"]["debug_clipboard"], ["13 -12 240 -230 1 1265 200 -2 9 (Undefined)"])

    def test_ceil_and_floor_round_to_original_script_integers(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            with (game / cases.FIGHTER).with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, zss="""[Statedef +1]
if RoundState = 2 && TeamSide = 1 {
    fvar(0) := 1.25;
    if Ceil(fvar(0)) = 2 && Ceil(-fvar(0)) = -1 && Floor(-fvar(0)) = -2
        && Ceil(7) / 2 = 3 && Floor(7) / 2 = 3 {
        ChangeAnim { value: 901 }
    }
}
""")
        self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)

    def test_cos_and_sin_use_radians_and_preserve_original_script_values(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = trig.zss"))
            definition.with_name("trig.zss").write_text("""
[Statedef +1]
if RoundState = 2 && TeamSide = 1 {
    fvar(0) := 0.75;
    let large = Cos(16777217);
    let sine = Sin(-fvar(0));
    let redirected = P2,Cos(fvar(0));
    let missing = Sin(Parent,Life);
    DisplayToClipboard { text: "%.9f %.9f %.9f %f"; params: $large, $sine, $redirected, $missing }
    if Cos(0) / 2 = 0.5 && Sin(-Pi / 2) = -1 {
        ChangeAnim { value: 901 }
    }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("priority", prepare=prepare, compare_reference=True, capture_clipboard=True)
        self.assertEqual(details[0]["player1"]["debug_clipboard"], ["0.994383991 -0.681638777 0.731688857 (Undefined)"])
        self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)

    def test_atan2_and_pi_select_the_same_analog_stick_quadrant_as_original(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = angles.zss"))
            definition.with_name("angles.zss").write_text("""
[Statedef -3]
if RoundState = 2 {
    let y = ifElse(var(58) % 2 = 0, 1, -1);
    let x = ifElse(var(58) % 4 < 2, 1, -1);
    let angle = ATan2($y, $x);
    if $angle < 0 { let angle = $angle + 2 * pi; }
    ChangeAnim { value: 901 + floor($angle / (pi / 2)) }
    if ATan2((Target(777), Pos X), -1) { ChangeAnim { value: 905 } }
    var(58) := var(58) + 1;
}
""")
            with definition.with_name("walker.air").open("a") as air:
                for action in range(901, 906):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows], [901, 904, 902, 903] * 2)

    def test_exponentiation_preserves_legacy_bits_precedence_and_number_types(self):
        for version, expected in (("1.0", 1064), ("2002,04,14", 1032)):
            with self.subTest(version=version):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 6
                    definition = game / cases.FIGHTER
                    definition.write_text(definition.read_text()
                        .replace("mugenversion = 1.0", f"mugenversion = {version}")
                        .replace("st = walker.cns", "st = walker.cns\nst1 = exponent.zss"))
                    definition.with_name("exponent.zss").write_text(f"""
[Statedef -3]
if RoundState = 2 {{
    VarSet {{ v: 0; value: 6 }}
    VarSet {{ fv: 0; value: 3.5 }}
    if 2 ** 3 ** 2 = 64 && 2 * 3 ** 2 = 18 && -2 ** 2 = 4 &&
       2 ** 3 / 3 = 2 && 2 ** -2 = .25 && 2 ** 31 = -2147483648 &&
       (fvar(0) ** 2 / 48.0) = [0.255, 0.256] &&
       0 ** -1 > PowerMax && !Cond(!((-fvar(0)) ** .5), 1, 0) &&
       2 ** 6 = {expected - 1000} {{
        ChangeAnim {{ value: 1000 + 2 ** var(0) }}
    }}
}}
""")
                    with definition.with_name("walker.air").open("a") as air:
                        air.write(f"\n[Begin Action {expected}]\n0,0,0,0,-1\n")
                    return tape

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual([row["players"][0]["action"] for row in rows], [expected] * 6)

    def test_ground_size_constants_read_the_standing_box_in_the_callers_coordinates(self):
        for box, back, front in (("", 17, 26), ("stand.sizebox = -47,-58,63,0", 23.5, 31.5)):
            with self.subTest(box=box):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 6
                    p2 = game / "chars/second/reference-walker.def"
                    p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    p2_script = p2.with_name("walker.cns")
                    p2_script.write_text(p2_script.read_text()
                        .replace("ground.back = 12", "ground.back = 34")
                        .replace("ground.front = 12", "ground.front = 52\n" + box))
                    p1_script = (game / cases.FIGHTER).with_name("walker.cns")
                    with p1_script.open("a") as script:
                        script.write(f"""
[Statedef -3]
[State -3, Observe own and redirected standing box widths]
type = ChangeAnim
triggerall = RoundState = 2 && Const(Size.Ground.Back) = 12 && Const(Size.Ground.Front) = 12
trigger1 = P2,Const(Size.Ground.Back) = {back} && P2,Const(Size.Ground.Front) = {front}
value = 901
""")
                    with p1_script.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
                    return tape

                rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)

    def test_size_attack_constants_read_authored_ranges_instead_of_current_hitdef(self):
        for width, front, back in (("", 90.5, 0), ("attack.dist.width = 123.5,29", 61.75, 14.5)):
            with self.subTest(width=width):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 16 if i == 3 else 0] for i in range(8)]
                    stage = game / "stages/reference-flat.def"
                    stage.write_text(stage.read_text().replace("p1startx = -18", "p1startx = -65")
                                     .replace("p2startx = 18", "p2startx = 65"))
                    p2 = game / "chars/second/reference-walker.def"
                    p2.write_text(p2.read_text().replace("localcoord = 320,240", "localcoord = 640,480"))
                    p2_script = p2.with_name("walker.cns")
                    p2_script.write_text(p2_script.read_text().replace("[Size]", f"""[Size]
attack.dist = 181
{width}
attack.dist.height = 345.5,41
attack.dist.depth = 13,18
attack.depth = 5,7
""").replace("ground.type = High", "ground.type = High\nguard.dist = 7,3"))
                    p1_script = (game / cases.FIGHTER).with_name("walker.cns")
                    with p1_script.open("a") as script:
                        script.write(f"""
[Statedef -3]
[State -3, Observe authored constants from both characters]
type = ChangeAnim
triggerall = RoundState = 2 && P2,StateNo = 200 && P2,Time > 0
triggerall = Const(Size.Attack.Dist) = 160
triggerall = P2,Const(Size.Attack.Dist) = {front} && P2,Const(Size.Attack.Dist.Width.Front) = {front}
triggerall = P2,Const(Size.Attack.Dist.Width.Back) = {back}
triggerall = P2,Const(Size.Attack.Dist.Height.Top) = 172.75 && P2,Const(Size.Attack.Dist.Height.Bottom) = 20.5
triggerall = P2,Const(Size.Attack.Dist.Depth.Top) = 6.5 && P2,Const(Size.Attack.Dist.Depth.Bottom) = 9
trigger1 = P2,Const(Size.Attack.Depth.Top) = 2.5 && P2,Const(Size.Attack.Depth.Bottom) = 3.5
value = 901
""")
                    with p1_script.with_suffix(".air").open("a") as air:
                        air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
                    return tape

                rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
                self.assertEqual([row["players"][0]["action"] for row in rows], [0] * 4 + [901] * 4)

    def test_juggle_points_resolves_runtime_target_id_and_returns_budget_after_recovery(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] += [[0, 0]] * 7
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = juggle.zss"))
            script = definition.with_name("walker.cns")
            text = (script.read_text().replace("[Data]", "[Data]\nairjuggle = 3")
                    .replace("movetype = A", "movetype = A\njuggle = 2")
                    .replace("ground.type = High", "ground.type = High\nfall = 1"))
            script.write_text(text)
            definition.with_name("juggle.zss").write_text("""
[Statedef -3]
ignoreHitPause if TeamSide = 2 && RoundState = 2 && ID = 57 && P2,ID = 56 {
    if (P2,JugglePoints(-1)) = 3 && JugglePoints(P2,ID) = 3 {
        ChangeAnim { value: 1000 + (P2,JugglePoints(ID)) }
    }
}
""")
            with script.with_suffix(".air").open("a") as air:
                for action in (1001, 1003):
                    air.write(f"\n[Begin Action {action}]\nClsn2Default: 1\nClsn2[0] = -10,-22,10,0\n0,0,0,0,-1\n")
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        actions = [row["players"][1]["action"] for row in rows]
        self.assertTrue(details[5]["contacts"])
        self.assertEqual(actions[0], 1003)
        self.assertIn(1001, actions)
        self.assertEqual(actions[-1], 1003)

    def test_projectile_collision_angle_controls_hits_and_clashes(self):
        for mode, life in (("flat", 1000), ("hit", 955), ("mirror", 955), ("modify", 955), ("clash", 1000)):
            with self.subTest(mode=mode):
                name = "mirror" if mode == "mirror" else "near"
                rows, details = self.match(name, compare_reference=True,
                    prepare=lambda game, case: prepare_projectile_collision_transform(game, case, mode))
                self.assertEqual(rows[-1]["players"][1]["life"], life)
                if mode == "clash":
                    self.assertEqual(details[-1]["projectiles"], [])
                    self.assertFalse(any(frame["contacts"] for frame in details))

    def test_projectile_collision_scale_defaults_differ_on_creation_and_modification(self):
        for mode in ("scale-spawn", "scale-modify"):
            with self.subTest(mode=mode):
                rows, details = self.match("near", compare_reference=True,
                    prepare=lambda game, case: prepare_projectile_collision_transform(game, case, mode))
                self.assertEqual(rows[-1]["players"][1]["life"], 955)
                first_contact = next(i for i, frame in enumerate(details) if frame["contacts"])
                self.assertEqual(first_contact, 1 if mode == "scale-spawn" else 5)

    def test_projectile_counts_exclude_retiring_animations_and_use_the_redirected_owner(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 10
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = count.zss"))
            definition.with_name("count.zss").write_text("""
[Statedef -3]
if TeamSide = 2 && RoundState = 2 && Time = 5 {
    Projectile { projid: 0; projanim: 930; projremanim: 931; projremovetime: 3; attr: S,NP }
    Projectile { projid: 56; projanim: 930; projremanim: 931; projremovetime: 5; attr: S,NP }
}
if TeamSide = 1 && RoundState = 2 && NumProj = 0 {
    let active = P2,NumProj;
    let zeroId = P2,NumProjID(-1);
    let callerId = P2,NumProjID(ID);
    if $active = $zeroId + $callerId && P2,NumProjID(57) = 0 &&
       !Cond(!NumProjID(Target,ID), 1, 0) {
        ChangeAnim { value: 1000 + $active * 10 + $zeroId * 2 + $callerId }
    }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                for action, duration in ((930, -1), (931, 4), (1000, -1), (1011, -1), (1023, -1)):
                    air.write(f"\n[Begin Action {action}]\n0,0,0,0,{duration}\n")
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows],
                         [1000, 1000, 1023, 1023, 1023, 1011, 1011, 1000, 1000, 1000])
        self.assertTrue(any(projectile["id"] == 0 and projectile["action"] == 931
                            for projectile in details[5]["projectiles"]))

    def test_post_state_uses_projectile_velocity_to_modify_only_one_depth_bound(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 10
            fighter = game / cases.FIGHTER
            with fighter.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 930]\n0,0,0,0,-1\n[Begin Action 931]\n0,0,0,0,4\n")
            return tape

        rows, details = self.match("near", prepare=prepare, zss="""[Statedef -3]
if TeamSide = 2 && RoundState = 2 && Time = 5 {
    Projectile { projid: 8; projanim: 930; projremanim: 931; projdepthbound: 0; velocity: 2, 0, 3; attr: S,NP }
    Projectile { projid: 9; projanim: 930; projremanim: 931; projdepthbound: 0; velocity: 2, 0, -3; attr: S,NP }
}

[Statedef +1]
if TeamSide = 2 && RoundState = 2 {
    for i = 0; NumProj - 1 {
        if ProjVar(-1, $i, vel z) > 0 {
            ModifyProjectile { id: -1; index: $i; projdepthbound: 30 }
        }
    }
}
if TeamSide = 1 && RoundState = 2 {
    if (P2, ProjVar(8, 0, vel x)) = 2 && (P2, ProjVar(8, 0, vel z)) = 3 &&
       !Cond(!(P2, ProjVar(9, -1, vel z)), 1, 0) {
        PosSet { y: -3 }
    }
}
""")
        self.assertTrue(any(row["players"][0]["position"][1] == -3 for row in rows))
        self.assertTrue(any({p["id"]: p["action"] for p in frame["projectiles"]} == {8: 930, 9: 931}
                            for frame in details))

    def test_script_auto_guard_applies_on_contact_without_preempting_guard_state(self):
        for guard_flag, last_asserted, expected_state, expected_life in (
            ("MA", 9, 150, 993), ("L", 9, 152, 993), ("MA", 8, 5000, 955),
        ):
            with self.subTest(guard_flag=guard_flag, last_asserted=last_asserted):
                def prepare(game, name):
                    tape = from_hits("cases", HITS.parent / "guard").prepare(game, "guard")
                    tape["inputs"] = [[p1, 0] for p1, _ in tape["inputs"][:8]]
                    definition = game / cases.FIGHTER
                    definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = guard.zss"))
                    definition.with_name("guard.zss").write_text(f"""
[Statedef -3]
if TeamSide = 2 && RoundState = 2 && Time = [8, {last_asserted}] {{
    AssertSpecial {{ flag: autoguard }}
}}
""")
                    script = definition.with_name("walker.cns")
                    script.write_text(script.read_text().replace("guardflag = MA", f"guardflag = {guard_flag}") + """
[Statedef 152]
type = C
movetype = H
physics = N
anim = 150
ctrl = 0
velset = 0,0
""")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                target = [row["players"][1] for row in rows]
                self.assertEqual(target[4]["state"], 0)
                self.assertEqual(target[5]["state"], expected_state)
                self.assertEqual(target[6]["life"], expected_life)
                self.assertEqual(details[5]["contacts"][0]["guarded"], expected_state != 5000)

    def test_match_auto_guard_blocks_a_low_attack_with_neutral_input_when_enabled(self):
        for enabled, no_stand_guard, expected_state, life in (
            (False, False, 5000, 955), (True, False, 152, 993), (True, True, 5000, 955),
        ):
            with self.subTest(enabled=enabled, no_stand_guard=no_stand_guard):
                def prepare(game, _):
                    tape = from_hits("cases", HITS.parent / "guard").prepare(game, "guard")
                    tape["inputs"] = [[p1, 0] for p1, _ in tape["inputs"][:8]]
                    config = game / "reference/config.ini"
                    config.write_text(config.read_text().replace("[Options]", f"[Options]\nAutoGuard = {int(enabled)}"))
                    definition = game / cases.FIGHTER
                    if no_stand_guard:
                        definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = guard.zss"))
                        definition.with_name("guard.zss").write_text("""
[Statedef -3]
if TeamSide = 2 && RoundState = 2 { AssertSpecial { flag: NoStandGuard } }
""")
                    script = definition.with_name("walker.cns")
                    script.write_text(script.read_text().replace("guardflag = MA", "guardflag = L") + """
[Statedef 152]
type = C
movetype = H
physics = N
anim = 150
ctrl = 0
velset = 0,0
""")
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                target = [row["players"][1] for row in rows]
                self.assertEqual(target[4]["state"], 0)
                self.assertEqual(target[5]["state"], expected_state)
                self.assertEqual(target[6]["life"], life)
                self.assertEqual(details[5]["contacts"][0]["guarded"], enabled and not no_stand_guard)

    def test_bitwise_expressions_keep_original_precedence_conversion_and_eager_operands(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = bits.zss"))
            definition.with_name("bits.zss").write_text("""
[Statedef -3]
if RoundState = 2 {
    let zero = 0 & (var(0) := 9);
    let assigned = var(1) := 6 & 3;
    let logical = 1 ^^ (var(2) := 3);
    if $zero = 0 && var(0) = 9 && $assigned = 2 && var(1) = 6 &&
       !$logical && var(2) = 3 && (2 > 1 & 6 = 6) = 1 &&
       (6 & 5 ^ 3 | 8) = 15 && (0||1^^1&&0) && (1 ^^ 1 || 1) &&
       (3.9 & 1) = 1 && (-2 | 1) = -1 && ~3.9 = -4 && ~(Target,ID) = -1 {
        ChangeAnim { value: 901 }
    }
}
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["action"] for row in rows], [901] * 6)

    def test_intro_assertions_skip_each_authored_call_and_follow_the_round_call_end(self):
        for flags, active_tick in (
            ("", 24),
            ("flag: SkipRoundDisplay", 21),
            ("flag: SkipFightDisplay", 13),
            ("flag: SkipRoundDisplay; flag2: SkipFightDisplay", 2),
        ):
            with self.subTest(flags=flags):
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0] for _ in tape["inputs"]]
                    fight = game / "reference/fight.def"
                    fight.write_text(fight.read_text().replace("ctrl.time = 2",
                        "ctrl.time = 7\nround.time = 3\nround.default.displaytime = 9")
                        .replace("callfight.time = 1", "callfight.time = 13"))
                    return tape

                script = "[Statedef +1]\nAssertSpecial { " + flags + " }" if flags else None
                rows, _ = self.match("near", zss=script, prepare=prepare, reference_build=None)
                self.assertEqual(rows[0]["tick"], active_tick)
                self.assertEqual(rows[0]["round_state"], 2)

    def test_round_not_skip_vetoes_shutter_and_win_pose_requests(self):
        for locked in (False, True):
            for intro in (False, True):
                with self.subTest(locked=locked, intro=intro), tempfile.TemporaryDirectory() as temporary:
                    folder = Path(temporary)
                    game = folder / "game"
                    tape = cases.prepare(game, "near")
                    definition = game / cases.FIGHTER
                    definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = round.zss"))
                    script = "[Statedef +1]\n"
                    if intro:
                        script += "if GameTime < 24 { AssertSpecial { flag: Intro } }\n"
                    if locked:
                        script += "AssertSpecial { flag: RoundNotSkip }\n"
                    definition.with_name("round.zss").write_text(script)
                    fight = game / "reference/fight.def"
                    timing = "shutter.time = 3"
                    if not intro:
                        timing += ("\nover.waittime = 6\nover.hittime = 3\nover.wintime = 2"
                                   "\nover.forcewintime = 3\nover.time = 45\nfadeout.time = 8")
                    fight.write_text(fight.read_text().replace("ctrl.time = 2", "ctrl.time = 2\n" + timing))
                    inputs, opening, trace, details = (folder / name for name in ("input", "opening", "trace", "details"))
                    tape["inputs"] = [[0, 0] for _ in range(20)]
                    options = []
                    if intro:
                        request = {"schema": 1, "seed": tape["seed"], "inputs": [[0, 0]] * 5,
                                   "round_skip": [False, False, False, False, True]}
                        opening.write_text(json.dumps(request))
                        options = ["--intro", str(folder / "intro.json"), "--intro-input", str(opening)]
                    else:
                        tape["round_skip"] = [index == 14 for index in range(20)]
                        options = ["--round-ticks", "3", "--wins", "2"]
                    inputs.write_text(json.dumps(tape))
                    result = subprocess.run([*self.cli, "--root", str(game), "--p1", cases.FIGHTER, "--p2", cases.FIGHTER,
                        "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def",
                        "--config", "reference/config.ini", "--input", str(inputs), "--output", str(trace),
                        "--details", str(details), *options], capture_output=True, text=True, check=False)
                    self.assertEqual(result.returncode, 0, result.stderr)
                    frames = json.loads(details.read_text())
                    if intro:
                        self.assertEqual(frames[0]["tick"], 28 if locked else 12)
                        opening_frames = json.loads((folder / "intro.json").read_text())
                        self.assertEqual([frame["shutter_remaining"] for frame in opening_frames if "shutter_remaining" in frame],
                                         [] if locked else [6, 5, 4, 3, 2, 1])
                    else:
                        self.assertEqual(frames[14]["round"]["intro"], -13 if locked else -45)

    def test_global_no_ko_protects_both_players_while_script_keeps_the_flag_asserted(self):
        for keep_asserted in (True, False):
            with self.subTest(keep_asserted=keep_asserted):
                assertion = "TeamSide = 2" if keep_asserted else "TeamSide = 2 && GameTime < 13"
                script = f"""
[Statedef -3]
ignoreHitPause if {assertion} {{
    AssertSpecial {{ flag: GlobalNoKO }}
}}
"""
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 16 if frame == 3 else 0] for frame in range(21)]
                    cns = (game / cases.FIGHTER).with_name("walker.cns")
                    cns.write_text(cns.read_text().replace("life = 1000", "life = 20"))
                    return tape

                rows, details = self.match("near", zss=script, prepare=prepare,
                                           reference_build=REFERENCE_BUILD if keep_asserted else None)
                depleted = [index for index, row in enumerate(rows) if row["players"][0]["life"] == 0]
                self.assertTrue(depleted)
                self.assertTrue(details[depleted[0]]["player1"]["recovery"]["alive"])
                self.assertEqual(details[-1]["player1"]["recovery"]["alive"], keep_asserted)
                self.assertEqual(details[-1]["round"]["finish"], 0 if keep_asserted else 1)

    def test_life_expressions_follow_damage_commit_and_the_live_redirected_character(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[16 if i == 3 else 0, 0] for i in range(21)]
            for slot, path in enumerate((cases.FIGHTER, "chars/second/reference-walker.def"), 1):
                definition = game / path
                definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = life.zss"))
                script = definition.with_name("walker.cns")
                script.write_text(script.read_text().replace("life = 1000", f"life = {900 if slot == 1 else 1234}"))
                definition.with_name("life.zss").write_text("""
[Statedef -3]
ignoreHitPause if RoundState = 2 && TeamSide = 1 && Life = 900 && LifeMax = 900 && P2,LifeMax = 1234 {
    if MoveContact && P2,Life = 1234 && var(0) = 0 {
        VarSet { v: 0; value: 1 }
    }
    if P2,Life = 1189 && var(0) = 1 {
        VarSet { v: 0; value: 2 }
    }
    if StateNo != 200 && var(0) = 2 {
        ChangeAnim { value: 901 }
    }
}
ignoreHitPause if RoundState = 2 && TeamSide = 2 && MoveType = H && LifeMax = 1234 && P2,Life = 900 {
    if Life = 1234 {
        VarSet { v: 1; value: 1 }
    } else if Life = 1189 && var(1) = 1 {
        ChangeAnim { value: 903 }
    }
}
""")
                with script.with_suffix(".air").open("a") as air:
                    for action in (901, 903):
                        air.write(f"\n[Begin Action {action}]\nClsn2Default: 1\nClsn2[0] = -10,-22,10,0\n0,0,0,0,-1\n")
            return tape

        rows, _ = self.match("priority", prepare=prepare, compare_reference=True)
        target = [row["players"][1] for row in rows]
        self.assertEqual([p["life"] for p in target[5:8]], [1234, 1189, 1189])
        self.assertEqual([p["action"] for p in target[6:8]], [5000, 903])
        self.assertEqual(rows[-1]["players"][0]["action"], 901)

    def test_character_debug_clipboard_appends_replaces_redirects_and_trims_rows(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 8
            return tape

        _, details = self.match("near", prepare=prepare, capture_clipboard=True, zss="""[Statedef -4]
if RoundState = 2 && TeamSide = 1 {
    if Time = 4 {
        DisplayToClipboard { text: "alpha\\nvalue=%d"; params: Life }
        AppendToClipboard { text: " / %.2f\\nlast"; params: Float(1) / 2 }
        DisplayToClipboard { redirectid: P2,ID; text: "opponent" }
    } else if Time = 5 {
        AppendToClipboard { text: "!" }
        AppendToClipboard { redirectid: P2,ID; text: "-from-%d"; params: TeamSide }
    } else if Time = 6 {
        DisplayToClipboard { text: "replace" }
        ClearClipboard { redirectid: P2,ID }
        DisplayToClipboard { redirectid: 999; text: "%d"; params: map(skip) := 9 }
    } else if Time = 7 {
        AppendToClipboard { text: "/%.1f"; params: map(skip) }
    }
}
""")
        found = [(frame["player1"].get("debug_clipboard"), frame["player2"].get("debug_clipboard"))
                 for frame in details]
        self.assertEqual(found[:5], [
            (["value=1000 / 0.50", "last"], ["opponent"]),
            (["value=1000 / 0.50", "last!"], ["opponent-from-1"]),
            (["replace"], None), (["replace/0.0"], None), (["replace/0.0"], None)])

    def test_analog_reads_native_signed_axes_and_redirects_to_the_subject(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 3
            tape["analog"] = [
                [[-128, 127, -64, 0, 127, 0], [0, 0, -128, 0, 0, 0]],
                [[127, -128, 0, -64, 0, 127], [0, 0, 127, 0, 0, 0]],
                [[0] * 6, [0] * 6],
            ]
            config = game / "reference/config.ini"
            with config.open("a") as source:
                source.write("\n[Input]\nControllerStickSensitivity = 0.7\n")
            return tape

        rows, _ = self.match("near", prepare=prepare, zss="""[Statedef -4]
if RoundState = 2 && GameOption(Input.ControllerStickSensitivity) = .7 {
    if TeamSide = 1 {
        PosSet { y: -20 + Analog(LeftX) * 2 + Analog(LeftY) * 3 + Analog(RightX) * 4 +
            Analog(RightY) * 5 + Analog(LeftTrigger) * 6 + Analog(RightTrigger) * 7 }
    } else {
        PosSet { y: -20 + (P2,Analog(LeftX)) + Analog(RightX) * 2 }
    }
}
""")
        self.assertEqual([[p["position"][1] for p in row["players"]] for row in rows],
                         [[-15, -23], [-16.5, -17], [-20, -20]])

    def test_print_to_console_emits_formatted_lines_and_evaluates_unused_params(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 6
            definition = game / cases.FIGHTER
            definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = console.zss"))
            definition.with_name("console.zss").write_text(r"""
[Statedef -3]
if RoundState = 2 && Time = 5 && TeamSide = 1 {
    PrintToConsole {
        text: "[trace-console] P%d hp=%d/%d ratio=%.2f byte=%02X %%\n[trace-console] value=%v i=%i u=%u %d";
        params: TeamSide, Life, LifeMax, .125, 9, Target,ID, -3, -2
    }
    PrintToConsole { text: "[trace-console] literal"; params: var(0) := 123 }
    if var(0) = 123 {
        ChangeAnim { value: 901 }
    }
}
""")
            with definition.with_name("walker.cns").open("a") as script:
                script.write("""
[Statedef -2]
[State -2, print a subsequent line using CNS]
type = PrintToConsole
trigger1 = RoundState = 2 && TeamSide = 1 && Time = 6
text = "[trace-console] CNS %d"
params = var(0)
""")
            with definition.with_name("walker.air").open("a") as air:
                air.write("\n[Begin Action 901]\n0,0,0,0,-1\n")
            return tape

        expected = ["[trace-console] P1 hp=1000/1000 ratio=0.12 byte=09 %",
                    "[trace-console] value=(Undefined) i=-3 u=-2 %!d(MISSING)",
                    "[trace-console] literal", "[trace-console] CNS 123"]
        rows, _ = self.match("near", prepare=prepare, compare_reference=True, console_lines=expected)
        self.assertEqual([row["players"][0]["action"] for row in rows], [0, 901, 901, 901, 901, 901])

    def test_ground_corner_push_moves_the_attacker_after_hit_pause(self):
        for corner, mirrored, expected in (
            (True, False, (110, 98, 73.294174)),
            (True, True, (-110, -98, -73.294174)),
            (False, False, (-18, -18, -18)),
        ):
            with self.subTest(corner=corner, mirrored=mirrored):
                def prepare(game, name):
                    return prepare_corner_push(game, name, corner=corner, mirrored=mirrored)

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                attacker = [row["players"][0] for row in rows]
                self.assertFalse(details[5]["contacts"][0]["guarded"])
                self.assertEqual(tuple(attacker[index]["position"][0] for index in (8, 9, 20)), expected)
                self.assertTrue(all(details[index]["player1"]["velocity"]["x"] == 0 for index in (8, 9, 20)))

    def test_corner_push_respects_version_defaults_hitshake_and_screen_confinement(self):
        for rule, expected in (
            ("modern", (110, 110, 110, 98)),
            ("default-legacy", (110, 103.5, 98.95, 95.765)),
            ("default-modern", (110, 110, 110, 105)),
            ("unconfined", (110, 110, 101.6, 95.72)),
            ("camera-off", (110, 98, 89.6, 83.72)),
            ("assertion", (110, 110, 101.6, 95.72)),
        ):
            with self.subTest(rule=rule):
                def prepare(game, name):
                    return prepare_corner_push_rules(game, name, rule)

                rows, _ = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(tuple(row["players"][0]["position"][0] for row in rows[8:12]), expected)

    def test_corner_push_selects_the_target_posture_and_guard_parameters(self):
        for posture, guarded, expected in (
            ("A", False, 107), ("L", False, 105), ("S", True, 103), ("A", True, 101),
        ):
            with self.subTest(posture=posture, guarded=guarded):
                def prepare(game, name):
                    return prepare_corner_push_posture(game, name, posture, guarded)

                rows, detail = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(detail[5]["contacts"][0]["guarded"], guarded)
                self.assertEqual(rows[9]["players"][0]["position"][0], expected)

    def test_reversal_uses_attack_boxes_attributes_and_the_original_pause(self):
        for mode in ("reversed", "different-posture", "different-attack", "boxes-miss", "clear", "clear-zss",
                     "ignore", "custom-state"):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    return prepare_reversal(game, name, mode)

                zss = """
[Statedef -2]
if TeamSide = 2 && StateNo = 215 && Time = 5 {
    ReversalDef {reversal.attr: }
}
""" if mode == "clear-zss" else None
                rows, details = self.match("near", prepare=prepare, zss=zss, compare_reference=True)
                contact = details[5]["contacts"][0]
                if mode in ("reversed", "custom-state"):
                    p1, p2 = rows[5]["players"]
                    self.assertEqual((p1["state"], p1["hit_pause_time"], p2["state"], p2["hit_pause_time"]),
                                     (217 if mode == "custom-state" else 200, 6, 216, 2))
                    if mode == "reversed":
                        self.assertEqual(rows[12]["players"][0]["action"], 20)
                    self.assertEqual(rows[8]["players"][1]["action"], 20)
                    self.assertEqual([player["life"] for player in rows[-1]["players"]], [1000, 1000])
                    self.assertEqual((contact["attacker"], contact["target"], contact["reversed"]), (2, 1, True))
                else:
                    self.assertEqual((contact["attacker"], contact["target"]), (1, 2))
                    self.assertEqual(rows[6]["players"][1]["life"], 955)

    def test_modify_hitdef_updates_the_armed_move_without_rearming_it(self):
        rows, detail = self.match("near", zss="""[Statedef -2]
ignoreHitPause if TeamSide = 2 && (Player(1), StateNo) = 200 {
    ModifyHitDef { redirectid: (Player(1), ID); damage: 30 * TeamSide; ground.velocity: n,0 }
    ModifyReversalDef { redirectid: (Player(1), ID); damage: 999 }
}
""")
        self.assertEqual(940, rows[-1]["players"][1]["life"])
        self.assertEqual(1, sum(len(frame["contacts"]) for frame in detail))

    def test_modify_reversaldef_retains_the_followup_and_skips_an_ineligible_write(self):
        def prepare(game, name):
            return prepare_reversal(game, name, "different-posture")

        rows, details = self.match("near", prepare=prepare, zss="""[Statedef -2]
if TeamSide = 1 && (Player(2), StateNo) = 215 {
    ModifyReversalDef { redirectid: (Player(2), ID); reversal.attr: CS, AA }
    ModifyHitDef { redirectid: (Player(2), ID); p1stateno: 999 }
}
""")
        contact, = details[5]["contacts"]
        self.assertTrue(contact["reversed"])
        self.assertEqual((2, 1), (contact["attacker"], contact["target"]))
        self.assertEqual(216, rows[5]["players"][1]["state"])
        self.assertEqual([1000, 1000], [p["life"] for p in rows[-1]["players"]])

    def test_hit_override_matches_attack_and_stance_at_the_expiry_boundary(self):
        for mode, reaction, life in (
            ("active", 216, 955), ("expired", 5000, 955), ("different-attack", 5000, 955),
            ("different-stance", 5000, 955), ("actual-stance", 216, 955), ("first-slot", 216, 955),
            ("fallback-slot", 219, 955), ("clear", 5000, 955), ("clear-zss", 5000, 955), ("parry-idle", 216, 1000),
        ):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    return prepare_hit_override(game, name, mode)

                zss = """
[Statedef -2]
if TeamSide = 2 && StateNo = 215 && Time = 5 {
    HitOverride {attr: ; time: 0}
}
""" if mode == "clear-zss" else None
                rows, details = self.match("near", prepare=prepare, zss=zss, compare_reference=True)
                self.assertEqual(rows[5]["players"][1]["state"], reaction)
                self.assertEqual(rows[6]["players"][1]["life"], life)
                self.assertEqual(rows[6]["players"][1]["action"], 5000 if reaction == 5000 else 20)
                self.assertEqual(len(details[5]["contacts"]), 1)

    def test_hit_override_controls_conflicts_with_attacker_and_defender_state_handoffs(self):
        for mode in ("custom-miss", "custom-hit"):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    return prepare_hit_override(game, name, mode)

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(len(details[5]["contacts"]), int(mode == "custom-hit"))
                if mode == "custom-miss":
                    self.assertEqual([p["state"] for p in rows[6]["players"]], [218, 218])
                else:
                    self.assertEqual([p["state"] for p in rows[5]["players"]], [200, 216])
                    self.assertEqual(rows[6]["players"][1]["life"], 955)

    def test_hit_override_preserves_the_authored_reaction_options_and_projectile_stance(self):
        for mode, contact_frame, reaction, action, life, attacker_pause in (
            ("force-air", 5, 216, 20, 955, 3), ("air-none", 5, 216, 0, 1000, 0),
            ("ground-none", 5, 216, 20, 955, 3), ("force-guard", 5, 216, 20, 993, 1),
            ("keep-state", 5, 215, 0, 1000, 3),
            ("projectile-matches", 3, 216, 20, 955, 0), ("projectile-different", 3, 5000, 5000, 955, 0),
        ):
            with self.subTest(mode=mode):
                def prepare(game, name):
                    return prepare_hit_override_effect(game, name, mode)

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                attacker, target = rows[contact_frame]["players"]
                self.assertEqual((target["state"], attacker["hit_pause_time"]), (reaction, attacker_pause))
                self.assertEqual((rows[contact_frame + 1]["players"][1]["action"], rows[contact_frame + 1]["players"][1]["life"]),
                                 (action, life))
                self.assertEqual(details[contact_frame]["contacts"][0]["guarded"], mode == "force-guard")
                if mode in ("force-air", "ground-none", "air-none"):
                    self.assertEqual(rows[contact_frame + 1]["players"][1]["position"][1], 0 if mode == "air-none" else -2)

    def test_hit_overridden_is_on_the_defender_only_until_the_next_collision_phase(self):
        for mode, observed_frame in (
            ("active", 6), ("expired", None), ("keep-state", 6), ("custom-miss", None),
            ("air-none", 6), ("projectile-matches", 4), ("projectile-different", None),
        ):
            with self.subTest(mode=mode):
                rows, _ = self.match("near", prepare=lambda game, _: prepare_hit_overridden_trigger(game, mode),
                                     compare_reference=True)
                marked = [[row["frame"] for row in rows if row["players"][slot]["position"][1] == -2]
                          for slot in (0, 1)]
                self.assertEqual(marked, [[], [] if observed_frame is None else [observed_frame]])

    def test_hit_override_timer_preserves_its_remaining_tick_during_hit_pause(self):
        for armed_on_contact, reaction in ((True, 216), (False, 5000)):
            with self.subTest(armed_on_contact=armed_on_contact):
                def prepare(game, name):
                    return prepare_hit_override_during_hitpause(game, name, armed_on_contact)

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(rows[2]["players"][1]["hit_pause_time"], 12)
                self.assertGreater(rows[7]["players"][1]["hit_pause_time"], 0)
                self.assertEqual(rows[8]["players"][1]["state"], reaction)
                self.assertEqual(details[8]["contacts"][0]["target"], 2)

    def test_hit_override_filters_the_authored_guard_flags_and_unguardable_attacks(self):
        for field, flags, unguardable, state in (
            ("guardflag", "H", False, 216), ("guardflag", "D", False, 5000),
            ("guardflag.not", "A", False, 5000), ("guardflag.not", "D", False, 216),
            ("guardflag", "H", True, 5000), ("guardflag.not", "A", True, 216),
        ):
            with self.subTest(field=field, flags=flags, unguardable=unguardable):
                def prepare(game, name):
                    tape = prepare_hit_override(game, name, "active")
                    fighter = (game / cases.FIGHTER).with_name("walker.cns")
                    script = fighter.read_text().replace("stateno = 216\ntime = 6",
                        f"stateno = 216\ntime = 6\n{field} = {flags}")
                    if unguardable:
                        script = script.replace("type = HitDef", "type = AssertSpecial\ntrigger1 = 1\n"
                            "flag = Unguardable\n\n[State 200, strike]\ntype = HitDef", 1)
                    fighter.write_text(script)
                    return tape

                rows, details = self.match("near", prepare=prepare, compare_reference=True)
                self.assertEqual(rows[5]["players"][1]["state"], state)
                self.assertEqual(len(details[5]["contacts"]), 1)

    def test_transform_clsn_scales_real_contact_and_reapplies_on_animation_change(self):
        # Pinned Go results for a normal whose unscaled boxes miss by one unit.
        for trigger_tick, hurt_scale_y, change_animation, life in (
            (6, 1.25, False, 955),
            (5, 1.25, False, 955),
            (6, 0.25, False, 1000),
            (5, 1.25, True, 1000),
        ):
            with self.subTest(trigger_tick=trigger_tick, hurt_scale_y=hurt_scale_y,
                              change_animation=change_animation):
                animation = "if var(55) = 6 { ChangeAnim { value: 200; elem: 3 } }" if change_animation else ""
                rows, _ = self.match("outside", compare_reference=True, zss=f"""[Statedef -3]
if TeamSide = 1 && RoundState = 2 {{
    var(55) := var(55) + 1;
    if var(55) = {trigger_tick} {{
        TransformClsn {{ scale: 2, 1.5 }}
        TransformClsn {{ scale: 0.75 }}
        TransformClsn {{ redirectid: Player(2),ID; scale: 0.75, {hurt_scale_y} }}
    }}
    {animation}
}}
""")
                self.assertEqual([1000, life, life], [row["players"][1]["life"] for row in rows[5:8]])

    def test_transform_clsn_angle_can_make_a_normal_reach_the_defender(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            air = (game / cases.FIGHTER).with_name("walker.air")
            air.write_text(air.read_text().replace("12,-20,32,-5", "7,24,14,36"))
            return tape

        rows, details = self.match("near", prepare=prepare, compare_reference=True, zss="""[Statedef -3]
if TeamSide = 1 && RoundState = 2 && StateNo = 200 {
    TransformClsn { angle: 45 }
    TransformClsn { angle: 45 }
}
""")
        self.assertEqual([1000, 955, 955], [row["players"][1]["life"] for row in rows[5:8]])
        self.assertEqual([2], [contact["target"] for contact in details[5]["contacts"]])

    def test_clsn_overlap_rotates_from_the_fighter_origin_and_clears_angle_next_tick(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0]] * 9
            air = (game / cases.FIGHTER).with_name("walker.air")
            with air.open("a") as animation:
                animation.write("""
[Begin Action 905]
Clsn1Default: 1
Clsn1[0] = 7,24,14,36
0,0,0,0,-1
""")
            return tape

        self.match("near", prepare=prepare,
                   console_lines=[f"[trace-console] rotate {i} {value}" for i, value in
                                  enumerate((0, 1, 0, 0, 0, 0, 1, 0, 1), 1)],
                   zss="""[Statedef -3]
if RoundState = 2 {
    PlayerPush { value: 0 }
    if TeamSide = 1 {
        var(55) := var(55) + 1;
        if var(55) = 1 { ChangeAnim { value: 905 } }
        if var(55) = 2 {
            TransformClsn { angle: 45 }
            TransformClsn { angle: 45 }
        }
        if var(55) = 4 { TransformClsn { scale: -1; angle: 90 } }
        if var(55) = 5 {
            TransformClsn { scale: 1; angle: 90 }
            Turn {}
        }
        if var(55) = 6 {
            if Facing = -1 { Turn {} }
            TransformClsn { angle: 90 }
            TransformClsn { redirectid: Player(2), ID; angle: 180 }
        }
        if var(55) = 7 { TransformClsn { angle: 90 } }
        if var(55) = 8 {
            PosAdd { x: -8; y: -10 }
            TransformClsn { angle: 45 }
        }
        if var(55) = 9 {
            PosAdd { x: 8 }
            TransformClsn { angle: 45 }
        }
        PrintToConsole { text: "[trace-console] rotate %d %d";
            params: var(55), ClsnOverlap(clsn1, Player(2), ID, clsn2) }
    }
}
""")

    def test_clsn_overlap_reads_live_boxes_with_facing_scaling_and_depth(self):
        # The first query touches at one shared edge. The second misses after TransformClsn scales X.
        flat = ["1 1 0 0 0 0 0", "2 0 0 0 0 0 0", "3 0 1 0 0 0 1",
                "4 0 1 0 1 0 1", "5 0 0 0 0 0 0", "6 0 0 0 0 0 0"]
        for depth in (False, True):
            with self.subTest(depth=depth):
                rows = [f"{tick} 0 0 0 0 0 0" for tick in range(1, 7)] if depth else flat
                def prepare(game, name):
                    tape = cases.prepare(game, name)
                    tape["inputs"] = [[0, 0]] * 6
                    if depth:
                        stage = game / "stages/reference-flat.def"
                        stage.write_text(stage.read_text().replace("[PlayerInfo]",
                            "[PlayerInfo]\ntopbound=-30\nbotbound=30\np2startz=20"))
                    air = (game / cases.FIGHTER).with_name("walker.air")
                    air.write_text(air.read_text() + """
[Begin Action 905]
Clsn1Default: 1
Clsn1[0] = 1,-20,26,-1
Clsn2Default: 1
Clsn2[0] = -10,-22,10,0
0,0,0,0,-1

[Begin Action 906]
Clsn2Default: 1
Clsn2[0] = -10,-22,26,0
0,0,0,0,-1
""")
                    return tape

                self.match("near", prepare=prepare, console_lines=[f"[trace-console] clsn {row}" for row in rows],
                           zss="""[Statedef -3]
if RoundState = 2 {
    PlayerPush { value: 0 }
    if TeamSide = 1 {
        var(55) := var(55) + 1;
        if var(55) = 1 { ChangeAnim { value: 905 } }
        if var(55) = 2 { TransformClsn { scale: .5 } }
        if var(55) = 3 { ChangeAnim { value: 906 } }
        if var(55) = 4 { Width { player: 30,0 } }
        if var(55) = 5 { PosAdd { y: -30 } }
        if var(55) = 6 {
            PosSet { y: 0 }
            Turn {}
        }
        PrintToConsole { text: "[trace-console] clsn %d %d %d %d %d %d %d";
            params: var(55), ClsnOverlap(clsn1, Player(2), ID, clsn2),
                ClsnOverlap(clsn2, Player(2), ID, clsn2), ClsnOverlap(clsn2, Player(2), ID, clsn1),
                ClsnOverlap(size, Player(2), ID, size), ClsnOverlap(clsn2, 9999, clsn2),
                (P2, ClsnOverlap(clsn2, ID, clsn2)) }
    }
}
""")

    def test_all_original_boxes_contacts_and_state_transitions(self):
        reference = verify.read(HITS / "original.json")
        for name in cases.CASES:
            with self.subTest(case=name):
                rows, details = self.match(name)
                actual = [verify.observed(row, detail) for row, detail in zip(rows, details, strict=True)]
                verify.compare(reference[name]["frames"], actual, name)

    def test_legacy_null_runs_triggers_without_compiling_or_evaluating_operands(self):
        def prepare(game, name):
            tape = cases.prepare(game, name)
            tape["inputs"] = [[0, 0] for _ in range(4)]
            fighter = (game / cases.FIGHTER).with_name("walker.cns")
            with fighter.open("a") as script:
                script.write("""
[Statedef -2]
[State -2, leave the old controller operands intact]
type = Null;PosAdd
triggerall = RoundState = 2 && TeamSide = 1
trigger1 = (var(0) := var(0) + 1) > 0
x = (var(1) := 100)
unused = undefinedFunction(

[State -2, observe which expressions ran]
type = PosAdd
trigger1 = RoundState = 2 && TeamSide = 1
x = (var(0) + var(1)) / 4.0
""")
            return tape

        rows, _ = self.match("near", prepare=prepare, compare_reference=True)
        self.assertEqual([row["players"][0]["position"][0] for row in rows], [-17.75, -17.25, -16.5, -15.5])
