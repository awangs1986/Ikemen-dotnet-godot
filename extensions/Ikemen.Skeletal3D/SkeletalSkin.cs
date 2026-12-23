using Godot;

namespace Ikemen.Skeletal3D;

/// <summary>Presentation data for one rig. Camera dimensions use model units.</summary>
public sealed record SkeletalSkin(PackedScene Model, string AnimationPlayerPath, string SkeletonPath,
    IReadOnlyDictionary<int, SkeletalClipMap> Actions)
{
    public Vector2I TextureSize { get; init; } = new(224, 256);
    public float OrthoHeight { get; init; } = 6;
    public float GroundFraction { get; init; } = 0.90f;
    public float CharacterUnitsPerModelUnit { get; init; } = 10;
    public float RightYawDegrees { get; init; } = 90;
    public float LeftYawDegrees { get; init; } = -90;
}
