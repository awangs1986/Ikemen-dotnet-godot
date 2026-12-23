using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>The active EnvColor fill and its remaining logic ticks. Negative time persists until replaced or reset.</summary>
public readonly record struct EnvironmentColorFrame(PaletteEffectRgb Color, int Time, bool Under);
