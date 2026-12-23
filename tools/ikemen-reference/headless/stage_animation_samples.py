"""Bind animated glTF samples to the original model.go time and interpolation functions.

Run with the project's tools directory on the import path. The Windows runner
supplies a locked subset of verify_cpu_stage_depth and builds the returned Go
source in an isolated, standard-library-only module. No GL entry point is used.
"""
from hashlib import sha256
import json
from zipfile import ZipFile

from verify_cpu_stage_depth import animation_program, channels, decode, fp, quat, trs, world

MODELS = ("stage3d", "stage3d_outline")
# Match.Step starts after the 207-tick introduction. The first visible sample
# must be resolved by stepping the original clip clock through that introduction.
FIRST, LAST = 208, 489


def model_data(stock):
    scenes, tracks = {}, []
    with ZipFile(stock) as z:
        for name in MODELS:
            data = z.read("stages/" + name + ".glb")
            scene, blob = decode(data)
            curves = channels(scene, blob)
            if (scene.get("skins") or any("matrix" in n for n in scene["nodes"]) or
                    len(scene["scenes"]) != 1 or len(scene["images"]) != 2 or
                    len(scene["animations"]) != 6 or len({t["Node"] for t in curves}) != 6 or
                    len({(t["Clip"], t["Node"]) for t in curves}) != 6 or
                    {t["Path"] for t in curves} != {"rotation", "translation"}):
                raise ValueError("Unexpected geometry " + name)
            scenes[name] = (scene, curves, sha256(data).hexdigest())
            tracks.extend(curves)
    return scenes, tracks


def source(ref):
    original = animation_program(ref)
    if original.count(b"os.Stdin") != 1 or original.count(b"tick<282;") != 1:
        raise ValueError("Unrecognized animation driver")
    original = original.replace(b"tick<282;", f"tick<{LAST};".encode())
    return original.replace(b"var paths []Curve;", b'input,err:=os.Open("curves.json");if err!=nil{panic(err)};defer input.Close(); var paths []Curve;').replace(
        b"os.Stdin", b"input")


def resolve(scenes, tracks, raw):
    for curve, outputs in zip(tracks, json.loads(raw), strict=True):
        if len(outputs) != LAST:
            raise ValueError("Missing animation samples")
        curve["Frames"] = outputs
    result = {}
    for name, (scene, curves, digest) in scenes.items():
        metadata = []
        def visit(n, parent):
            node = scene["nodes"][n]
            outline = node.get("extras", {}).get("meshOutline", 0)
            mesh = scene["meshes"][node["mesh"]] if "mesh" in node else None
            attr = bool(mesh) and any("_OUTLINE_ATTRIBUTE" in p["attributes"] for p in mesh["primitives"])
            metadata.append(dict(name=node["name"], parent=parent, index=n, mesh=mesh is not None,
                                 outline=outline, attribute=attr))
            for child in node.get("children", []):
                visit(child, node["name"])
        for n in scene["scenes"][0]["nodes"]:
            visit(n, None)
        if len(metadata) != len(scene["nodes"]) or len({m["name"] for m in metadata}) != len(metadata):
            raise ValueError("Missing or duplicate node")
        base = trs(dict(translation=[0, -.2, -.9], scale=[.05]*3))
        frames = []
        for tick in range(FIRST - 1, LAST):
            nodes = [dict(n) for n in scene["nodes"]]
            for curve in curves:
                sample = curve["Frames"][tick]
                j = sample["I"]
                if curve["Path"] == "translation":
                    value = list(map(fp, sample["XYZ"]))
                elif curve["Step"]:
                    value = curve["Values"][j]
                else:
                    value = quat(curve["Values"][j], curve["Values"][j+1], fp(sample["Rate"]))
                nodes[curve["Node"]][curve["Path"]] = value
            local = [trs(n) for n in nodes]
            global_poses = world(scene, base, local)
            frames.append([dict(local=local[m["index"]], world=global_poses[m["index"]]) for m in metadata])
        result[name] = dict(glb=digest, base=base, nodes=metadata, first=FIRST, last=LAST, frames=frames)
    return result
