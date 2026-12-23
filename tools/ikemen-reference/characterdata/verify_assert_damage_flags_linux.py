"""Check live hit/guard damage and KO assertions, not merely stored flags."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

LEGACY = ("baseline-hit", "nohit-hit", "noguard-hit", "baseline-guard", "nohit-guard", "noguard-guard",
          "lethal-chip", "noguardko-chip", "noguardko-hit", "legacy-attacker-noko")
MODERN = ("modern-attacker-noko", "modern-defender-noko")


def modern_def(base, _stock):
    path = base / "chars/hit-confirm/robot.def"
    path.write_text(path.read_text().replace("mugenversion = 1.0", "mugenversion = 1.0\nikemenversion = 1.0"))


def fixture(case):
    guard = case.endswith("-guard") or case.endswith("-chip")
    lethal = "noko" in case or "chip" in case or case == "noguardko-hit"
    flag = ("NoHitDamage" if case.startswith("nohit-") else "NoGuardDamage" if case.startswith("noguard-")
            else "NoGuardKO" if case.startswith("noguardko-") else "NoKO" if "noko" in case else "")
    flag_side = 1 if "attacker" in case else 2
    assertion = f"if TeamSide = {flag_side} {{ AssertSpecial {{ flag: {flag}; }} }}" if flag else ""
    victim_life = "if TeamSide = 2 { LifeSet { value: 5; } }" if lethal else ""
    tape = [[0, 8 if tick >= 4 and guard else 0] for tick in range(INPUT_COUNT)]
    return f"""[Statedef -3]
