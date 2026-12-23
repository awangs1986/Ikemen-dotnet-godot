extends SceneTree

# Offline art tool. The published 2D game consumes a plain indexed SFF.
func _initialize() -> void:
	call_deferred("bake")

func bake() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2:
		push_error("Expected a pose list and an existing output directory.")
		quit(1)
		return
	var poses = JSON.parse_string(FileAccess.get_file_as_string(args[0]))
	var view := SubViewport.new()
	view.size = Vector2i(160, 160)
	view.transparent_bg = true
	view.world_3d = World3D.new()
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	var rig = load("res://art/RobotExpressive.glb").instantiate()
	rig.rotation_degrees.y = 75.0
	view.add_child(rig)
	var player: AnimationPlayer = rig.get_node("AnimationPlayer")
	player.callback_mode_process = AnimationMixer.ANIMATION_CALLBACK_MODE_PROCESS_MANUAL
	player.playback_auto_capture = false
	player.deterministic = true
	var camera := Camera3D.new()
	camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	camera.size = 9.4
	camera.position = Vector3(0, 2.65, 12)
	view.add_child(camera)
	camera.current = true
	for spec in [[-32.0, -25.0, 1.4], [-55.0, 110.0, 0.65]]:
		var light := DirectionalLight3D.new()
		light.rotation_degrees = Vector3(spec[0], spec[1], 0)
		light.light_energy = spec[2]
		view.add_child(light)
	for pose in poses:
		var clip := StringName(pose[2])
		player.play(clip, 0)
		player.seek(float(pose[3]) * player.get_animation(clip).length, true, true)
		await RenderingServer.frame_post_draw
		await RenderingServer.frame_post_draw
		var texture := view.get_texture().get_image()
		texture.convert(Image.FORMAT_RGBA8)
		var filename := "%s/%d-%d.rgba" % [args[1], pose[0], pose[1]]
		var file := FileAccess.open(filename, FileAccess.WRITE)
		file.store_buffer(texture.get_data())
		file.close()
	print("Baked ", poses.size(), " independent side-view poses.")
	quit()
