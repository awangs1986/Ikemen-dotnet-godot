"""Check native authored caption PalFX visit order without claiming a GPU color capture."""
import os
import re
from zipfile import ZipFile

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("caption-two-ticks", "caption-no-time", "caption-invalid-redirect", "caption-refresh", "sprite-operands", "air-operands")


def stage(base, stock):
    fight = base / "reference/fight.def"
    os.link(base / "chars/hit-confirm/robot.sff", base / "reference/palette-art.sff")
    source = fight.read_text().replace("spr =\n", "sff = palette-art.sff\n", 1)
    source = source.replace("snd =\n", "snd =\nfont1 = probe-hud.fnt\n", 1)
    action = "[Action]\nteam1.pos = 120,44\nteam1.text.font = 1,0,0,220,210,200\n\n"
    source, count = re.subn(r"(?ims)^\[Action\]\s*\r?\n.*?(?=^\[|\Z)", action, source, count=1)
    if not count:
        source += "\n" + action
    fight.write_text(source + "\n[Begin Action 4460]\n0,0,0,0,-1\n")
    with ZipFile(stock) as archive:
        (base / "reference/probe-hud.fnt").write_bytes(archive.read("font/f-4x6.fnt"))


def fixture(case):
    body = {"sprite-operands": "spr: 0,0;", "air-operands": "anim: 4460;",
            "caption-two-ticks": 'text: "READY"; spr: 0,0;'}.get(case, 'text: "READY";')
    time = "" if case == "caption-no-time" else "palfx.time: (Var(46) := 2);"
    redirect = "redirectid: (Var(45) := 9009);" if case == "caption-invalid-redirect" else ""
    refresh = """if RoundState = 2 && TeamSide = 1 && GameTime = 9 {
    LifebarAction { text: "READY"; time: 10; palfx.add: (Var(49) := 92),0,0; palfx.time: 8; }
    PrintToConsole { text: "lifebar-palfx refreshed=%d"; params: Var(49); }
}""" if case == "caption-refresh" else ""
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && GameTime = 8 {{
    LifebarAction {{
        {redirect}
        {body}
        time: 10;
        palfx.add: (Var(47) := 30 + Var(46)),0,0;
        {time}
        refreshtype: (Var(48) := Var(47)) * 0 + 2;
    }}
    PrintToConsole {{
        text: "lifebar-palfx redirect=%d time=%d add=%d refresh=%d";
        params: Var(45), Var(46), Var(47), Var(48);
    }}
}}
{refresh}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("lifebar-palfx ")]
    if case == "caption-invalid-redirect":
        fields = "redirect=9009 time=0 add=0 refresh=0"
    elif case == "caption-no-time":
        fields = "redirect=0 time=0 add=30 refresh=30"
    else:
        fields = "redirect=0 time=2 add=32 refresh=32"
    expected = [f"lifebar-palfx {fields}"]
    if case == "caption-refresh":
        expected.append("lifebar-palfx refreshed=92")
    if rows != expected:
        raise ValueError(f"{case}/{engine}: unexpected caption palette packet order {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, setup_base=stage))
