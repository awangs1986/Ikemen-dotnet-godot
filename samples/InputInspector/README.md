# Desktop game

This is the main Godot .NET project for the Ikemen GO port. Despite its historical name, it starts [DesktopGame.tscn](DesktopGame.tscn). [DesktopGame.cs](DesktopGame.cs) registers the supported systems and opens the chosen game mode.

Use the [Windows build guide](../../docs/START-HERE.md) to prepare game content and native audio. A standard Godot export alone does not include the upstream Windows game. For a small match with bundled content, open [Sprite Duel](../SpriteDuel/) instead.

## Where to make changes

- [VersusMode.cs](VersusMode.cs) coordinates host refreshes, menu transitions and matches.
- [VersusBattle.cs](VersusBattle.cs) routes input into an active match and handles presentation.
- [ArcadeFlow.cs](ArcadeFlow.cs) coordinates the arcade sequence, including selection and transitions.
- [The C# simulation](../../src/Ikemen.Core/Combat/) owns combat state. Inspect it when the first wrong value is already present in a combat frame.

Use `--ikemen-root` after Godot's `--` separator when launching with a prepared external content directory. Use the launcher for the exported Windows game. Keep your own saves outside the source tree.
