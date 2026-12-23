// Ikemen GO v1.0.0 stage.go [BGdef]/[Model] and model.go Stage.drawModel.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

/// <summary>The original model reference and camera properties authored in a stage DEF.</summary>
public sealed record StageModelDefinition(string Path, Vector3 Offset, Vector3 Scale, float Fov, float Near, float Far,
    float YShift)
{
    internal static StageModelDefinition? Read(string root, string stage, CharacterSection? background,
        CharacterSection? model, CharacterSection? camera)
    {
        string name = CharacterIni.Unquote(background?.Get("model")?.Text ?? "", files: true);
        if (string.IsNullOrWhiteSpace(name)) return null;
        string path = ScreenpackAssets.ResolveBeside(root, stage, name)
            ?? throw new FileNotFoundException($"{stage}: stage model '{name}' was not found.", name);
        return new(path, ReadVector(model?.Get("offset")?.Text, Vector3.Zero), ReadVector(model?.Get("scale")?.Text, Vector3.One),
            CameraNumber(camera?.Get("fov")?.Text, 40), CameraNumber(camera?.Get("near")?.Text, .1f),
            CameraNumber(camera?.Get("far")?.Text, 10000), CameraNumber(camera?.Get("yshift")?.Text, 0));
    }

    internal int GroundLine(int height, int authored)
    {
        float halfHeight = height / 2f;
        float depthPerCoordinate = MathF.Tan(Fov * MathF.PI / 360) * -Offset.Z / halfHeight;
        if (depthPerCoordinate == 0) return authored;
        float ground = halfHeight - Offset.Y / depthPerCoordinate - YShift * halfHeight;
        return float.IsFinite(ground) && ground is > int.MinValue and < int.MaxValue ? (int)ground : authored;
    }

    private static Vector3 ReadVector(string? text, Vector3 fallback)
    {
        if (text is null) return fallback;
        string[] parts = text.Split(',');
        for (int axis = 0; axis < Math.Min(parts.Length, 3); axis++)
        {
            float number = Number(parts[axis], float.NaN);
            if (!float.IsFinite(number)) break;
            fallback[axis] = number;
        }
        return fallback;
    }

    // Stage camera fields use Go ReadF32 with a single destination. A missing,
    // empty or non-finite first component still uses the existing fallback.
    private static float CameraNumber(string? text, float fallback)
    {
        if (text is null) return fallback;
        int comma = text.IndexOf(',');
        return Number(comma < 0 ? text : text[..comma], fallback);
    }

    private static float Number(string? text, float fallback) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number)
            ? number : fallback;
}
