"""Recompute R25 from locked native captures. Does not start a game."""
from datetime import datetime, timezone
from hashlib import sha256
from pathlib import Path
import json
import os
import re
import shutil
import sys

from consume_matrix import CASES, candidate_arguments, scene, script
from consume_witness import assessment, candidate_rows, cases_parity, need, original_rows

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "evidence"
UPSTREAM = "81c6da71d689625e20db79586815b695da00dd6d"


def load(path, digest):
    need(path.is_file() and path.resolve(strict=True) == path, f"Unavailable or redirected evidence {path}")
    data = path.read_bytes()
    need(sha256(data).hexdigest() == digest, f"Unbound evidence {path}")
    return data


def document(path, digest):
    return json.loads(load(path, digest))


def write(path, data):
    with path.open("x", encoding="utf8", newline="\n") as output:
        json.dump(data, output, indent=2, allow_nan=False)
        output.write("\n")


def source_scope(pins):
    prep = ROOT.parent / "goprep01"
    inventory = document(prep / "source.json", pins["source_manifest"])
    names = ("system.go", "state.go", "fightscreen.go")
    binding = {}
    for name in names:
        rel = f"source/Ikemen-GO-{UPSTREAM}/src/{name}"
        row, = [row for row in inventory if row["path"].replace("\\", "/") == rel]
        lines = load(prep / rel, row["sha256"]).decode("utf-8-sig").splitlines()
        selected = set()
        for index, line in enumerate(lines):
            if re.search(r"\bsaveState\.(?:SaveState|LoadState)\(|^func .*\b(?:SaveState|LoadState)\(|"
                         r"\b(?:s|sys|gs|g)\.fightScreen\b|\b(?:Action|FightScreen)\).*\b(?:reset|step)\(", line):
                selected.update(range(max(0, index - 2), min(len(lines), index + 4)))
        binding[name] = dict(path=rel, sha256=row["sha256"], lines=[[i + 1, lines[i]] for i in sorted(selected)])
    write(OUT / "source.json", binding)


def captured(name, base, report, policy, original):
    row = report["cases"][name]
    off = report["cases"][name + "-off"]
    folder = base / name
    need(row["status"] == off["status"] == "captured", "Missing switched capture")
    process = document(folder / "console.process.json", row["console.process.json"]["sha256"])
    need(process == row["process"] and process["session_id"] == process["exit"] == process["after_exit"]["active"] == 0
         and process["job_closed"] and Path(process["cwd"]) == folder / "game", "Unverified engine process")
    main = load(folder / "trace.json", row["trace_sha256"])
    need(main == load(base / (name + "-off") / "trace.json", off["trace_sha256"]), "Observer alters main trace")
    trace = json.loads(main)
    need(trace["completion"] == "complete" and sum(x["domain"] == "battle" and x["phase"] == "end"
         for x in trace["observations"]) == 22, "Incomplete battle")
    authored = scene(name)
    args = authored["arguments"] if original else candidate_arguments(name)
    need(row["arguments"] == off["arguments"] == args
         and row["initial_sha256"] == off["initial_sha256"] and row["scenario_sha256"] == off["scenario_sha256"],
         "Unexpected scenario identity")
    tape = document(folder / "scenario.json", row["scenario_sha256"])
    need(tape == dict(authored, arguments=args), "Wrong scene inputs")
    if original:
        need(row["scenario_sha256"] == policy["scenario_sha256"], "Unsealed original tape")
        exe = base.parent / "runtime/ikemen-r25consume-cpu.exe"
        need(process["command"] == [str(exe), *args] and process["job_accounting_verified"],
             "Wrong original command")
        sidecar = document(folder / "phases.json", row["phases_sha256"])
        need(sidecar["enabled"] and sidecar["scenario_sha256"] == row["scenario_sha256"], "Unbound original sidecar")
        readings, checkpoints = original_rows(sidecar)
    else:
        exe = base.parent / "runtime/Ikemen.exe"
        need(process["command"] == [str(exe), "--godot", "--headless", "--audio-driver", "Dummy", "--fixed-fps",
                                    "60", "--log-file", str(folder / "godot.log"), "--", *args], "Wrong candidate command")
        sidecar = [json.loads(line) for line in load(folder / "phases.jsonl", row["phases_sha256"]).splitlines()]
        need(sidecar[-1]["phase"] == "closed", "Incomplete candidate sidecar")
        readings, checkpoints = candidate_rows(sidecar), []
    assets = document(folder / "initial-content.json", row["initial_sha256"])
    normalized = {}
    for path, digest in assets.items():
        canonical = path.replace("chars/hit-confirm/robot.def", "chars/reference-walker/reference-walker.def")
        canonical = canonical.replace("chars/hit-confirm/", "chars/reference-walker/")
        expected = (policy["original_match_lua_sha256"] if not original and path == "reference/match.lua"
                    else policy["assets"][canonical])
        need(digest == expected and not (canonical in normalized), "Unexpected fixture digest or duplicate")
        normalized[canonical] = digest
        if path.endswith("/subjects.zss"):
            need(load(folder / "game" / path, digest) == script(name).encode(), "Unbound character input")
    need(set(normalized) == set(policy["assets"]), "Missing fixture paths")
    return readings, checkpoints, dict(pid=process["pid"], trace=row["trace_sha256"], off_trace=off["trace_sha256"],
                                       phases=row["phases_sha256"], input=row["scenario_sha256"])


