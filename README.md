# Ikemen GO for Godot .NET

A C# port of [Ikemen GO](https://github.com/ikemen-engine/Ikemen-GO) to **Godot 4.7.2 .NET**. Build a 2D fighting game with your own characters and rules, or run the desktop game against content from the [Ikemen GO v1.0.0 Windows release](https://github.com/ikemen-engine/Ikemen-GO/releases/tag/v1.0.0).

This is an independent port. It targets the behavior of upstream v1.0.0, including the timing of input, movement, contact, hit pause, recovery and round results. The simulation runs in .NET 8 without a Godot scene tree. The Godot projects provide input, presentation, sound and game flow.

**Status:** In development. Windows x64 is the primary target. Compatibility varies by character, mode and media format. Full feature parity, hardware validation and macOS distribution are still open. Upstream releases on GitHub contain the original Go engine.

## Choose a starting point

| I want to… | Start here |
| --- | --- |
| Play a small local match without downloading a game archive | [Sprite Duel](samples/SpriteDuel/) |
| Run the port with the original theme, roster and stages | [Build and assemble the Windows game](docs/START-HERE.md) |
| Create a game with different rules and a custom HUD | [Developer guide](docs/reusable-2d.md) |
| Investigate a gameplay difference | [Compare a match tick by tick](docs/behavior.md) |

## First match

Install [Godot 4.7.2 stable **.NET**](https://godotengine.org/download/archive/4.7.2-stable/) and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The standard Godot editor cannot build the C# projects.

```powershell
git clone https://github.com/awangs1986/Ikemen-dotnet-godot.git
cd Ikemen-dotnet-godot
dotnet build samples/SpriteDuel/SpriteDuel.csproj
```

Import [samples/SpriteDuel/project.godot](samples/SpriteDuel/project.godot) in the Godot .NET project manager and press **F5**. Walk into range before attacking. The two fighters share a keyboard.

| Action | Player 1 | Player 2 |
| --- | --- | --- |
| Move | A / D | Left / Right |
| Jump / crouch | W / S | Up / Down |
| Light strike | F | J |
| Sweep | H | L |
| Block | Hold away from the opponent | Hold away from the opponent |

Sprite Duel includes a small practice stage and two sprite fighters. The full game uses a different project, [InputInspector](samples/InputInspector/), and its own input profiles. The original full game archive is not bundled.

## What the port implements

- **Combat:** buffered directional commands, character state controllers, hit and hurt boxes, blocking, throws, projectiles, helpers, team rules, round clocks and KO resolution.
- **Content:** loaders for M.U.G.E.N-style DEF, CMD, CNS, AIR, SFF and SND data, plus stage and screenpack definitions.
- **Game flow:** title and character selection, arcade campaigns, training, local versus, survival, results and replay menus.
- **Playback and networking:** seeded matches, snapshots, replay readers and writers, delay-based netplay and rollback. See the [verification guide](docs/behavior.md) for the limits of a single successful run.
- **Game development:** C# mode registration, per-match timing settings, sprite and HUD adapters, and a separate experimental skeletal presentation extension.

The port implements game behavior in C#. Some data still contains upstream names such as `reference/match.lua`. A registered mode can resolve that name directly to a C# factory. Arbitrary Lua mods are not supported by the game runtime. Go patches and Lua fixtures under the reference tools are for comparison with the original engine.

## How the pieces fit

```text
Game project  ──►  Ikemen.Godot  ──►  Godot 4.7.2 .NET
     │                   │
     └─────────────► Ikemen.Core ◄──  headless .NET tools
```

| Directory | Responsibility |
| --- | --- |
| [src/Ikemen.Core](src/Ikemen.Core/) | Character loading, commands, simulation, snapshots, replay and networking |
| [src/Ikemen.Godot](src/Ikemen.Godot/) | Device sampling, sprite presentation, screenpacks, audio and video |
| [src/Ikemen.WindowsLauncher](src/Ikemen.WindowsLauncher/) | Windows command-line entry point and content-root handling |
| [samples](samples/) | Playable examples, the desktop game and shared presentation code |
| [extensions](extensions/) | Optional extensions outside the core game loop |
| [tests](tests/) and [tools](tools/) | Regression programs, content inspectors, reference fixtures and packaging tools |

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) before submitting a change. For a timing bug, include the input sequence and the first tick where the observed behavior diverges.

## Credits and licensing

This project builds on the work of Suehiro and the [Ikemen GO contributors](https://github.com/ikemen-engine/Ikemen-GO/graphs/contributors). The reference source is [Ikemen GO v1.0.0](https://github.com/ikemen-engine/Ikemen-GO/tree/81c6da71d689625e20db79586815b695da00dd6d). The Godot engine is developed by the [Godot community](https://godotengine.org/).

See [LICENCE.txt](LICENCE.txt), [upstream notices](src/Ikemen.Core/THIRD-PARTY-NOTICES.txt), [dependency licenses](src/Ikemen.Godot/licenses/) and [asset credits](docs/credits.md). Game content has its own terms. Check the licenses of characters, stages, fonts, music, screenpacks and native libraries before redistributing a build.
