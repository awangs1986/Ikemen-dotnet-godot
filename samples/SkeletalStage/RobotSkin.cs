using System.Collections.Generic;
using Godot;
using Ikemen.Skeletal3D;

internal static class RobotSkin
{
    public static SkeletalSkin Load() => new(
        GD.Load<PackedScene>("res://art/RobotExpressive.glb"),
        "AnimationPlayer", "RootNode/RobotArmature/Skeleton3D",
        new Dictionary<int, SkeletalClipMap>
        {
            [0] = new("Idle", 0, 0.25, 0.55, 1),
            [5] = new("Standing", 0, 1),
            [20] = new("Walking", 0, 0.20, 0.65, 1),
            [40] = new("Jump", 0, 0.2),
            [50] = new("Jump", 0.2, 0.7),
            [52] = new("Jump", 0.7, 1),
        })
    {
        RightYawDegrees = 75, LeftYawDegrees = -75
    };
}
