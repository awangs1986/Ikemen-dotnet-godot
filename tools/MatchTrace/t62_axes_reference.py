"""Exercise stock KFM Z Axis analog paths through the real Go replay decoder."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import math
import os
from pathlib import Path, PurePosixPath
import shutil
import struct
import subprocess
from zipfile import ZipFile

from t62_paired_reference import compare, sha

FIGHTER = "chars/kfm_zaxis/kfm_zaxis.def"
SEED = 783
FIRST_TICK = 207
FRAME = struct.Struct("<h6b")
WIRE_BYTES = 8 * FRAME.size
ROOTS = {"chars", "data", "external", "font", "sound", "stages", "video"}
# Official EO sectors, light/middle/heavy; 5 and 6 are super sectors.
ENTRY = ((1000, 1010, 1020), (1100, 1110, 1120), (1200, 1210, 1220),
         (1050, 1060, 1070), (1400, 1410, 1420), (0, 0, 3000), (0, 0, 3050))


def make_case(group, sector):
    left = group == "depth"
    if left:
        periods = [(245, 6, (0, -96, 0, 0, 0, 0)), (345, 6, (0, 96, 0, 0, 0, 0))]
        return "stages/stageZ.def", 435, [], periods, []
    level = {"light": 0, "middle": 1, "heavy": 2, "super": 2, "short": 1}[group]
    count = {"heavy": 6, "super": 17}.get(group, 0)
    start = FIRST_TICK + 18
    cast = start + count * 56 + 30
    # Samples within their sector, not on a floating point or deadband boundary.
    angle = 2 * math.pi * (sector + 0.4) / 7
    radius = {"light": 37, "middle": 64, "heavy": 120, "super": 120, "short": 120}[group]
    axes = (0, 0, round(radius * math.cos(angle)), round(radius * math.sin(angle)), 0, 0)
    digital = [(start + i*56 + j, mask) for i in range(count)
               for j, mask in enumerate((2, 6, 4, 260))]
    return "stages/kfm.def", cast + 175, digital, [(cast, 7, axes)], [(cast, ENTRY[sector][level])]


def write_replay(path, stop, digital, periods):
    metadata = b'{"format_version":2,"sync_version":1}'
    prefix = b"IKRPLCFG" + struct.pack("<HI", 2, len(metadata)) + metadata
    prefix += b"IKRPLSYN" + struct.pack("<ii", SEED, 0)
    buttons = dict(digital)
    axes = {i: sample for start, length, sample in periods for i in range(start, start+length)}
    with path.open("wb") as f:
        f.write(prefix)
        for tick in range(0, stop + 30):
            f.write(FRAME.pack(buttons.get(tick, 0), *axes.get(tick, (0,)*6)))
            f.write(bytes(WIRE_BYTES - FRAME.size))
    return len(prefix)


def bound_axes(path, trace, first_wire_byte, expected_count):
    original = json.loads(trace.read_bytes())
    rows = [r for r in original["observations"] if (r["domain"], r["phase"]) == ("battle", "analog-input")]
    inputs = [r for r in original["observations"] if (r["domain"], r["phase"]) == ("battle", "input")]
    if original["completion"] != "complete" or len(rows) != expected_count or len(inputs) != expected_count:
        raise ValueError("Partial Go analogue/input capture")
    wire = path.read_bytes()
    tape = {"schema": 1, "seed": SEED, "inputs": [], "analog": []}
    for index, (a, b) in enumerate(zip(rows, inputs, strict=True)):
        sample = a["values"]
        offset = sample["replay_frame_offset"]
        if (offset != first_wire_byte + WIRE_BYTES * (FIRST_TICK + index) or
                sample["engine_tick"] != FIRST_TICK + index or a["tick"] != index or b["tick"] != index):
            raise ValueError(f"Unbound original replay frame {index}: {sample}")
        slots = [FRAME.unpack_from(wire, offset+slot*FRAME.size) for slot in range(2)]
        expected_buttons, expected_axes = [s[0] for s in slots], [list(s[1:]) for s in slots]
        if b["values"]["input"] != expected_buttons or sample["players"] != expected_axes:
            raise ValueError(f"Original changed or did not consume wire sample {index}")
        tape["inputs"].append(expected_buttons)
        tape["analog"].append(expected_axes)
    return tape, original


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("archive", "lock", "config", "observer", "runtime-lib", "dotnet", "matchtrace", "output"):
        parser.add_argument("--"+arg, type=lambda v: Path(v).resolve(), required=True)
    parser.add_argument("--groups", default="light,middle,heavy,short,super,depth")
    a = parser.parse_args()
    digest = sha(a.archive)
    if digest != json.loads(a.lock.read_bytes())["archives"]["windows-x64"]["sha256"]:
        raise ValueError("Unexpected stock archive")
    a.output.mkdir()
    stock = a.output/"stock"
    stock.mkdir()
    expected = {}
    with ZipFile(a.archive) as z:
        for member in z.infolist():
            name = PurePosixPath(member.filename)
            if member.is_dir() or not name.parts or name.parts[0] not in ROOTS:
                continue
            if name.is_absolute() or ".." in name.parts or name in expected:
                raise ValueError(f"Invalid stock archive entry {name}")
            z.extract(member, stock)
            expected[name] = sha(stock/name)
            (stock/name).chmod(0o444)
    jobs = []
    for group in a.groups.split(","):
        zones = {"light":range(5), "middle":range(5), "heavy":range(5), "short":range(1),
                 "super":range(5,7), "depth":range(1)}[group]
        jobs += [(group, sector) for sector in zones]

    def case(job):
        group, sector = job
        name = f"{group}-{sector}"
        p = a.output/name
        p.mkdir()
        game = p/"game"
        shutil.copytree(stock, game, copy_function=os.link)
        custom = game/"reference"
        custom.mkdir()
        stage, stop, digital, periods, casts = make_case(group, sector)
        replay = custom/"axes.replay"
        marker = write_replay(replay, stop, digital, periods)
        original_ini = a.config.read_text(encoding="utf-8-sig")
        import re
        go_ini = re.sub(r"(?im)^System\s*=.*$", "System = reference/match.lua", original_ini)
        go_ini = re.sub(r"(?im)^FirstRun\s*=.*$", "FirstRun = 0", go_ini)
        go_ini = re.sub(r"(?im)^VSync\s*=.*$", "VSync = 0", go_ini)
        (custom/"settings.ini").write_text(go_ini)
        shutil.copyfile(a.config, game/"stock-config.ini")
        (custom/"match.lua").write_text(
            'function menuReset() end\nfunction loop() end\n'
            'loadMotif("data/ikemen1/system.def")\nloadFightScreen("data/fight.def")\n'
            'setGameMode("quickvs")\nsetMatchNo(1)\nsetRoundTime(99*60)\n'
            'assert(addChar("kfm_zaxis/kfm_zaxis.def"))\n'
            f'assert(addStage("{stage}") ~= 0)\n'
            'for p=1,2 do setTeamMode(p,0,1); assert(selectChar(p,0,1) ~= 0); '
            'setCom(p,0); remapInput(p,p) end\n'
            'selectStage(1)\nloadStart("pausemenu=false")\n'
            'assert(enterReplay("reference/axes.replay"),getSessionWarning())\ngame()\n')
        scenario = p/"go-scenario.json"
        scenario.write_text(json.dumps({"schema":1, "id":"t62-eo-"+name, "entry":"engine", "seed":SEED, "input":[],
                           "limits":{"battle":stop-FIRST_TICK,"ui":0}, "observe_analog_input":True, "prevent_frame_skip":True})+"\n")
        for directory in ("home","cache"):
            (p/directory).mkdir()
        env = dict(os.environ, HOME=str(p/"home"), XDG_CACHE_HOME=str(p/"cache"),
                   SDL_VIDEODRIVER="offscreen", SDL_AUDIODRIVER="dummy", LIBGL_ALWAYS_SOFTWARE="1", LP_NUM_THREADS="2",
                   LD_LIBRARY_PATH=str(a.runtime_lib), IKEMEN_HEADLESS_SCENARIO=str(scenario),
                   IKEMEN_HEADLESS_OUTPUT=str(p/"go.json"))
        with (p/"go.log").open("wb") as log:
            subprocess.run([a.observer,"-windowed","-nojoy","-config","reference/settings.ini"],
                           cwd=game,env=env,stdout=log,stderr=subprocess.STDOUT,timeout=120,check=True)
        tape, original = bound_axes(replay,p/"go.json",marker,stop-FIRST_TICK)
        (p/"input.json").write_text(json.dumps(tape)+"\n")
        (p/"scenario.json").write_text(json.dumps({"seed":SEED,"limits":{"battle":stop-FIRST_TICK},
                               "input":[{"domain":"battle","tick":i,"players":b} for i,b in enumerate(tape["inputs"]) if b!=[0,0]]})+"\n")
        with (p/"candidate.log").open("wb") as log:
            subprocess.run([a.dotnet,a.matchtrace,"--root",game,"--p1",FIGHTER,"--p2",FIGHTER,
                           "--stage",stage,"--fight","data/fight.def","--config","stock-config.ini","--input",p/"input.json",
                           "--output",p/"candidate-trace.json","--details",p/"candidate.json"],stdout=log,
                           stderr=subprocess.STDOUT,timeout=60,check=True)
        contacts = [(r["values"]["engine_tick"] if "engine_tick" in r["values"] else r["tick"]+FIRST_TICK, h["guarded"])
                    for r in original["observations"] if r["phase"]=="collision" for h in r["values"]["resolved_contacts"]]
        result = compare(name,p,(contacts,[]))
        port = json.loads((p/"candidate.json").read_bytes())
        for i,row in enumerate(port):
            for slot in (1,2):
                axes = row["input"].get(f"analog{slot}", {})
                if [axes.get(k, 0) for k in ("left_x","left_y","right_x","right_y","left_trigger","right_trigger")] != tape["analog"][i][slot-1]:
                    raise ValueError(f"Candidate analog axes do not match verified wire sample {name}:{i}")
        original_players = {r["values"]["engine_tick"]:r["values"]["players"][0] for r in original["observations"] if r["phase"]=="end"}
        for t,state in casts:
            result["intended_move"] = state
            result["observed_move_tick"] = next((i for i in range(t,t+16) if original_players[i]["state"]==state),None)
            if result["observed_move_tick"] is None:
                result["failure"] = f"Reference EO sector did not enter intended move {state}"
        if group=="depth":
            pos = original_players
            result["depth_movements"] = [pos[start+length-1]["position"][2]-pos[start-1]["position"][2] for start,length,_ in periods]
            if not(result["depth_movements"][0] < 0 < result["depth_movements"][1]):
                result["failure"] = "Reference depth did not move in both directions"
        result["replay_sha256"] = sha(replay)
        print(name, result.get("first_difference") or result.get("failure") or "PASS", flush=True)
        return result

    with ThreadPoolExecutor(max_workers=4) as pool:
        results = list(pool.map(case,jobs))
    for name, digest_before in expected.items():
        if sha(stock/name) != digest_before:
            raise ValueError(f"Stock files modified: {name}")
    result = {"scope":"synthetic native GO replay vs current candidate analog tape; both consume exact axes; no physical controller or replay-select flow",
              "stock_zip_sha256":digest, "stock_files":len(expected), "observer_sha256":sha(a.observer),
              "core_sha256":sha(a.matchtrace.with_name("Ikemen.Core.dll")), "matchtrace_sha256":sha(a.matchtrace), "cases":results}
    (a.output/"receipt.json").write_text(json.dumps(result,indent=2)+"\n")
    return int(any(r.get("failure") or r.get("first_difference") for r in results))


if __name__ == "__main__":
    raise SystemExit(main())
