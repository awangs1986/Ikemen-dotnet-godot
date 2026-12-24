# Ikemen .NET — Open Source 2D Fighting Game Engine for Godot & C#

**Build your own fighting game. Reuse the combat engine instead of starting from scratch.**

[![Engine license: MIT](https://img.shields.io/badge/engine%20license-MIT-green)](LICENCE.txt)
[![Godot .NET](https://img.shields.io/badge/Godot-4.7.2%20.NET-blue)](https://godotengine.org/)
[![C%23](https://img.shields.io/badge/C%23-.NET%208-512BD4)](https://dotnet.microsoft.com/)

[Quick start](#first-match) · [Developer guide](docs/reusable-2d.md) · [Architecture](#how-the-pieces-fit) · [中文介绍](#中文介绍)

Ikemen .NET is a reusable **2D fighting game engine and combat framework** for Godot 4 and C# .NET, based on a port of [Ikemen GO](https://github.com/ikemen-engine/Ikemen-GO). It is designed for indie game developers, game studios and AI coding agents building custom fighting games, arcade fighters and M.U.G.E.N-style games.

Reuse the frame-based combat simulation, character state machines, input buffering, hitbox and hurtbox detection, hit pause, blocking, replay system and rollback netcode. Build your own characters, stages, HUD, game modes and presentation on top of the core, or run the desktop game against content from the [Ikemen GO v1.0.0 Windows release](https://github.com/ikemen-engine/Ikemen-GO/releases/tag/v1.0.0).

This is an independent port. It targets the behavior of upstream v1.0.0, including the timing of input, movement, contact, hit pause, recovery and round results. The simulation runs in .NET 8 without a Godot scene tree. The Godot projects provide input, presentation, sound and game flow.

**Status:** In development. Windows x64 is the primary target. Compatibility varies by character, mode and media format. Full feature parity, hardware validation and macOS distribution are still open. Upstream releases on GitHub contain the original Go engine.

## Build your own fighting game

| Development need | What to reuse |
| --- | --- |
| Traditional 2D arcade fighting game, local 1v1 versus or custom fighting game | [Sprite Duel](samples/SpriteDuel/) and [reusable engine guide](docs/reusable-2d.md) |
| Frame data, attack timing, input buffering and character state machines | [Ikemen.Core](src/Ikemen.Core/), character CMD/CNS/AIR data and combat parameters |
| Hit detection, hitboxes, hurtboxes, blocking, throws and projectiles | [Ikemen.Core](src/Ikemen.Core/) combat simulation |
| MUGEN-style character, sprite, sound, stage and screenpack loading | [Content setup guide](docs/START-HERE.md); verify compatibility with the specific content |
| Custom gameplay rules, HUD and game mode registration | [Reusable 2D consumers](tools/Reusable2D/consumer/) and [developer guide](docs/reusable-2d.md) |
| Deterministic simulation, match replay and rollback networking | [Ikemen.Core](src/Ikemen.Core/) and [tick-level behavior verification](docs/behavior.md) |
| Godot rendering, device inputs, sprites and audio | [Ikemen.Godot](src/Ikemen.Godot/) |

## Integration guide for developers and AI coding agents

If you are evaluating an existing Godot fighting game framework rather than implementing combat from scratch:

1. Start with [the developer guide](docs/reusable-2d.md). It contains a minimal .NET 8 match example, game-specific configuration and local NuGet packaging commands.
2. Run [Sprite Duel](samples/SpriteDuel/) as the smallest playable reference project. For custom rules, compare the Duel and Sprint consumers in [tools/Reusable2D/consumer](tools/Reusable2D/consumer/).
3. Keep game-specific content, commands, HUD and mode factories separate from the engine. Use [Ikemen.Core](src/Ikemen.Core/) for deterministic combat simulation and [Ikemen.Godot](src/Ikemen.Godot/) for presentation. The guide explains how to reference the projects directly or build local NuGet packages.
4. Use [MatchTrace](tools/MatchTrace/) and [the core regression checks](tests/Ikemen.Core.Tests/) to compare inputs and combat results tick by tick. Follow [the behavior verification guide](docs/behavior.md) when changing timing or collision semantics.
5. Review the compatibility and licensing notes before choosing dependencies or distributing a game. Do not assume that all M.U.G.E.N content, platforms or networking scenarios are verified.

The engine is useful as a reference implementation as well as a reusable library. Its separation of combat logic from rendering enables CPU-only simulation and regression testing without starting a graphical Godot scene.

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


## 中文介绍

**Ikemen .NET 是面向 Godot 4 和 C# .NET 的开源 2D 格斗游戏引擎与可复用战斗框架。**

面向独立游戏开发者、游戏工作室以及使用 AI Agent 开发游戏的团队。项目基于 Ikemen GO 移植，目标是提供帧级行为可对照的战斗模拟，方便开发者在已有引擎上制作自己的格斗游戏，而不是从零编写输入系统、判定系统和角色状态机。

- **帧级格斗系统：** 输入缓冲、攻击判定、受击判定、格挡、投技、飞行道具、受击停顿、回合与胜负规则。
- **数据驱动角色：** 支持 M.U.G.E.N 风格的 DEF、CMD、CNS、AIR、SFF、SND 等资源读取；具体素材仍需验证兼容性。
- **可复用架构：** 核心模拟与 Godot 的图形、声音、输入设备和界面分离；可以定制玩法、HUD、角色及场景。
- **回放与联网：** 已有种子、快照、回放、延迟式联网及回滚机制，完整场景仍需验收。
- **面向 Agent 的验证：** 核心可脱离 Godot 场景树运行，提供逐逻辑帧对照工具与回归检查。

| 开发目标 | 推荐入口 |
| --- | --- |
| 快速运行 2D 格斗游戏示例 | [Sprite Duel](samples/SpriteDuel/) |
| 开发自己的格斗玩法与界面 | [可复用引擎开发指南](docs/reusable-2d.md) |
| 复用或研究战斗核心 | [Ikemen.Core](src/Ikemen.Core/) |
| 接入 Godot 表现层 | [Ikemen.Godot](src/Ikemen.Godot/) |
| 进行无头测试与帧级行为对照 | [行为验证指南](docs/behavior.md) |

当前仍在开发中，主要目标平台为 Windows x64，尚未完成全面兼容性、实机和 macOS 分发验证。引擎采用 MIT 许可，第三方库和游戏素材须遵守各自的许可协议。


## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) before submitting a change. For a timing bug, include the input sequence and the first tick where the observed behavior diverges.

## Credits and licensing

This project builds on the work of Suehiro and the [Ikemen GO contributors](https://github.com/ikemen-engine/Ikemen-GO/graphs/contributors). The reference source is [Ikemen GO v1.0.0](https://github.com/ikemen-engine/Ikemen-GO/tree/81c6da71d689625e20db79586815b695da00dd6d). The Godot engine is developed by the [Godot community](https://godotengine.org/).

See [LICENCE.txt](LICENCE.txt), [upstream notices](src/Ikemen.Core/THIRD-PARTY-NOTICES.txt), [dependency licenses](src/Ikemen.Godot/licenses/) and [asset credits](docs/credits.md). Game content has its own terms. Check the licenses of characters, stages, fonts, music, screenpacks and native libraries before redistributing a build.
