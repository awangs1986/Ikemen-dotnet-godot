"""Run two fresh Godot projects whose only Ikemen reference is the packaged adapter."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import time
from xml.etree import ElementTree
from zipfile import ZipFile

from check import check_packages

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
ROUND_FIXTURE = ROOT / "tools/ikemen-reference/rounds"
CONTENT = ROOT / "samples/SpriteDuel/content/duel.zip"
TRACES = ("battle.json", "events.json", "rounds.json")
PROFILE = Path("godot/app_userdata")

PROJECT = """<Project Sdk="Godot.NET.Sdk/4.7.2">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ikemen.Godot" Version="{version}" />
  </ItemGroup>
</Project>
"""
SETTINGS = """config_version=5

[application]
config/name="{name}"
run/main_scene="res://Game.tscn"
config/features=PackedStringArray("4.7", "C#", "GL Compatibility")

[display]
window/size/viewport_width=320
window/size/viewport_height=240
window/stretch/mode="canvas_items"

[dotnet]
project/assembly_name="{name}"

[physics]
common/physics_ticks_per_second=60

[rendering]
renderer/rendering_method="gl_compatibility"
renderer/rendering_method.windows="gl_compatibility"
environment/defaults/default_clear_color=Color({color}, 1)
"""
WINDOWS = """[preset.0]
name="Windows Desktop"
platform="Windows Desktop"
runnable=true
export_filter="all_resources"
include_filter=""
exclude_filter=""

