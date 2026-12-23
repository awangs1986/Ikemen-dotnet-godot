#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 2 || $# -gt 4 ]]; then
    echo 'Usage: bash verify_linux.sh GODOT LIBIKEMEN_SFX.SO [FPS] [effect|direct|stall]' >&2
    exit 2
fi

godot=$(realpath "$1")
effect_library=$(realpath "$2")
fps=${3:-60}
mode=${4:-stall}
sources=$(dirname "$(realpath "${BASH_SOURCE[0]}")")
run=$(mktemp -d "${IKEMEN_SFX_TMPDIR:-/tmp}/ikemen-sfx-probe.XXXXXXXX")
mkdir "$run/.godot" "$run/pulse"
cp "$effect_library" "$run/libikemen_sfx.so"
cp "$sources/pcm_probe.gd" "$run/pcm_probe.gd"
cat > "$run/project.godot" <<'PROJECT'
config_version=5

[application]
config/name="Ikemen SFX PCM probe"

[audio]
driver/mix_rate=44100

[rendering]
renderer/rendering_method="gl_compatibility"
PROJECT
cat > "$run/ikemen_sfx.gdextension" <<'EXTENSION'
[configuration]
entry_symbol = "ikemen_sfx_library_init"
compatibility_minimum = "4.7"

[libraries]
linux.x86_64 = "res://libikemen_sfx.so"
EXTENSION
printf 'res://ikemen_sfx.gdextension\n' > "$run/.godot/extension_list.cfg"

export PULSE_SERVER="unix:$run/pulse/socket" PULSE_SINK=ikemen_sfx_probe
export PULSE_RUNTIME_PATH="$run/pulse" PULSE_STATE_PATH="$run/pulse"
DBUS_SESSION_BUS_ADDRESS="unix:path=$run/pulse/unused-dbus" \
    pulseaudio -n --daemonize=no --use-pid-file=no --exit-idle-time=-1 --log-target=stderr \
    --load="module-native-protocol-unix socket=$run/pulse/socket" \
    --load="module-null-sink sink_name=ikemen_sfx_probe rate=44100 channels=2" \
    > "$run/pulse.log" 2>&1 &
pulse_pid=$!
trap 'kill "$pulse_pid" 2>/dev/null || true; wait "$pulse_pid" 2>/dev/null || true' EXIT
for _ in {1..40}; do
    if pactl info > "$run/pactl.log" 2>&1; then break; fi
    sleep .05
done
printf 'Probe logs: %s\n' "$run"
pactl info | grep -E '^Server Name|^Default Sample Specification|^Default Sink'

timeout 20 "$godot" --path "$run" --display-driver headless --audio-driver PulseAudio \
    --script res://pcm_probe.gd -- "$fps" "$mode" |& tee "$run/godot.log"
