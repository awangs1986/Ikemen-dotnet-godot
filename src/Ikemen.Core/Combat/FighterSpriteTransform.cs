namespace Ikemen.Core.Combat;

public enum FighterSpriteProjection
{
    Orthographic,
    Perspective,
    Perspective2,
}

/// <summary>Sprite clipping bounds relative to the draw origin.</summary>
public readonly record struct FighterSpriteWindow(float Left, float Top, float Right, float Bottom);

/// <summary>Additional sprite drawing parameters, with distances expressed in stage units in a presented pose.</summary>
public readonly record struct FighterSpriteTransform(FighterSpriteWindow Window, float XShear,
    float FocalLength, FighterSpriteProjection Projection);
