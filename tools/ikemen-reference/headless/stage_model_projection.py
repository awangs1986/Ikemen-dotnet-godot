"""Reconcile software stage requests with the model.go samples, never rendered pixels.

The tolerances come from the original T48 depth contract. Raw float32
differences are counted separately even if they fit the projection budget.
"""
from copy import deepcopy
from math import radians, tan
from stage_lifecycle import stable_visit
from verify_cpu_stage_depth import delta, fp, project, trs


def require(condition, message):
    if not condition:
        raise ValueError(message)


def lens(height, near, far):
    f = 2 * near / height
    return [[f * 720 / 1280, 0, 0, 0], [0, f, 0, 0],
            [0, 0, -(far + near) / (far - near), -1], [0, 0, -2 * near * far / (far - near), 0]]


def pair(visit, expected):
    v = stable_visit(visit)
    nodes = expected["nodes"]
    names = [n["name"] for n in nodes]
    require(v["nodes"][1:] == [dict(name=n["name"], parent=n["parent"] or "<root>") for n in nodes],
            "Parent chain or authored order")
    mats = {m["name"]: m for m in v["materials"]}
    require(len(mats) == len(v["materials"]) == 9, "Distinct mesh identities")
    for n in nodes:
        if not n["mesh"]:
            require(n["name"] not in mats, "Extra mesh")
            continue
        m = mats[n["name"]]
        require(m["mask"] == 2 and m["textures"] == m["surfaces"] == 1, n["name"] + " material")
        require(bool(m["outline"]) == bool(n["outline"]), n["name"] + " outline")
        if n["outline"]:
            width = n["outline"] * .003 * tan(radians(30))
            require(m["outline"]["attribute"] == n["attribute"] and
                    abs(m["outline"]["width"] - width) <= 1e-7, n["name"] + " attribute")
    lens0 = lens(2 * .1 * tan(radians(15)), .1, 10000)
    base = expected["base"]
    require((v["Width"], v["Height"], v["GroundLine"]) == (1280, 720, 658), "Stage dimensions")
    worst, subpixel, strict, count = 0.0, 0.0, 0, 0
    first = {}
    for tick, f, wanted in zip(range(expected["first"], expected["last"]+1), v["frames"], expected["frames"], strict=True):
        require(f["StageAnimationTicks"] == tick, "Clock " + str(tick))
        require(f["draw"] == [0, 0, 1] and f["origin"] == base, "Camera " + str(tick))
        camera = f["lens"]
        require(camera["shift"] == [0, 0] and camera["view"] == [1280, 720] and camera["CullMask"] == 2,
                "Frustum identity " + str(tick))
        actual_lens = lens(camera["Size"], camera["Near"], camera["Far"])
        require((camera["Near"], camera["Far"]) == (.1, 10000) and delta(actual_lens, lens0) <= 1e-5,
                "Frustum " + str(tick))
        require(f["pose"][0] == dict(local=trs({}), world=base), "Root transform")
        for node, actual, ref in zip(names, f["pose"][1:], wanted, strict=True):
            count += 1
            err = delta(project(actual_lens, actual["world"][3]), project(lens0, ref["world"][3]))
            subpixel = max(err, subpixel)
            if err > .01:
                first.setdefault("projection", [tick, node, err])
            for part in ("local", "world"):
                err = delta(actual[part], ref[part])
                worst = max(err, worst)
                strict += sum(fp(a) != fp(b) for ca, cb in zip(actual[part], ref[part], strict=True)
                              for a, b in zip(ca, cb, strict=True))
                if err > 1e-5:
                    first.setdefault(part, [tick, node, err, actual[part], ref[part]])
    return dict(frames=len(v["frames"]), nodes=count, worst=worst, projected=subpixel, strict=strict, first=first)


def controls(v, expected):
    def pose(doc):
        doc["frames"][12]["pose"][2]["world"][3][0] += .005
    def skipped(doc):
        del doc["frames"][1]
    def material(doc):
        doc["materials"][5]["textures"] = 0
    def near(doc):
        doc["frames"][18]["lens"]["Near"] += .1
    def attribute(doc):
        x = next(m["outline"] for m in doc["materials"] if m["outline"])
        x["attribute"] = not x["attribute"]
    results = {}
    for edit in (pose, skipped, material, near, attribute):
        bad = deepcopy(v)
        edit(bad)
        try:
            changes = pair(bad, expected)["first"]
        except ValueError as e:
            if edit is pose:
                raise
            results[edit.__name__] = str(e)
            continue
        require(edit is pose and set(changes) == {"world", "projection"}, "Missed fault " + edit.__name__)
        results["pose"] = changes["projection"]
    return results
