"""R22. Exercise two command tables through the native two-slot game.
Names, order and physical sequences vary independently. The observed values
come from the scripts at runtime, never from the input generator.
"""
from itertools import product
from zipfile import ZipFile

KEYS = {"alias-x": (0, 128), "alias-y": (0, 256), "borrow-z": (128, 512),
        "borrow-b": (128, 32), "borrow-none": (128, 0), "self-z": (128, 512)}
ARMS = {"-".join(parts): parts for parts in product(("cns", "zss"), ("ikemen", "legacy"), KEYS)}
CASES = tuple(ARMS)
TICKS = 16


def scene(name):
    _, _, case = ARMS[name]
    return dict(schema=1, id="r22keys-" + name, entry="engine", seed=783,
                arguments=["-nojoy", "-nosound", "-config", "reference/config.ini"],
                input=[dict(domain="battle", tick=i+3, players=[0, key]) for i, key in enumerate(KEYS[case])],
                limits=dict(battle=TICKS, ui=0), prevent_frame_skip=True, observe_helpers=True, observe_damage=True)


def commands(side):
    values = [("alias", "x"), ("alias", "z"), ("other", "y"), ("history41", "x, z")] if side == 1 else [
        ("other", "y"), ("alias", "x"), ("history41", "b")]
    return "".join(f'[Command]\nname = "{name}"\ncommand = {keys}\ntime = 8\nbuffer.time = 1\n\n'
                   for name, keys in values)


def script(name, side):
    language, _, case = ARMS[name]
    zss = language == "zss"
    lines = ["[Statedef -4]"]

    def add(test, kind, **parameters):
        if zss:
            body = " ".join(f"{key}: {value};" for key, value in parameters.items())
            lines.append(f"if {test} {{ {kind} {{ {body} }} }}")
        else:
            lines.extend(["", "[State -4, read]", "type = " + kind, "trigger1 = " + test])
            lines.extend(f"{key} = {value}" for key, value in parameters.items())

    if side == 2:
        add("0", "Null")
    else:
        if case.startswith("alias"):
            expressions = ('(Enemy, Command = "alias")', '(Enemy, Command != "alias")',
                           '(Enemy, Command = "alias")', '(Enemy, Command = "other")')
            test = "GameTime >= 6 && GameTime <= 11"
        else:
            add("GameTime = 8", "TargetAdd", playerid="(Enemy, ID)")
            add("GameTime = 8", "TargetState", value=7498)
            if zss:
                lines.append("[Statedef 7498; type: S; movetype: I; physics: N;]")
            else:
                lines.extend(["[Statedef 7498]", "type = S", "movetype = I", "physics = N"])
            keyword = "SelfCommand" if case == "self-z" else "Command"
            expressions = (f'{keyword} = "history41"', f'{keyword} != "history41"',
                           f'{keyword} = "history41"', 'Command = "history41"')
            test = "GameTime <= 11"
        read = ", ".join(f"({e}), ({e})" for e in expressions)
        add(test, "PrintToConsole", text='"[r22keys] %d %d %d %d %T=%v %T=%v %T=%v %T=%v"',
            params="GameTime, ID, StateNo, Time, " + read)
    return "\n".join(lines) + "\n"


def prepare(game, name, bundle):
    language, version, _ = ARMS[name]
    prefix = "tools/ikemen-reference/fixture/"
    with ZipFile(bundle) as z:
        files = {k[len(prefix):]: z.read(k) for k in z.namelist() if k.startswith(prefix) and not k.endswith("/")}
    root = "chars/reference-walker/"
    for key in list(files):
        if key.startswith(root):
            files[key.replace(root, "chars/receiver/")] = files[key]
    for side, path in enumerate((root, "chars/receiver/"), 1):
        definition = path + "reference-walker.def"
        data = files[definition]
        if data.count(b"st = walker.cns") != 1 or data.count(b"mugenversion = 1.0") != 1:
            raise ValueError("Unrecognized actor")
        if version == "ikemen":
            data = data.replace(b"mugenversion = 1.0", b"ikemenversion = 1.0")
        files[definition] = data.replace(b"st = walker.cns", f"st = walker.cns\nst1 = keys.{language}".encode())
        files[path + "walker.cmd"] = commands(side).encode() + files[path + "walker.cmd"]
        files[path + "keys." + language] = script(name, side).encode()
    startup = files["reference/match.lua"]
    startup = startup.replace(b"for player = 1, 2 do",
                              b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    files["reference/match.lua"] = startup.replace(b"selectChar(player, 0, 1)", b"selectChar(player, player - 1, 1)")
    files["reference/config.ini"] += b"\n[Debug]\nConsoleRows = 512\n"
    for key, raw in files.items():
        file = game / key
        file.parent.mkdir(parents=True, exist_ok=True)
        with file.open("xb") as out:
            out.write(raw if key.endswith(".sff") else raw.replace(b"\r\n", b"\n"))
    return scene(name)
