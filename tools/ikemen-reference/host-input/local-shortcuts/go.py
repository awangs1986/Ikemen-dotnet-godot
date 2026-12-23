"""Build the shortcut / slot-zero time projection from locked source only, without evaluating scripts."""
from pathlib import Path
import base64
import hashlib
import io
import json
import os
import re
import sys
import tarfile
import zipfile

here = Path(__file__).resolve().parent
sys.path.insert(0, str(here))
from monitor import invoke, publish, sha

source = {
    "char": "14163e85ed0a0f19376bc5be613e50823e16a00dd754990146cc625a3a4474a4",
    "input": "a3dfb4a71ae37b63b0acefffd338f3164b5df9f58448265d30559794ec64e510",
    "input_sdl": "0f05c43afb91a7375dec02ce17ca5a5f69dab6325e8be21c263a2a1b3791ceaa",
    "system": "52b2ed4935a3a74981b3f38777b00766d8f54a2871250a2aa3cd885b99e2798e",
    "state": "fbd1d03c70059a75de50d592bd3acea2658b0c47e491b63a1b2bc65515e0138f",
    "script": "32624dd444180cb0950dca7cdcbcedea6e07f2b547041178a01db68ad2722603",
    "bytecode": "26ab83961e999736748c48114bfb336c2748a8d3412b9efbd59eb67c76b40980",
}
debug = "160a54b3c4191e7e7735d322d6b300553e2f0828f1b2ea6d876a06061bb12bf2"
go_sha = "6910d481204033d70e35f488bede9893c737cc88516f958064ea47e4e6045b6d"


def hash_bytes(b):
    return hashlib.sha256(b).hexdigest()


def setup(deps, src, work):
    assert sha(deps) == "1d1360fe715d045c6485f8fce73ce766a2030daaa708e462cf777caf3ff318dd"
    with tarfile.open(deps, "r:gz") as tf:
        tree = tf.extractfile("t51native/upstream-tree.json").read()
        lib = tf.extractfile("t51native/reference-v1.1.0.zip").read()
    assert hash_bytes(tree) == "beeeb75871e35c0c28a5360b47867dd420e26c41035027c3effb00b2784c6354"
    assert hash_bytes(lib) == "512a1dd69380b9c12e260656d17f935182c0bbed85685a8fa2e079efef34e376"
    tree = json.loads(tree)
    h = hashlib.sha256()
    with zipfile.ZipFile(io.BytesIO(lib)) as z:
        assert len(z.namelist()) == len(tree) == 89
        prefix = "github.com/yuin/gopher-lua@v1.1.0/"
        for entry in sorted(z.namelist()):
            data = z.read(entry)
            name = entry.removeprefix(prefix)
            assert entry.startswith(prefix) and ".." not in Path(name).parts and not Path(name).is_absolute()
            assert hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest() == tree[name]
            h.update(f"{hash_bytes(data)}  {entry}\n".encode())
            target = work / "lib" / name
            target.parent.mkdir(exist_ok=True, parents=True)
            target.write_bytes(data)
    assert "github.com/yuin/gopher-lua v1.1.0 h1:" + base64.b64encode(h.digest()).decode() in (src/"go.sum").read_text().splitlines()
    (work / "go.mod").write_text("module k51\n\ngo 1.20\nrequire github.com/yuin/gopher-lua v1.1.0\nreplace github.com/yuin/gopher-lua => ./lib\n")
    (work / "sdl").mkdir()
    (work / "sdl/key.go").write_text("package sdl\ntype Keycode int32\ntype Keymod uint16\nconst (K_UNKNOWN=0;KMOD_GUI=0x0c00;KMOD_CTRL=0x00c0;KMOD_ALT=0x0300;KMOD_SHIFT=0x0003)\n")
    lines = {}
    for key, expected in source.items():
        original = src / "src" / f"{key}.go"
        assert sha(original) == expected
        lines[key] = original.read_text().splitlines()

    def select(m):
        key, start, end = m.groups()
        return "\n".join(lines[key][int(start)-1:int(end)])

    code = re.sub(r"@@([a-z_]+):(\d+)-(\d+)@@", select, (here / "clock.go.in").read_text())
    assert "@@" not in code
    (work / "main.go").write_text(code)
    return sha(work / "main.go")


def request(src, receipts):
    script = src / "external/script/debug.lua"
    assert sha(script) == debug
    entries = script.read_text().splitlines()
    bindings = []
    for n in (16, 31, 34, 43, 44, 47, 48):
        name, flags, body = re.fullmatch(r"addHotkey\('([^']+)', ([a-z, ]+), '([^']+)'\)", entries[n-1]).groups()
        keys = ["Ctrl", "Alt", "Shift", "Pause", "Debug"]
        values = json.loads("[" + flags + "]")
        assert len(keys) == len(values) and all(type(v) is bool for v in values)
        bindings.append(dict(Key=name, Script=body, **dict(zip(keys, values))))
    runs = []
    for enabled in range(2):
        for arm in ("idle", "mapped", "keys"):
            log = receipts / f"fixture51-{enabled}-{arm}-1" / "stdout.log"
            rows = [json.loads(s[7:]) for s in log.read_text().splitlines() if s.startswith("LIVE51 ")]
            assert rows[0]["stage"] == "open" and rows[-1]["stage"] == "done"
            assert len(rows) == 31
            frames = [[{k:e[k] for k in ("key","action","control","alt","shift")} for e in r["events"]] for r in rows[1:-1]]
            runs.append(dict(Id=f"{enabled}-{arm}", Enable=bool(enabled), Frames=frames))
    def edge(name, action, **kw):
        return dict(key=name, action=action, **kw)
    def tap(name, **kw):
        return [edge(name, arg, **kw) for arg in ("down", "up")]
    both = tap("F9") + tap("F10")
    gates = [tap("F9"), tap("F10"), tap("F9"), both, tap("F10")+tap("F9"), tap("F2"), []]
    for name, values in (("open", {}), ("net", {"Net": True}), ("replay", {"Replay": True}), ("menu", {"Menu": True})):
        runs.append(dict(Id="gate-"+name, Enable=True, Frames=gates, **values))
    for seed, name in (("load","F10"),("save","F9")):
        runs.append(dict(Id="script-"+seed, Enable=False, Seed=seed, Frames=[tap(name),[],tap("F9")]))
    runs.append(dict(Id="repeat", Enable=False, Frames=[
        [edge("F10","down")], [edge("F10","echo")], [edge("F10","down")],
        [edge("F10","up")], tap("F9", alt=True), tap("F9", shift=True),
        tap("F10", control=True), tap("F9"), tap("F9")+tap("F9"), []]))
    return dict(Bindings=bindings, Runs=runs)


if __name__ == "__main__":
    assert __debug__
    dest, work, src, deps, go, receipts = map(Path,sys.argv[1:])
    assert sha(go) == go_sha
    dest.mkdir()
    work.mkdir()
    os.environ.update(GOPROXY="off", GOSUMDB="off", GOWORK="off", GOMAXPROCS="1",
                      CGO_ENABLED="0", GO111MODULE="on", GOFLAGS="", GOENV="off")
    go_input = setup(deps, src, work)
    req = request(src, receipts)
    publish(dest/"request.json", req)
    publish(work/"events.json", req)
    publish(dest/"sources.json", dict(Go=source, Debug=debug, Tool=go_sha, Generated=go_input,
                                     Edges=sha(work/"events.json")))
    invoke(dest, work, [go, "run", "-mod=readonly", "-p=1", "."], limit=90)
    publish(dest/"reference.json", json.loads((work/"reference.json").read_bytes()))
