extends SceneTree

var dry: AudioStreamPlayer
var wet: AudioStreamPlayer
var capture: AudioEffectCapture
var effect: AudioEffect
var rate: int
var direct: bool
var stall: bool
var stall_frames := 0
var next_play := 0
var scheduled := 0
var processed := 0
var onsets := [[], []]
var last_loud := [-44100, -44100]
var peak := [0.0, 0.0]
var off_ratio := 0.0
var started := -1
var began_at := 0

func _initialize() -> void:
    call_deferred("begin")

func begin() -> void:
    var args := OS.get_cmdline_user_args()
    direct = args.has("direct")
    stall = args.has("stall")
    Engine.max_fps = int(args[0])
    rate = int(AudioServer.get_mix_rate())
    if AudioServer.get_driver_name() != "PulseAudio" or not ClassDB.class_exists(&"IkemenSfxEffect"):
        printerr("Driver/extension unavailable: ", AudioServer.get_driver_name())
        quit(1)
        return
    AudioServer.add_bus()
    AudioServer.set_bus_name(1, &"SfxProbe")
    AudioServer.set_bus_send(1, &"Master")
    if not direct:
        effect = ClassDB.instantiate(&"IkemenSfxEffect") as AudioEffect
        if not is_instance_valid(effect):
            printerr("AudioEffect could not be instantiated")
            quit(2)
            return
        effect.call("configure", false, 0.5, rate)
        AudioServer.add_bus_effect(1, effect)
        if not is_instance_valid(AudioServer.get_bus_effect_instance(1, 0)):
            printerr("AudioEffectInstance could not be instantiated")
            quit(3)
            return
    capture = AudioEffectCapture.new()
    capture.buffer_length = 1.0
    AudioServer.add_bus_effect(0, capture)
    dry = player(true, &"Master")
    wet = player(false, &"Master" if direct else &"SfxProbe")
    start_pilot(256, &"Master")
    if not direct: start_pilot(0, &"SfxProbe")
    var timer := Timer.new()
    timer.wait_time = 0.002
    timer.timeout.connect(check)
    root.add_child(timer)
    timer.start()
    began_at = Time.get_ticks_msec()
    print("PCM_PROBE driver=", AudioServer.get_driver_name(), " rate=", rate, " fps=", Engine.max_fps,
        " direct=", direct, " stall=", stall)

func player(left: bool, bus: StringName) -> AudioStreamPlayer:
    var bytes := PackedByteArray()
    bytes.resize(rate / 10 * 4)
    for frame in range(rate / 10):
        var sample := int(10000 * cos(TAU * 480 * frame / rate))
        bytes.encode_s16(frame * 4 + (0 if left else 2), sample)
    var tone := AudioStreamWAV.new()
    tone.stereo = true
    tone.format = AudioStreamWAV.FORMAT_16_BITS
    tone.mix_rate = rate
    tone.data = bytes
    var p := AudioStreamPlayer.new()
    p.bus = bus
    p.stream = tone
    root.add_child(p)
    return p

# A low-level loop keeps the audio device and Master sample timeline running through silence.
const PILOT := 256.0 / 32768.0
func start_pilot(sample: int, bus: StringName) -> void:
    var bytes := PackedByteArray()
    bytes.resize(4096 * 4)
    for frame in range(4096):
        bytes.encode_s16(frame * 4, sample)
        bytes.encode_s16(frame * 4 + 2, sample)
    var tone := AudioStreamWAV.new()
    tone.stereo = true
    tone.format = AudioStreamWAV.FORMAT_16_BITS
    tone.mix_rate = rate
    tone.data = bytes
    tone.loop_mode = AudioStreamWAV.LOOP_FORWARD
    tone.loop_begin = 0
    tone.loop_end = 4096
    var p := AudioStreamPlayer.new()
    p.stream = tone
    p.bus = bus
    root.add_child(p)
    p.play()

func check() -> void:
    var count := capture.get_frames_available()
    if count > 0:
        for s in capture.get_buffer(count):
            if started >= 0:
                observe(0, abs(s.x - PILOT))
                observe(1, abs(s.y - PILOT))
            processed += 1
    var now := Time.get_ticks_msec()
    if started < 0:
        if processed >= rate / 2:
            started = now
            next_play = started + 250
            print("PCM_WARMUP ms=", now - began_at, " frames=", processed)
        elif now - began_at > 5000:
            printerr("The private PulseAudio stream did not warm up.")
            quit(5)
        return
    if now - started >= 5650:
        var measured := []
        for i in range(min(onsets[0].size(), onsets[1].size())):
            measured.append(onsets[1][i] - onsets[0][i])
        print("PCM_ONSETS left=", onsets[0], " right=", onsets[1], " deltas=", measured)
        var ratio: float = peak[1] / max(peak[0], 0.001)
        var lost := capture.get_discarded_frames()
        var expected_gain: bool = abs(ratio - 1.0) < 0.001 if direct else off_ratio > 0.35 and off_ratio < 0.65 and ratio > 1.2
        var passed: bool = measured.size() == 12 and measured.all(func(delta): return delta == 0) and expected_gain and lost == 0 and (not stall or stall_frames >= rate / 60)
        print("PCM_RESULT trials=", measured.size(), " before_toggle=", off_ratio, " gain=", ratio, " scheduled=", scheduled, " lost=", lost, " stall_frames=", stall_frames, " pass=", passed)
        AudioServer.remove_bus_effect(0, 0)
        AudioServer.remove_bus(1)
        quit(0 if passed else 4)
        return
    if scheduled < 12 and now >= next_play:
        if scheduled == 6 and not direct:
            off_ratio = peak[1] / max(peak[0], 0.001)
            peak = [0.0, 0.0]
            effect.call("configure", true, 0.5, rate)
        dry.play()
        wet.play()
        scheduled += 1
        next_play = now + 400
        print("PCM_SCHEDULE trial=", scheduled, " ms=", now - started)
        if stall and scheduled == 6:
            var before := capture.get_pushed_frames()
            OS.delay_msec(120)
            stall_frames = capture.get_pushed_frames() - before

func observe(channel: int, magnitude: float) -> void:
    peak[channel] = max(peak[channel], magnitude)
    if magnitude > 0.03:
        if processed - last_loud[channel] > rate / 5:
            onsets[channel].append(processed)
        last_loud[channel] = processed
