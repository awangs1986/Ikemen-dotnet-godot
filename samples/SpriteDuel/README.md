# Sprite Duel

Open [project.godot](project.godot) with Godot 4.7.2 .NET and run the main scene. The project embeds [duel.zip](content/duel.zip), so you can try the combat loop before obtaining the full game data.

Start by walking toward the opponent with **D** or **Left**. Use **F** or **J** for a light attack and **H** or **L** for a sweep. Hold away from the opponent to block. The default match is first to two round wins.

[SpriteDuel.cs](SpriteDuel.cs) loads fighter definitions, starts a match and samples the players. [SpriteDuelPresentation](../Shared/SpriteDuel/SpriteDuelPresentation.cs) presents the resulting fighter state and sounds. The sample uses sprites baked from a model. It does not need a live 3D character rig.

To change the rules without modifying this example, see [Build your own fighting game](../../docs/reusable-2d.md).
