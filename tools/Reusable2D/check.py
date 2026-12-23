"""Verify the binary 2D packages and run independent Godot consumers."""
import argparse
import json
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile


def check_packages(feed, version):
    expected_dependencies = {
        "Ikemen.Core": {},
        "Ikemen.Godot": {
            "Ikemen.Core": version,
            "GodotSharp": "4.7.2",
            "FFmpeg.AutoGen": "7.1.1",
            "MeltySynth": "2.4.1",
            "NLayer": "3.0.1",
            "NVorbis": "0.10.5",
        },
    }
    packages = {}
    for name, expected in expected_dependencies.items():
        path = feed / f"{name}.{version}.nupkg"
        with ZipFile(path) as archive:
            package = ElementTree.fromstring(archive.read(name + ".nuspec"))
            metadata = package.find("{*}metadata")
            readme = metadata.findtext("{*}readme")
            if not readme or readme not in archive.namelist():
                raise ValueError(f"{name} does not include the 2D package usage instructions")
            if f"lib/net8.0/{name}.dll" not in archive.namelist():
                raise ValueError(f"{name} is missing the managed runtime assembly")
            if any(member.endswith((".glb", ".lua", ".pck")) or "Skeletal3D" in member for member in archive.namelist()):
                raise ValueError(f"{name} includes game data or a character extension")
            dependencies = {
                item.get("id"): item.get("version")
                for item in metadata.findall(".//{*}dependency")
            }
            if dependencies != expected:
                raise ValueError(f"{name} has unexpected package dependencies {dependencies}")
            packages[name] = path.name
    return packages


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("--version", default="0.1.0")
    arguments = parser.parse_args()
    print(json.dumps(check_packages(arguments.feed, arguments.version), indent=2))