def main():
    pins = json.loads((ROOT / "approved.json").read_bytes())
    need(sys.platform == "win32" and ROOT == Path.cwd() == Path(os.environ["PI_JOB_ROOT"])
         and ROOT.name == pins["job"] and shutil.disk_usage(ROOT).free >= 40 * 1024**3, "Wrong pairing root")
    OUT.mkdir()
    report = dict(verdict="incomplete", started=datetime.now(timezone.utc).isoformat(), inputs=pins, cases={}, missing={})
    try:
        source_scope(pins)
        root = ROOT.parent
        bases = [root / pins[key + "_job"] / "evidence" for key in ("go", "gd")]
        docs = [document(base / "summary.json", pins[key]) for key, base in zip(("go", "gd"), bases, strict=True)]
        policy = document(root / "r25consumebuild01/fight-policy.json", pins["policy"])
        go, gd = docs
        need(go["build"]["sha256"] == pins["build"] and go["runtime"]["ikemen-r25consume-cpu.exe"] == pins["exe"]
             and go["policy"]["sha256"] == pins["policy"] and go["imports"]["sha256"] == pins["imports"], "Wrong original provenance")
        need(gd["candidate"]["candidate"]["sha256"] == pins["pin"]
             and gd["candidate"]["installation"]["sha256"] == pins["installation"]
             and gd["candidate"]["managed"]["Ikemen.Core.dll"]["sha256"] == pins["core"]
             and gd["candidate"]["commit"] == pins["commit"] and gd["candidate"]["tree"] == pins["tree"], "Wrong candidate provenance")
        data = {}
        for name in CASES:
            try:
                records = [captured(name, base, doc, policy["cases"][name], original=(index == 0))
                           for index, (base, doc) in enumerate(zip(bases, docs, strict=True))]
                (reference, checkpoints, go_source), (candidate, _, gd_source) = records
                diff = cases_parity(name, reference, candidate, checkpoints)
                data[name] = dict(original=reference, candidate=candidate)
                result = dict(first_difference=diff, samples=[len(reference), len(candidate)], checkpoints=checkpoints,
                              original=go_source, candidate=gd_source)
                report["cases"][name] = result
                write(OUT / (name + ".json"), dict(result=result, **data[name]))
            except (ValueError, OSError, KeyError, TypeError) as exc:
                report["missing"][name] = f"{type(exc).__name__}: {exc}"
        if not report["missing"]:
            report["effects"] = assessment(data)
        effects_ok = all(not any(value["effects"].values())
                         and all(c["suppressed_consumer_rejected"] and c["first_control_difference"] is None
                                 for c in value["controls"].values())
                         and all(r["first_difference"] is None for r in value["replay"].values())
                         for value in report.get("effects", {}).values())
        report["verdict"] = ("missing-witness" if report["missing"] else "paired-scope-pass"
                             if effects_ok and all(row["first_difference"] is None for row in report["cases"].values())
                             else "difference")
        return 2 if report["missing"] else int(report["verdict"] != "paired-scope-pass")
    except (ValueError, OSError, KeyError, TypeError) as exc:
        report["failure"] = f"{type(exc).__name__}: {exc}"
        return 2
    finally:
        report["ended"] = datetime.now(timezone.utc).isoformat()
        write(OUT / "summary.json", report)
        print(report["verdict"], report.get("failure"), report["missing"], flush=True)


if __name__ == "__main__":
    sys.exit(main())
