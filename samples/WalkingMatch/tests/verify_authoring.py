"""Use a disposable real editor to move the cancel window, then play the saved Resource on the original Go cases."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[3]
SPEC = importlib.util.spec_from_file_location("authored_cancel_verifier", ROOT / "tools/ikemen-reference/cancels/verify.py")
oracle = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(oracle)


def run(command, env=None, timeout=100):
    result = subprocess.run([str(v) for v in command], capture_output=True, text=True, env=env, timeout=timeout)
    if result.returncode or "ERROR:" in result.stderr:
        raise RuntimeError(f"{command} exit {result.returncode}\n{result.stdout[-1400:]}\n{result.stderr[-2200:]}")
    return result.stdout


def sha(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def verify(godot, dotnet, out, headless_inspector=False, check_skeletal=False):
    out.mkdir(parents=True)
    valid = ["normal-only", "hit-8", "hit-9", "hit-10", "hit-11", "mirror-first", "blocked-first", "miss-first", "second-player"]
    edited = ["shifted-no-input", "delayed-early", "delayed-first", "delayed-last", "delayed-late"]
    references = oracle.read_reference()
    results = {"godot": run([godot, "--version"]).strip(), "upstream_commit": "81c6da71d689625e20db79586815b695da00dd6d", "cases": {}}
    with tempfile.TemporaryDirectory(prefix="ikemen-author-editor-") as directory:
        temp = Path(directory)
        env = {**os.environ, "XDG_CONFIG_HOME": str(temp / "editor-config"), "XDG_CACHE_HOME": str(temp / "editor-cache"),
               "IKEMEN_AUTHOR_INSPECTOR_PNG": "" if headless_inspector else str(out / "inspector.png"), "LIBGL_ALWAYS_SOFTWARE": "1"}
        for part in ("samples/WalkingMatch", "samples/Shared", "src/Ikemen.Core", "src/Ikemen.Godot", "tools/ikemen-reference"):
            shutil.copytree(ROOT / part, temp / part, ignore=shutil.ignore_patterns("bin", "obj", ".godot", "__pycache__"))
        project = temp / "samples/WalkingMatch"
        if check_skeletal:
            extension = Path("extensions/Ikemen.Skeletal3D")
            shutil.copytree(ROOT / extension, temp / extension, ignore=shutil.ignore_patterns("bin", "obj"))
            art = project / "art"
            art.mkdir()
            for asset in ("RobotExpressive.glb", "RobotExpressive.glb.import"):
                shutil.copyfile(ROOT / "samples/SkeletalStage/art" / asset, art / asset)
            csproj = project / "WalkingMatch.csproj"
            csproj.write_text(csproj.read_text().replace("</Project>", """  <PropertyGroup>
    <DefineConstants>$(DefineConstants);AUTHORED_SKELETAL_PROBE</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../extensions/Ikemen.Skeletal3D/Ikemen.Skeletal3D.csproj" />
  </ItemGroup>
