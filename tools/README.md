# Development tools

The game does not depend on a local Go checkout. The reference tools use upstream code to investigate differences.

- [Ikemen.NativeAudio](Ikemen.NativeAudio/) builds the native audio extension. See [Windows build instructions](../docs/START-HERE.md).
- [Reusable2D](Reusable2D/) contains example consumers and package verification code. Its Windows installer expects a separately assembled author kit with a package feed and manifest.
- [AirTimeline](AirTimeline/), [CommandInspector](CommandInspector/) and [StateInspector](StateInspector/) help inspect authored data.
- [CharacterImport](CharacterImport/) and [SoundInspector](SoundInspector/) inspect character and audio packages.
- [MatchTrace](MatchTrace/) emits simulation data. [The comparison guide](../docs/behavior.md) explains how to use first differences.
- [ikemen-reference](ikemen-reference/) contains sample content, observer sources and fixtures for the original engine. Some specialized checks require separately prepared data.

Use a new output directory for each experiment. Avoid committing generated installations, machine-specific logs or player profiles.
