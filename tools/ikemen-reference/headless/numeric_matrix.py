"""T41.5. Run the actual author and a borrower in both character slots.

The same spelling is used in CNS and ZSS. Dynamic exponents come from Enemy's
real ID. Printing a value twice asks the engine separately for its type and
its value, so the diagnostic track must retain both evaluations.
"""
from itertools import product
from zipfile import ZipFile


VERSIONS = {"ikemen": "ikemenversion = 1.0", "mugen": "mugenversion = 1.0", "win": ""}
ARMS = {"-".join(parts): parts for parts in product(("cns", "zss"), VERSIONS,
                                                    ("own", "borrow"), ("p1", "p2"))}
CASES = tuple(ARMS)
TICKS = 16


def inputs(name):
    language, version, owner, slot = ARMS[name]
    author = int(slot[-1])
    peer = "ikemen" if version == "win" else "win"
    actors = (version, peer) if author == 1 else (peer, version)
    executor = author if owner == "own" else 3 - author
    return language, author, executor, actors


def expressions(name):
    _, _, executor, _ = inputs(name)
    enemy = 58 - executor
    def live(n):
        return f"((Enemy, ID) - {enemy - n})"
    power = f"(2 ** {live(5)})"
    zero = live(0)
    return {
        "positive": "2 ** 5", "legacy-minus": "1 / ((2 ** 5) - 64)",
        "modern-minus": "1 / ((2 ** 5) - 32)", "zero": "0 ** 0",
        "negative": "2 ** (-2)", "overflow": "0 ** (-1)", "nan": "(-1) ** 0.5",
        "zero-divisor": "1 / ((0 ** 2) - 0)", "dynamic": power,
        "dynamic-minus32": f"1 / ({power} - 32)", "dynamic-minus64": f"1 / ({power} - 64)",
        "dynamic-negative": f"2 ** {live(-2)}", "dynamic-zero": f"0 ** {zero}",
        "dynamic-infinite": f"0 ** {live(-1)}", "integer-zero": zero,
        "negative-zero": f"(-1.0) * {zero}", "minimum": "(-2147483647 - 1)",
        "overflow-add": f"2147483647 + {live(1)}", "mod-negative": f"(-13) % {live(5)}",
        "div-negative": f"(-13) / {live(5)}", "mod-zero": f"9 % {zero}",
        "mod-subunit": f"9 % ({zero} + 0.5)", "div-zero": f"9.0 / {zero}",
        "missing": "(Helper(987), ID)", "undefined-add": f"(9 / {zero}) + 1",
        "false-branch": f"Cond({zero}, 1 / {zero}, 23)",
        "true-branch": f"Cond({live(1)}, 23, 1 / {zero})",
        "eager-branch": f"IfElse({zero}, 1 / {zero}, 23)",
        "ln-zero": f"Ln({zero})", "log-invalid": f"Log({live(1)}, {live(2)})",
    }


def script(name, side):
    lang, author, executor, _ = inputs(name)
    if side != author:
        return ("[Statedef -4]\nif 0 { Null { } }\n" if lang == "zss" else
                "[Statedef -4]\n[State -4, unused]\ntype = Null\ntrigger1 = 0\n")
    lines = ["[Statedef -4]"]
    def add(test, kind, **params):
        if lang == "zss":
            fields = " ".join(f"{key}: {value};" for key, value in params.items())
            lines.append(f"if {test} {{ {kind} {{ {fields} }} }}")
        else:
            lines.extend(["", "[State 0, probe]", "type = " + kind, "trigger1 = " + test])
            lines.extend(f"{key} = {value}" for key, value in params.items())
    def state(number):
        if lang == "zss":
            lines.append(f"\n[Statedef {number}; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]")
        else:
            lines.extend([f"\n[Statedef {number}]", "type = S", "movetype = I", "physics = N",
                          "anim = 0", "ctrl = 0"])
    test = "GameTime = 5"
    if author != executor:
        add(test, "TargetAdd", playerid="(Enemy, ID)")
        add(test, "TargetState", value=7160)
        state(7160)
        test = "Time = 0"
    exprs = expressions(name)
    for tag, expr in exprs.items():
        add(test, "PrintToConsole", text=f'"[r22math] {tag} %d %d %d %d %T=%v"',
            params=f"GameTime, ID, (Enemy, ID), StateNo, ({expr}), ({expr})")
    add("GameTime = 6", "ChangeState", value=f"IfElse(({exprs['dynamic']}) = 32, 9110, 9111)")
    for number in (9110, 9111):
        state(number)
        add("Time = 0", "PrintToConsole", text='"[r22math] landed %d %d %d %d %T=%v"',
            params="GameTime, ID, (Enemy, ID), StateNo, Time, Time")
    return "\n".join(lines) + "\n"


def scene(name):
    return dict(schema=1, id="r22math-" + name, entry="engine", seed=783, input=[],
                arguments=["-nojoy", "-nosound", "-config", "reference/config.ini"],
                limits=dict(battle=TICKS, ui=0), prevent_frame_skip=True, observe_helpers=True, observe_damage=True)


def prepare(game, name, bundle):
    lang, _, _, actors = inputs(name)
    prefix = "tools/ikemen-reference/fixture/"
    with ZipFile(bundle) as z:
        files = {k[len(prefix):]: z.read(k) for k in z.namelist() if k.startswith(prefix) and not k.endswith("/")}
    def change(key, old, new):
        if files[key].count(old) != 1:
            raise ValueError("Ambiguous fixture " + key)
        files[key] = files[key].replace(old, new)
    root = "chars/reference-walker/"
    for key in list(files):
        if key.startswith(root):
            files[key.replace(root, "chars/receiver/")] = files[key]
    for slot, path in enumerate((root, "chars/receiver/"), 1):
        definition = path + "reference-walker.def"
        change(definition, b"mugenversion = 1.0", VERSIONS[actors[slot-1]].encode())
        change(definition, b"st = walker.cns", f"st = walker.cns\nst1 = numbers.{lang}".encode())
        files[path + "numbers." + lang] = script(name, slot).encode()
    change("reference/match.lua", b"for player = 1, 2 do",
           b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    change("reference/match.lua", b"selectChar(player, 0, 1)", b"selectChar(player, player - 1, 1)")
    files["reference/config.ini"] += b"\n[Debug]\nConsoleRows = 512\n"
    for key, raw in files.items():
        file = game / key
        file.parent.mkdir(parents=True, exist_ok=True)
        with file.open("xb") as out:
            out.write(raw if key.endswith(".sff") else raw.replace(b"\r\n", b"\n"))
    return scene(name)
