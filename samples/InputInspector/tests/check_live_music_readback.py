"""Exercise BgmVar through the game host and a real music backend, on Godot Dummy audio."""
import argparse
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import wave

from check_local_versus_rematch import SAMPLE, prepare


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--tracker", type=Path, help="use the pinned libxmp test/test.xm fixture")
    parser.add_argument("--same-tick", action="store_true", help="also exercise ModifyBGM and explicit Stop")
    parser.add_argument("--replace-track", action="store_true", help="exercise opening a different WAV and reading it on the same tick")
    parser.add_argument("--edit-stopped", action="store_true", help="modify a stopped source and read it on the next tick")
    parser.add_argument("--failed-track", action="store_true", help="distinguish missing files from malformed WAV data")
    parser.add_argument("--muted", choices=("nomusic", "nosound"), help="observe a decoded WAV without a playback controller")
    args = parser.parse_args()
    if args.muted and (args.failed_track or args.same_tick or args.replace_track or args.tracker or args.edit_stopped):
        parser.error("--muted is a standalone WAV case")
    if args.failed_track and (args.same_tick or args.replace_track or args.tracker):
        parser.error("--failed-track is a standalone WAV case")
    if args.edit_stopped and (not args.same_tick or args.replace_track):
        parser.error("--edit-stopped requires --same-tick without --replace-track")
    with tempfile.TemporaryDirectory(prefix="ikemen-bgmvar-") as work:
        root = Path(work)
        prepare(root)
        stage = root / "stages/hit-confirm.def"
        file_name = "probe.xm" if args.tracker else "probe.wav"
        total_frames = 352800 if args.tracker else 8000
        with stage.open("a", encoding="utf-8") as file:
            file.write(f"\n[Music]\nbgmusic = {file_name}\nbgmvolume = 80\nbgmloop = 1\n"
                       "bgmloopstart = 2000\nbgmloopend = 7900\nbgmstartposition = 3000\n")
        sound = stage.parent / "sound"
        sound.mkdir(exist_ok=True)
        if args.tracker:
            shutil.copyfile(args.tracker, sound / file_name)
        else:
            with wave.open(str(sound / file_name), "wb") as file:
                file.setparams((1, 1, 8000, 0, "NONE", "not compressed"))
                file.writeframes(bytes([120, 136]) * 4000)
        if args.failed_track:
            (sound / "broken.wav").write_bytes(b"not a wave")
        if args.replace_track or args.muted:
            with wave.open(str(sound / "replacement.wav"), "wb") as file:
                file.setparams((1, 1, 12000, 0, "NONE", "not compressed"))
                file.writeframes(bytes([110, 146]) * 8000)
        probe = root / "chars/hit-confirm/fighter-rematch.zss"
        script = probe.read_text(encoding="utf-8")
        search = "        Var(55) := 1;"
        observation = """        if BgmVar(filename) = "stages/sound/PROBE_RESOURCE" {
            PrintToConsole { text: "bgmvar-host len=%d pos=%d loop=%d count=%d first=%d last=%d start=%d volume=%d";
                params: BgmVar(length), BgmVar(position), BgmVar(loop), BgmVar(loopcount),
                        BgmVar(loopstart), BgmVar(loopend), BgmVar(startposition), BgmVar(volume) }
        }
""".replace("PROBE_RESOURCE", file_name)
        if args.same_tick:
            observation += """        ModifyBGM { volume: 41; loopstart: 2300; loopend: 7400; position: 3725 }
        PrintToConsole { text: "bgmvar-modified len=%d pos=%d first=%d last=%d volume=%d";
            params: BgmVar(length), BgmVar(position), BgmVar(loopstart), BgmVar(loopend), BgmVar(volume) }
        PlayBGM { bgm: "" }
        if BgmVar(filename) = "" {
            PrintToConsole { text: "bgmvar-stopped len=%d pos=%d volume=%d";
                params: BgmVar(length), BgmVar(position), BgmVar(volume) }
        }
"""
        if args.replace_track:
            observation += """        PlayBGM { bgm: "stages/sound/replacement.wav"; loop: 1; loopstart: 500; loopend: 9000;
            startposition: 3601; volume: 67 }
        if BgmVar(filename) = "stages/sound/replacement.wav" {
            PrintToConsole { text: "bgmvar-new len=%d pos=%d first=%d last=%d start=%d volume=%d";
                params: BgmVar(length), BgmVar(position), BgmVar(loopstart), BgmVar(loopend), BgmVar(startposition), BgmVar(volume) }
        }
"""
        if args.muted:
            report = """PrintToConsole { text: "bgmvar-muted-LABEL len=%d pos=%d loop=%d count=%d first=%d last=%d start=%d volume=%d evaluated=%d";
            params: BgmVar(length), BgmVar(position), BgmVar(loop), BgmVar(loopcount), BgmVar(loopstart),
                    BgmVar(loopend), BgmVar(startposition), BgmVar(volume), Var(53) }"""
            observation += """        PlayBGM { bgm: "stages/sound/replacement.wav"; loop: 1; loopstart: 500; loopend: 9000;
            startposition: 3601; volume: 67 }
        ModifyBGM { volume: (Var(53) := 41); position: 2300 }
        NOW
        Var(54) := 1;
""".replace("NOW", report.replace("LABEL", "now"))
            later = """    if Var(54) = 1 {
        NEXT
        PlayBGM { bgm: "" }
        STOPPED
        Var(54) := 2;
    }
""".replace("NEXT", report.replace("LABEL", "next")).replace("STOPPED", report.replace("LABEL", "stopped"))
            script = script.replace("    if Var(55) = 0 {", later + "    if Var(55) = 0 {", 1)
        script = script.replace(search, search + "\n" + observation, 1)
        if args.edit_stopped:
            stopped_ticks = '''    if Var(54) = 2 && BgmVar(filename) = "" {
        PrintToConsole { text: "bgmvar-stopped-next len=%d pos=%d first=%d last=%d start=%d volume=%d";
            params: BgmVar(length), BgmVar(position), BgmVar(loopstart), BgmVar(loopend), BgmVar(startposition), BgmVar(volume) }
        Var(54) := 3;
    }
    if Var(54) = 1 && BgmVar(filename) = "" {
        ModifyBGM { volume: 25; loopstart: 1200; loopend: 6200; position: 4321 }
        Var(54) := 2;
    }
'''
            script = script.replace("    if Var(55) = 0 {", stopped_ticks + "    if Var(55) = 0 {", 1)
            script = script.replace(search, search + "\n        Var(54) := 1;", 1)
        if args.failed_track:
            report = ("""PrintToConsole { text: "bgmvar-failed-LABEL len=%d first=%d last=%d start=%d volume=%d loop=%d";
            params: BgmVar(length), BgmVar(loopstart), BgmVar(loopend), BgmVar(startposition), BgmVar(volume), BgmVar(loop) }""")
            failed_ticks = '''    if Var(54) = 2 && BgmVar(filename) = "stages/sound/broken.wav" {
        BROKEN_NEXT
        Var(54) := 3;
    }
    if Var(54) = 1 && BgmVar(filename) = "stages/sound/absent.wav" {
        MISSING_NEXT
        PlayBGM { bgm: "stages/sound/broken.wav"; loop: 1; loopcount: 2; startposition: 99; volume: 52 }
        if BgmVar(filename) = "stages/sound/broken.wav" {
            BROKEN_NOW
        }
        Var(54) := 2;
    }
'''
            for marker in ("BROKEN_NEXT", "MISSING_NEXT", "BROKEN_NOW"):
                failed_ticks = failed_ticks.replace(marker, report.replace("LABEL", marker.lower().replace("_", "-")))
            script = script.replace("    if Var(55) = 0 {", failed_ticks + "    if Var(55) = 0 {", 1)
            first = '''
        PlayBGM { bgm: "stages/sound/absent.wav"; loop: 0; startposition: 102; volume: 64 }
        if BgmVar(filename) = "stages/sound/absent.wav" {
            MISSING_NOW
        }
        Var(54) := 1;
'''.replace("MISSING_NOW", report.replace("LABEL", "missing-now"))
            at = script.index('        PrintToConsole { text: "local-vs-opening')
            script = script[:at] + first + script[at:]
        probe.write_text(script, encoding="utf-8")
        run = subprocess.run([args.godot, "--headless", "--audio-driver", "Dummy", "--path", str(SAMPLE),
            "--fixed-fps", "60", "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root),
            "--local-versus-rematch", *(["-" + args.muted] if args.muted else [])], capture_output=True, text=True, timeout=55)
        print(run.stdout, end="")
        if run.stderr:
            print(run.stderr, end="")
        run.check_returncode()
        rows = re.findall(r"^bgmvar-host len=(\d+) pos=(\d+) loop=(\d+) count=(-?\d+) first=(\d+) "
                          r"last=(\d+) start=(\d+) volume=(\d+)$", run.stdout, re.MULTILINE)
        observations = [tuple(map(int, row)) for row in rows]
        if args.muted:
            if observations != [(8000, 0, 1, 0, 0, 0, 0, 80)] * 2:
                raise ValueError(f"Muted stage WAV must expose only decoder metadata: {observations}")
            expected = [f"bgmvar-muted-{phase} len=16000 pos=0 loop=1 count=0 first=0 last=0 start=0 volume=67 evaluated=0"
                        for phase in ("now", "next", "stopped")]
            actual = [line for line in run.stdout.splitlines() if line.startswith("bgmvar-muted-")]
            if actual != expected * 2 or "ERROR:" in run.stderr:
                raise ValueError(f"{args.muted} music readbacks or controller gating differed: {actual}, {run.stderr}")
            print(f"PASS -{args.muted} exposes initial, replacement and stopped source length but never a playback controller")
            return
        if len(observations) != 2 or any(
            length != total_frames or (position != 0 if args.tracker else not 2000 <= position < 7900) or
            (loop, count, first, last, start, volume) != (1, -1, 2000, 7900, 3000, 80)
            for length, position, loop, count, first, last, start, volume in observations
        ):
            raise ValueError(f"The two live fights did not read the expected source coordinates: {observations}")
        if args.same_tick:
            position = 0 if args.tracker else 3725
            edited = f"bgmvar-modified len={total_frames} pos={position} first=2300 last=7400 volume=41"
            stopped = f"bgmvar-stopped len={total_frames} pos={position} volume=41"
            actual = [line for line in run.stdout.splitlines() if line.startswith(("bgmvar-modified ", "bgmvar-stopped "))]
            if actual != [edited, stopped] * 2:
                raise ValueError(f"Same-tick music state did not match the controller order: {actual}")
        if args.replace_track:
            expected = "bgmvar-new len=16000 pos=3601 first=500 last=9000 start=3601 volume=67"
            actual = [line for line in run.stdout.splitlines() if line.startswith("bgmvar-new ")]
            if actual != [expected] * 2:
                raise ValueError(f"Same-tick new track did not report its own source coordinates: {actual}")
        if args.edit_stopped:
            position = 0 if args.tracker else 4321
            expected = f"bgmvar-stopped-next len={total_frames} pos={position} first=1200 last=6200 start=3000 volume=25"
            actual = [line for line in run.stdout.splitlines() if line.startswith("bgmvar-stopped-next ")]
            if actual != [expected] * 2:
                raise ValueError(f"Stopped transport did not retain edits across ticks: {actual}")
        if args.failed_track:
            expected = [
                "bgmvar-failed-missing-now len=8000 first=2000 last=7900 start=3000 volume=64 loop=0",
                "bgmvar-failed-missing-next len=8000 first=2000 last=7900 start=3000 volume=64 loop=0",
                "bgmvar-failed-broken-now len=0 first=2000 last=7900 start=3000 volume=52 loop=1",
                "bgmvar-failed-broken-next len=0 first=2000 last=7900 start=3000 volume=52 loop=1",
            ]
            actual = [line for line in run.stdout.splitlines() if line.startswith("bgmvar-failed-")]
            if actual != expected * 2:
                raise ValueError(f"Missing and malformed sources did not preserve the expected fields: {actual}")
            if run.stderr.count("background music file was not found") != 2 or run.stderr.count("Invalid RIFF/WAVE header") != 2:
                raise ValueError("Expected one missing-file and one malformed-file diagnostic per fight")
        if "ERROR:" in run.stderr:
            raise ValueError(run.stderr)
        print("PASS both Local VS scripts read the actual music backend without a physical mixer")


if __name__ == "__main__":
    main()