[preset.0.options]
binary_format/architecture="x86_64"
binary_format/embed_pck=true
application/modify_resources=false
"""


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(command, log, cwd, environment):
    with log.open("w", encoding="utf-8") as output:
        subprocess.run(command, stdout=output, stderr=subprocess.STDOUT, cwd=cwd, env=environment,
                       check=True, timeout=150)


def nuget_config(project, feed, godot, cache):
    config = ElementTree.Element("configuration")
    sources = ElementTree.SubElement(config, "packageSources")
    ElementTree.SubElement(sources, "clear")
    mapping = ElementTree.SubElement(config, "packageSourceMapping")
    for name, path, patterns in (
        ("Ikemen", feed, ["Ikemen.*"]),
        ("Godot", godot.parent / "GodotSharp/Tools/nupkgs", ["Godot.*", "GodotSharp*"]),
        ("SdkPackages", cache, ["*"]),
        ("nuget.org", "https://api.nuget.org/v3/index.json", ["*"]),
    ):
        ElementTree.SubElement(sources, "add", {"key": name, "value": str(path)})
        source = ElementTree.SubElement(mapping, "packageSource", {"key": name})
        for pattern in patterns:
            ElementTree.SubElement(source, "package", {"pattern": pattern})
    ElementTree.ElementTree(config).write(project / "NuGet.Config", encoding="utf-8", xml_declaration=True)


def prepare(output, role, version, feed, godot, cache):
    name = f"Packaged{role.title()}"
    project = output / role / "project"
    source = HERE / "consumer" / role
    shutil.copytree(source, project, ignore=shutil.ignore_patterns("match.json"))
    shutil.copyfile(HERE / "consumer/ConsumerGame.cs", project / "ConsumerGame.cs")
    color = "0.045, 0.10, 0.14" if role == "duel" else "0.18, 0.09, 0.065"
    (project / "project.godot").write_text(SETTINGS.format(name=name, color=color))
    (project / f"{name}.csproj").write_text(PROJECT.format(version=version))
    (project / "export_presets.cfg").write_text(WINDOWS)
    nuget_config(project, feed, godot, cache)
    content = output / role / "content"
    with ZipFile(CONTENT) as archive:
        files = [file for file in archive.namelist() if not file.endswith((".lua", ".luac"))]
        archive.extractall(content, files)
    shutil.copyfile(source / "match.json", content / "reference/match.json")
    if role == "sprint":
        config = content / "reference/config.ini"
        config.write_text(config.read_text().replace("reference/match.lua", "game/sprint"))
    return name, project, content


def require_same_traces(expected, actual):
    for trace in TRACES:
        if (expected / trace).read_bytes() != (actual / trace).read_bytes():
            raise ValueError(f"{actual}: {trace} differs from {expected}")


def check_content_isolation(output, godot, tape, environment, proof):
    proof.mkdir()
    # Switch Sprint's selected stage using only its game-owned match resource.
    original_content = output / "sprint/content"
    modified = proof / "sprint-content"
    shutil.copytree(original_content, modified)
    selection = Path("reference/match.json")
    settings = json.loads((modified / selection).read_bytes())
    original_stage = settings["stage"]
    selected_stage = "stages/robot-duel.def"
    settings["stage"] = selected_stage
    (modified / selection).write_text(json.dumps(settings, indent=2) + "\n")
    stage_hashes = {stage: digest(original_content / stage) for stage in (original_stage, selected_stage)}
    if any(digest(modified / stage) != sha for stage, sha in stage_hashes.items()):
        raise ValueError("Selecting the other stage must keep both DEF files intact")
    profile_root = proof / "profile"
    shutil.copytree(output / "profile" / PROFILE, profile_root / PROFILE)
    isolated_environment = dict(environment, XDG_DATA_HOME=str(profile_root))

    duel_saved = profile_root / PROFILE / "PackagedDuel/match.json"
    duel_config = output / "duel/content/reference/config.ini"
    original_recording = duel_saved.read_bytes()
    original = {"config": digest(duel_config), "recording": hashlib.sha256(original_recording).hexdigest()}

    def record(role, content, result):
        project = output / role / "project"
        command = [godot, "--headless", "--path", project, "--fixed-fps", "60", "--", content,
                   "record", tape, proof / result]
        run(command, proof / f"{result}.log", project, isolated_environment)

    record("sprint", modified, "sprint-replacement")
    if not duel_saved.is_file() or duel_saved.read_bytes() != original_recording:
        raise ValueError("Sprint changed the Duel recording before Duel re-recorded")
    record("duel", output / "duel/content", "duel-after-replacement")

    def spawn(trace):
        frame = json.loads(trace.read_bytes())["frames"][0]
        return [player["position"][0] for player in frame["players"]]

    before = spawn(output / "sprint/recorded/battle.json")
    after = spawn(proof / "sprint-replacement/battle.json")
    if before != [-18, 18] or after != [-52, 52]:
        raise ValueError(f"Sprint's replacement stage must move the initial spawns from ±18 to ±52: {before} → {after}")
    saved_sprint = json.loads((profile_root / PROFILE / "PackagedSprint/match.json").read_bytes())
    if saved_sprint["match"]["stage"] != selected_stage:
        raise ValueError("The fresh Sprint recording did not select the configured stage path")
    replacement_rounds = json.loads((proof / "sprint-replacement/rounds.json").read_bytes())
    if not replacement_rounds[-1]["match_over"]:
        raise ValueError("Sprint did not settle on the replacement stage")
    require_same_traces(output / "duel/recorded", proof / "duel-after-replacement")
    if original != {"config": digest(duel_config), "recording": digest(duel_saved)}:
        raise ValueError("Sprint's stage replacement changed the Duel configuration or recording")
    return {
        "changed_file": selection.as_posix(),
        "selected_stage": [original_stage, selected_stage],
        "unchanged_stage_sha256": stage_hashes,
        "sprint_spawn_x": [before, after],
        "sprint_frames": len(replacement_rounds),
        "duel_unchanged": original | {trace: digest(proof / "duel-after-replacement" / trace) for trace in TRACES},
    }


def check_match_isolation(output, proof, feed, version, dotnet, godot, cache, environment):
    proof.mkdir()
    project = proof / "project"
    project.mkdir()
    (project / "IsolateMatches.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ikemen.Core" Version="{version}" />
  </ItemGroup>
</Project>
""")
    shutil.copyfile(HERE / "IsolateMatches.cs", project / "Program.cs")
    nuget_config(project, feed, godot, cache)
    recording = output / "profile" / PROFILE / "PackagedDuel/match.json"
    run([dotnet, "run", "--project", "IsolateMatches.csproj", "-p:NuGetAudit=false", "--",
         output / "duel/content", recording, proof], proof / "match.log", project, environment)
    package_dll = "lib/net8.0/Ikemen.Core.dll"
    with ZipFile(feed / f"Ikemen.Core.{version}.nupkg") as archive:
        if (project / "bin/Debug/net8.0/Ikemen.Core.dll").read_bytes() != archive.read(package_dll):
            raise ValueError("The in-process check used a different Ikemen.Core assembly")
    require_same_traces(output / "duel/replayed", proof)
    return json.loads((proof / "state.json").read_bytes()) | {
        trace: digest(proof / trace) for trace in TRACES
    }


