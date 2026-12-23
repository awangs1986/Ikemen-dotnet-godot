from verify_checkpoint_helper_linux import main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES=("varrandom-active","varrandom-skipped")
CTRL="VarRandom { v: 37; range: 7, 7; }"
POINT='shader: "";  }'
MARK='PrintToConsole { text: "varrandom-slot=%d"; params: Var(37); }'
def fixture(case):
    script,tape,gobs=shader_fixture("checkpoint-shader-wide-last")
    assert script.count(POINT)==1
    arm=CTRL if case==CASES[0] else "if 0 { "+CTRL+" }"
    script=script.replace(POINT,POINT+"\n        "+arm)
    script=script.replace("Var(32) := 99;", MARK+"\n        Var(32) := 99;")
    if case==CASES[0]:gobs["second.gob"]={"exact_only":7,"known_bonus":21}
    return script,tape,gobs
def observed(case,console,engine):
    events=witness("checkpoint-restore",console,engine)
    markers=[line for line in console.splitlines() if line.startswith("varrandom-slot=")]
    assert markers==["varrandom-slot="+("7" if case==CASES[0] else "0")],(case,engine,markers)
    return events,markers
if __name__=="__main__":
    raise SystemExit(main(CASES,fixture,observed))
