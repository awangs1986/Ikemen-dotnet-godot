// Ikemen GO v1.0.0 system.go: System.draw renders each fight-screen layer between scene passes.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;

namespace Ikemen.Godot;

/// <summary>Orders stage, combat sprites and authored fight-screen layers on the same canvas.</summary>
public static class GodotFightDrawOrder
{
    public const int StageBehindBackSprites = 256;
    public const int StageBackground = 768;
    public const int StageForeground = 1288;
    public const int Hud = 2048;
    public const int RoundFade = 2561;
    internal const int ShadowsAndReflections = StageBackground + 4;

    public static bool IsSpriteLayer(int layer) => layer is >= -1 and <= 1;

    // System.draw calls the motif (including battle storyboards) just after
    // fight-screen art and character text on that same authored layer.
    internal static int Storyboard(int layer) => layer == 3 ? ScriptText(2) + 2 : ScriptText(layer) + 1;

    public static int ScriptText(int layer) => Screenpack(layer) + 1;

    public static int EnvironmentColor(bool under) => under ? Sprite(0, -255) - 1 : StageForeground;

    internal static void PlaceHud(CanvasItem item, int layer)
    {
        // Keep HUD visibility and clipping inherited while placing artwork in the shared fight canvas.
        item.ZAsRelative = false;
        item.ZIndex = Screenpack(layer);
    }

    private static int Screenpack(int layer) => layer switch
    {
        < 0 => StageBackground + 1,
        0 => ShadowsAndReflections + 1,
        1 => StageForeground + 1,
        _ => Hud,
    };

    // The actor subtree follows the stage subtree at the same effective Z. Inside this
    // one pass the draw queue orders bodies and recorded poses by their full priority.
    public static int FighterSprite(int layer, int priority, bool drawUnder) =>
        layer == 0 && drawUnder ? StageBackground : Sprite(layer, priority);

    // Reserve space between priority ranges for the corresponding stage and fight-screen passes.
    public static int Sprite(int layer, int priority) =>
        1032 + 520 * Math.Clamp(layer, -1, 1) + Math.Clamp(priority, -255, 255);
}