if RoundState = 2 {{
    {assertion}
    if GameTime = 6 {{
        PosSet {{ x: 10 * (2 * TeamSide - 3); }}
        {victim_life}
    }}
    if GameTime = 7 && TeamSide = 1 {{ ChangeState {{ value: 1820; }} }}
}}
if TeamSide = 2 && GameTime >= 9 && GameTime <= 14 {{
    PrintToConsole {{
        text: "assert-damage tick=%d state=%d life=%d alive=%d guard=%d guardko=%d hit=%d chip=%d";
        params: GameTime, StateNo, Life, Floor(Alive), Floor(GetHitVar(guarded)),
            Floor(GetHitVar(guardko)), Floor(GetHitVar(hitdamage)), Floor(GetHitVar(guarddamage));
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45,7; hitflag: MAF; guardflag: MA;
        pausetime: 0,0; guard.pausetime: 0,0; kill: 1; guard.kill: 1;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        guard.hittime: 6; guard.velocity: 0,0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1;
    }}
}}
""", tape, {}


WITNESS = {'baseline-hit': ['assert-damage tick=9 state=0 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
                  'assert-damage tick=10 state=5000 life=130 alive=1 guard=0 guardko=0 hit=45 chip=7',
                  'assert-damage tick=11 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                  'assert-damage tick=12 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                  'assert-damage tick=13 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                  'assert-damage tick=14 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0'],
 'nohit-hit': ['assert-damage tick=9 state=0 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
               'assert-damage tick=10 state=5000 life=130 alive=1 guard=0 guardko=0 hit=45 chip=7',
               'assert-damage tick=11 state=5001 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
               'assert-damage tick=12 state=5001 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
               'assert-damage tick=13 state=5001 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
               'assert-damage tick=14 state=5001 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0'],
 'noguard-hit': ['assert-damage tick=9 state=0 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=10 state=5000 life=130 alive=1 guard=0 guardko=0 hit=45 chip=7',
                 'assert-damage tick=11 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=12 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=13 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=14 state=5001 life=85 alive=1 guard=0 guardko=0 hit=0 chip=0'],
 'baseline-guard': ['assert-damage tick=9 state=120 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
                    'assert-damage tick=10 state=150 life=130 alive=1 guard=1 guardko=0 hit=45 chip=7',
                    'assert-damage tick=11 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=12 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=13 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=14 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0'],
 'nohit-guard': ['assert-damage tick=9 state=120 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=10 state=150 life=130 alive=1 guard=1 guardko=0 hit=45 chip=7',
                 'assert-damage tick=11 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                 'assert-damage tick=12 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                 'assert-damage tick=13 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0',
                 'assert-damage tick=14 state=151 life=123 alive=1 guard=1 guardko=0 hit=0 chip=0'],
 'noguard-guard': ['assert-damage tick=9 state=120 life=130 alive=1 guard=0 guardko=0 hit=0 chip=0',
                   'assert-damage tick=10 state=150 life=130 alive=1 guard=1 guardko=0 hit=45 chip=7',
                   'assert-damage tick=11 state=151 life=130 alive=1 guard=1 guardko=0 hit=0 chip=0',
                   'assert-damage tick=12 state=151 life=130 alive=1 guard=1 guardko=0 hit=0 chip=0',
                   'assert-damage tick=13 state=151 life=130 alive=1 guard=1 guardko=0 hit=0 chip=0',
                   'assert-damage tick=14 state=151 life=130 alive=1 guard=1 guardko=0 hit=0 chip=0'],
 'lethal-chip': ['assert-damage tick=9 state=120 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                 'assert-damage tick=10 state=5000 life=5 alive=1 guard=0 guardko=1 hit=45 chip=7',
                 'assert-damage tick=11 state=5030 life=0 alive=0 guard=0 guardko=1 hit=0 chip=0',
                 'assert-damage tick=12 state=5030 life=0 alive=0 guard=0 guardko=1 hit=0 chip=0',
                 'assert-damage tick=13 state=5030 life=0 alive=0 guard=0 guardko=1 hit=0 chip=0',
                 'assert-damage tick=14 state=5030 life=0 alive=0 guard=0 guardko=1 hit=0 chip=0'],
 'noguardko-chip': ['assert-damage tick=9 state=120 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                    'assert-damage tick=10 state=150 life=5 alive=1 guard=1 guardko=0 hit=45 chip=7',
                    'assert-damage tick=11 state=151 life=0 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=12 state=151 life=0 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=13 state=151 life=0 alive=1 guard=1 guardko=0 hit=0 chip=0',
                    'assert-damage tick=14 state=151 life=0 alive=1 guard=1 guardko=0 hit=0 chip=0'],
 'noguardko-hit': ['assert-damage tick=9 state=0 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                   'assert-damage tick=10 state=5000 life=5 alive=1 guard=0 guardko=0 hit=45 chip=7',
                   'assert-damage tick=11 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 chip=0',
                   'assert-damage tick=12 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 chip=0',
                   'assert-damage tick=13 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 chip=0',
                   'assert-damage tick=14 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 chip=0'],
 'legacy-attacker-noko': ['assert-damage tick=9 state=0 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                          'assert-damage tick=10 state=5000 life=5 alive=1 guard=0 guardko=0 hit=45 '
                          'chip=7',
                          'assert-damage tick=11 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=12 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=13 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=14 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0'],
 'modern-attacker-noko': ['assert-damage tick=9 state=0 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                          'assert-damage tick=10 state=5000 life=5 alive=1 guard=0 guardko=0 hit=45 '
                          'chip=7',
                          'assert-damage tick=11 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=12 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=13 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=14 state=5030 life=0 alive=0 guard=0 guardko=0 hit=0 '
                          'chip=0'],
 'modern-defender-noko': ['assert-damage tick=9 state=0 life=5 alive=1 guard=0 guardko=0 hit=0 chip=0',
                          'assert-damage tick=10 state=5000 life=5 alive=1 guard=0 guardko=0 hit=45 '
                          'chip=7',
                          'assert-damage tick=11 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=12 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=13 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0',
                          'assert-damage tick=14 state=5030 life=0 alive=1 guard=0 guardko=0 hit=0 '
                          'chip=0']}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("assert-damage ")]
    if rows != WITNESS[case]:
        raise ValueError(f"{case}/{engine}: missing hit/guard life evidence {rows}")
    return rows


if __name__ == "__main__":
    import sys
    modern = sys.argv[-1] == "--modern"
    if modern:
        sys.argv.pop()
    raise SystemExit(main(MODERN if modern else LEGACY, fixture, observed,
                          copy_fixture_file=copy_private_fixture, setup_base=modern_def if modern else None))
