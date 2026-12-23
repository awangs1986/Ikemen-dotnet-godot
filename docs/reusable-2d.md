# Build your own fighting game

Start with [Sprite Duel](https://github.com/awangs1986/Ikemen-dotnet-godot/tree/develop/samples/SpriteDuel) for a playable example. Use the small Duel and Sprint consumers under `tools/Reusable2D/consumer` to see how two games can share the engine while keeping separate rules and presentation.

## Pick the right layer

| Change | Starting point |
| --- | --- |
| Fighters, palette, stage and wins needed | Your game's `reference/match.json` |
| Command sequences and transitions | Character CMD and state files |
| Attack timing and reach | AIR action elements, attack boxes and state controllers |
| Hit pause or command windows | `CombatParameters` on a `MatchSetup` |
| Menus, mode progression and the HUD | Game-owned scenes and mode factories |
| Device input, rendering and mixing | `Ikemen.Godot` |
| New simulation semantics | `Ikemen.Core` and a focused regression case |

## Start a match without Godot

Reference `src/Ikemen.Core/Ikemen.Core.csproj` from a .NET 8 console project. Extract `samples/SpriteDuel/content/duel.zip` into a separate directory. Pass that directory as the first argument to your console program.

```csharp
using System;
using System.IO;
using Ikemen.Core;
using Ikemen.Core.Combat;

var root = Path.GetFullPath(args[0]);
const string robot = "chars/hit-confirm/robot.def";
var modes = new DesktopGameModes<MatchSetup>();
modes.Register("reference/match.lua", startup => new MatchSetup(
    robot, robot, "stages/robot-duel.def", "reference/fight.def",
    startup.ConfigPath) { MatchWins = 2 });

var setup = modes.Open(root, ["-config", "reference/config.ini"], persist: false);
var match = setup.Load(root).Start(783);
var frame = match.Step(new TwoPlayerInputFrame(0, InputBits.None, InputBits.None));
Console.WriteLine($"frame={frame.Frame} next={match.NextFrame} life={frame.Player1.Life}");
```

The first frame is numbered 0. The next input belongs to frame 1. The string `reference/match.lua` identifies the mode registered in C#; this example does not execute Lua.

## Wire the game into Godot

1. Look at `tools/Reusable2D/consumer/ConsumerGame.cs`. It opens the content root, samples the input assigned to the current logic tick and passes the resulting frame to the display and sound code.
2. Compare `duel/Game.cs` with `sprint/Game.cs`. Each registers a mode and implements `PresentHud`. The configured `System` identifier must match the registered key.
3. Copy the content to a separate game directory before editing. For a simple experiment, switch the stage between `stages/robot-duel.def` and `stages/hit-confirm.def`. Observe the difference in starting distance.
4. Redrawing the HUD must not call `match.Step` a second time. Read the same `CombatFrame` for each presentation of that tick.

## Package the libraries

Run from the repository root. Use a fresh local package directory and a version of your choice.

```powershell
dotnet pack src/Ikemen.Core -c Release -o ../ikemen-packages -p:PackageVersion=0.1.0
dotnet pack src/Ikemen.Godot -c Release -o ../ikemen-packages -p:PackageVersion=0.1.0
```

Add that directory as a NuGet source for your game. A Godot .NET project can reference `Ikemen.Godot` at the chosen version. It depends on `Ikemen.Core`. Keep character data, input configuration, save paths and game-specific scenes in your own project.

The packages do not embed the full game or native media stack. For native audio, stage the matching extension for your project with the builder's `--project` option. WebM playback needs FFmpeg libraries for the target platform. See the [Windows build guide](https://github.com/awangs1986/Ikemen-dotnet-godot/blob/develop/docs/START-HERE.md).
