"""Build the desktop audio GDExtension offline on Windows with LLVM-MinGW.

The host supplies two verified source archives, a Godot header of the matching
version, and a process runner. No configure scripts or system packages run.
The caller must use a fresh working directory and keep its old bundle intact.
"""
from hashlib import sha256
from pathlib import Path
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile


ARCHIVES = {
    "libxmp-4.7.2.tar.gz": "510a96eefd79e4558fb1fa41fb5494870328776b3f77563f94f61f241f64bde1",
    "flac-1.5.0.tar.xz": "f2c1c76592a82ffff8413ba3c4a1299b6c7ab06c734dee03fd88630485c2b920",
}
UNITS = ("Sfx/sfx_effect.c", "Sfx/sfx_normalizer.c", "Music/music_stream.c", "Music/flac_decode.c")
MUSIC_METHODS = ("open_module", "open_flac", "open_pcm", "modify_pcm", "read_pcm")


def unpack(archives, work):
    for name, expected in ARCHIVES.items():
        path = archives / name
        with path.open("rb") as source:
            if sha256(source.read()).hexdigest() != expected:
                raise ValueError(f"Incorrect upstream archive {name}")
            source.seek(0)
            with tarfile.open(fileobj=source, mode="r:*") as library:
                prefix = name.split(".tar.")[0]
                for member in library:
                    # Only regular source and include files are accepted.
                    entry = Path(member.name)
                    if entry.parts[:1] != (prefix,) or ".." in entry.parts or ":" in member.name or "\\" in member.name:
                        raise ValueError(f"Unexpected member {member.name}")
                    if not member.isfile() or entry.suffix.lower() not in (".h", ".c", ".inc", ".cmake"):
                        continue
                    target = work / entry
                    target.parent.mkdir(exist_ok=True, parents=True)
                    with library.extractfile(member) as src, target.open("xb") as dst:
                        shutil.copyfileobj(src, dst)


def patch_loader(xmp, patch):
    """Apply the same three zero-context hunks as build.py, with no fuzz."""
    file = xmp / "src/loaders/prowizard/p61a.c"
    lines = file.read_bytes().decode("utf8").splitlines(keepends=True)
    changes = re.split(r"(?m)^@@ -(\d+)(?:,(\d+))? \+\d+(?:,\d+)? @@\n", patch.read_text("utf8"))
    if len(changes) != 10 or not changes[0].startswith("--- a/src/loaders/prowizard/p61a.c\n"):
        raise ValueError("Unexpected libxmp patch")
    for start, count, hunk in reversed(list(zip(changes[1::3], changes[2::3], changes[3::3], strict=True))):
        old = [s[1:] for s in hunk.splitlines(True) if s.startswith("-")]
        new = [s[1:] for s in hunk.splitlines(True) if s.startswith("+")]
        at = int(start) - int(bool(old))
        if len(old) != int(count or 1) or lines[at:at + len(old)] != old:
            raise ValueError(f"Unexpected libxmp source at {start}")
        lines[at:at + len(old)] = new
    file.write_bytes("".join(lines).encode("utf8"))
    return sha256(file.read_bytes()).hexdigest()


def sources(xmp, flac):
    manifest = (xmp / "cmake/libxmp-sources.cmake").read_text("utf8")
    sections = re.findall(r"set\(LIBXMP_SRC_LIST(?:_DEPACKERS|_PROWIZARD)?\s+([^)]+)\)", manifest)
    modules = [xmp / path for group in sections for path in group.split() if path.endswith(".c")]
    if len(sections) != 3 or len(set(modules)) != len(modules) or len(modules) != 179:
        raise ValueError("Unexpected libxmp build units")
    # metadata_object_get_raw uses add_metadata_block from the framing unit.
    # No stream encoder, command line tool, Ogg or SIMD unit is built.
    decoders = [flac / "src/libFLAC" / f"{name}.c" for name in (
        "bitmath", "bitreader", "bitwriter", "cpu", "crc", "fixed", "float", "format",
        "lpc", "md5", "memory", "metadata_object", "stream_decoder", "stream_encoder_framing")]
    decoders.append(flac / "src/share/win_utf8_io/win_utf8_io.c")
    return modules, decoders


