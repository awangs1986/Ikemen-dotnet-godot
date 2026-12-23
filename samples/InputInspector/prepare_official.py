"""Install frozen official game data and native media dependencies beside a Godot export."""
import argparse
import hashlib
from pathlib import Path
from zipfile import ZipFile

OFFICIAL_SHA256 = "9338eaeb68599ceb13b0867819a091ea3f92eba58077e800b4540b7a1f9c3731"
MEDIA_LIBRARIES = frozenset({
    "lib/avcodec-61.dll",
    "lib/avformat-61.dll",
    "lib/avutil-59.dll",
    "lib/swresample-5.dll",
    "lib/swscale-8.dll",
    "lib/libgcc_s_seh-1.dll",
    "lib/libstdc++-6.dll",
    "lib/libwinpthread-1.dll",
})
REPLACED_EXTENSIONS = {".exe", ".dll", ".lua", ".luac"}


def install(archive_path, output):
    with archive_path.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != OFFICIAL_SHA256:
            raise ValueError("Expected the frozen Ikemen_GO-v1.0.0-windows.zip.")
        source.seek(0)
        with ZipFile(source) as original:
            members = [
                item for item in original.infolist()
                if not item.is_dir()
                and (item.filename in MEDIA_LIBRARIES or Path(item.filename).suffix.lower() not in REPLACED_EXTENSIONS)
            ]
            pending = []
            for item in members:
                target = output / item.filename
                if target.is_symlink() or not target.resolve().is_relative_to(output):
                    raise ValueError(f"Install path escapes destination: {target}")
                if not target.exists():
                    pending.append((target, item))
                elif not target.is_file() or target.read_bytes() != original.read(item):
                    raise FileExistsError(f"Existing file differs from the official member: {target}")
            for target, item in pending:
                target.parent.mkdir(parents=True, exist_ok=True)
                with target.open("xb") as destination, original.open(item) as content:
                    while data := content.read(64 * 1024):
                        destination.write(data)
    return len(members), len(pending)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, help="Ikemen_GO-v1.0.0-windows.zip")
    parser.add_argument("output", type=Path, help="Folder containing the Godot Windows export")
    args = parser.parse_args()
    try:
        total, written = install(args.archive, args.output.resolve())
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
    print(f"Official files verified: {total}. Installed: {written}.")


if __name__ == "__main__":
    main()
