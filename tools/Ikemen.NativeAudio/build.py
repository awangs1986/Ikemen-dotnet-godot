"""Build and stage the Godot 4.7.2 native audio extension for desktop export."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import tarfile
import tempfile
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "src/Ikemen.Godot/Native"
GAME = ROOT / "samples/InputInspector"
STAGED = Path("native/audio_ducking")
ENTRY_SYMBOL = "ikemen_sfx_library_init"
GODOT_VERSION = "4.7.2"
ZIG_VERSION = "0.17.1"
ZIG_HOST_PACKAGE = f"zig-x86_64-linux-{ZIG_VERSION}"
ZIG_URL = f"https://ziglang.org/download/{ZIG_VERSION}/{ZIG_HOST_PACKAGE}.tar.xz"
ZIG_SHA256 = "3581863e3cbcfd0fce0efc682ce7e9e93da96668a977791d356a26d2a7e9b17a"
XMP_VERSION = "4.7.2"
XMP_PACKAGE = f"libxmp-{XMP_VERSION}"
XMP_URL = f"https://github.com/libxmp/libxmp/releases/download/{XMP_PACKAGE}/{XMP_PACKAGE}.tar.gz"
XMP_SHA256 = "510a96eefd79e4558fb1fa41fb5494870328776b3f77563f94f61f241f64bde1"
XMP_PATCH = Path(__file__).with_name("libxmp-p61a-sample-bounds.patch")
FLAC_PACKAGE = "flac-1.5.0"
FLAC_URL = f"https://downloads.xiph.org/releases/flac/{FLAC_PACKAGE}.tar.xz"
FLAC_SHA256 = "f2c1c76592a82ffff8413ba3c4a1299b6c7ab06c734dee03fd88630485c2b920"

TARGETS = {
    "linux-x64": ("x86_64-linux-gnu", "linux.x86_64", "libikemen_sfx.so", ("-fPIC", "-Wl,-z,now,--version-script=exports.map")),
    "windows-x64": ("x86_64-windows-gnu", "windows.x86_64", "ikemen_sfx.dll", ()),
}


def executable(value):
    if path := shutil.which(value):
        return Path(path).resolve()
    raise ValueError(f"Executable not found: {value}")


def output(*command):
    return subprocess.check_output(command, text=True).strip()


def bootstrap_zig(cache):
    if platform.system() != "Linux" or platform.machine().lower() not in ("x86_64", "amd64"):
        raise ValueError("Portable bootstrap runs on Linux x86_64. Pass --zig for another host.")
    destination = cache / ZIG_HOST_PACKAGE
    zig = destination / "zig"
    if zig.is_file():
        return zig

    with tempfile.TemporaryDirectory(prefix="zig-bootstrap-", dir=cache) as temp:
        temporary = Path(temp)
        archive = temporary / "zig.tar.xz"
        with urlopen(ZIG_URL, timeout=60) as response, archive.open("wb") as local:
            shutil.copyfileobj(response, local)
        verify_archive(archive, ZIG_SHA256)
        with tarfile.open(archive, "r:xz") as package:
            package.extractall(temporary, filter="data")
        try:
            (temporary / ZIG_HOST_PACKAGE).rename(destination)
        except OSError:
            if not zig.is_file():
                raise
    return zig


def stage_file(source, destination):
    # Build in cache, then replace only the generated file in the game project.
    temporary = tempfile.NamedTemporaryFile(dir=destination.parent, delete=False)
    staged = Path(temporary.name)
    try:
        with temporary, source.open("rb") as binary:
            shutil.copyfileobj(binary, temporary)
        staged.replace(destination)
    finally:
        staged.unlink(missing_ok=True)


def verify_archive(archive, expected):
    with archive.open("rb") as local:
        digest = hashlib.file_digest(local, "sha256").hexdigest()
    if digest != expected:
        raise ValueError(f"{archive.name} archive SHA-256 mismatch: {digest}")


def source_archive(cache, temporary, filename, url, expected):
    archive = cache / filename
    if archive.is_file():
        verify_archive(archive, expected)
    else:
        download = temporary / archive.name
        with urlopen(url, timeout=60) as response, download.open("wb") as target:
            shutil.copyfileobj(response, target)
        verify_archive(download, expected)
        stage_file(download, archive)
    return archive


def build_decoders(xmp_archive, flac_archive, zig, target, triple, temporary, environment):
    build_directory = temporary / target
    build_directory.mkdir()
    with tarfile.open(xmp_archive, "r:gz") as package:
        package.extractall(build_directory, filter="data")
    with tarfile.open(flac_archive, "r:xz") as package:
        package.extractall(build_directory, filter="data")
    xmp = build_directory / XMP_PACKAGE
    flac = build_directory / FLAC_PACKAGE
    subprocess.run(["patch", "--batch", "--fuzz=0", "-p1", "-i", XMP_PATCH], cwd=xmp, check=True)

    # Autoconf and make invoke these names as shell words. Small launchers keep
    # paths with spaces out of their compiler argument processing.
    commands = build_directory / "bin"
    commands.mkdir()
    for name, arguments in (("cc", f"cc -target {triple}"), ("ar", "ar"), ("ranlib", "ranlib")):
        launcher = commands / f"ikemen-native-{name}"
        launcher.write_text(f'#!/bin/sh\nexec "$IKEMEN_NATIVE_ZIG" {arguments} "$@"\n', encoding="utf-8", newline="\n")
        launcher.chmod(0o700)
    host = "x86_64-w64-mingw32" if target == "windows-x64" else "x86_64-pc-linux-gnu"
    flags = "-O2 -ffp-contract=off -fvisibility=hidden"
    if target == "linux-x64":
        flags += " -fPIC"
    compiler = environment | {
        "PATH": str(commands) + os.pathsep + environment.get("PATH", os.defpath),
        "IKEMEN_NATIVE_ZIG": str(zig),
        "CC": "ikemen-native-cc",
        "AR": "ikemen-native-ar",
        "RANLIB": "ikemen-native-ranlib",
        "CFLAGS": flags,
    }
    configure = ["sh", "./configure", f"--host={host}", "--enable-static", "--disable-shared"]
    jobs = str(min(os.cpu_count() or 1, 8))
    subprocess.run(configure, cwd=xmp, env=compiler, check=True)
    subprocess.run(["make", "-j", jobs, "static"], cwd=xmp, env=compiler, check=True)

    # The runtime only decodes native FLAC frames, without an Ogg or CLI dependency.
    subprocess.run([*configure, "--disable-ogg", "--disable-cpplibs", "--disable-programs", "--disable-examples",
                    "--disable-asm-optimizations"], cwd=flac, env=compiler, check=True)
    subprocess.run(["make", "-C", "src/libFLAC", "-j", jobs, "libFLAC.la"], cwd=flac, env=compiler, check=True)
    return xmp, flac


def seed_extension_list(project, descriptor, temporary):
    # Load at editor startup. Discovering the extension during the first scan
    # can leave the editor's class cache in a state that crashes on exit.
    listing = project / ".godot/extension_list.cfg"
    listing.parent.mkdir(parents=True, exist_ok=True)
    existing = listing.read_bytes() if listing.exists() else b""
    resource = f"res://{(STAGED / descriptor).as_posix()}".encode("utf-8")
    if resource in existing.splitlines():
        return
    separator = b"\n" if existing and not existing.endswith(b"\n") else b""
    updated = temporary / listing.name
    updated.write_bytes(existing + separator + resource + b"\n")
    stage_file(updated, listing)


def build(godot, zig, cache, project, target):
    if not output(godot, "--version").startswith(GODOT_VERSION + "."):
        raise ValueError(f"The GDExtension build requires Godot {GODOT_VERSION}.")
    if output(zig, "version") != ZIG_VERSION:
        raise ValueError(f"The GDExtension build requires Zig {ZIG_VERSION}.")

    # Include the Linux library when cross-exporting Windows from the Linux editor.
    platforms = ["linux-x64", "windows-x64"] if target == "windows-x64" and platform.system() == "Linux" else [target]
    environment = os.environ | {
        "ZIG_LOCAL_CACHE_DIR": str(cache / "zig-local"),
        "ZIG_GLOBAL_CACHE_DIR": str(cache / "zig-global"),
    }
    with tempfile.TemporaryDirectory(prefix="native-build-", dir=cache) as temp:
        temporary = Path(temp)
        xmp_archive = source_archive(cache, temporary, f"{XMP_PACKAGE}.tar.gz", XMP_URL, XMP_SHA256)
        flac_archive = source_archive(cache, temporary, f"{FLAC_PACKAGE}.tar.xz", FLAC_URL, FLAC_SHA256)
        subprocess.run([godot, "--headless", "--dump-gdextension-interface", "--quit"], cwd=temporary, check=True)
        if not (temporary / "gdextension_interface.h").is_file():
            raise ValueError("Godot did not write gdextension_interface.h.")

        # Keep the statically linked decoder symbols private to the extension.
        (temporary / "exports.map").write_text(f"{{ global: {ENTRY_SYMBOL}; local: *; }};\n", encoding="utf-8")
        descriptor = [
            "[configuration]",
            f'entry_symbol = "{ENTRY_SYMBOL}"',
            f'compatibility_minimum = "{GODOT_VERSION}"',
            "reloadable = false",
            "",
            "[libraries]",
        ]
        for name in platforms:
            triple, feature, library, flags = TARGETS[name]
            xmp, flac = build_decoders(xmp_archive, flac_archive, zig, name, triple, temporary, environment)
            subprocess.run([
                zig, "cc", "-target", triple, "-std=c17", "-O2", "-shared", "-fvisibility=hidden", *flags,
                "-Wall", "-Wextra", "-Werror", "-Wno-cast-function-type", "-ffp-contract=off",
                "-DLIBXMP_STATIC", "-DFLAC__NO_DLL", "-I", temporary, "-I", xmp / "include", "-I", flac / "include",
                SOURCE / "Sfx/sfx_effect.c", SOURCE / "Sfx/sfx_normalizer.c", SOURCE / "Music/music_stream.c",
                SOURCE / "Music/flac_decode.c", xmp / "lib/libxmp.a", flac / "src/libFLAC/.libs/libFLAC.a", "-lm",
                "-o", temporary / library,
            ], cwd=temporary, env=environment, check=True)
            descriptor.append(f'{feature} = "res://{(STAGED / library).as_posix()}"')
        filename = "ikemen_sfx.gdextension"
        (temporary / filename).write_text("\n".join(descriptor) + "\n", encoding="utf-8")
        notices = temporary / "libxmp-NOTICES.txt"
        notices.write_bytes(b"\n\n".join((xmp / name).read_bytes() for name in (
            "docs/COPYING", "docs/CREDITS", "src/loaders/prowizard/LICENSE.txt",
        )))

        target_directory = project / STAGED
        target_directory.mkdir(parents=True, exist_ok=True)
        for name in platforms:
            library = TARGETS[name][2]
            stage_file(temporary / library, target_directory / library)
            print(f"Staged {name} SFX library: {target_directory / library}")
        stage_file(temporary / filename, target_directory / filename)
        stage_file(notices, target_directory / notices.name)
        stage_file(flac / "COPYING.Xiph", target_directory / "libFLAC-NOTICES.txt")
        seed_extension_list(project, filename, temporary)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot-mono"))
    parser.add_argument("--zig", help=f"Use an existing Zig {ZIG_VERSION} executable.")
    parser.add_argument("--project", type=Path, default=GAME)
    parser.add_argument("--cache", type=Path, help="Toolchain and build cache, default PROJECT/.godot/ikemen-native-audio.")
    parser.add_argument("--target", choices=sorted(TARGETS), default="windows-x64")
    args = parser.parse_args()
    project = args.project.resolve()
    if not (project / "project.godot").is_file():
        parser.error(f"Godot project not found: {project}")
    if not (SOURCE / "Sfx/sfx_effect.c").is_file():
        parser.error(f"Native audio sources not found: {SOURCE}")
    cache = (args.cache or project / ".godot/ikemen-native-audio").resolve()
    cache.mkdir(parents=True, exist_ok=True)
    try:
        godot = executable(args.godot)
        zig = executable(args.zig) if args.zig else bootstrap_zig(cache)
        build(godot, zig, cache, project, args.target)
    except (OSError, ValueError, subprocess.CalledProcessError, tarfile.TarError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
