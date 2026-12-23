using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>A fragment capability implemented by the fight renderer.</summary>
public enum SpriteShaderKind { ScreenWobble, StaticAuxiliaryMix }

/// <summary>Authored parameters and the fight clock sampled at the rendered frame.</summary>
public readonly record struct SpriteShaderFrame(SpriteShaderKind Kind, CombatVector Parameters, float TimeSeconds)
{
    [JsonIgnore]
    public SpriteAuxiliaryMixFrame? AuxiliaryMix { get; init; }
}

/// <summary>Resolved immutable receiver texture and operands for the restricted sprite fragment.</summary>
public readonly record struct SpriteAuxiliaryMixFrame(CombatVector Constant, float Weight, IndexedSprite StaticTexture);

/// <summary>One live effect in the creating fighter's local coordinate space.</summary>
public sealed record ExplodFrame(long Instance, int OwnerSlot, int Id, int Action, bool FightEffects,
    AirFrameSample Presented, CombatVector Position, int Facing, int VerticalFacing, CombatVector Scale,
    float StageScale, float ScreenWidth, int Layer, int Priority, int Age, long SpawnTick, bool OnTop)
{
    // ModifyExplod may change layer/priority via ontop, but does not move
    // the existing object within Ikemen's original insertion order.
    [JsonIgnore]
    public bool InsertedOnTop { get; init; } = OnTop;

    // The effect belongs to OwnerSlot even when its selected sprite sheet does not.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ForeignSpriteSlot { get; init; }
    public bool InScreenSpace { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideWithBars { get; init; }
    public bool IsVisible(bool barsHidden) => !HideWithBars || !barsHidden;

    // cueDraw adjusts draw priority in both spaces, without changing ExplodVar.
    [JsonIgnore] public int DepthPriorityOffset { get; init; }
    [JsonIgnore] public int DrawPriority => unchecked(Priority + DepthPriorityOffset);
    [JsonIgnore] public float ShadowGround { get; init; }
    [JsonIgnore] public FighterDepthProjection? DepthProjection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpriteShaderFrame? Shader { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EffectLibrary { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Angle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float XAngle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float YAngle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public FighterSpriteProjection Projection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float FocalLength { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float XShear { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public FighterSpriteWindow Window { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Reflects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AirDisplay? Transparency { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ShadowColor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ShadowDestinationAlpha { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpritePaletteMap? PaletteRemap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterPaletteEffect? PaletteEffect { get; init; }
}
