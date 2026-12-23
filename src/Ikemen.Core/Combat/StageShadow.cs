// Ikemen GO v1.0.0 char.go Explod.cueDraw and anim.go ShadowList.draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Text.Json.Serialization;
using System.Collections.Generic;
using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed record StageShadow(int Color, int Intensity, float ScaleX, float ScaleY,
    float OffsetX, float OffsetY, float YDelta, float FadeBegin, float FadeEnd)
{
    public static StageShadow Default { get; } = new(0, 128, 1, .4f, 0, 0, 1, 0, 0);
    public float ShearX { get; init; }
    public FighterStageCastTransform Transform { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FighterSpriteWindow Window { get; init; }

    internal static StageShadow Read(CharacterSection? shadow, bool legacyMugen11)
    {
        if (shadow is null) return Default;
        string[] color = Parts("color"), offset = Parts("offset"), fade = Parts("fade.range");
        int rgb = (Channel(color, 0) << 16) | (Channel(color, 1) << 8) | Channel(color, 2);
        if (legacyMugen11) rgb = 0;
        int intensity = shadow.Get("intensity") is { Text.Length: > 0 } value
            ? Math.Clamp(CharacterIni.ReadInteger(value.Text), 0, 255) : Default.Intensity;
        return new(rgb, intensity, Float("xscale", 1), Float("yscale", .4f), Coordinate(offset, 0), Coordinate(offset, 1),
            Float("ydelta", 1), Component(fade, 1), Component(fade, 0))
        {
            ShearX = Float("xshear", 0), Transform = FighterStageCastTransform.Read(shadow),
            Window = StageCastCsv.ReadWindow(shadow),
        };

        string[] Parts(string key) => StageCastCsv.Parts(shadow.Get(key)?.Text);
        float Float(string key, float fallback) => StageNumber.Float(shadow, key, fallback);
        static int Component(string[] source, int index) => index < source.Length ? CharacterIni.ReadInteger(source[index]) : 0;
        static int Channel(string[] source, int index) => Math.Clamp(Component(source, index), 0, 255);
        static float Coordinate(string[] source, int index) => index < source.Length
            ? FighterStateProgram.ReadFloat(source[index]) : 0;
    }

    public (int Color, int Intensity) Paint(int requested, int alpha, float height) => Paint(requested, alpha, height, null);

    public (int Color, int Intensity) Paint(int requested, int alpha, float height, FighterStageEffectStyle? style)
    {
        if (requested == 0) return default;
        if (FadeBegin > FadeEnd && height < FadeBegin)
        {
            if (height <= FadeEnd) return default;
            alpha = (int)(alpha * (1 - (FadeBegin - height) / (FadeBegin - FadeEnd)));
        }
        int color = style?.Color ?? (requested < 0 ? Color : requested);
        int intensity = style?.Intensity ?? Intensity;
        if (style?.Color is null && requested < 0 && alpha < 255) intensity = intensity * alpha >> 8;
        int red = ((color >> 16) & 255) * alpha >> 8;
        int green = ((color >> 8) & 255) * alpha >> 8;
        int blue = (color & 255) * alpha >> 8;
        return ((red << 16) | (green << 8) | blue, intensity);
    }
}

// Stage DEF tuples preserve empty slots but stop after the first component with
// whitespace after its token. Trimming both ends would read values Go ignores.
internal static class StageCastCsv
{
    internal static FighterSpriteWindow ReadWindow(CharacterSection section)
    {
        // Stage DEF permits short tuples, unlike a ModifyShadow/Reflection packet.
        var parts = Parts(section.Get("window")?.Text);
        return new(At(0), At(1), At(2), At(3));

        float At(int index) => index < parts.Length ? FighterStateProgram.ReadFloat(parts[index]) : 0;
    }

    internal static string[] Parts(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var parts = new List<string>(3);
        foreach (string field in text.Split(','))
        {
            string component = field.TrimStart();
            parts.Add(component);
            if (Array.Exists(component.ToCharArray(), char.IsWhiteSpace)) break;
        }
        return parts.ToArray();
    }
}
