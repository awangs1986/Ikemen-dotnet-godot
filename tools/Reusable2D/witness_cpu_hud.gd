extends SceneTree
## Isolated CPU observation only. The pack's own main scene executes unchanged.
class Witness extends Node:
    var game: Node

    func _physics_process(_delta: float) -> void:
        if game.name == &"Duel":
            print("CPU60-HUD ", JSON.stringify([str(game.name), game.get_node("Scores").text]))
        elif game.name == &"Sprint":
            print("CPU60-HUD ", JSON.stringify([str(game.name), game.get_node("Clock").text, game.get_node("OpponentLife").value]))
        else:
            push_error("Unexpected packed game")
            get_tree().quit(71)

func _initialize() -> void:
    var path := str(ProjectSettings.get_setting("application/run/main_scene"))
    var scene: PackedScene = load(path)
    var game := scene.instantiate()
    root.add_child(game)
    current_scene = game
    var observer := Witness.new()
    observer.game = game
    observer.process_physics_priority = 100
    root.add_child(observer)
