"""Bind the 1.0 model.go local-file decoder before textures or GL are used.

The host supplies only fixed original or generated fixtures. For the open step,
each local filename is already resolved. The source's ZIP branch has other
resolution rules and is not treated as an equivalent local path.
"""
from hashlib import sha256

SOURCE = {
    "model.go": "fd517b182c52a217cc6e2c2d3df61c3be18163eda426cfe726096858f9f4f089",
    "stage.go": "dab38cc6f6260da177399080ecc078e729273e8d0e5ca897e01e6b76dab4f769",
    "render.go": "54f3a568af7e6dcac0e99317ac9c53a6d7b747798a4934332c925881f15f7fcb",
    "render_vk.go": "c8da18c4ed96f308ac9757a9bf1df13d5e79523aba587950c8f9e531aa502c9d",
    "shaders/model.vert.glsl": "0eda6a5549a0846a3d1a90cffc1ce785c374f3233de05a5ca80c28a30835cf11",
    "shaders/model.frag.glsl": "0535c1a1c755cb9e617508b33fe5a22a3bb9c75bce0b01ffa9dafbd469df7930",
    "shaders/model.vert.spv": "e116e02b71d629b4a4f7171c0f181fd47aea4c94295a0687b8c9c9431e0aa682",
    "shaders/model.frag.spv": "d1a52ab9fcb77eaa9a0a7b2d385e4c0987fdcd68b21e0a91e522540a2936e4e8",
}
FILES = ("stage3d", "stage3d_outline", "check-missing", "check-header", "check-chunk", "check-dependency")


def source(src):
    def lines(name, first, last):
        path = src/name
        if sha256(path.read_bytes()).hexdigest() != SOURCE[name]:
            raise ValueError("Wrong " + name)
        return "\n".join(path.read_text("utf8").splitlines()[first-1:last]) + "\n"

    declaration = lines("render.go", 106, 110)
    if ("modelVertShader" not in declaration or "modelFragShader" not in declaration or
            lines("render_vk.go", 32, 33).count("//go:embed shaders/model.") != 2 or
            "loadglTFModel(filename)" not in lines("stage.go", 1318, 1336)):
        raise ValueError("Renderer declarations changed")
    template = r'''package main
import (
    _ "embed"
    "crypto/sha256"
    "encoding/json"
    "fmt"
    "os"
    "path"
    "github.com/qmuntal/gltf"
)

@EMBED@
func OpenFile(name string) (*os.File, error) { return os.Open(name) }
func read(filepath string) (*gltf.Document, error) {
    var doc *gltf.Document
    var err error
@FILE@
    return doc, nil
}

func main(){
    results:=map[string]any{}
    for _, name:=range []string{"stage3d","stage3d_outline","check-missing","check-header","check-chunk","check-dependency"} {
        model,err:=read("stages/"+name+".glb")
        if err!=nil {
            results[name]=map[string]any{"error":err.Error(),"missing":os.IsNotExist(err)}
        } else {
            results[name]=map[string]any{"nodes":len(model.Nodes),"animations":len(model.Animations),"images":len(model.Images)}
        }
    }
    if err:=json.NewEncoder(os.Stdout).Encode(map[string]any{
        "vertex":fmt.Sprintf("%x",sha256.Sum256([]byte(modelVertShader))),
        "fragment":fmt.Sprintf("%x",sha256.Sum256([]byte(modelFragShader))),
        "results":results,
    });err!=nil{panic(err)}
}
'''
    return template.replace("@EMBED@", declaration).replace("@FILE@", lines("model.go", 437, 449))


def verify(doc, gd):
    if doc["vertex"] != SOURCE["shaders/model.vert.glsl"] or doc["fragment"] != SOURCE["shaders/model.frag.glsl"]:
        raise ValueError("Embedded shader mismatch")
    rows = doc["results"]
    if sorted(rows) != sorted(FILES):
        raise ValueError("Input list changed")
    for case, nodes in zip(FILES[:2], (9, 10), strict=True):
        if rows[case] != dict(nodes=nodes, animations=6, images=2):
            raise ValueError("Missing stock " + case)
    for case in FILES[2:]:
        name = case.removeprefix("check-")
        error = rows[case].get("error", "")
        if not error or case + ".glb" not in error or case + ".glb" not in gd["errors"][name]:
            raise ValueError("Missing cause for " + case)
        if name == "missing":
            if not rows[case]["missing"] or "FileNotFound" not in gd["errors"][name]:
                raise ValueError("Missing file was not identified")
        elif "failed to decode gltf" not in error:
            raise ValueError("Not a decoder failure")
    return rows
