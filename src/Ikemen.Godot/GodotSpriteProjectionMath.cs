// Ikemen GO v1.0.0 render.go applyProjection. See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using Godot;

namespace Ikemen.Godot;

internal static class GodotSpriteProjectionMath
{
    internal static Vector3 Project(Vector2 flat, Vector2 center, float focal, float z)
    {
        float depth = focal - z;
        var numerator = center * depth + (flat - center) * focal;
        return new(numerator.X, numerator.Y, depth);
    }

    internal static (Vector3 U, Vector3 V, Vector3 W) InversePlane(Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft)
    {
        var u = topRight - topLeft;
        var v = bottomLeft - topLeft;
        return (v.Cross(topLeft), topLeft.Cross(u), u.Cross(v));
    }

    internal static Vector2[] ClipDepth(Vector3[] corners, float near, float far = float.PositiveInfinity)
    {
        var clipped = ClipPlane(corners, near, keepGreater: true);
        if (float.IsFinite(far)) clipped = ClipPlane(clipped, far, keepGreater: false);
        var result = new Vector2[clipped.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = new(clipped[i].X / clipped[i].Z, clipped[i].Y / clipped[i].Z);
        return result;
    }

    private static List<Vector3> ClipPlane(IReadOnlyList<Vector3> corners, float plane, bool keepGreater)
    {
        var result = new List<Vector3>(6);
        if (corners.Count == 0) return result;
        var previous = corners[^1];
        foreach (var corner in corners)
        {
            bool keep = keepGreater ? corner.Z >= plane : corner.Z <= plane;
            bool keepPrevious = keepGreater ? previous.Z >= plane : previous.Z <= plane;
            if (keep != keepPrevious)
                result.Add(previous.Lerp(corner, (plane - previous.Z) / (corner.Z - previous.Z)));
            if (keep) result.Add(corner);
            previous = corner;
        }
        return result;
    }
}
