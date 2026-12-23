"""Round-trip three real character save types through MatchTrace and Go encoding/gob."""
import argparse
import hashlib
import json
import shutil
from pathlib import Path
import subprocess
from zipfile import ZipFile


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
PROBE = '''[Statedef -4]
if RoundState = 2 {
    Map(fixturephase) := Map(fixturephase) + 1;
    if Map(fixturephase) = 1 {
        Map(untouched) := 14;
        Map(selected) := 2;
        LoadFile { path: "original-map.gob"; savedata: map; maps: "selected"; maps.include: "tag_"; }
        PrintToConsole { text: "character-filter selected=%d tag=%d"; params: Floor(Map(selected)), Floor(Map(tag_bonus) * 10) }
        LoadFile { path: "original-map.gob"; savedata: map; maps: "selected"; }
        LoadFile { path: "original-var.gob"; savedata: var; }
        LoadFile { path: "original-fvar.gob"; savedata: fvar; }
        PrintToConsole { text: "character-data map=%d tag=%d unaffected=%d var=%d fvar=%d";
            params: Floor(Map(selected)), Floor(Map(tag_bonus) * 10), Floor(Map(untouched)), Var(3), Floor(FVar(3) * 1000) }
        SaveFile { path: "candidate-map.gob"; savedata: map; maps: "overwritten", "selected", "absent"; maps.include: "tag_"; }
        SaveFile { path: "candidate-var.gob"; savedata: var; }
        SaveFile { path: "candidate-fvar.gob"; savedata: fvar; }
    }
    if Map(fixturephase) = 2 {
        Map(selected) := 8;
        LoadFile { redirectid: (P2, ID); path: "original-map.gob"; savedata: map; maps: "selected"; }
        SaveFile { redirectid: (P2, ID); path: "candidate-redirect.gob"; savedata: map;
            maps: "discarded", "remote"; maps.include: "tag_"; }
        SaveFile { path: "candidate-map.gob"; savedata: map; maps: "overwritten", "selected", "absent"; maps.include: "tag_"; }
    }
}
'''


def run(command, cwd, log):
    result = subprocess.run(command, cwd=cwd, capture_output=True, text=True, timeout=90)
    log.write_text(result.stdout + result.stderr, encoding="utf-8")
    result.check_returncode()
    return result.stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--go", required=True)
    parser.add_argument("--dotnet", required=True)
    parser.add_argument("--match-trace", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir()
    game = output / "game"
    with ZipFile(ROOT / "samples/SpriteDuel/content/duel.zip") as source:
        source.extractall(game)
    actor = game / "chars/hit-confirm"
    probe = actor / "probe.def"
    probe.write_text((actor / "robot.def").read_text(encoding="utf-8").replace(
        "st4 = round.cns", "st4 = round.cns\nst5 = character-data.zss", 1), encoding="utf-8")
    (actor / "character-data.zss").write_text(PROBE, encoding="utf-8")
    recipient = game / "chars/recipient"
    shutil.copytree(actor, recipient)
    (recipient / "character-data.zss").write_text('''[Statedef -4]
if RoundState = 2 {
    Map(recipientphase) := Map(recipientphase) + 1;
    if Map(recipientphase) = 1 { Map(remote) := 21; }
    if Map(recipientphase) = 3 {
        PrintToConsole { text: "character-redirect selected=%d"; params: Floor(Map(selected)) }
    }
}
''', encoding="utf-8")

    tool = [args.go, "run", HERE / "gob_fixture.go"]
    run([*tool, "seed", actor], output, output / "seed.log")
    tape = output / "input.json"
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 6}), encoding="utf-8")
    stdout = run([args.dotnet, args.match_trace.resolve(), "--root", game,
        "--p1", "chars/hit-confirm/probe.def", "--p2", "chars/recipient/probe.def",
        "--stage", "stages/robot-duel.def", "--fight", "reference/fight.def", "--config", "reference/config.ini",
        "--input", tape, "--output", output / "trace.json"], output, output / "candidate.log")
    expected_line = "character-data map=7 tag=25 unaffected=14 var=-71 fvar=-625"
    if [line for line in stdout.splitlines() if line.startswith("character-data ")] != [expected_line]:
        raise ValueError(f"Go-authored files did not reach the character state: {stdout}")
    expect_filter = "character-filter selected=2 tag=25"
    if [line for line in stdout.splitlines() if line.startswith("character-filter ")] != [expect_filter]:
        raise ValueError(f"Expected the same-controller argument buffer semantics: {stdout}")
    expect_recipient = "character-redirect selected=7"
    if [line for line in stdout.splitlines() if line.startswith("character-redirect ")] != [expect_recipient] \
            or list(recipient.glob("*.gob")):
        raise ValueError(f"Redirect should change the recipient state but not the caller file directory: {stdout}")
    saved = json.loads(run([*tool, "read", actor], output, output / "decode.log"))
    if saved["map"] != {"selected": 8, "tag_bonus": 2.5, "tag_": 0, "absent": 0} or saved["fvar"] != {"3": -0.625} \
            or saved["var"] != {"3": -71} or saved["redirected"] != {"remote": 21, "tag_": 0}:
        raise ValueError(f"Go did not read the expected C# save values: {saved}")
    report = {"observed_by_character": expected_line, "filter_observation": expect_filter,
              "redirect_observation": expect_recipient, "decoded_by_go": saved, "sha256": {
        p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(actor.glob("*.gob"))
    }}
    (output / "report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
