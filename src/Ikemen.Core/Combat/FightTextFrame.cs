using System.Text.Json.Serialization;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>One character-authored text instance in the emitter's local screen coordinates.</summary>
public sealed record FightTextFrame(string Text, int Layer, int Alignment, float X, float Y,
    float ScaleX, float ScaleY, int LocalCoordinateWidth)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FontFile { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? FontHeight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float? FontScaleX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float? FontScaleY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FighterPaletteEffect? PaletteEffect { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Bank { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? ColorRgba { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float SpacingX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float SpacingY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Angle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float XAngle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float YAngle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public ScreenpackProjection Projection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float FocalLength { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float XShear { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideWithBars { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AbsoluteScaleX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AbsoluteScaleY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? VisibleCharacters { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int AlignmentWidth { get; init; }
}
