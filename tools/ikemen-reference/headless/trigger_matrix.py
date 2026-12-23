"""Replay the exact expressions in the T41 index without inheriting historical answers.

The original and candidate run the same script. Splitting the source into groups
keeps a complete console history including missing-subject diagnostics. ID 234
uses Random twice (one for type and one for value), so compare post-state too.
"""
import csv
from hashlib import sha256
from pathlib import Path
from zipfile import ZipFile

INDEX = "3854cb9cceb03d422f197e12922e70ad116c05477e41d472b9bbab1e574d22df"
CASES = tuple(f"{lang}-{group:02}" for lang in ("cns", "zss") for group in range(12))
TICKS = 16


def index():
    path = Path(__file__).with_name("expressions.tsv")
    if sha256(path.read_bytes()).hexdigest() != INDEX:
        raise ValueError("Unexpected expression inventory")
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t"))
    if [int(r["ID"]) for r in rows] != list(range(941)):
        raise ValueError("Unordered or missing source expressions")
    return [r["expression"] for r in rows]


def expressions(name):
    if name not in CASES:
        raise ValueError(name)
    start = int(name[-2:]) * 80
    return dict(enumerate(index()[start:start+80], start))


def script(name, slot):
    if slot != 1:
        return ("[Statedef -4]\nif 0 { Null { } }\n" if name.startswith("zss-") else
                "[Statedef -4]\n[State -4, unused]\ntype = Null\ntrigger1 = 0\n")
    lines = ["[Statedef -4]"]
    for key, expr in expressions(name).items():
        title = f'"[r22reads] {key} %d %d %d %d %T=%v"'
        params = f"GameTime, ID, (Enemy, ID), StateNo, ({expr}), ({expr})"
        if name.startswith("zss-"):
            lines.append(f"if GameTime = 12 {{ PrintToConsole {{ text: {title}; params: {params}; }} }}")
        else:
            lines.extend(["", f"[State -4, read {key}]", "type = PrintToConsole", "trigger1 = GameTime = 12",
                          "text = " + title, "params = " + params])
    return "\n".join(lines) + "\n"


def scene(name):
    return dict(schema=1, id="r22reads-" + name, entry="engine", seed=783, input=[],
                arguments=["-nojoy", "-nosound", "-config", "reference/config.ini"],
                limits=dict(battle=TICKS, ui=0), prevent_frame_skip=True, observe_helpers=True, observe_damage=True)


def prepare(game, name, bundle):
    lang = name[:3]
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
        change(definition, b"mugenversion = 1.0", b"ikemenversion = 1.0")
        change(definition, b"st = walker.cns", f"st = walker.cns\nst1 = reads.{lang}".encode())
        files[path + "reads." + lang] = script(name, slot).encode()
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
