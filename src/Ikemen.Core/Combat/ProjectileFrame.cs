using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public enum ProjectileStatus { Active, Hit, Cancelled, Removed }

/// <summary>A projectile snapshot published after collisions, with the AIR element drawn for this tick.</summary>
public sealed record ProjectileFrame(long Instance, int OwnerSlot, int Id, ProjectileStatus Status, int Age,
    int Hits, int Action, bool FightEffects, AirFrameSample? Presented, CombatVector Position, CombatVector Velocity,
    int Facing, CombatVector Scale, float StageScale, int Layer, int Priority)
{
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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ShadowColor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float ShadowGround { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Reflects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int DepthPriorityOffset { get; init; }
    [JsonIgnore] public int DrawPriority => unchecked(Priority + DepthPriorityOffset);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SpritePaletteMap? PaletteRemap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FighterPaletteEffect? PaletteEffect { get; init; }
    [JsonIgnore] internal float StageDepthScale { get; init; } = 1;
    [JsonIgnore] public FighterDepthProjection? DepthProjection { get; init; }
}
