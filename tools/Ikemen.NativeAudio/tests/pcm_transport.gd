# Exercise the native playback object directly. No AudioStreamPlayer, bus,
# recording, output device, wall-clock wait, or scene presentation is involved.
extends SceneTree

const TRACKS = ["tone.flac", "unknown.flac", "stereo.flac", "stereo-unknown.flac"]
const BUFFER = 28000


func transport(playback: AudioStreamPlayback) -> Array:
	var fields: Array = []
	for field in 5:
		fields.append(playback.call("read_pcm", field))
	return fields


# A nonzero ramp ends before, on or just after a resampler block boundary.
# Keep both channels distinct so a swap, duplicate or missing tail is visible.
func inspect_boundary(count: int) -> Dictionary:
	var stream := ClassDB.instantiate("IkemenMusicStream") as AudioStream
	var frames := PackedVector2Array()
	for i in count:
		frames.append(Vector2((i + 1) / 1024.0, -(i + 2) / 1024.0))
	var status: int = stream.call("open_pcm", frames.to_byte_array(), 48000, 0, 0, count, 0)
	if status != 0:
		return {"count": count, "status": status}
	var playback := stream.instantiate_playback()
	playback.start()
	var data := playback.mix_audio(1.0, 1024)
	var name := "boundary." + str(count) + ".f32"
	var path := "res://out/" + name
	if FileAccess.file_exists(path):
		return {"error": "Cannot reuse a boundary result"}
	var out := FileAccess.open(path, FileAccess.WRITE)
	out.store_buffer(data.to_byte_array())
	out.close()
	return {"count": count, "status": status, "pcm": name, "frames": data.size(),
		"after": transport(playback), "running": playback.is_playing()}


func inspect_track(file: String, wraps: int) -> Dictionary:
	var stream := ClassDB.instantiate("IkemenMusicStream") as AudioStream
	var source := FileAccess.get_file_as_bytes("res://fixtures/" + file)
	var start := 0 if wraps == 0 else 199
	var status: int = stream.call("open_flac", source, start, 77, 800, wraps)
	if status != 0:
		return {"file": file, "wraps": wraps, "status": status}
	var playback := stream.instantiate_playback()
	var other := stream.instantiate_playback()
	var opening := transport(playback)
	var result := {"file": file, "wraps": wraps, "status": status,
		"opening": opening, "duration": stream.get_length()}
	# A playback must retain its decoded clip even after its stream is released.
	stream = null
	playback.start()
	result["primed"] = transport(playback)
	var data := playback.mix_audio(1.0, BUFFER)
	result["frames"] = data.size()
	result["after"] = transport(playback)
	result["running"] = playback.is_playing()
	result["independent"] = transport(other)
	playback.stop()
	result["stopped"] = not playback.is_playing()
	var buffer_name := file + "." + str(wraps) + ".f32"
	var path := "res://out/" + buffer_name
	if FileAccess.file_exists(path):
		return {"error": "Refusing to replace an existing PCM result"}
	var output := FileAccess.open(path, FileAccess.WRITE)
	output.store_buffer(data.to_byte_array())
	output.close()
	result["pcm"] = buffer_name
	var alive: WeakRef = weakref(playback)
	playback = null
	other = null
	result["released"] = alive.get_ref() == null
	return result


func _initialize() -> void:
	if DisplayServer.get_name() != "headless" or AudioServer.get_driver_name() != "Dummy":
		quit(2)
		return
	if not ClassDB.class_exists("IkemenMusicStream") or FileAccess.file_exists("res://out/results.json"):
		quit(2)
		return
	var report := {"rate": AudioServer.get_mix_rate(), "tracks": [], "boundaries": []}
	for file in TRACKS:
		for wraps in [0, 3, -1]:
			report["tracks"].append(inspect_track(file, wraps))
	for count in [1, 2, 3] + range(120, 137) + range(248, 265) + range(376, 393):
		report["boundaries"].append(inspect_boundary(count))
	var output := FileAccess.open("res://out/results.json", FileAccess.WRITE)
	output.store_string(JSON.stringify(report, "", true, true))
	output.close()
	quit(0)
