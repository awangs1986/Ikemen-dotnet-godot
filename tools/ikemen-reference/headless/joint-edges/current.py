"""Pair current Windows traces with seven isolated original effect paths, including a real stage node.

The historical T42 archive uses ctrlid in a fighter CNS. Current parsing
requires id, while the stage DEF and the internal Go operand retain ctrlid.
Keep the old archive and extractor intact. Only the new input spells it id.
"""
from hashlib import sha256
import json

import check_cpu_direct_edges as legacy

COMPILER = "f932d5993ba0f807c28f2f714523be35e50e63202b62eea08516a0a2bb55975b"


def candidate_source(template):
    legacy.require(sha256(template).hexdigest() == legacy.TEMPLATE, "Historical template")
    field = b'"ctrlid = 17\\nvalue = 0"'
    legacy.require(template.count(field) == 1, "Ambiguous CNS control")
    return template.replace(field, b'"id = 17\\nvalue = 0"')


def reference_source(base, template):
    compiler = (base / "src/compiler_functions.go").read_bytes()
    legacy.require(sha256(compiler).hexdigest() == COMPILER, "Compiler drift")
    section = compiler.decode().split("func (c *CharCompiler) modifyBGCtrl3d(", 1)[1].split("\n}", 1)[0]
    legacy.require('c.paramValue(is, sc, "id",\n\t\t\tmodifyBGCtrl3d_ctrlid, VT_Int, 1, true)' in section,
                   "Controller registration")
    legacy.EDGE = template
    body = legacy.go_body(base)
    mapping = b'"ctrlid":modifyBGCtrl3d_ctrlid'
    legacy.require(body.count(mapping) == 1 and body.count(b"os.Stdin") == 1, "Unexpected literal encoder")
    # The JSON file supplies fixed numeric operands, not executable expressions.
    return (body.replace(mapping, b'"id":modifyBGCtrl3d_ctrlid')
            .replace(b"var arms []Arm", b'input,err:=os.Open("trials.json");if err!=nil{panic(err)};defer input.Close();var arms []Arm')
            .replace(b"os.Stdin", b"input"))


def load_tracks(read):
    arms, measurements = [], {}
    for kind in legacy.KINDS:
        group = measurements[kind] = {}
        for mode in legacy.MODES:
            name = f"{kind}-{mode}"
            text = read(name + ".cns").decode().replace("\r\n", "\n")
            arm = legacy.parse_script(text, kind, mode)
            if kind == "modifybgctrl3d" and mode != "absent":
                legacy.require(arm["Keys"] == ["id", "value"] and arm["Values"] == [17, 0], "Model parameters")
            arms.append(arm)
            frames = group[mode] = json.loads(read(name + ".json"))
            legacy.require(len(frames) == 12 and all(f["Tick"] == f["T"] == i and
                           f["Model"] and f["RngState"] == 783 for i, f in enumerate(frames, 4)), name)
            for cut in (2, 3, 7):
                legacy.require(json.loads(read(f"{name}-{cut}.json")) == frames[cut:], f"{name} restore {cut}")
        legacy.require(group["absent"] == group["muted"], "Silent controls diverged: " + kind)
        legacy.require(group["active"][:2] == group["muted"][:2], "Premature change: " + kind)
    return arms, measurements


def judge(arms, measurements, source):
    legacy.require(len(arms) == len(source) == 21, "Expected 21 independent inputs")
    changes = legacy.compare(arms, measurements, source)
    rejected = legacy.negative_controls(arms, measurements, source)
    return dict(changes=changes, controls=rejected, ticks=252, restores=63,
                scope="Original controller methods on matched operands plus live Core. No rendering, rumble or GL.")
