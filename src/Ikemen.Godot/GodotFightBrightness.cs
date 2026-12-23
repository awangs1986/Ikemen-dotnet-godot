// Ikemen GO v1.0.0 anim.go alphaToBlend and render.go renderWithBlending.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using Godot;

namespace Ikemen.Godot;

/// <summary>Converts the match brightness to the renderer's authored source contribution.</summary>
public static class GodotFightBrightness
{
    internal static int SourceAlpha(int source, float brightness) => (int)(source * brightness);

    internal static float SourceOpacity(int source, float brightness) => SourceAlpha(source, brightness) / 255f;

    public static Color OpaqueTint(float brightness) => OpaqueTint(255, brightness);

    internal static Color OpaqueTint(int source, float brightness)
    {
        // For opaque AIR frames the source replaces the masked destination even at zero brightness.
        float contribution = SourceOpacity(source, brightness);
        return new(contribution, contribution, contribution, 1);
    }
}