def build(native, archives, work, header, patch, compiler, execute):
    """Compile only the four product units and the pinned decoder units."""
    work.mkdir()
    unpack(archives, work)
    xmp, flac = work / "libxmp-4.7.2", work / "flac-1.5.0"
    fixed = patch_loader(xmp, patch)
    modules, decoders = sources(xmp, flac)
    objects = []
    settings = ["-O2", "-ffp-contract=off", "-fvisibility=hidden", "-DLIBXMP_STATIC", "-DFLAC__NO_DLL"]
    groups = [
        ("host", [native / unit for unit in UNITS],
         ["-std=c17", "-Wall", "-Wextra", "-Werror", "-Wno-cast-function-type",
          "-I", header.parent, "-I", xmp / "include", "-I", flac / "include"]),
        ("flac", decoders,
         ["-std=gnu17", "-DFLAC__NO_ASM", "-DFLAC__HAS_OGG=0", "-DHAVE_LROUND=1",
          # LLVM-MinGW already declares fseeko and ftello. The fallback aliases
          # in share/compat.h would rename and redeclare both stdio functions.
          "-DHAVE_FSEEKO=1", "-D_FILE_OFFSET_BITS=64", "-DHAVE_INTTYPES_H=1",
          '-DPACKAGE_VERSION="1.5.0"', "-I", flac / "include", "-I", flac / "src/libFLAC/include"]),
        ("xmp", modules, ["-std=gnu17", "-D_REENTRANT", "-DHAVE_POWF=1", "-DHAVE_DIRENT=1",
                          "-I", xmp / "include", "-I", xmp / "src"]),
    ]
    failures = []
    for group, units, flags in groups:
        for index, unit in enumerate(units):
            name = f"{group}-{index:03}"
            obj = work / f"{name}.o"
            if not unit.is_file():
                raise FileNotFoundError(unit)
            # Collect independent compiler diagnostics in one run. Runner failures,
            # missing inputs and admission limits always abort immediately.
            try:
                execute(name, [compiler, *settings, *flags, "-c", unit, "-o", obj])
            except CompilationFailure:
                failures.append(name)
                if len(failures) >= 6:
                    break
                continue
            objects.append(obj)
        if len(failures) >= 6:
            break
    if failures:
        raise CompilationFailure("Failed to compile " + ", ".join(failures))
    # Use a response file rather than a long, machine-specific Windows command line.
    response = work / "objects.rsp"
    response.write_text("".join(f'"{o.as_posix()}"\n' for o in objects), encoding="utf8", newline="\n")
    output = work / "ikemen_sfx.dll"
    execute("link", [compiler, "-shared", "-Wl,--no-insert-timestamp", "@" + response.as_posix(), "-lm", "-o", output])
    return output, dict(objects=len(objects), patch_result=fixed, xmp=len(modules), flac=len(decoders))


class CompilationFailure(RuntimeError):
    """A compiler produced diagnostics and exited normally with a failing status."""


def validate_library(library):
    """Reject stale input before packaging. A live Godot probe must still exercise these methods."""
    data = library.read_bytes()
    offset = int.from_bytes(data[0x3c:0x40], "little")
    if data[:2] != b"MZ" or data[offset:offset+6] != b"PE\0\0\x64\x86":
        raise ValueError("Expected Windows x86-64 PE")
    missing = [name for name in ("ikemen_sfx_library_init", *MUSIC_METHODS)
               if name.encode("ascii") + b"\0" not in data]
    if missing:
        raise ValueError(f"Stale native music interface in {library.name}: {', '.join(missing)}")


