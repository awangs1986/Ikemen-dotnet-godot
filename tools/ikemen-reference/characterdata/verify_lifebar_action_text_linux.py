"""Run text-only LifebarAction with a Fight DEF font and deliberately no HUD SFF."""
from zipfile import ZipFile

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("text-only", "empty-text", "invalid-redirect", "different-caption",
         "font-override", "font-identity", "font-missing")


def stage(base, stock):
    fight = base / "reference/fight.def"
    fight.write_text(fight.read_text().replace("snd =\n", "snd =\nfont1 = probe-hud.fnt\nfont2 = probe-alternate.fnt\n", 1)
                    .replace("[Action]", "[Action]\nteam1.pos = 120,44\nteam1.text.font = 1,0,0,220,210,200", 1))
    with ZipFile(stock) as archive:
        font = archive.read("font/f-4x6.fnt")
        (base / "reference/probe-hud.fnt").write_bytes(font)
        (base / "reference/probe-alternate.fnt").write_bytes(font)


def fixture(case):
    text = "" if case == "empty-text" else "READY"
    redirect = "redirectid: (Var(46) := 9009);" if case == "invalid-redirect" else ""
    second = 'LifebarAction { text: "GO"; time: (Var(47) := 12); }' if case == "different-caption" else ""
    options = ""
    if case == "font-override":
        options = """
        refreshtype: (Var(47) := Var(43) + 1) * 0 + 2;
        font.color: (Var(43) := Var(42) + 1),-5,299,128;
        palfx.mul: 256,256,256;
        palfx.time: (Var(42) := Var(41) + 1);
        font.align: (Var(41) := Var(40) + 1);
        font.bank: (Var(40) := Var(39) - 2);
        font.no: (Var(39) := 2);
        """
    elif case == "font-identity":
        second = """
        LifebarAction { text: "READY"; font.color: 255; }
        LifebarAction { text: "READY"; font.color: 255,255,255,255; }
        LifebarAction { text: "READY"; font.color: 300; }
        """
    elif case == "font-missing":
        options = "font.no: 90909;"
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && GameTime = 8 {{
    LifebarAction {{ {redirect} text: "{text}"; time: (Var(47) := 10); {options} }}
    {second}
    PrintToConsole {{
        text: "lifebar-caption redirect=%d time=%d";
        params: Var(46), Var(47);
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("lifebar-caption ")]
    expected = {
        "text-only": "redirect=0 time=10",
        "empty-text": "redirect=0 time=10",
        "invalid-redirect": "redirect=9009 time=0",
        "different-caption": "redirect=0 time=12",
        "font-override": "redirect=0 time=4",
        "font-identity": "redirect=0 time=10",
        "font-missing": "redirect=0 time=10",
    }[case]
    if rows != [f"lifebar-caption {expected}"]:
        raise ValueError(f"{case}/{engine}: incorrect LifebarAction text route: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, setup_base=stage))