def check_extended_tape(output, godot, tape, environment):
    proof = output / "extended-tape"
    proof.mkdir()
    inputs = json.loads(tape.read_bytes())
    inputs["analog"] = [[[0] * 6, [0] * 6] for _ in inputs["inputs"]]
    inputs["analog"][40] = [[-128, 31, 0, 127, 0, 32], [45, -79, 64, 0, 20, 1]]
    inputs["round_skip"] = [index == 0 for index in range(len(inputs["inputs"]))]
    extended = proof / "input.json"
    extended.write_text(json.dumps(inputs))

    project = output / "sprint/project"
    content = output / "sprint/content"
    profile = proof / "profile"
    isolated_environment = dict(environment, XDG_DATA_HOME=str(profile))
    command = [godot, "--headless", "--path", project, "--fixed-fps", "60", "--", content]
    run([*command, "record", extended, proof / "recorded"], proof / "record.log", project, isolated_environment)
    recording = profile / PROFILE / "PackagedSprint/match.json"
    saved = json.loads(recording.read_bytes())
    count = len(saved["inputs"])
    for field in ("inputs", "analog", "round_skip"):
        if saved.get(field) != inputs[field][:count]:
            raise ValueError(f"The extended tape did not preserve {field}")
    before = digest(recording)
    run([*command, "replay", proof / "replayed"], proof / "replay.log", project, isolated_environment)
    require_same_traces(proof / "recorded", proof / "replayed")
    if digest(recording) != before:
        raise ValueError("Playing the extended tape rewrote its recording")
    return {"frames": count, "axes_at_40": saved["analog"][40], "round_skip_at_0": saved["round_skip"][0]}


def check_live_keyboard(output, godot, environment, proof):
    sys.path.insert(0, str(ROOT / "tools/ikemen-reference"))
    from x11_keyboard import Keyboard, owned_window

    proof.mkdir()
    project = output / "sprint/project"
    content = proof / "content"
    shutil.copytree(output / "sprint/content", content)
    with (content / "reference/config.ini").open("a", encoding="utf-8") as config:
        config.write("\n[Keys_P1]\nright = v\n")

    profile = proof / "profile"
    recording = profile / PROFILE / "PackagedSprint/match.json"
    isolated_environment = dict(environment, XDG_DATA_HOME=str(profile))
    log = proof / "live-keyboard.log"
    keyboard = Keyboard()
    with log.open("w", encoding="utf-8") as stream:
        command = [godot, "--path", project, "--max-fps", "60", "--quit-after", "540", "--", content]
        with subprocess.Popen(command, cwd=project, env=isolated_environment, stdout=stream,
                              stderr=subprocess.STDOUT) as process:
            try:
                keyboard.focus(owned_window(process, "PackagedSprint"))
                deadline = time.monotonic() + 10
                while "Loaded game/sprint:" not in log.read_text() and process.poll() is None:
                    if time.monotonic() >= deadline:
                        raise ValueError("Sprint did not mount its live match")
                    time.sleep(.05)
                time.sleep(.35)
                keyboard.key("v", True)
                time.sleep(.48)
                keyboard.key("v", False)
                for _ in range(6):
                    keyboard.key("c", True)
                    time.sleep(.065)
                    keyboard.key("c", False)
                    time.sleep(.17)
                process.wait(timeout=22)
            finally:
                keyboard.close()
                if process.poll() is None:
                    process.terminate()
                    process.wait(timeout=10)

    text = log.read_text()
    if process.returncode or not recording.exists() or "ERROR:" in text:
        raise ValueError(f"Sprint did not finish live keyboard play: {text}")
    saved = json.loads(recording.read_bytes())
    right = [index for index, (p1, _) in enumerate(saved["inputs"]) if p1 & 8]
    if len(right) < 3:
        raise ValueError("The live desktop profile did not map the physical V key to P1 Right")
    return {"profile": "Keys_P1.right = v", "right_frames": right, "recorded_frames": len(saved["inputs"])}


