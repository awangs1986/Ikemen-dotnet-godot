"""Extract the exact Bgm.Open source/loop path, stopping before mixing or any speaker call."""
import argparse
import hashlib
import json
from pathlib import Path


def render(source, gopath):
    def read(name, sha):
        raw = (source / "src" / name).read_bytes()
        if hashlib.sha256(raw).hexdigest() != sha:
            raise ValueError("Wrong original file: " + name)
        return raw.decode("utf8").splitlines(keepends=True)

    for item, expected in json.loads(Path(__file__).with_name("cpu_open_blobs.json").read_bytes()).items():
        data = (gopath / "src" / item).read_bytes()
        if hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest() != expected:
            raise ValueError("Wrong original dependency: " + item)
    sound = read("sound.go", "19756d65ae0f3b43a9908d561e376f83de4222024531893382b89c792d522533")
    common = read("common.go", "201dc9e8fb3ef0b48983e3fe6ea5ff5520fdcf25ea422e50bc16dbb668303456")
    xm = read("sound_xm.go", "6a3bbcc9b22e41e14f525f455c6b746b5644f0b78183dbf3f414376e42ec814c")
    # HasExtension, xmpDecode, SwapSeeker without the unused async Swap function, StreamLooper, Bgm.Open.
    lines = common[775:779] + xm[141:157] + sound[112:120] + sound[141:176] + sound[223:297]
    lines += sound[301:426] + sound[436:437] + ["\t_ = ctx // asynchronous cache intentionally absent\n}\n"]
    return Path(__file__).with_name("cpu_open.go.in").read_text(encoding="utf8").replace("// PINNED", "".join(lines))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("gopath", type=Path)
    args = parser.parse_args()
    print(render(args.source, args.gopath))
