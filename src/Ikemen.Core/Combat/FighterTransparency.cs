// Ikemen GO v1.0.0 char.go Char.draw and anim.go DrawList.draw.
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

/// <summary>The selected blend and unadjusted alpha weights. A null mode selects the interpolated AIR blend.</summary>
public readonly record struct FighterTransparency(AirBlend? Blend, int SourceAlpha, int DestinationAlpha)
{
    internal static FighterTransparency ForDraw(FighterTransparency? controller, AirFrameSample? presented)
    {
        if (controller is { Blend: not null } authored) return authored;

        var air = presented?.GetVisualPose().Display ?? AirDisplay.Default;
        return new(air.Blend, air.SourceAlpha, air.DestinationAlpha);
    }

    /// <summary>The normalized destination weight before the renderer applies mode-specific factors.</summary>
    public int NormalizedDestinationAlpha =>
        SourceAlpha + DestinationAlpha == 256 ? 255 - SourceAlpha : DestinationAlpha;
}
