@tool
extends EditorPlugin

func _enter_tree() -> void:
    call_deferred("_check_move_editor")

func _fail(text: String) -> void:
    push_error(text)
    get_tree().quit(1)

func _check_move_editor() -> void:
    for frame in range(45):
        await get_tree().process_frame
    EditorInterface.set_main_screen_editor("2D")
    var original := ResourceLoader.load("res://authoring/HitConfirmMoves.tres")
    if original == null:
        _fail("Inspector could not open the authored fighter.")
        return
    var edited := original.duplicate_deep(Resource.DEEP_DUPLICATE_ALL)
    var move: Resource = edited.get("Moves")[0]
    EditorInterface.edit_resource(move)
    var inspector := EditorInterface.get_inspector()
    var control: EditorProperty
    for frame in range(240):
        await get_tree().process_frame
        for property in inspector.find_children("*", "EditorProperty", true, false):
            if property.get_edited_object() == move and property.get_edited_property() == &"CancelWindow":
                control = property
                break
        if control != null:
            break
    if control == null or move.get("CancelWindow") != Vector2i(2, 4):
        _fail("The actual Inspector did not expose CancelWindow on state 200.")
        return
    control.emit_changed(&"CancelWindow", Vector2i(4, 5))
    await get_tree().process_frame
    if move.get("CancelWindow") != Vector2i(4, 5) or original.get("Moves")[0].get("CancelWindow") != Vector2i(2, 4):
        _fail("Editing one Inspector property did not change only the copy.")
        return
    var filename := "res://authoring/EditedMoves.tres"
    if ResourceSaver.save(edited, filename) != OK:
        _fail("The editor could not save the edited fighter.")
        return
    var reloaded := ResourceLoader.load(filename, "", ResourceLoader.CACHE_MODE_IGNORE_DEEP)
    if reloaded.get("Moves")[0].get("CancelWindow") != Vector2i(4, 5):
        _fail("The Inspector edit did not survive a fresh ResourceLoader read.")
        return
    var screenshot := OS.get_environment("IKEMEN_AUTHOR_INSPECTOR_PNG")
    if not screenshot.is_empty():
        var ancestor := control.get_parent()
        while ancestor != null and ancestor != inspector:
            if ancestor.has_method("unfold"):
                ancestor.call("unfold")
            ancestor = ancestor.get_parent()
        await get_tree().process_frame
        inspector.ensure_control_visible(control)
        for frame in range(12):
            await get_tree().process_frame
        RenderingServer.force_draw()
        EditorInterface.get_base_control().get_viewport().get_texture().get_image().save_png(screenshot)
    print("INSPECTOR_EDIT state=200 property=CancelWindow before=2,4 after=4,5")
    get_tree().quit()
