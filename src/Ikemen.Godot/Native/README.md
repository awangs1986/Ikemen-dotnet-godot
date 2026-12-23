# Native audio

The [build tool](../../../tools/Ikemen.NativeAudio/build.py) creates a GDExtension for Godot 4.7.2 using the C interface dumped by the editor. The exported entry point is `ikemen_sfx_library_init`.

- [Sfx](Sfx/) handles stereo filtering, clipping and the optional adaptive gain used for sound effects.
- [Music](Music/) provides native PCM streaming and FLAC decoding. It supports playback positions and loop boundaries in source samples.
- [Tracker](Tracker/) uses the libxmp backend for module music. libxmp 4.7.2 and libFLAC 1.5.0 are linked into the extension.

The build stages `ikemen_sfx.gdextension` and platform libraries under the game project. Keep the generated license notices. See the [desktop build guide](../../../docs/START-HERE.md).
