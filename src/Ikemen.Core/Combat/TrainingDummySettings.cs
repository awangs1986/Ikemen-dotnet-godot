namespace Ikemen.Core.Combat;

public enum TrainingDummyControl { Cooperative, Ai, Manual }
public enum TrainingDummyGuard { None, Auto, All, Random }
public enum TrainingDummyPosture { Stand, Crouch, Jump, WideJump }
public enum TrainingDummyFallRecovery { None, Ground, Air, Random }
public enum TrainingDummyDistance { Any, Close, Medium, Far }

/// <summary>The live opponent settings of one Training match.</summary>
public sealed record TrainingDummySettings(TrainingDummyControl Control = TrainingDummyControl.Cooperative,
    int AiLevel = 5, TrainingDummyPosture Posture = TrainingDummyPosture.Stand,
    TrainingDummyGuard Guard = TrainingDummyGuard.None, InputBits ButtonJam = InputBits.None)
{
    public TrainingDummyFallRecovery FallRecovery { get; init; }
    public TrainingDummyDistance Distance { get; init; }
}
