"""Compare direct native source reads with the real Go decoder, never an audio device."""
from hashlib import sha256
from pathlib import Path
import struct


TRACKS = ("tone.flac", "unknown.flac", "stereo.flac", "stereo-unknown.flac")
LIMIT = 28000
FRAME = struct.Struct("<ff")


def samples(root, name, count):
    path = root / name
    if not (0 <= count <= LIMIT and path.resolve(strict=True) == path and path.stat().st_size == count * FRAME.size):
        raise ValueError(f"Missing or invalid PCM {path}")
    raw = path.read_bytes()
    return list(FRAME.iter_unpack(raw)), sha256(raw).hexdigest()


def difference(left, right):
    # At unity gain and equal rates Godot exposes the two preceding samples
    # used for cubic interpolation. Record the latency independently. Never
    # search an arbitrary shift, rescale, stretch or discard tail differences.
    start = 2 if right[:2] == [(0.0, 0.0)] * 2 and left and left[0] != (0.0, 0.0) else 0
    first = None
    for i, sample in enumerate(left):
        actual = right[i + start] if i + start < len(right) else None
        if actual != sample:
            first = dict(frame=i, source=sample, actual=actual)
            break
    tail = right[start+len(left):]
    if first is None and any(v != (0.0, 0.0) for v in tail):
        first = dict(frame=len(left), source=None, actual="nonzero after EOF")
    return dict(preroll=start, compared=len(left) if first is None else first["frame"], first=first)


def compare(reference, target, root: Path, output: Path):
    go = {(row["File"], row["Repeats"]): row for row in reference}
    gd = {(row["file"], row["wraps"]): row for row in target["tracks"]}
    wanted = {(name, n) for name in TRACKS for n in (0, 3, -1)}
    if (len(reference) != 10 or len(target["tracks"]) != 12 or set(gd) != wanted or
            set(go) != {key for key in wanted if not ("unknown" in key[0] and key[1] == -1)}
            or target["rate"] != 48000):
        raise ValueError("Wrong decoder inventory or mix rate")
    results = {}
    for name, n in sorted(wanted):
        issues = []
        result = results[f"{name}/{n}"] = dict(issues=issues)
        game = gd[name, n]
        file = f"{name}.{n}.f32"
        if game["status"] != 0 or game.get("pcm") != file:
            issues.append("initialization")
            continue
        after, digest = samples(output, file, game["frames"])
        result.update(candidate=digest, frames=len(after), native=game)
        if not game["stopped"] or not game["released"] or game["independent"] != game["opening"]:
            issues.append("playback isolation or disposal")
        if (name, n) not in go:
            result["scope"] = "candidate-only infinite-repeat guard for zero declared length"
            if game["running"] or game["after"] != [0, 0, 0, 0, -1] or any(any(s) for s in after):
                issues.append("unbounded empty interval")
            continue
        original = go[name, n]
        if original["Rate"] != 48000 or original["Buffer"] != file:
            raise ValueError("Unexpected reference source")
        before, digest = samples(root, file, original["Frames"])
        result.update(reference=digest, source=original)
        if game["opening"] != original["Opening"] or round(game["duration"] * 48000) != original["Length"]:
            issues.append("source metadata")
        unknown = "unknown" in name
        length = 9601 if "stereo" in name else 24000
        count = (length if n == 0 else (0 if unknown else LIMIT if n == -1 else length - 199 + 3 * (800 - 77)))
        if len(before) != count or (not unknown and original["ReadError"]):
            issues.append("reference did not reach intended branch")
        if not n and (game["after"][1] != length or game["running"]):
            issues.append("unknown or known length sequential EOF")
        if n > 0 and (game["after"] != original["After"] or game["running"]):
            issues.append("finite loop EOF")
        if n == -1 and (game["after"][4] != -1 or not game["running"]):
            issues.append("infinite loop interrupted")
        # An infinite reference intentionally stops at the buffer boundary.
        # First compare the common duration. Its two remaining samples are
        # unobservable until a further read. No short finite tail is excused.
        if n < 0:
            if len(after) != LIMIT:
                issues.append("short infinite buffer")
            before = before[:LIMIT-2]
            after = after if after[:2] == [(0.0, 0.0)]*2 else after[:LIMIT-2]
        result["pcm"] = difference(before, after)
        if result["pcm"]["first"]:
            issues.append("PCM")
        if n >= 0 and before and len(after) > len(before) + 6:
            issues.append("unbounded trailing silence")
        if before:
            mutated = list(before)
            mutated[0] = (1.0, -1.0)
            if not difference(mutated, before)["first"]:
                issues.append("undetected sample mutation")
    return results


def boundaries(target, output: Path):
    """Check every frame against the authored ramp, including the final frame."""
    counts = [1, 2, 3, *range(120, 137), *range(248, 265), *range(376, 393)]
    rows = target["boundaries"]
    if [item["count"] for item in rows] != counts:
        raise ValueError("Incomplete boundary matrix")
    result = {}
    for row in rows:
        count = row["count"]
        name = f"boundary.{count}.f32"
        if row["status"] != 0 or row["pcm"] != name:
            raise ValueError("Bad open_pcm probe")
        actual, digest = samples(output, name, row["frames"])
        expected = [((i + 1) / 1024, -(i + 2) / 1024) for i in range(count)]
        check = difference(expected, actual)
        # begin_resample fills the initial 128-frame buffer even for a short source.
        check["passed"] = (check["first"] is None and check["preroll"] == 2 and
                           len(actual) <= max(128, count + 6) and not row["running"] and
                           row["after"] == [count, count, 0, count, 0])
        check.update(frames=len(actual), digest=digest, cursor=row["after"], running=row["running"])
        result[name] = check
    return result
