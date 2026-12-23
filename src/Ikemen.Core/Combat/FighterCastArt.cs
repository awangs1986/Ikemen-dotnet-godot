// Ikemen GO v1.0.0 char.go: getShadowReflectionSprite and setAnimElemTo.
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

/// <summary>A one-tick shadow or reflection image. An explicit blank suppresses this cast, not the fighter.</summary>
public sealed record FighterCastArt(int Action, int AnimationSlot, int SpriteSlot, string Library,
    float StageScale, float AnimationScale, AirFrameSample? Presented)
{
    // Definitions can be shared across snapshots; never keep a live player or a mutable cursor here.
    internal AirAction? Source { get; init; }
    [JsonIgnore] public MatchFighterArt? CharacterArt { get; init; }
    [JsonIgnore] public FightEffectVisuals? EffectArt { get; init; }
    [JsonIgnore] public SpritePaletteMap? PaletteRemap { get; init; }
    public int PaletteSlot { get; init; }

    internal FighterCastArt SelectElement(int element)
    {
        if (Source is null) return this;
        var cursor = Source.CreateCursor();
        cursor.SetElement(element, 0);
        return this with { Presented = cursor.Presented };
    }
}
