"""Exercise repeated stage loads in the same backdrop using original data and five private faults."""
from copy import deepcopy
import json
import math
import re
import struct

VISITS = ("stage3d", "stageZ", "stage3d_outline", "kfm", "stage3d")
FAULTS = ("missing", "header", "chunk", "dependency", "camera")


def command(root):
    return [root / "host/Godot_v4.7.2-stable_mono_win64.exe",
            "--headless", "--audio-driver", "Dummy", "--disable-render-loop", "--single-threaded-scene",
            "--fixed-fps", "60", "--verbose", "--log-file", root / "evidence/godot.log", "--path", root / "project",
            "res://tests/StageModelLifecycleCheck.tscn", "--", "-nojoy", "-nosound", root / "game",
            root / "evidence/visits.json"]


def faults(root):
    stages = root / "game/stages"
    normal = (stages / "stage3d.def").read_bytes()
    if normal.count(b"model = stage3d.glb") != 1 or normal.count(b"fov = 30") != 1:
        raise ValueError("Unexpected stock DEF")
    header = struct.pack("<5I", 0x46546c67, 2, 20, 120, 0x4e4f534a)
    corrupt = {
        "chunk": header, "header": header[:12],
        "dependency": json.dumps({"asset": {"version": "2.0"}, "buffers": [
            {"uri": "missing-stage.bin", "byteLength": 140}]}).encode()
    }
    for key in FAULTS:
        data = (normal.replace(b"fov = 30", b"fov = 0") if key == "camera" else
                normal.replace(b"model = stage3d.glb", ("model = check-" + key + ".glb").encode()))
        target = stages / ("check-" + key + ".def")
        with target.open("xb") as out:
            out.write(data)
        yield target
        if key in corrupt:
            target = stages / ("check-" + key + ".glb")
            with target.open("xb") as out:
                out.write(corrupt[key])
            yield target


def stable_visit(visit):
    """Godot assigns the unnamed scene root a new instance name on each import.

    Require fresh roots separately. Resolve only their own node and its edges.
    Names and transforms of all nodes that came from the actual GLB stay exact.
    """
    if not visit["nodes"]:
        return visit
    root = visit["nodes"][0]
    name = root["name"]
    if root["parent"] != "StageModel" or not re.fullmatch(r"@Node3D@[0-9]+", name):
        raise ValueError("Expected one generated import root")
    if any(n["name"] == name for n in visit["nodes"][1:]):
        raise ValueError("Repeated import root")
    nodes = [dict(name="<root>", parent="StageModel")]
    nodes.extend(dict(n, parent="<root>" if n["parent"] == name else n["parent"]) for n in visit["nodes"][1:])
    return dict(visit, nodes=nodes)


def validate(data):
    errors = data["errors"]
    messages = ("check-missing.glb", "invalid glTF binary header", "invalid glTF JSON chunk size",
                "missing-stage.bin", "invalid stage model camera")
    if set(errors) != set(FAULTS) or any(message not in errors[key] for key, message in zip(FAULTS, messages, strict=True)):
        raise ValueError("Incorrect error: " + str(errors))
    visits = data["visits"]
    if tuple(v["name"] for v in visits) != VISITS or stable_visit(visits[0]) != stable_visit(visits[-1]):
        raise ValueError("After retirement the initial stage changed")
    if visits[0]["nodes"][0]["name"] == visits[-1]["nodes"][0]["name"]:
        raise ValueError("Previous import root reused")
    out = []
    for v in visits:
        model = v["name"] in ("stage3d", "stage3d_outline")
        frames = v["frames"]
        if len(frames) != 282 or v["expected"] != model:
            raise ValueError("Incomplete visit " + v["name"])
        if any(f[k]["Life"] <= 0 or not math.isfinite(f[k]["StageScale"]) for f in frames for k in ("p1", "p2")):
            raise ValueError("Missing live fighter")
        materials = v["materials"]
        row = dict(name=v["name"], frames=len(frames), meshes=len(materials),
                   nodes=[n["name"] for n in v["nodes"]], ground=v["GroundLine"])
        out.append(row)
        if not model:
            if materials or v["nodes"] or v["plane"] or any(f["pose"] or f["origin"] or f["lens"] for f in frames):
                raise ValueError("Residual model: " + v["name"])
            continue
        if v["plane"] != "StageBackground" or len(materials) != 9 or v["GroundLine"] != 658:
            raise ValueError("Model placement")
        if any(m["mask"] != 2 or not m["surfaces"] for m in materials):
            raise ValueError("Model layer")
        outlines = [m["outline"] for m in materials if m["outline"] is not None]
        row.update(outlines=len(outlines), textured=sum(m["textures"] for m in materials))
        if len(outlines) != (8 if v["name"] == "stage3d_outline" else 0) or not row["textured"]:
            raise ValueError("Material and shader routes: " + str(row))
        expected_width = .003 * math.tan(math.radians(30))
        if any(abs(s["width"]-expected_width) > 1e-7 or s["shader"] <= 0 or
               s["scale"] != [.05, .05, .05] for s in outlines):
            raise ValueError("Outline parameters")
        for f in frames:
            plane = f["lens"]
            if len(f["pose"]) != len(v["nodes"]) or plane["CullMask"] != 2 or plane["view"] != [1280,720]:
                raise ValueError("Frame " + str(f["Tick"]))
        row["first"] = frames[0]["StageAnimationTicks"]
        row["last"] = frames[-1]["StageAnimationTicks"]
    return out


def controls(data):
    def stale(doc):
        doc["visits"][1]["frames"][0]["lens"] = doc["visits"][0]["frames"][0]["lens"]
    def shifted(doc):
        doc["visits"][-1]["frames"][0]["p1"]["X"] += 1
    def missing(doc):
        del doc["errors"]["missing"]
    def layer(doc):
        doc["visits"][2]["materials"][0]["mask"] = 1
    def width(doc):
        next(m["outline"] for m in doc["visits"][2]["materials"] if m["outline"])["width"] += 1
    def parent(doc):
        doc["visits"][-1]["nodes"][1]["parent"] = "wrong-parent"
    def renamed(doc):
        doc["visits"][-1]["nodes"][1]["name"] = "wrong-name"
    observed = {}
    for fault in (stale, shifted, missing, layer, width, parent, renamed):
        bad = deepcopy(data)
        fault(bad)
        try:
            validate(bad)
        except ValueError as e:
            observed[fault.__name__] = str(e)
        else:
            raise ValueError("Missed fault " + fault.__name__)
    return observed
