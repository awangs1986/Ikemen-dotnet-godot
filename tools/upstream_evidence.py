"""Validate a parity claim against the comparison and raw artifacts for each platform."""

import hashlib
import json
from pathlib import Path
import re


ARCHITECTURE = {"windows-x64": "x64", "macos-arm64": "arm64"}
EVIDENCE_ROLES = ("upstream", "port", "input", "configuration")


def read_evidence(reference, root, field):
    if not isinstance(reference, dict):
        raise ValueError(f"{field}: evidence reference missing")
    name = reference.get("path")
    sha256 = reference.get("sha256")
    if not isinstance(name, str) or not name or Path(name).is_absolute():
        raise ValueError(f"{field}: expected a path relative to the evidence directory")
    if not isinstance(sha256, str) or not re.fullmatch("[0-9a-f]{64}", sha256):
        raise ValueError(f"{field}: invalid SHA-256")
    try:
        path = (root / name).resolve(strict=True)
        if not path.is_relative_to(root) or not path.is_file():
            raise ValueError(f"{field}: path must name a file inside the evidence directory")
        content = path.read_bytes()
    except OSError as error:
        raise ValueError(f"{field}: unreadable evidence {name}: {error.strerror}") from error
    if not content:
        raise ValueError(f"{field}: empty evidence {name}")
    if hashlib.sha256(content).hexdigest() != sha256:
        raise ValueError(f"{field}: SHA-256 mismatch for {name}")
    return content


def read_json(content, field):
    try:
        decoded = json.loads(content)
    except (ValueError, UnicodeError) as error:
        raise ValueError(f"{field}: invalid JSON evidence") from error
    if not isinstance(decoded, dict):
        raise ValueError(f"{field}: expected a JSON object")
    return decoded


def require_fields(body, expected, field):
    for key, value in expected.items():
        if body.get(key) != value:
            raise ValueError(f"{field}.{key}: expected {value!r}, got {body.get(key)!r}")


def mapping_field(body, field, key):
    values = body.get(field)
    if not isinstance(values, dict):
        raise ValueError(f"{field}: expected platform-keyed evidence")
    if key not in values:
        raise ValueError(f"{field}: missing {key} record")
    return values[key]


def scenario_coverage(comparison, captures, row, baseline, platform, root, candidate_sha256):
    coverage = mapping_field(comparison, "entries", row["id"])
    if coverage not in ("sample", "entry"):
        raise ValueError("comparison.entries: expected sample or entry coverage")
    require_fields(comparison, {
        "upstream_archive_sha256": baseline["archives"][platform]["sha256"],
    }, "comparison")
    package = comparison.get("candidate_sha256")
    if not isinstance(package, str) or not re.fullmatch("[0-9a-f]{64}", package):
        raise ValueError("comparison.candidate_sha256: expected an installation manifest SHA-256")
    if candidate_sha256 is not None and candidate_sha256 != package:
        raise ValueError("comparison.candidate_sha256: evidence belongs to another installation")
    for role, capture in captures.items():
        label = f"evidence.{role}"
        require_fields(capture, {"archive_sha256": comparison["upstream_archive_sha256"]}
                       if role == "upstream" else {"candidate_sha256": package}, label)
        artifacts = capture.get("artifacts")
        if not isinstance(artifacts, dict) or not artifacts:
            raise ValueError(f"{label}.artifacts: expected retained capture files")
        for name, reference in artifacts.items():
            read_evidence(reference, root, f"{label}.artifacts.{name}")
        if role == "port" and artifacts.get("installation", {}).get("sha256") != package:
            raise ValueError(f"{label}.artifacts.installation: capture manifest digest differs")
    return coverage


