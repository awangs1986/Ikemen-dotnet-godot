// Ikemen GO v1.0.0 stage.go loadStage and anim.go ReflectionList.draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public readonly record struct StageReflectionBlend(int Source, int Destination, bool Subtract);

/// <summary>Flat stage reflection settings authored in the match's stage DEF.</summary>
public sealed record StageReflection(int Intensity, int Color, int Layer, float ScaleX, float ScaleY,
    float OffsetX, float OffsetY, float YDelta, int FadeBegin, int FadeEnd)
{
    public static StageReflection Disabled { get; } = new(0, 0, 0, 1, 1, 0, 0, 1, 0, 0);

    public FighterStageCastTransform Transform { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FighterSpriteWindow Window { get; init; }

    internal static StageReflection Read(CharacterSection? reflection)
    {
        if (reflection is null) return Disabled;
        string[] offset = Parts("offset"), colors = Parts("color"), fade = Parts("fade.range");
        return new(Math.Clamp(Int("intensity"), 0, 255), Channel(0) << 16 | Channel(1) << 8 | Channel(2),
            Math.Clamp(Int("layerno"), -1, 0), Float("xscale", 1), Float("yscale", 1),
            Coordinate(offset, 0), Coordinate(offset, 1), Float("ydelta", 1), Component(fade, 1), Component(fade, 0))
        {
            Transform = FighterStageCastTransform.Read(reflection), Window = StageCastCsv.ReadWindow(reflection),
        };

        string[] Parts(string key) => StageCastCsv.Parts(reflection.Get(key)?.Text);
        int Int(string key) => StageNumber.Int(reflection, key, 0);
        int Channel(int index) => Math.Clamp(Component(colors, index), 0, 255);
        float Float(string key, float fallback) => StageNumber.Float(reflection, key, fallback);
        static int Component(string[] parts, int index) => index < parts.Length ? CharacterIni.ReadInteger(parts[index]) : 0;
        static float Coordinate(string[] parts, int index) => index < parts.Length ? FighterStateProgram.ReadFloat(parts[index]) : 0;
    }

    public StageReflectionBlend Blend(AirElement element, float height) => Blend(element, height, Intensity);

    public StageReflectionBlend Blend(AirElement element, float height, int intensity) =>
        Blend(new FighterTransparency(element.Display.Blend, element.Display.SourceAlpha, element.Display.DestinationAlpha),
            height, intensity);

    public StageReflectionBlend Blend(FighterTransparency display, float height, int intensity)
    {
        int source = display.SourceAlpha * intensity / 255;
        int destination = 255 - (255 - display.DestinationAlpha) * intensity / 255;
        if (FadeBegin > FadeEnd && height < FadeBegin)
        {
            if (height <= FadeEnd) return new(0, 255, false);
            float fade = (FadeBegin - height) / (FadeBegin - FadeEnd);
            source = (int)(source * (1 - fade));
            destination = (int)(destination + (255 - destination) * fade);
        }
        if (source + destination == 256) destination = 255 - source;
        return new(source, destination, display.Blend == AirBlend.Subtract);
    }
}
