using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>Stage or fighter overrides for the shadow and reflection pose.</summary>
public readonly record struct FighterStageCastTransform(float XShear, FighterDrawAngles Angles, float FocalLength,
    FighterSpriteProjection? Projection, bool? KeepTransform = null, float ScaleX = 0, float ScaleY = 0)
{
    internal static FighterStageCastTransform Read(CharacterSection section)
    {
        return new(Number("xshear"), new(Number("angle"), Number("xangle"), Number("yangle")), Number("focallength"),
            section.Get("projection")?.Text.Trim().ToLowerInvariant() switch
            {
                "perspective" => FighterSpriteProjection.Perspective,
                "perspective2" => FighterSpriteProjection.Perspective2,
                _ => null, // A zero stage projection falls back to the fighter.
            });

        float Number(string field) => section.Get(field) is { Text.Length: > 0 } value
            ? FighterStateProgram.ReadFloat(value.Text) : 0;
    }
}