def inspect_platform_comparison(row, baseline, platform, root, candidate_sha256=None):
    """Return the validated outcome and evidence kind without conflating assets and behavior."""
    comparison_ref = mapping_field(row, "comparison", platform)
    comparison = read_json(read_evidence(comparison_ref, root, "comparison"), "comparison")
    implementation = row.get("implementation")
    if not isinstance(implementation, dict) or not isinstance(implementation.get("entrypoint"), str) or not implementation["entrypoint"].strip():
        raise ValueError("implementation.entrypoint: missing implementation entry point")
    commit = implementation.get("commit")
    if not isinstance(commit, str) or not re.fullmatch("[0-9a-f]{40}", commit):
        raise ValueError("implementation.commit: expected a full implementation Git hash")

    kind = comparison.get("kind")
    scenario = kind == "runtime-scenario"
    identity = {"platform": platform, "architecture": ARCHITECTURE[platform]}
    if scenario:
        scenario_id = comparison.get("scenario_id")
        if not isinstance(scenario_id, str) or not scenario_id.strip():
            raise ValueError("comparison.scenario_id: missing capture identifier")
        identity["scenario_id"] = scenario_id
    else:
        identity["entry_id"] = row["id"]
        if candidate_sha256 is not None:
            raise ValueError("comparison.candidate_sha256: no frozen installation identity")
    require_fields(comparison, {
        **identity,
        "upstream_commit": baseline["commit"],
        "implementation_commit": commit,
        "result": "match",
    }, "comparison")
    if kind not in ("runtime", "runtime-scenario") and (kind != "asset" or row["family"] != "release"):
        raise ValueError("comparison.kind: expected runtime or an applicable release asset")
    references = mapping_field(row, "evidence", platform)
    if not isinstance(references, dict):
        raise ValueError("evidence: expected input, configuration, upstream and port references")
    content = {
        role: read_evidence(references.get(role), root, f"evidence.{role}")
        for role in EVIDENCE_ROLES
    }
    hashes = {
        "input_sha256": references["input"]["sha256"],
        "configuration_sha256": references["configuration"]["sha256"],
    }
    require_fields(comparison, {
        **hashes,
        "upstream_output_sha256": references["upstream"]["sha256"],
        "port_output_sha256": references["port"]["sha256"],
    }, "comparison")
    outputs = {}
    captures = {}
    for role, version in (("upstream", baseline["commit"]), ("port", commit)):
        label = f"evidence.{role}"
        capture = read_json(content[role], label)
        require_fields(capture, {
            **identity, **hashes, "engine": role, "commit": version,
            "kind": comparison["kind"],
        }, label)
        captures[role] = capture
        if kind != "asset":
            command = capture.get("command")
            if not isinstance(command, list) or not command or not all(
                isinstance(part, str) and part.strip() for part in command
            ):
                raise ValueError(f"{label}.command: missing actual capture command")
        else:
            member = capture.get("member")
            if not isinstance(member, str) or not member.strip():
                raise ValueError(f"{label}.member: missing decoded archive member")
            member_sha256 = capture.get("member_sha256")
            if not isinstance(member_sha256, str) or not re.fullmatch("[0-9a-f]{64}", member_sha256):
                raise ValueError(f"{label}.member_sha256: missing decoded member digest")
            if role == "upstream":
                original = next(item for item in row["members"] if item["platform"] == platform)
                require_fields(capture, {
                    "archive_sha256": baseline["archives"][platform]["sha256"],
                    "member": original["member"], "member_sha256": original["sha256"],
                }, label)
        output = mapping_field(capture, "output", row["id"]) if scenario else capture.get("output")
        if output is None:
            raise ValueError(f"{label}.output: missing captured result")
        outputs[role] = json.dumps(output, sort_keys=True, allow_nan=False)
    if outputs["upstream"] != outputs["port"]:
        raise ValueError("output: captured upstream and port results differ")
    if scenario and scenario_coverage(comparison, captures, row, baseline, platform, root, candidate_sha256) == "sample":
        return "observed", kind
    return "verified", kind


def platform_comparison(row, baseline, platform, root, candidate_sha256=None):
    return inspect_platform_comparison(row, baseline, platform, root, candidate_sha256)[0]


def assess_passed_entry(row, baseline, root):
    issues = []
    for platform in row["platforms"]:
        try:
            if platform_comparison(row, baseline, platform, root) != "verified":
                issues.append(f"{row['id']} [{platform}] comparison: sample coverage only")
        except ValueError as error:
            issues.append(f"{row['id']} [{platform}] {error}")
    applicable = set(row["platforms"])
    for field in ("comparison", "evidence"):
        if isinstance(row.get(field), dict):
            for platform in sorted(row[field].keys() - applicable):
                issues.append(f"{row['id']} [{platform}] {field}: platform is outside upstream applicability")
    return issues