</Project>"""))
            results["skeletal"] = {"model_sha256": sha(art / "RobotExpressive.glb"), "cases": {}}
        run([dotnet, "build", project / "WalkingMatch.csproj", "--disable-build-servers", "-m:1",
             "-p:UseSharedCompilation=false", "-p:NuGetAudit=false"], env)
        run([godot, "--headless", "--editor", "--path", project, "--import"], env)
        # Only this disposable editor loads the UI probe.
        addon = project / "addons/inspect_test"
        addon.mkdir()
        for name in ("plugin.cfg", "probe.gd"):
            shutil.copyfile(project / "tests/inspector_fixture" / name, addon / name)
        with (project / "project.godot").open("a") as settings:
            settings.write('\n[editor_plugins]\nenabled=PackedStringArray("res://addons/inspect_test/plugin.cfg")\n')
        source = project / "authoring/HitConfirmMoves.tres"
        before = sha(source)
        display = ["--headless"] if headless_inspector else ["--single-window"]
        log = run([godot, *display, "--editor", "--max-fps", "60", "--quit-after", "1200", "--path", project], env, timeout=65)
        if not headless_inspector and not (out / "inspector.png").is_file():
            raise ValueError("The windowed Inspector did not capture a screenshot.")
        if headless_inspector:
            results["editor_mode"] = "headless-inspector-no-screenshot"
        if "INSPECTOR_EDIT state=200 property=CancelWindow before=2,4 after=4,5" not in log or sha(source) != before:
            raise ValueError(f"The Inspector did not save the window edit while preserving the source.\n{log[-1600:]}")
        changed = project / "authoring/EditedMoves.tres"
        shutil.copyfile(changed, out / "EditedMoves.tres")
        results["inspector"] = {"property": "Moves[200].CancelWindow", "before": [2, 4], "after": [4, 5],
                                "original_sha256": before, "edited_sha256": sha(changed)}
        default_scene = project / "authoring/MoveWorkshop.tscn"
        (project / "authoring/EditedWorkshop.tscn").write_text(default_scene.read_text().replace("HitConfirmMoves.tres", "EditedMoves.tres"))
        validation = run([godot, "--headless", "--path", project, "res://tests/WorkshopValidationCheck.tscn"], env)
        if "AUTHORING_VALIDATION_OK" not in validation:
            raise ValueError("Missing resource recovery verification.")
        for name in valid + edited:
            case = oracle.cases.BY_NAME[name]
            game = temp / ("input-" + name)
            # The legacy template keeps the original 2..4 window in the edited runs.
            oracle.cases.prepare(game, case if name in valid else oracle.cases.BY_NAME["normal-only"])
            snapshot = {p: sha(p) for p in game.rglob("*") if p.is_file()}
            tape = temp / "input.json"
            tape.write_text(json.dumps(references[name]["tape"]))
            trace, details = temp / "trace.json", temp / "details.json"
            scene = "MoveWorkshop" if name in valid else "EditedWorkshop"
            log = run([godot, "--headless", "--fixed-fps", "120", "--path", project, f"res://authoring/{scene}.tscn", "--",
                       "--root", game, "--input", tape, "--trace", trace, "--details", details], env)
            if "AUTHORED_FIGHTERS 2" not in log:
                raise ValueError(f"{name} did not use both authored definitions.")
            rows = [oracle.observed(row, d) for row, d in zip(oracle.hits.read(trace)["frames"], oracle.hits.read(details), strict=True)]
            oracle.hits.compare(references[name]["frames"], rows, name)
            if snapshot != {p: sha(p) for p in game.rglob("*") if p.is_file()}:
                raise ValueError(f"{name} changed the original package")
            results["cases"][name] = oracle.metrics(case, rows)
            if check_skeletal:
                base_outputs = (sha(trace), sha(details))
                scene_with_model = project / "authoring/SkeletalProbe.tscn"
                scene_with_model.write_text((project / f"authoring/{scene}.tscn").read_text().replace(
                    "res://authoring/MoveWorkshop.cs", "res://tests/AuthoredPresentationProbe.cs"))
                trace.unlink()
                details.unlink()
                model_log = run([godot, "--headless", "--fixed-fps", "120", "--path", project,
                                 "res://authoring/SkeletalProbe.tscn", "--", "--root", game, "--input", tape,
                                 "--trace", trace, "--details", details], env)
                posed = [int(line.split()[-1]) for line in model_log.splitlines()
                         if line.startswith("AUTHORED_SKELETAL_FRAME ")]
                if posed != [row["frame"] for row in rows] or (sha(trace), sha(details)) != base_outputs:
                    raise ValueError(f"{name}: model adapter missed frames or changed authoritative battle output")
                if snapshot != {p: sha(p) for p in game.rglob("*") if p.is_file()}:
                    raise ValueError(f"{name}: model run changed the original package")
                results["skeletal"]["cases"][name] = {"presented_frames": len(posed),
                                                       "trace_sha256": base_outputs[0], "details_sha256": base_outputs[1]}
        results["validation"] = ["invalid action", "reversed cancel window", "missing sprite", "corrected hot reload"]
    (out / "checks.json").write_text(json.dumps(results, indent=2) + "\n")
    print(f"{len(results['cases'])} Go matches, saved Inspector edit and invalid-resource recovery")
    if check_skeletal:
        frames = sum(case["presented_frames"] for case in results["skeletal"]["cases"].values())
        print(f"PASS model adapters sampled both slots for {frames} ticks; battle outputs byte-identical to pure sprite cases")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--headless-inspector", action="store_true",
                        help="Exercise actual Inspector controls without a rendering surface or screenshot.")
    parser.add_argument("--check-skeletal", action="store_true",
                        help="Also replay the same cases with the optional model adapter on both slots.")
    args = parser.parse_args()
    verify(args.godot, args.dotnet, args.output.resolve(), args.headless_inspector, args.check_skeletal)
