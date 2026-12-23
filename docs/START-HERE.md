# Build the Windows desktop game

This guide covers the full desktop host. For a quick source-only match, start with [Sprite Duel](../samples/SpriteDuel/). For an independent game, use the [2D developer guide](reusable-2d.md).

## What you need

- Windows x64, the .NET 8 SDK, [Godot 4.7.2 stable .NET](https://godotengine.org/download/archive/4.7.2-stable/) and matching .NET Windows export templates.
- Python 3.12 or later, with `python` on PATH.
- For the native audio extension, a compatible POSIX build environment with `sh`, `make`, `patch`, Zig 0.17.1 and a Godot 4.7.2 executable for the build host. The Windows target alone does not install those tools.
- The unmodified [Ikemen GO v1.0.0 Windows ZIP](https://github.com/ikemen-engine/Ikemen-GO/releases/download/v1.0.0/Ikemen_GO-v1.0.0-windows.zip). Keep it outside the repository. The [version lock](../.scratch/ikemen-godot-port/upstream/baseline.lock.json) records the reference source and archive digests.

Run the commands from the repository root. Use new output directories outside the source tree. Stop at the first error.

## 1. Prepare native audio

[The builder](../tools/Ikemen.NativeAudio/build.py) compiles the SFX effect and music stream extension. It checks the libxmp and FLAC downloads and applies the bundled libxmp patch. For a POSIX build host with the toolchain installed, specify paths to native host tools and select the Windows target.

```sh
python3 tools/Ikemen.NativeAudio/build.py --godot "$GODOT" --zig "$ZIG" --target windows-x64
```

The automatic Zig bootstrap targets Linux x86-64 only. Plain Windows PowerShell does not supply the Unix build tools used by the decoder build. If cross-building, transfer the generated Windows files into the same relative project directory on Windows before importing the project. The native files belong in `samples/InputInspector/native/audio_ducking/`. Keep `ikemen_sfx.gdextension`, `ikemen_sfx.dll`, `libFLAC-NOTICES.txt` and `libxmp-NOTICES.txt` together. The builder also registers the descriptor in the project’s local `.godot/extension_list.cfg`. Ensure the Windows editor discovers the extension before exporting.

## 2. Export the host

Set the two input paths below to the local Godot .NET console executable and the original release ZIP. Install the matching export templates in Godot before exporting.

```powershell
$godot = 'C:\SDK\Godot_v4.7.2-stable_mono_win64_console.exe'
$stock = 'C:\Games\Ikemen_GO-v1.0.0-windows.zip'
$work = Join-Path (Split-Path -Parent $PWD.Path) 'ikemen-build'
if (Test-Path $work) { throw 'Choose a new output directory.' }
$hostDir = (New-Item -ItemType Directory -Path "$work\host").FullName

dotnet publish src/Ikemen.WindowsLauncher -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $hostDir
if ($LASTEXITCODE) { throw 'Launcher publish failed.' }
dotnet build samples/InputInspector/InputInspector.csproj
if ($LASTEXITCODE) { throw 'C# build failed.' }
& $godot --headless --editor --path samples/InputInspector --import
if ($LASTEXITCODE) { throw 'Godot import failed.' }
& $godot --headless --path samples/InputInspector --export-release 'Windows Desktop' "$hostDir\IkemenGame.exe"
if ($LASTEXITCODE) { throw 'Godot export failed.' }
Copy-Item 'samples/InputInspector/native/audio_ducking/*-NOTICES.txt' $hostDir
python samples/InputInspector/tests/check_export.py $hostDir --native-audio
if ($LASTEXITCODE) { throw 'Check the managed payload and native audio extension.' }
```

`Ikemen.exe` is the command-line launcher. `IkemenGame.exe` is the Godot export. Keep both with the generated .NET data folder. Check the editor log as well as the exit status.

## 3. Assemble and run

```powershell
python tools/assemble_windows_release.py --host $hostDir --archive $stock --output "$work\release"
if ($LASTEXITCODE) { throw 'Assembly failed. Check the ZIP version and destination.' }
Set-Location "$work\release\game"
.\Ikemen.exe
```

The assembler verifies the source ZIP, skips the upstream executable and replaced system scripts, and places the content next to the port. It writes an installation manifest outside `game`. This is a local build. Check all content and library licenses before distributing it.

For a CPU match that writes a local result, use the game directory as the working directory. Use a fresh log filename if you want to keep an earlier run.

```powershell
.\Ikemen.exe -p1 kfm_zss -p2 kfm_zss -s stages/kfm.def -p1.ai 8 -p2.ai 8 -rounds 1 -time 9 -log quick-match.log
```

## Troubleshooting

| Symptom | Where to look |
| --- | --- |
| The editor cannot build C# | Confirm the .NET edition, SDK and export templates match. |
| The host cannot find a motif or character | Launch from the assembled game directory. A bare export contains no full roster. |
| The native music extension is missing | Check the staged extension descriptor, target architecture and exported DLL. |
| A WebM file will not play | Check the FFmpeg 7.1 libraries in the assembled game’s `lib` directory. The managed binding alone does not decode video. |
| A custom system identifier fails to load | Register the corresponding mode factory. See the [developer guide](reusable-2d.md). |
