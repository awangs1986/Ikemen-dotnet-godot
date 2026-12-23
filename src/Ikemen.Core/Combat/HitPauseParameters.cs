using static Ikemen.Core.Combat.CombatParameters;

namespace Ikemen.Core.Combat;

/// <summary>Overrides for the frame counts supplied by an attack's pausetime and guard.pausetime.</summary>
/// <remarks>The battle applies each character's normal hit pause and shake timing rules to these values.</remarks>
public sealed record HitPauseParameters
{
    /// <summary>The first value of pausetime in logic frames.</summary>
    public int? AttackerOnHit { get; init; }
    /// <summary>The second value of pausetime, which starts the defender's hit shake.</summary>
    public int? DefenderOnHit { get; init; }
    /// <summary>The first value of guard.pausetime in logic frames.</summary>
    public int? AttackerOnGuard { get; init; }
    /// <summary>The second value of guard.pausetime, which starts the defender's guard shake.</summary>
    public int? DefenderOnGuard { get; init; }

    internal void Validate()
    {
        // Some character versions count the contact frame as an additional pause frame.
        ValidateFrames(AttackerOnHit, nameof(AttackerOnHit), maximum: int.MaxValue - 1);
        ValidateFrames(DefenderOnHit, nameof(DefenderOnHit), maximum: int.MaxValue - 1);
        ValidateFrames(AttackerOnGuard, nameof(AttackerOnGuard), maximum: int.MaxValue - 1);
        ValidateFrames(DefenderOnGuard, nameof(DefenderOnGuard), maximum: int.MaxValue - 1);
    }
}
