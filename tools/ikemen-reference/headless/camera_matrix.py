"""R34. A shared camera fixture for the original observer and the C# engine.

Use the existing reference-walker fixture archive. The viewport, camera freeze,
and stage depth arms change one input at a time. No game is launched here.
"""
from zipfile import ZipFile


CASES = ("fixed", "zoom", "hold-one", "hold-four", "wide", "flat-z", "depth", "nonunit", "views")
# The sampler owns "-off" as an extra directory for each unobserved control.
if len({case + suffix for case in CASES for suffix in ("", "-off")}) != 2 * len(CASES):
    raise ValueError("Camera and unobserved control output directories must be distinct")
TICKS = 38


def script(name):
    commands = ["""[Statedef -4]
PlayerPush { value: 0; }
ScreenBound { value: 0; stagebound: 1; movecamera: 1, 1; }
if GameTime >= 5 {
    PosSet { x: ifElse(TeamSide = 1, -130.625, 120.375) - CameraPos X; y: 0; }
}
if GameTime >= 9 && TeamSide = 2 {
    PosSet { x: 198.125 + (GameTime - 9) * 1.875 - CameraPos X; y: -49.625; z: 43; }
}
if GameTime >= 17 && TeamSide = 1 {
    PosSet { x: 17.375 - CameraPos X; y: -88.875; }
}
"""]
    if name in ("flat-z", "depth"):
        # Observe the committed Z after Char.zDepthBound. Writing it again
        # before PrintToConsole would hide the difference between these arms.
        commands[0] = commands[0].replace("; z: 43;", ";")
        commands.append("if GameTime = 9 && TeamSide = 2 { PosSet { z: 43; } }")
    if name in ("hold-one", "hold-four"):
        end = 9 if name == "hold-one" else 12
        commands.append(f"if TeamSide = 1 && GameTime >= 9 && GameTime <= {end} {{ "
                        "AssertSpecial { flag: camerafreeze; } }")
    if name == "views":
        commands.append("""if TeamSide = 1 {
    if GameTime = 6 { Camera { view: Free; pos: 37.32617, -51.625; } }
    if GameTime = 10 { Camera { view: Follow; followid: (P2, ID); } }
    if GameTime = 14 { Camera { view: Free; pos: -101.25, -43.625; } }
    if GameTime = 17 { Camera { view: Fighting; } }
}""")
    commands.append("""if TeamSide = 1 && GameTime = 24 {
    Zoom { pos: 24, -12; scale: 1.625; lag: 0.5; endlag: 0.5; camerabound: 0; time: 2; stagebound: 0; }
}
if GameTime >= 5 {
    PrintToConsole { text: "[r34] %d %d %d %.7f %.7f %.7f %.7f %.7f %.7f %.7f %.7f %.7f";
        params: GameTime, TeamSide, IsAsserted(camerafreeze), CameraPos X, CameraPos Y, CameraZoom,
        ScreenPos X, ScreenPos Y, Pos X, Pos Y, Pos Z, FrontEdgeDist + 0.0; }
}
""")
    return "\n".join(commands).encode()


def scene(name):
    return dict(schema=1, id="r34-" + name, entry="engine", seed=783,
                arguments=["-nojoy", "-nosound", "-config", "reference/config.ini"], input=[],
                limits=dict(battle=TICKS, ui=0), prevent_frame_skip=True,
                observe_camera=True, observe_helpers=True, observe_damage=True)


def prepare(game, name, bundle):
    if name not in CASES:
        raise ValueError(name)
    prefix = "tools/ikemen-reference/fixture/"
    with ZipFile(bundle) as z:
        files = {k[len(prefix):]: z.read(k) for k in z.namelist() if k.startswith(prefix) and not k.endswith("/")}

    def change(path, before, after):
        if files[path].count(before) != 1:
            raise ValueError(f"Ambiguous fixture field {path}: {before}")
        files[path] = files[path].replace(before, after)

    folder = "chars/reference-walker/"
    definition = folder + "reference-walker.def"
    change(definition, b"[Info]", b"[Info]\nikemenversion = 1.0")
    change(definition, b"st = walker.cns", b"st = walker.cns\nst1 = camera.zss")
    files[folder + "camera.zss"] = script(name)
    for path in list(files):
        if path.startswith(folder):
            files[path.replace(folder, "chars/receiver/")] = files[path]
    change("reference/match.lua", b"for player = 1, 2 do",
           b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    change("reference/match.lua", b"selectChar(player, 0, 1)", b"selectChar(player, player - 1, 1)")

    config = "reference/config.ini"
    files[config] += b"\n[Debug]\nConsoleRows = 512\n"
    if name != "fixed":
        change(config, b"ZoomActive = 0", b"ZoomActive = 1")
    if name == "wide":
        # The defaults (-1, -1) select the stage aspect even in a wide window.
        change(config, b"[Video]", b"[Video]\nFightAspectWidth = 384\nFightAspectHeight = 240")
    stage = "stages/reference-flat.def"
    change(stage, b"mugenversion = 1.0", b"ikemenversion = 1.0.0")
    change(stage, b"boundleft = -160", b"boundleft = -420")
    change(stage, b"boundright = 160", b"boundright = 420")
    change(stage, b"boundhigh = 0", b"boundhigh = -215")
    change(stage, b"verticalfollow = 0", b"verticalfollow = 0.65")
    change(stage, b"zoomout = 1", b'zoomout = 0.625\nzoomanchor = "bottom"\nautocenter = 1')
    change(stage, b"zoomin = 1", b"zoomin = 1.125")
    if name == "depth":
        change(stage, b"[PlayerInfo]", b"[PlayerInfo]\ntopbound = -100\nbotbound = 100")
    if name == "nonunit":
        change(stage, b"localcoord = 320,240", b"localcoord = 480,360")
        change(stage, b"zoffset = 210", b"zoffset = 315")
    files[stage] += b"\n[Scaling]\ntopz = 0\nbotz = 100\ntopscale = 1\nbotscale = 1.5\ndepthtoscreen = 0.5\n"
    for name_in_package, data in files.items():
        dest = game / name_in_package
        dest.parent.mkdir(parents=True, exist_ok=True)
        with dest.open("xb") as out:
            out.write(data if dest.suffix == ".sff" else data.replace(b"\r\n", b"\n"))
    return scene(name)
