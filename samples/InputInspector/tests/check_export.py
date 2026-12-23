"""Check for the managed payload in a desktop export folder or app bundle."""

import argparse
from pathlib import Path
import struct

RUNTIME_CONFIG = "InputInspector.runtimeconfig.json"
MANAGED_FILES = (
    RUNTIME_CONFIG,
    "InputInspector.deps.json",
    "InputInspector.dll",
    "Ikemen.Core.dll",
    "Ikemen.Godot.dll",
    "GodotSharp.dll",
    "MeltySynth.dll",
    "NLayer.dll",
    "NVorbis.dll",
    "licenses/nlayer-LICENSE.txt",
    "licenses/nvorbis-LICENSE.txt",
    "licenses/go-meltysynth-LICENSE.txt",
    "licenses/meltysynth-LICENSE.txt",
)


def is_windows_x64_dll(path):
    if not path.is_file():
        return False
    with path.open("rb") as source:
        dos = source.read(64)
        if len(dos) != 64 or dos[:2] != b"MZ":
            return False
        source.seek(struct.unpack_from("<I", dos, 60)[0])
        pe = source.read(26)
    if len(pe) != 26 or pe[:4] != b"PE\x00\x00":
        return False
    machine = struct.unpack_from("<H", pe, 4)[0]
    characteristics, optional_magic = struct.unpack_from("<HH", pe, 22)
    return machine == 0x8664 and bool(characteristics & 0x2000) and optional_magic == 0x020B


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("export_directory", type=Path)
    parser.add_argument("--native-audio", action="store_true", help="Check the native Windows x64 SFX DLL beside the export.")
    args = parser.parse_args()
    root = args.export_directory
    if not root.is_dir():
        parser.error(f"export directory does not exist: {root}")

    if args.native_audio:
        library = root / "ikemen_sfx.dll"
        if not is_windows_x64_dll(library):
            parser.exit(1, f"Missing or incompatible Windows x64 SFX library: {library}\n")
        for filename in ("libxmp-NOTICES.txt", "libFLAC-NOTICES.txt"):
            notice = root / filename
            if not notice.is_file() or notice.stat().st_size == 0:
                parser.exit(1, f"Missing native audio license notice: {notice}\n")
        print(f"Native Windows x64 SFX library verified: {library}")

    configs = sorted(root.rglob(RUNTIME_CONFIG))
    if not configs:
        parser.exit(1, f"No {RUNTIME_CONFIG} in {root}\n")

    for config in configs:
        directory = config.parent
        missing = []
        for name in MANAGED_FILES:
            file = directory / name
            if not file.is_file() or file.stat().st_size == 0:
                missing.append(name)

        if missing:
            parser.exit(1, f"{directory}: missing or empty {', '.join(missing)}\n")
        print(f"Managed payload verified: {directory}")


if __name__ == "__main__":
    main()
