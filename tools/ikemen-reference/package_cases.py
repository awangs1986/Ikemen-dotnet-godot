"""Isolated variations of the checked-in Reference Walker package for import/Go comparisons."""

from pathlib import Path
import struct

CHAR = Path("chars/reference-walker")
DEF = CHAR / "reference-walker.def"
CASES = ("baseline", "lookup", "common-media", "base-state-first", "alternate-state-first",
         "missing-sound", "missing-air", "preload-data-only")


def prepare(root, case):
    if case == "baseline":
        return
    char = root / CHAR
    def_file = root / DEF
    text = def_file.read_text(encoding="utf-8")
    if case == "lookup":
        (char / "air-files").mkdir()
        (char / "walker.air").rename(char / "air-files/wAlK.Air")
        text = text.replace("walker.air", '"Air-Files\\WALK.AIR" ; mixed-case reference')
        text = text.replace("st = walker.cns", "st10 = st-ten.cns\nst2 = st-two.cns\nst3 = CASE.CNS\nst4 = backup.cns\nst = walker.cns")
        for filename in ("st-ten.cns", "st-two.cns", "Case.CnS"):
            (char / filename).write_text("; empty state file\n")
        (root / "Case.CnS").write_text("; shadowed by character file\n")
        (root / "reference/backup.cns.zss").write_text("# empty ZSS\n")
        text = text.replace("localcoord = 320,240", "; use upstream default")
        text = text.replace("[Files]", "[FiLeS]").replace("[Palette Keymap]", "anim = ignored-duplicate.air\n[Files]\nanim = ignored-section.air\n[Palette Keymap]")
        text = "\ufeff" + text.replace("\n", "\r\n")
    elif case == "common-media":
        config = root / "reference/config.ini"
        settings = config.read_text()
        for key, file, contents in (("Air", "extra.air", "; empty\n"), ("Cmd", "extra.cmd", "; empty\n"),
                                    ("Const", "extra.const", "[Constants]\nprobe = 1\n"),
                                    ("States", "extra.cns", "; empty\n")):
            settings = settings.replace(key + " =", key + " = " + file)
            (root / "reference" / file).write_text(contents)
        config.write_text(settings)
        (char / "empty.snd").write_bytes(b"ElecbyteSnd\0" + struct.pack("<HHII", 1, 0, 0, 24))
        text = text.replace("anim = walker.air", "anim = walker.air\nsound = empty.snd")
    elif case in ("base-state-first", "alternate-state-first"):
        # Define the same positive state twice with independently observable walking velocities.
        states = (char / "walker.cns").read_text()
        duplicate = states[states.index("[Statedef 20]"):].replace("const(velocity.walk.fwd.x)", "9")
        (char / "alternate.cns").write_text(duplicate)
        order = ("walker.cns", "alternate.cns") if case == "base-state-first" else ("alternate.cns", "walker.cns")
        text = text.replace("st = walker.cns", f"st = {order[0]}\nst2 = {order[1]}")
    elif case == "missing-sound":
        text = text.replace("anim = walker.air", "anim = walker.air\nsound = absent.snd")
    elif case == "missing-air":
        text = text.replace("anim = walker.air", "anim = absent.air")
    elif case == "preload-data-only":
        (root / "data").mkdir(exist_ok=True)
        (char / "walker.air").rename(root / "data/walker.air")
    else:
        raise ValueError(case)
    def_file.write_bytes(text.encode("utf-8"))
