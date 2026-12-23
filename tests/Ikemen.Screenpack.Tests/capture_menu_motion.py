"""Capture menu cursor and scroll ticks from the locked engine on authored menu rows."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

from capture_roster_navigation import REVISION, digest


HERE = Path(__file__).resolve().parent
MARKER = "MENU_MOTION "


def encode_as_lua(values):
    if values is None:
        return "nil"
    if isinstance(values, list):
        return "{" + ", ".join(map(encode_as_lua, values)) + "}"
    return json.dumps(values)


def run(build, source, fixture):
    metadata = json.loads((build / "build.json").read_bytes())
    binary = build / metadata["binary"]
    if metadata["upstream_commit"] != REVISION or digest(binary) != metadata["binary_sha256"]:
        raise ValueError("Unexpected original engine executable.")
    main_script = source / "external/script/main.lua"
    text = main_script.read_text()
    first = text.index("local function f_tweenStep(")
    last = text.index("--common menu draw", first)
    probe = f"""
main = {{}}
motif = {{ Snd = {{}} }}
local currentInput = {{}}
local moveSounds = 0
local function getInput(_, index)
    return currentInput[index] == 1
end
local function sndPlay()
    moveSounds = moveSounds + 1
end
{text[first:last]}
for _, menu in ipairs({encode_as_lua(fixture["menus"])}) do
    local items = {{}}
    for _, id in ipairs(menu) do
        items[#items + 1] = {{ itemname = id }}
    end
    for _, visible in ipairs({encode_as_lua(fixture["visible"])}) do
        for _, spacing in ipairs({encode_as_lua(fixture["spacing"])}) do
            for _, factor in ipairs({encode_as_lua(fixture["factors"])}) do
                for _, snap in ipairs({{false, true}}) do
                    local menuState = {{
                        window = {{ visibleitems = visible }},
                        next = {{ key = 1 }}, previous = {{ key = 2 }},
                        item = {{ spacing = {{0, spacing}} }},
                        tween = {{ factor = {{factor}}, wrap = {{ snap = snap }} }}
                    }}
                    local item, cursor, offset = 1, 1, 0
                    local activeVisible = visible > 0 and visible or #items
                    main.menuSnap = true
                    for _, frame in ipairs({encode_as_lua(fixture["frames"])}) do
                        local before = item
                        moveSounds = 0
                        currentInput = frame
                        cursor, offset, item = main.f_menuCommonCalc(items, item, cursor, offset, menuState,
                            {{ move = {{ snd = {{0, 0}} }} }}, frame[3])
                        local firstIndex = math.max(0, math.min(item - cursor, #items - activeVisible))
                        print(string.format("{MARKER}%d %d %d %.17g %.17g %d %d %d",
                            item - 1, cursor - 1, firstIndex, offset, menuState.menuTweenData.targetPos,
                            (item ~= before and 1 or 0), (main.menuWrapped and 1 or 0), moveSounds))
                    end
                end
            end
        end
    end
end
os.exit()
"""
    with tempfile.TemporaryDirectory(prefix="ikemen-menu-motion-probe-") as fresh:
        root = Path(fresh)
        for name in ("data", "external", "font"):
            shutil.copytree(build / name, root / name)
        (root / "probe.lua").write_text(probe)
        (root / "probe.ini").write_text("[Config]\nSystem = probe.lua\nFirstRun = 0\n")
        result = subprocess.run([str(binary), "-config", "probe.ini"], cwd=root,
                                env={"SDL_AUDIODRIVER": "dummy", **os.environ},
                                text=True, capture_output=True, timeout=30)
        values = [line[len(MARKER):].split() for line in result.stdout.splitlines() if line.startswith(MARKER)]
        frame_count = len(fixture["frames"])
        groups = 2 * len(fixture["menus"]) * len(fixture["visible"]) * len(fixture["spacing"]) * len(fixture["factors"])
        if result.returncode or len(values) != groups * frame_count:
            raise RuntimeError(result.stdout[-2200:] + result.stderr)

    def pack(row):
        return struct.pack("<iii2d3B", *map(int, row[:3]), *map(float, row[3:5]), *map(int, row[5:]))

    return {
        "upstream_commit": REVISION,
        "upstream_executable_sha256": metadata["binary_sha256"],
        "main_lua_sha256": digest(main_script),
        "groups": [
            hashlib.sha256(b"".join(map(pack, values[i:i + frame_count]))).hexdigest()
            for i in range(0, len(values), frame_count)
        ]
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    fixture = json.loads((HERE / "menu-motion.json").read_bytes())
    result = run(args.build.resolve(), args.source.resolve(), fixture)
    args.output.write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
