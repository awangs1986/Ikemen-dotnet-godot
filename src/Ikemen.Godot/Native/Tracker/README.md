# Tracker music

The native extension uses libxmp to play MOD, XM, S3M and IT files. The [build script](../../../../tools/Ikemen.NativeAudio/build.py) verifies the source archive and applies [the P61A bounds patch](../../../../tools/Ikemen.NativeAudio/libxmp-p61a-sample-bounds.patch) before building the static library.

The tracker handles its own sequence looping. Do not assume that a loop position expressed in WAV sample frames will have the same meaning for a module. Keep the generated libxmp notices with distributed builds.
