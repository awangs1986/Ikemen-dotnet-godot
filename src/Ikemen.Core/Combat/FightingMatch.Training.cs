// Ikemen GO v1.0.0 data/training.zss, global root training rules.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private int? initialTrainingDifficulty;
    private TrainingDummy? trainingDummy;

    public TrainingDummySettings? DummySettings => trainingDummy?.Settings;

    /// <summary>Resets training menu values and P2 AI level to defaults (upstream <c>menu.f_trainingReset</c>).</summary>
    public void ResetTrainingSettings()
    {
        if (trainingDummy is null) return;
        int difficulty = initialTrainingDifficulty ?? trainingDummy.Settings.AiLevel;
        SetTrainingDummy(new TrainingDummySettings(AiLevel: difficulty));
    }

    /// <summary>Updates this match's opponent. Setting a normal match's opponent is a caller error.</summary>
    public void SetTrainingDummy(TrainingDummySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (trainingDummy is null) throw new InvalidOperationException("The match is not Training.");
        var before = trainingDummy.Settings;
        trainingDummy.Update(settings);
        trainingDummy.ApplySettings(second.State, before);
    }

    private sealed class TrainingDummy(int difficulty)
    {
        private static readonly InputBits[] JamButtons = [InputBits.None, InputBits.A, InputBits.B, InputBits.C,
            InputBits.X, InputBits.Y, InputBits.Z, InputBits.S, InputBits.D, InputBits.W];
        private CpuCommandInput cpu = new(difficulty);
        private int autoGuardTimer, buttonJamDelay;

        internal TrainingDummySettings Settings { get; private set; } = new(AiLevel: difficulty);
        internal CpuCommandInput? ActiveCpu => Settings.Control == TrainingDummyControl.Ai ? cpu : null;

        internal TrainingDummy Copy()
        {
            var copy = (TrainingDummy)MemberwiseClone();
            copy.cpu = cpu.Copy();
            return copy;
        }

        internal void Update(TrainingDummySettings settings)
        {
            if (!Enum.IsDefined(settings.Control) || !Enum.IsDefined(settings.Posture) || !Enum.IsDefined(settings.Guard)
                || !Enum.IsDefined(settings.FallRecovery) || !Enum.IsDefined(settings.Distance)
                || settings.AiLevel is < 1 or > 8 || Array.IndexOf(JamButtons, settings.ButtonJam) < 0)
                throw new ArgumentOutOfRangeException(nameof(settings));
            Settings = settings;
            cpu.Level = settings.AiLevel;
        }

        // These are the character maps set by menu.lua and read by data/training.zss.
        internal void ApplySettings(FighterStateMachine fighter, TrainingDummySettings? before = null)
        {
            int previousLevel = before is { Control: TrainingDummyControl.Ai } ? before.AiLevel : 0;
            float level = ActiveCpu?.Level ?? 0;
            if (before is null || level != previousLevel) fighter.SetAiLevel(level);
            if (before?.Control != Settings.Control)
                fighter.SetCharacterMap("_iksys_trainingdummycontrol", (int)Settings.Control);
            if (before?.Posture != Settings.Posture)
                fighter.SetCharacterMap("_iksys_trainingdummymode", (int)Settings.Posture);
            if (before?.Guard != Settings.Guard)
                fighter.SetCharacterMap("_iksys_trainingguardmode", (int)Settings.Guard);
            if (before?.FallRecovery != Settings.FallRecovery)
                fighter.SetCharacterMap("_iksys_trainingfallrecovery", (int)Settings.FallRecovery);
            if (before?.Distance != Settings.Distance)
                fighter.SetCharacterMap("_iksys_trainingdistance", (int)Settings.Distance);
            if (before?.ButtonJam != Settings.ButtonJam)
                fighter.SetCharacterMap("_iksys_trainingbuttonjam", Array.IndexOf(JamButtons, Settings.ButtonJam));
        }

        internal bool AssertCommands(FighterStateMachine fighter)
        {
            if (fighter.RoundState != 2 || Settings.Control != TrainingDummyControl.Cooperative) return false;

            bool guard = Settings.Guard switch
            {
                TrainingDummyGuard.All => true,
                TrainingDummyGuard.Auto => FollowUpGuard(fighter),
                TrainingDummyGuard.Random => fighter.Random.NextTrigger() < 500,
                _ => false,
            };

            var motion = fighter.Commands;
            if (motion.InputTime("L") < 0 && motion.InputTime("R") < 0)
            {
                if (Settings.Posture == TrainingDummyPosture.Crouch && motion.InputTime("U") < 0)
                    fighter.AssertAbsoluteInput(InputBits.Down);
                else if ((Settings.Posture == TrainingDummyPosture.Jump
                    || Settings.Posture == TrainingDummyPosture.WideJump && fighter.VelocityY >= 0)
                    && motion.InputTime("D") < 0)
                    fighter.AssertAbsoluteInput(InputBits.Up);
            }

            if (Settings.ButtonJam != InputBits.None && buttonJamDelay-- <= 0)
            {
                fighter.AssertAbsoluteInput(Settings.ButtonJam);
                buttonJamDelay = 11;
            }
            return guard;
        }

        private bool FollowUpGuard(FighterStateMachine fighter)
        {
            autoGuardTimer = fighter.MoveType == 'H' || fighter.StateNumber == 5120 ? 15 : autoGuardTimer - 1;
            return autoGuardTimer > 0;
        }
    }

    private sealed partial class Actor
    {
        private bool trainingRules;
        private TrainingDummy? trainingOpponent;
        private int lifeRecoveryTicks, powerRecoveryTicks;

        internal void EnableTraining(TrainingDummy? opponent = null)
        {
            trainingRules = true;
            trainingOpponent = opponent;
            if (!State.UsesSharedTrainingRules) State.RestorePower(State.PowerMax);
            trainingOpponent?.ApplySettings(State);
        }

        private void ApplyTrainingRecovery()
        {
            lifeRecoveryTicks = State.MoveType == 'H' ? 0 : lifeRecoveryTicks + 1;
            if (lifeRecoveryTicks >= 60)
            {
                State.RestoreFullLife();
                lifeRecoveryTicks = 0;
            }

            powerRecoveryTicks = State.Control ? powerRecoveryTicks + 1 : 0;
            if (powerRecoveryTicks >= 60)
            {
                State.RestorePower(State.PowerMax);
                powerRecoveryTicks = 0;
            }
        }
    }
}
