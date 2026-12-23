"""Six sealed P1 QuickVS tapes. Opponent always neutral. No assigned meter or state."""
import json
from r09_cases import FIGHTERS, make_tape as mirror

GROUPS = ("normal", "special")
QCF, QCB, DP, FF = (2, 10, 8), (2, 6, 4), (8, 2, 10), (8, 0, 8)
MOVES = {1000:(QCF,128), 1010:(QCF,256), 1020:(QCF,384),
         1050:(FF,16), 1060:(FF,32), 1070:(FF,48),
         1100:(DP,128), 1110:(DP,256), 1120:(DP,384),
         1200:(QCB,128), 1210:(QCB,256), 1220:(QCB,384),
         1400:(QCF,16), 1410:(QCF,32), 1420:(QCF,48),
         3000:(QCF*2,128), 3050:(QCB*2,128)}


def cases(group):
    if group not in GROUPS:
        raise ValueError(group)
    for fighter in FIGHTERS:
        yield fighter + "-p1-" + group


def plan(name):
    fighter, slot, group = name.split("-")
    if name not in cases(group):
        raise ValueError(name)
    axis = fighter == "kfm_zaxis"
    jump, low = (512,64) if axis else (1,2)
    windows = []
    def add(start, target, bits, offset=0, kind="command"):
        windows.append(dict(start=start, target=target, bits=list(bits), tick=start+offset, kind=kind))
    def move(start, target, kind="special"):
        directions, button = MOVES[target]
        add(start, target, (*directions, directions[-1] | button), len(directions), kind)
    if group == "normal":
        add(211, 195, [1024])
        add(282, 100, [8,0,8,8,8,8,8,8], 2)
        add(312, 105, [4,0,4], 2)
        for i, button in enumerate((128,256,16,32)):
            base = 360+48*i
            add(base, (200,210,230,240)[i], [button])
            add(base+192, (400,410,430,440)[i], [low]*4+[low|button,low], 4)
            add(744+76*i, (600,610,630,640)[i], [jump]+[0]*10+[button], 11)
        if axis:
            add(1050, 45, [jump]+[0]*14+[jump], 15)
            add(1140, 110, [1,0,1,1,1,1], 2)
            add(1195, 115, [2,0,2,2,2,2], 2)
        for i in range(17):
            move(1250+i*56, 1210, "charge")
        move(2202, 3050)
    else:
        # Strike first from neutral. Give advancing moves room by walking back
        # before their sequences. Never substitute an assigned meter level.
        for i, state in enumerate((1200,1210,1100,1110,1400,1410,1000,1010,1050,1060)):
            move(225+100*i, state)
        move(1225, 1220)
        for i in range(17):
            move(1310+i*56, 1210, "charge")
        move(2262, 3000)
    return sorted(windows, key=lambda w: w["start"])


def make_tape(name):
    fighter, _, group = name.split("-")
    tape = mirror(fighter+"-p1-whiff")
    if fighter == "kfm_zaxis" and group == "normal":
        tape["arguments"][7] = "stages/stageZ.def"
    stop = 2399
    data = {}
    for w in plan(name):
        start = w["start"]
        if group == "special" and w["kind"] == "special" and 325 <= start <= 1225:
            for t in range(start-34, start-12):
                data[t] = 4
        for t, value in enumerate(w["bits"],start):
            if t in data or not 207 <= t <= stop:
                raise ValueError("Overlapping input")
            data[t] = value
    tape.update(id="r09-"+name, observe_command="x" if group == "normal" else "y",
                input=[dict(domain="battle",tick=t,players=[data.get(t,0),0]) for t in range(207,stop+1)])
    tape["limits"]["battle"] = 2500
    tape["stop"]["tick"] = stop
    return tape


def build_tapes(templates):
    for group in GROUPS:
        for name in cases(group):
            yield name, (json.dumps(make_tape(name),separators=(",",":"))+"\n").encode()
