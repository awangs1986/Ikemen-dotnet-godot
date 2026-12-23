"""Compile a reference tracker library for plain MOD/XM/IT/S3M only.
No depacker entry, shell, archive application, ProWizard transform or host hook.
The release DLL must never be substituted in this offline process.
"""
from hashlib import sha256
from pathlib import Path
from tarfile import open as tar_open
import re
import shutil

ARCHIVE = "510a96eefd79e4558fb1fa41fb5494870328776b3f77563f94f61f241f64bde1"
HEADER = "dc0cd1e8e6b882fe5d28bbb2544e07048cfc2aafffb59805c445e2c2f10c6566"


def prepare(archive, work):
    if sha256(archive.read_bytes()).hexdigest() != ARCHIVE:
        raise ValueError("Unrecognized source archive")
    with tar_open(archive, "r:gz") as packed:
        for entry in packed:
            path = Path(entry.name)
            if path.parts[:1] != ("libxmp-4.7.2",) or ".." in path.parts or ":" in entry.name or "\\" in entry.name:
                raise ValueError("Non-local source member")
            if not entry.isfile() or path.suffix not in (".c", ".inc", ".h", ".cmake"):
                continue
            if {"depackers", "prowizard"}.intersection(path.parts):
                continue
            dest = work / path
            dest.parent.mkdir(exist_ok=True, parents=True)
            with packed.extractfile(entry) as inp, dest.open("xb") as out:
                shutil.copyfileobj(inp, out)
    tree = work / "libxmp-4.7.2"
    manifest = (tree / "cmake/libxmp-sources.cmake").read_text(encoding="utf8")
    block, = re.findall(r"set\(LIBXMP_SRC_LIST\s+([^)]+)\)", manifest)
    files = [tree / key for key in block.split() if key.endswith(".c")]
    if len(files) != 95 or len(set(files)) != 95:
        raise ValueError("Unexpected reference decoder inventory")
    if sha256((tree / "include/xmp.h").read_bytes()).hexdigest() != HEADER:
        raise ValueError("Changed decoder API")
    with (work / "xmp-sources.rsp").open("x", encoding="utf8", newline="\n") as stream:
        for item in files:
            relative = item.relative_to(tree / "src")
            if not item.is_file() or not re.fullmatch(r"[A-Za-z0-9_/-]+\.c", relative.as_posix()):
                raise ValueError("Unknown decoder input")
            stream.write('"' + item.as_posix() + '"\n')
    return files


def command(root):
    tree = root / "libxmp-4.7.2"
    clang = root.parent / "goprep01/cc/bin/x86_64-w64-mingw32-clang.exe"
    return [clang, "-shared", "-O2", "-std=gnu17", "-ffp-contract=off", "-D_REENTRANT",
            "-DHAVE_POWF=1", "-DHAVE_DIRENT=1", "-DBUILDING_DLL",
            "-DLIBXMP_NO_DEPACKERS", "-DLIBXMP_NO_PROWIZARD",
            "-I", tree / "include", "-I", tree / "src", "@" + (root / "xmp-sources.rsp").as_posix(),
            "-Wl,--no-insert-timestamp", "-lm", "-o", root / "libxmp.dll"]
