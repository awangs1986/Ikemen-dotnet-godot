# Contributing

Start a topic branch from `develop`. Keep changes to combat rules, presentation and game-specific content separate where possible.

## Reproduce first

1. Choose a deterministic starting position, character pair, seed and input sequence.
2. Identify the first incorrect state, event or tick. State whether you observed it in the original game, the port, or both.
3. Fix the first incorrect decision. Add a nearby case that should keep its old behavior, such as a strike that misses by one unit.
4. Report the platform, tool versions, commands run and any missing checks. See [behavioral comparisons](docs/behavior.md).

For changes to the Godot adapter, verify the visible result as well as the simulation. For a new game mode, prefer an example in the game project before adding a core abstraction.

## What to include

Include the smallest relevant source change and a redistributable example. Use relative paths. Keep local profiles, saved games, private logs, authentication data, exported builds and third-party game archives out of version control. Preserve the license and attribution of every dependency and asset you add.
