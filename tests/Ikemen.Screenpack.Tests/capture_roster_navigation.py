"""Capture the locked engine's cursor movement using a synthetic roster grid."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


HERE = Path(__file__).resolve().parent
REVISION = "81c6da71d689625e20db79586815b695da00dd6d"
MARKER = "CURSOR_MATRIX "


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(build, source, fixture):
    metadata = json.loads((build / "build.json").read_bytes())
    binary = build / metadata["binary"]
    if metadata["upstream_commit"] != REVISION or digest(binary) != metadata["binary_sha256"]:
        raise ValueError("Unexpected original engine executable.")
    start_script = source / "external/script/start.lua"
    text = start_script.read_text()
    first = text.index("function start.f_cellMovement(")
    last = text.index("-- Returns player cursor data", first)
    rows, columns = fixture["rows"], fixture["columns"]
    cells = []
    for cell in fixture["cells"]:
        fields = []
        character = cell.get("characterId")
        if character is not None:
            fields += ['char = "fighter"', f"char_ref = {character}"]
        if cell.get("random"):
            fields.append('char = "randomselect"')
        if cell.get("skip"):
            fields.append("skip = 1")
        fields.append(f"hidden = {cell.get('hidden', 0)}")
        cells.append("{" + ", ".join(fields) + "}")
    grid = ",\n".join("{" + ", ".join(cells[i:i + columns]) + "}" for i in range(0, len(cells), columns))
    reserved = ", ".join(f"[{value}] = true" for value in fixture["reserved"])
    probe = f"""
start = {{ t_grid = {{ {grid} }} }}
motif = {{ select_info = {{ rows = {rows}, columns = {columns},
    cell = {{
        up = {{key = 1}}, down = {{key = 2}}, left = {{key = 4}}, right = {{key = 8}}
    }}
}} }}
local t_reservedChars = {{ {{ {reserved} }} }}
local moves = 0
local allowDuplicates = false
local function enabled(mask, value)
    return math.floor(mask / value) % 2 == 1
end
local function getInput(mask, key)
    return enabled(mask, key)
end
local function gameOption(key)
    assert(key == "Options.Team.Duplicates")
    return allowDuplicates
end
local function sndPlay()
    moves = moves + 1
end
{text[first:last]}
for options = 0, 31 do
    local selectInfo = motif.select_info
    selectInfo.wrapping = enabled(options, 1)
    selectInfo.moveoveremptyboxes = enabled(options, 2)
    selectInfo.searchemptyboxesup = enabled(options, 4)
    selectInfo.searchemptyboxesdown = enabled(options, 8)
    allowDuplicates = enabled(options, 16)
    local cells = {{}}
    for y = 0, selectInfo.rows - 1 do
        for x = 0, selectInfo.columns - 1 do
            for mask = 0, 15 do
                moves = 0
                local col, row = start.f_cellMovement(x, y, mask, 1, {{0, 0}})
                assert(moves <= 1)
                cells[#cells + 1] = (row * selectInfo.columns + col) * 2 + moves
            end
        end
    end
    print("{MARKER}" .. table.concat(cells, ","))
end
os.exit()
"""
    with tempfile.TemporaryDirectory(prefix="ikemen-roster-probe-") as fresh:
        root = Path(fresh)
        for name in ("data", "external", "font"):
            shutil.copytree(build / name, root / name)
        (root / "probe.lua").write_text(probe)
        (root / "probe.ini").write_text("[Config]\nSystem = probe.lua\nFirstRun = 0\n")
        result = subprocess.run([str(binary), "-config", "probe.ini"], cwd=root,
                                env={"SDL_AUDIODRIVER": "dummy", **os.environ},
                                text=True, capture_output=True, timeout=30)
        matrix = [bytes(map(int, line[len(MARKER):].split(","))) for line in result.stdout.splitlines()
                  if line.startswith(MARKER)]
        if result.returncode or len(matrix) != 32 or any(len(group) != rows * columns * 16 for group in matrix):
            raise RuntimeError(result.stdout[-2400:] + result.stderr)
    return {
        "upstream_commit": REVISION,
        "upstream_executable_sha256": metadata["binary_sha256"],
        "start_lua_sha256": digest(start_script),
        "groups": [hashlib.sha256(group).hexdigest() for group in matrix],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    fixture = json.loads((HERE / "roster-navigation.json").read_bytes())
    result = run(args.build.resolve(), args.source.resolve(), fixture)
    args.output.write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
