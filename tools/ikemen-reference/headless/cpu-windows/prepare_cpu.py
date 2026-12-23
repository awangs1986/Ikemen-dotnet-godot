#!/usr/bin/env python3
"""Apply the Windows CPU observer overlay to a fresh, already pinned observer source tree."""

import argparse
import hashlib
import json
from pathlib import Path
import re

HERE = Path(__file__).resolve().parent
UPSTREAM = "81c6da71d689625e20db79586815b695da00dd6d"
SHIM = "e6844c99e3c986db5205002aaf7b16165ef2cd3eb3e839fe4d2dfbaa8aa2d44f"
HOOK = "b425ee14c48f6d532530a9fce78af2c26acc0bf9a75a7ce4bf748a7ad2017908"
ARCHIVE = "e1afd0b6923f0579ec06c5e81855dfa8e4b45e32f23ccbfb131d02767852d77a"
EXCLUDED = (
    "audio_sdl.go", "system_sdl.go", "stdout_windows.go", "util_desktop.go",
    "font_gl33.go", "font_gles32.go", "font_vk.go",
    "render_gl33.go", "render_gles32.go", "render_vk.go",
)


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def replace(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected one source anchor: {old[:100]!r}")
    return text.replace(old, new, 1)


def cut(text, start, end, replacement):
    if text.count(start) != 1:
        raise ValueError(f"Expected one block start: {start!r}")
    low = text.index(start)
    high = text.index(end, low)
    return text[:low] + replacement + text[high:]


def redefine(text, name, body):
    expression = rf"(?m)(^func (?:\([^)]+\) )?{re.escape(name)}\([^\n]*\) [^\n]*\{{\n|^func (?:\([^)]+\) )?{re.escape(name)}\([^\n]*\) \{{\n).*?^}}"
    result, matches = re.subn(expression, lambda match: match[1] + body + "\n}", text,
                              flags=re.MULTILINE | re.DOTALL)
    if matches != 1:
        raise ValueError(f"Expected exactly one definition for {name}, found {matches}")
    return result


def exclude(text):
    package = re.search(r"(?m)^package[ \t]+[A-Za-z_][A-Za-z_0-9]*\b", text)
    if package is None:
        raise ValueError("Excluded Go file has no package clause")
    header = text[:package.start()]
    modern = re.compile(r"(?m)^//go:build[ \t]+([^\n]+)\n")
    legacy = re.compile(r"(?m)^//[ \t]+\+build[ \t]+[^\n]+\n")
    constraints = modern.findall(header)
    if len(constraints) > 1:
        raise ValueError("Excluded Go file already has multiple //go:build directives")
    if not constraints and legacy.search(header):
        raise ValueError("Excluded Go file uses legacy-only constraints")
    condition = "!observer_cpu"
    if constraints:
        condition += f" && ({constraints[0].strip()})"
    comments = legacy.sub("", modern.sub("", header)).strip("\n")
    if comments:
        comments += "\n\n"
    return f"//go:build {condition}\n\n" + comments + text[package.start():]


def main_source(text):
    text = replace(text, '\t"github.com/veandco/go-sdl2/sdl"\n', "")
    text = replace(text, "\theadlessInit()\n", "\theadlessInit()\n\tcpuCheckScenario()\n")
    text = cut(text, '\tif runtime.GOOS == "android" {\n\t\tLogcat("Inside realMain...")',
               "\n\t// Handle Permissions and Directory Creation", '\tsys.baseDir = "./"\n')
    text = replace(text, '''\tif runtime.GOOS == "android" {
		sdl.InitSubSystem(sdl.INIT_JOYSTICK)
		sdl.InitSubSystem(sdl.INIT_GAMECONTROLLER)
		Logcat("LOG: Subsystems initialized!")
	}

''', "")
    text = replace(text, "\theadlessSeed(sys.luaLState)\n",
                   "\theadlessSeed(sys.luaLState)\n\tcpuRestrictLua(sys.luaLState)\n")
    return text


def system_source(text):
    text = cut(text, "\t// Select the renderer first", "\t// Init renderer", '''	gfx, gfxFont = &cpuRenderer{}, &cpuFontRenderer{}
	if len(s.cfg.Video.ExternalShaders) != 0 {
		cpuReject("external postprocessing shaders")
	}
	s.window, err = s.newWindow(int(s.scrrect[2]), int(s.scrrect[3]))
	chk(err)

''')
    text = replace(text, "\tspeaker = &SDLSpeaker{}\n\tspeaker.Init(beep.SampleRate(sys.cfg.Sound.SampleRate), audioOutLen)\n",
                   "\tspeaker = &cpuSpeaker{}\n\tchk(speaker.Init(beep.SampleRate(sys.cfg.Sound.SampleRate), audioOutLen))\n")
    text = cut(text, '\tif runtime.GOOS != "android" {\n\t\t// So now that we have a window we add an icon.',
               "\treturn l\n", "")
    for package in ("bufio", "image", "io", "path"):
        if not re.search(rf"\b{package}\s*\.", text):
            text = replace(text, f'\t"{package}"\n', "")
    return text


def without_sdl_binding(text):
    adapter = HERE.joinpath("reference_cpu_windows.go").read_text(encoding="utf-8")
    constants = set(re.findall(r"(?m)^[ \t]+cpuSDL_([A-Za-z0-9_]+)[ \t]+", adapter))
    types = {"Keycode": "cpuKeycode", "Keymod": "cpuKeymod", "GameControllerButton": "cpuControllerButton"}

    def substitute(match):
        symbol = match[1]
        if symbol in types:
            return types[symbol]
        if symbol in constants:
            return "cpuSDL_" + symbol
        raise ValueError(f"Unsupported SDL binding symbol: {symbol}")

    text = replace(text, '\t"github.com/veandco/go-sdl2/sdl"\n', "")
    return re.sub(r"\bsdl\.([A-Za-z_][A-Za-z_0-9]*)", substitute, text)


def input_source(text):
    for package in ("encoding/binary", "encoding/hex", "math", "os", "strings"):
        text = replace(text, f'\t"{package}"\n', "")
    for name, replacement in {
        "UpdateGamepadMappings": '\tcpuReject("loading physical controller mappings")',
        "GetMaxJoystickCount": "\treturn 0",
        "IsJoystickPresent": "\treturn false",
        "GetJoystickName": '\tcpuReject("reading a physical controller name")\n\treturn ""',
        "GetJoystickAxes": '\tcpuReject("reading physical controller axes")\n\treturn [6]float32{}',
        "GetJoystickButtons": '\tcpuReject("reading physical controller buttons")\n\treturn nil',
        "GetJoystickPath": '\tcpuReject("reading a physical controller path")\n\treturn ""',
        "GetJoystickGUID": '\tcpuReject("reading a physical controller GUID")\n\treturn ""',
        "RumbleController": '''	if joy >= 0 && joy < len(sys.joystickConfig) {
		cpuReject("physical controller rumble")
	}''',
        "getJoystickKey": '\tcpuReject("polling a physical controller binding")\n\treturn "", -1',
    }.items():
        text = redefine(text, name, replacement)
    text = replace(text, "\tcontrollers     [MaxPlayerNo]*sdl.GameController\n", "")
    return without_sdl_binding(text)


def script_source(text):
    for feature in ("enterNetPlay", "enterReplay", "replayRecord", "screenshot"):
        key = f'\tluaRegister(l, "{feature}", func(*lua.LState) int {{\n'
        text = replace(text, key, key + f'\t\tcpuReject("{feature}")\n')
    return replace(text, "\t\tsys.gameMode = strArg(l, 1)\n",
                   "\t\tmode := strArg(l, 1)\n\t\tcpuCheckMode(mode)\n\t\tsys.gameMode = mode\n")


def prepend_rejection(text, marker, feature):
    return replace(text, marker, marker + f'\tcpuReject("{feature}")\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("src", type=Path, help="src directory written by the pinned headless prepare.py")
    args = parser.parse_args()
    root = args.src.resolve()
    if root.name != "src" or root.parent.name != "Ikemen-GO-" + UPSTREAM:
        parser.error("expected an isolated pinned upstream src directory")
    provenance = json.loads((root.parent.parent / "provenance.json").read_bytes())
    required = dict(upstream_commit=UPSTREAM, source_sha256=ARCHIVE,
                    observer_patch_sha256=HOOK, observer_shim_sha256=SHIM)
    if any(provenance.get(key) != value for key, value in required.items()):
        parser.error("upstream or observer provenance differs from the pinned input")
    if sha((root / "reference_headless.go").read_bytes()) != SHIM:
        parser.error("original observer source differs")
    overlays = {
        "main.go": main_source,
        "system.go": system_source,
        "input.go": without_sdl_binding,
        "input_sdl.go": input_source,
        "dllsearch_windows.go": lambda text: replace(text, '\t\t"SDL2*.dll",\n', ""),
        "script.go": script_source,
        "video_ffmpeg.go": lambda text: prepend_rejection(
            text,
            "func (bgv *bgVideo) Open(filename string, volume int, sm BgVideoScaleMode, sf BgVideoScaleFilter, loop bool) error {\n",
            "background video"),
        "model.go": lambda text: prepend_rejection(prepend_rejection(
            text, "func loadEnvironment(filepath string) (*Environment, error) {\n", "3D environment"),
            "func loadglTFModel(filepath string) (*Model, error) {\n", "glTF model"),
        **{file: exclude for file in EXCLUDED},
    }
    receipt = dict(required, cpu_tag="observer_cpu", files={})
    changed = {}
    for name, transform in overlays.items():
        data = (root / name).read_bytes()
        amended = transform(data.decode("utf-8").replace("\r\n", "\n")).encode("utf-8")
        if data == amended:
            raise ValueError(f"No CPU overlay change for {name}")
        changed[name] = amended
        receipt["files"][name] = {"before": sha(data), "after": sha(amended)}
    # Preserve the original pure aspect calculation, which has no device calls.
    sdl = (root / "system_sdl.go").read_text(encoding="utf-8")
    viewport = re.search(r"(?m)^func \(w \*Window\) GetScaledViewportSize\(\).*?^}", sdl, re.DOTALL)
    if viewport is None:
        raise ValueError("Original viewport calculation not found")
    overlay = "reference_cpu_windows.go"
    target = root / overlay
    index = root.parent / "cpu-observer-provenance.json"
    if target.exists() or index.exists():
        parser.error("expected a fresh unmodified destination")
    changed[overlay] = (HERE.joinpath(overlay).read_text(encoding="utf-8") + "\n" + viewport[0] + "\n").encode()
    receipt["files"][overlay] = {"before": None, "after": sha(changed[overlay])}
    for name, data in changed.items():
        (root / name).write_bytes(data)
    with index.open("x", encoding="utf-8", newline="\n") as stream:
        json.dump(receipt, stream, indent=2)
        stream.write("\n")
    print(index)


if __name__ == "__main__":
    main()
