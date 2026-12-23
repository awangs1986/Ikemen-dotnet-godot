using System.Numerics;

namespace Ikemen.Core;

/// <summary>A motif sprite reference and its authored two-dimensional placement.</summary>
public sealed record ScreenpackSpriteStyle(int Animation, int Group, int Number, Vector2 Offset, Vector2 Scale,
    int Facing = 1, bool Mask = true)
{
    public ScreenpackSpriteRotation Rotation { get; init; }
}

public enum ScreenpackProjection { Orthographic, Perspective, Perspective2 }

/// <summary>Rotation and projection of a two-dimensional sprite plane.</summary>
public readonly record struct ScreenpackSpriteRotation(float Angle, float XAngle, float YAngle,
    ScreenpackProjection Projection, float FocalLength)
{
    public bool IsRotated => Angle != 0 || XAngle != 0 || YAngle != 0;
}
