using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

public enum AfterImageBlendKind { Opaque, Add, Subtract, SubtractAdd }

public readonly record struct AfterImageBlend(AfterImageBlendKind Kind, int SourceAlpha, int DestinationAlpha);

/// <summary>A previously recorded sprite with its pose, placement and current trail palette.</summary>
public readonly record struct AfterImageFrame(int Action, int Element, int AnimationSlot, CombatVector Position,
    float SpriteStageScale, int Facing, int Layer, int Priority, FighterPaletteEffect Palette, AfterImageBlend Blend,
    int InvertBlend)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoreSuperPauseDarkening { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DrawUnder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ForeignSpriteSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FightFxArt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawScale? SpriteAirOffsetScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpritePaletteMap? PaletteRemap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpriteNumber? SpriteRemap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawScale? DrawScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawAngles? DrawAngles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterSpriteTransform? SpriteTransform { get; init; }
}
