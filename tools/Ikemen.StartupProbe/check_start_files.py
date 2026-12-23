"""Compare desktop startup flags and filesystem side effects with a running pinned Ikemen GO."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
SCRIPT = """
local all = getCommandLineFlags()
local f = assert(io.open("probe37-paths.txt", "w"))
f:write(assert(all["-stats"]), "\\n", assert(getCommandLineValue("-stats")), "\\n")
f:close()
"""
CASES = (
    ("fresh", False, None, False),
    ("dump", True, None, False),
    ("custom-existing", True, "probe37/player-stats.json", True),
    ("debug-file", True, None, False),
)


def state(game, stats):
    debug = game / "debug"
    return {
        "stats": (game / stats).read_text(), "default_stats_exists": (game / "save/stats.json").is_file(),
        "debug": "directory" if debug.is_dir() else debug.read_text() if debug.is_file() else "absent",
        "debug_mode": oct(debug.stat().st_mode & 0o7777) if debug.is_dir() and os.name == "posix" else None,
        "save_logs": (game / "save/logs").is_dir(), "save_replays": (game / "save/replays").is_dir(),
    }


def compare_missing_script(build, program, dotnet, godot):
    """A failed bootstrap must return from the real process before it starts a match."""
    results = {}
    version = subprocess.check_output([godot, "--version"], text=True).strip() if godot else None
    if godot:
        subprocess.run([dotnet, "build", str(ROOT / "samples/InputInspector/InputInspector.csproj"), "--nologo"],
                       capture_output=True, check=True)
        subprocess.run([godot, "--headless", "--editor", "--path", str(ROOT / "samples/InputInspector"), "--import"],
                       capture_output=True, check=True, timeout=60)
    with tempfile.TemporaryDirectory(prefix="ikemen-missing-script-") as directory:
        for engine in ("go", "csharp", "godot") if godot else ("go", "csharp"):
            game = Path(directory) / engine
            shutil.copytree(HERE / "fixture", game)
            cfg = game / "probe37/config.ini"
            cfg.write_text(cfg.read_text().replace("System = probe37/read.lua", "System = probe37/missing-system.lua"))
            flags = ["-config", "probe37/config.ini"]
            cmd = {"go": [str(build / "reference_ikemen"), *flags],
                   "csharp": [dotnet, str(program), str(game), "--persist", *flags],
                   "godot": [godot, "--headless", "--path", str(ROOT / "samples/InputInspector"),
                             "--", "--ikemen-root", str(game), *flags]}[engine]
            child = subprocess.run(cmd, cwd=game, text=True, capture_output=True, timeout=15)
            results[engine] = {"exit_code": child.returncode,
                               "missing_script_reported": "missing-system.lua" in child.stdout + child.stderr}
            if results[engine] != {"exit_code": 2, "missing_script_reported": True}:
                raise ValueError(f"{engine} missing system script: {results[engine]}")
    return {"hosts": results, "godot": version}


def compare(build, dotnet, godot):
    program = ROOT / "tools/Ikemen.StartupProbe/bin/Release/net8.0/Ikemen.StartupProbe.dll"
    subprocess.run([dotnet, "build", str(HERE), "-c", "Release", "--nologo"], check=True, capture_output=True)
    report = {"go": json.loads((build / "build.json").read_bytes()), "cases": {}}
    report["missing_script"] = compare_missing_script(build, program, dotnet, godot)
    with tempfile.TemporaryDirectory(prefix="ikemen-start-files-") as directory:
        for name, dump, custom, exists in CASES:
            flags = ["-config", "probe37/config.ini"] + (["-stats", custom] if custom else [])
            stats = custom or "save/stats.json"
            observed = {}
            for engine in ("go", "csharp"):
                game = Path(directory) / name / engine
                game.mkdir(parents=True)
                if engine == "go":
                    for resource in ("data", "external", "font"):
                        shutil.copytree(build / resource, game / resource)
                shutil.copytree(HERE / "fixture", game, dirs_exist_ok=True)
                (game / "probe37/read.lua").write_text(SCRIPT)
                with (game / "probe37/config.ini").open("a") as out:
                    out.write(f"\n[Debug]\nDumpLuaTables = {int(dump)}\n")
                if exists:
                    (game / stats).write_text('{"wins":9}\n')
                if name == "debug-file":
                    (game / "debug").write_text("preserved")
                command = [str(build / "reference_ikemen"), *flags] if engine == "go" else [dotnet, str(program), str(game), "--persist", *flags]
                child = subprocess.run(command, cwd=game, capture_output=True, text=True, timeout=25)
                if child.returncode:
                    raise RuntimeError(f"{name}/{engine}: {child.stdout[-750:]} {child.stderr[-750:]}")
                values = state(game, stats)
                if engine == "go":
                    values["stats_flag"], values["stats_path"] = (game / "probe37-paths.txt").read_text().splitlines()
                else:
                    plan = json.loads(child.stdout)
                    values["stats_flag"] = plan["flags"].get("-stats")
                    values["stats_path"] = plan["stats_path"]
                observed[engine] = values
            if observed["go"] != observed["csharp"]:
                raise ValueError(f"{name}: {observed}")
            report["cases"][name] = {"flags": flags, "observed": observed}
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--godot", help="Run the normal Godot desktop entry on a missing system script")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    report = compare(args.build.resolve(), args.dotnet, args.godot)
    args.output.write_text(json.dumps(report, indent=2) + "\n")
    print("Matched four original startup flag and filesystem observations.")