def check_frozen_draw(proof):
    snapshot = proof / "frozen-draw.json"
    if not snapshot.is_file():
        raise ValueError("The consumer did not present an audible frozen frame twice")
    state = json.loads(snapshot.read_bytes())
    if state["draws"] != 2 or state["before"] != state["after"] or not state["before"]["soundEvents"]:
        raise ValueError(f"The frozen frame changed state or did not contain an audible event: {state}")
    first = proof / "frozen-first.png"
    second = proof / "frozen-second.png"
    if first.read_bytes() != second.read_bytes():
        raise ValueError("Frozen frame produced different sprite or HUD pixels on redraw")
    return state["before"] | {"draws": state["draws"], "image_sha256": digest(first)}


def verify(output, godot, feed, version, dotnet, export_windows, window, cache):
    packages = check_packages(feed, version)
    output.mkdir(parents=True)
    environment = dict(os.environ, NUGET_PACKAGES=str(output / "nuget"), XDG_DATA_HOME=str(output / "profile"))
    if "XDG_DATA_HOME" in os.environ:
        # Godot imports the project's managed scripts through the installed export templates.
        templates = Path(os.environ["XDG_DATA_HOME"]) / "godot/export_templates"
        if templates.is_dir():
            target = output / "profile/godot/export_templates"
            target.parent.mkdir(parents=True)
            target.symlink_to(templates.absolute(), target_is_directory=True)
    export_requires_window = [] if window else ["--headless"]
    tape = ROUND_FIXTURE / "keyboard.json"
    inputs = json.loads(tape.read_bytes())["inputs"]
    summaries = {}
    for role, render_rate in (("duel", "120"), ("sprint", "30")):
        name, project, content = prepare(output, role, version, feed, godot, cache)
        proof = output / role
        run([dotnet, "new", "sln", "-n", name], proof / "solution.log", project, environment)
        run([dotnet, "sln", f"{name}.sln", "add", f"{name}.csproj"], proof / "solution-add.log", project, environment)
        run([dotnet, "build", f"{name}.csproj", "-nologo", "-p:NuGetAudit=false"], proof / "build.log",
            project, environment)
        assets = json.loads((project / ".godot/mono/temp/obj/project.assets.json").read_bytes())
        packaged = {item: details["type"] for item, details in assets["libraries"].items() if item.startswith("Ikemen.")}
        if packaged != {f"Ikemen.Core/{version}": "package", f"Ikemen.Godot/{version}": "package"}:
            raise ValueError(f"{role} restored these unexpected Ikemen dependencies: {packaged}")
        run([godot, "--headless", "--path", project, "--editor", "--import"], proof / "import.log", project, environment)
        command = [godot, *export_requires_window, "--path", project, "--fixed-fps", render_rate, "--", content]
        run([*command, "record", tape, proof / "recorded"], proof / "record.log", project, environment)
        recording = output / "profile/godot/app_userdata" / name / "match.json"
        original_hash = digest(recording)
        run([*command, "replay", proof / "replayed"], proof / "replay.log", project, environment)
        if digest(recording) != original_hash:
            raise ValueError(f"{role} rewrote the saved recording during playback")
        require_same_traces(proof / "recorded", proof / "replayed")
        if window and digest(proof / "recorded/settlement.png") != digest(proof / "replayed/settlement.png"):
            raise ValueError(f"{role} drew a different HUD or sprite frame after playback")
        frozen_draw = check_frozen_draw(proof / "recorded") if window else None
        if window and check_frozen_draw(proof / "replayed") != frozen_draw:
            raise ValueError(f"{role} replay changed the rendered frozen frame")
        saved = json.loads(recording.read_bytes())
        frames = len(saved["inputs"])
        if saved["inputs"] != inputs[:frames]:
            raise ValueError(f"{role} sampled input differs from the action tape")
        rounds = json.loads((proof / "recorded/rounds.json").read_bytes())
        if not rounds[-1]["match_over"]:
            raise ValueError(f"{role} did not settle the match")
        if role == "duel":
            sys.path.insert(0, str(ROUND_FIXTURE))
            from verify import check_rounds, originals
            oracle = originals(ROUND_FIXTURE / "original.jsonl")["keyboard"]
            (proof / "original.json").write_text(json.dumps({"schema": 1, "seed": saved["seed"], "frames": oracle["battle"]}))
            run([sys.executable, ROOT / "tools/ikemen-reference/reference.py", "compare", proof / "original.json",
                 proof / "recorded/battle.json"], proof / "original-comparison.json", project, environment)
            check_rounds(oracle["rounds"], proof / "recorded/rounds.json")
        if export_windows:
            target = proof / "windows-x64"
            target.mkdir()
            runnable = target / f"{name}.exe"
            run([godot, "--headless", "--path", project, "--export-release", "Windows Desktop", runnable],
                proof / "windows-export.log", project, environment)
            for package, filename in packages.items():
                library = f"{package}.dll"
                files = list(target.rglob(library))
                with ZipFile(feed / filename) as archive:
                    expected = archive.read(f"lib/net8.0/{library}")
                if len(files) != 1 or files[0].read_bytes() != expected:
                    raise ValueError(f"{role} export lacks packaged {library}")
            if any(target.rglob("Ikemen.Skeletal3D.dll")):
                raise ValueError(f"{role} export added the optional 3D character extension")
            shutil.copytree(content, target, dirs_exist_ok=True)
        summaries[role] = {"frames": frames, "stage": saved["match"]["stage"], "result": rounds[-1],
                           "recording_sha256": original_hash, "battle_sha256": digest(proof / "recorded/battle.json"),
                           "frozen_draw": frozen_draw}
        print(f"PASS {role}: {frames} sampled input, battle/round/event traces after new process", flush=True)
    stored = sorted(path.parent.name for path in (output / "profile/godot/app_userdata").rglob("match.json"))
    if stored != ["PackagedDuel", "PackagedSprint"] or summaries["duel"]["stage"] == summaries["sprint"]["stage"]:
        raise ValueError("The consumers must use separate save directories and stages")
    if any(output.rglob("Ikemen.Skeletal3D.dll")) or any(output.rglob("*.lua")):
        raise ValueError("The clean consumers include Lua or the optional 3D character extension")
    live_keyboard = check_live_keyboard(output, godot, environment, output / "live-keyboard") if window else None
    extended_tape = check_extended_tape(output, godot, tape, environment)
    content_isolation = check_content_isolation(output, godot, tape, environment, output / "content-isolation")
    match_isolation = check_match_isolation(output, output / "match-isolation", feed, version, dotnet, godot, cache, environment)
    (output / "comparison.json").write_text(json.dumps({
        "platform": platform.system(), "packages": {name: digest(feed / file) for name, file in packages.items()},
        "consumers": summaries, "content_isolation": content_isolation, "match_isolation": match_isolation,
        "extended_tape": extended_tape, "live_keyboard": live_keyboard,
        "windows_exports": export_windows, "window": window,
    }, indent=2) + "\n")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--godot", type=Path, required=True)
    cli.add_argument("--feed", type=Path, required=True)
    cli.add_argument("--output", type=Path, required=True)
    cli.add_argument("--version", default="0.1.0")
    cli.add_argument("--dotnet", default="dotnet")
    cli.add_argument("--cache", type=Path, default=Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages")))
    cli.add_argument("--export-windows", action="store_true")
    cli.add_argument("--window", action="store_true")
    args = cli.parse_args()
    verify(args.output.resolve(), args.godot.resolve(), args.feed.resolve(), args.version, args.dotnet,
           args.export_windows, args.window, args.cache.resolve())
