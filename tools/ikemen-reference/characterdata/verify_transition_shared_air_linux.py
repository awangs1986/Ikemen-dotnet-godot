"""Compare ChangeState/SelfState default shared fightfx AIR against pinned native."""
from zipfile import ZipFile

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main
from verify_arity_linux import change_once

CASES = ("change-shared", "self-shared", "change-own", "self-own", "self-missing-shared")


def setup(base, stock):
    with ZipFile(stock) as original:
        for item in ("fightfx.air", "fightfx.sff"):
            (base / "reference" / item).write_bytes(original.read(f"data/{item}"))
    change_once(base / "reference/fight.def", "[Files]",
                "[Files]\nfightfx.air = fightfx.air\nfightfx.sff = fightfx.sff")


def fixture(case):
    kind = "SelfState" if case.startswith("self-") else "ChangeState"
    prefix = "f" if "shared" in case else ""
    missing = "if GameTime = 11 { SelfState { value: 1829; anim: f20; } }" if "missing" in case else ""
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 6 {{ ChangeState {{ value: 1822; }} }}
    if GameTime = 8 {{
        {kind} {{ value: 1829; anim: {prefix}(Var(44) := 11); }}
    }}
    {missing}
    if GameTime >= 9 && GameTime <= 14 {{
        PrintToConsole {{
            text: "transition-fx tick=%d state=%d action=%d elem=%d owners=%d/%d custom=%d own20=%d mark=%d";
            params: GameTime, StateNo, Anim, AnimElemNo(0), AnimPlayerNo, SpritePlayerNo,
                    Floor(InCustomAnim), Floor(AnimExist(20)), Var(44);
        }}
    }}
}}
[Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
[Statedef 1829; type: S; movetype: I; physics: N;]
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("transition-fx ")]
    shared = "shared" in case
    owner = 0 if shared else 1
    elems = [2, 2, 3, 4, 4, 5] if shared else [1] * 6
    # At tick 11 the intentionally invalid f20 retains the prior AIR, but SelfState
    # still stops this caller block. The checkpoint witnesses resume on tick 12.
    expected = [f"transition-fx tick={tick} state=1829 action=11 elem={elem} owners={owner}/{owner} "
                f"custom={int(shared)} own20=1 mark=11" for tick, elem in enumerate(elems, start=9)
                if not (case == "self-missing-shared" and tick == 11)]
    if rows != expected:
        raise ValueError(f"{case}/{engine}: wrong real action, cursor, lookup or source: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, setup_base=setup))
