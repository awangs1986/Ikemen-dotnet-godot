"""Replace recorded menu D-pad bytes with signed axes and replay the full fixture."""
import argparse
import gzip
import hashlib
from pathlib import Path
import re
import struct
import tempfile

from check_cooperative_replays import playback, prepare

FIXTURES = Path(__file__).with_name("team-versus-replays")
CASES = {
    "char": (386, [*range(126, 131), *range(141, 148), *range(159, 163)],
             "chars/kfm_zaxis/kfm_zaxis.def (4) vs chars/kfm_zss/kfm_zss.def (4) at stages/stageZ.def"),
    "palette": (378, list(range(128, 133)),
                "chars/kfm720/kfm720.def (6) vs chars/kfm_zss/kfm_zss.def (4) at stages/stage1.def"),
}


def variant(data, axis, menu_frames, menu_right):
    result = bytearray(data)
    assert result[:8] == b"IKRPLCFG"
    start = 14 + struct.unpack_from("<I", result, 10)[0]
    assert result[start:start + 8] == b"IKRPLSYN"
    second = start + 16 + menu_frames * 64
    assert result[second:second + 8] == b"IKRPLSYN"
    for tick in menu_right:
        assert 0 <= tick < menu_frames
        offset = start + 16 + tick * 64
        assert result[offset:offset + 8] == b"\x08" + bytes(7)
        result[offset:offset + 3] = bytes((0, 0, axis))
    assert result[second:] == data[second:]
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    content = parser.add_mutually_exclusive_group(required=True)
    content.add_argument("--original", type=Path, help="Checksum-pinned Windows release archive.")
    content.add_argument("--extracted-linux", type=Path, help="Already verified Linux release content.")
    parser.add_argument("--receipts", type=Path, required=True)
    parser.add_argument("--case", choices=CASES, default="char")
    args = parser.parse_args()
    args.receipts.mkdir(parents=True, exist_ok=True)
    fixture = FIXTURES / f"random-{args.case}.replay.gz"
    menu_frames, menu_right, lineup = CASES[args.case]
    raw = gzip.decompress(fixture.read_bytes())
    receipt = {}
    with tempfile.TemporaryDirectory(prefix="replay-menu-stick-") as directory:
        for key, sample in (("digital", None), ("active", 64), ("neutral", 0), ("boundary", 63)):
            game = Path(directory) / key
            before = prepare(game, args.extracted_linux or args.original, fixture,
                             extracted_linux=args.extracted_linux is not None)
            replay = game / "save/replays/coop-reference.replay"
            new = raw if sample is None else variant(raw, sample, menu_frames, menu_right)
            replay.write_bytes(new)
            before[replay] = bytes(new)
            run = playback(args.godot, game, "versus-random-roster")
            output = run.stdout
            (args.receipts / (key + ".log")).write_text(output + "\n" + run.stderr, encoding="utf-8")
            assert run.returncode == 0, f"{key}: exit {run.returncode}"
            assert "Replay stopped:" not in output, f"{key}: premature playback stop"
            assert {path: path.read_bytes() for path in before} == before, key
            sync = re.findall(r"^Replay synchronized: (.+)", output, re.MULTILINE)
            assert len(sync) == 3 and all(line.endswith("skippedBytes=0") for line in sync), sync
            assert "Replay playback returned to Replay Select." in output, key
            receipt[key] = (re.findall(r"^Replay match: (.+)", output, re.MULTILINE),
                            [line for line in output.splitlines() if line.startswith("Replay ")])
            print(f"{key}: {hashlib.sha256(new).hexdigest()} {receipt[key][0]}")
    assert receipt["digital"][0] == [lineup], receipt["digital"]
    assert receipt["active"] == receipt["digital"], "An active axis must pick the same roster and play the same fight"
    assert receipt["boundary"] == receipt["neutral"], "The positive threshold byte must remain neutral"
    assert receipt["neutral"][0] != receipt["digital"][0], "The neutral control did not change the roster"
    print(f"PASS public replay {args.case}: +64 matches D-pad and +63 matches neutral")


if __name__ == "__main__":
    main()