def package(library, archives, output):
    """Write a fresh four-file bundle with the original decoder licence notices."""
    validate_library(library)
    output.mkdir()
    shutil.copyfile(library, output / library.name)
    (output / "ikemen_sfx.gdextension").write_text(
        '[configuration]\nentry_symbol = "ikemen_sfx_library_init"\ncompatibility_minimum = "4.7.2"\n'
        'reloadable = false\n\n[libraries]\nwindows.x86_64 = "res://native/audio_ducking/ikemen_sfx.dll"\n',
        encoding="utf8", newline="\n")
    for name, files, dest in (
        ("libxmp-4.7.2.tar.gz", ("docs/COPYING", "docs/CREDITS", "src/loaders/prowizard/LICENSE.txt"), "libxmp"),
        ("flac-1.5.0.tar.xz", ("COPYING.Xiph",), "libFLAC"),
    ):
        with (archives / name).open("rb") as source:
            if sha256(source.read()).hexdigest() != ARCHIVES[name]:
                raise ValueError(f"Changed notice source {name}")
            source.seek(0)
            with tarfile.open(fileobj=source, mode="r:*") as package_file:
                prefix = name.split(".tar.")[0]
                notices = []
                for part in files:
                    with package_file.extractfile(f"{prefix}/{part}") as notice:
                        notices.append(notice.read())
                (output / f"{dest}-NOTICES.txt").write_bytes(b"\n\n".join(notices))
    files = [dict(path=f.name, bytes=f.stat().st_size, sha256=sha256(f.read_bytes()).hexdigest())
             for f in sorted(output.iterdir())]
    (output / "manifest.json").write_text(json.dumps(files, indent=2) + "\n", encoding="utf8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("archives", "compiler", "godot", "output"):
        parser.add_argument(f"--{name}", required=True, type=Path)
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("Use a Windows x86-64 host")
    root = args.output.resolve()
    godot, compiler = args.godot.resolve(strict=True), args.compiler.resolve(strict=True)
    archives = args.archives.resolve(strict=True)
    if compiler.name.lower() != "x86_64-w64-mingw32-clang.exe":
        parser.error("Use LLVM-MinGW's x86_64-w64-mingw32-clang.exe")
    root.mkdir()
    profile = root / "profile"
    profile.mkdir()
    env = os.environ.copy()
    for key in ("TEMP", "TMP", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "DOTNET_CLI_HOME"):
        folder = profile / key
        folder.mkdir()
        env[key] = str(folder)

    def execute(name, command):
        log = root / (name + ".log")
        with log.open("xb") as out:
            result = subprocess.run(command, cwd=root, env=env, stdin=subprocess.DEVNULL, stdout=out,
                                    stderr=subprocess.STDOUT, timeout=180, creationflags=subprocess.CREATE_NO_WINDOW)
        if result.returncode:
            raise CompilationFailure(f"{name} returned {result.returncode}. See {log}")

    tools = Path(__file__).resolve().parent
    execute("version", [godot, "--headless", "--audio-driver", "Dummy", "--version"])
    if not (root / "version.log").read_text("utf8").strip().startswith("4.7.2."):
        raise ValueError("Godot 4.7.2 .NET is required")
    execute("headers", [godot, "--headless", "--audio-driver", "Dummy", "--log-file", root / "godot.log",
                        "--dump-gdextension-interface", "--quit"])
    header = (root / "gdextension_interface.h").resolve(strict=True)
    library, report = build(tools.parents[1] / "src/Ikemen.Godot/Native", archives, root / "obj", header,
                            tools / "libxmp-p61a-sample-bounds.patch", compiler, execute)
    package(library, archives, root / "native-inputs")
    report.update(compiler=sha256(compiler.read_bytes()).hexdigest(), header=sha256(header.read_bytes()).hexdigest())
    (root / "build.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf8")


if __name__ == "__main__":
    main()
