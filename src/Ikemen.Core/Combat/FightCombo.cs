// Ikemen GO v1.0.0 fightscreen.go: FightScreenCombo and ComboShake.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Numerics;

namespace Ikemen.Core.Combat;

internal readonly record struct ComboTally(int ReceivedHits, int Damage, float Percentage, int Targets)
{
    internal ComboTally Add(int hits, int damage, int lifeMax) =>
        new(unchecked(ReceivedHits + hits), unchecked(Damage + damage),
            Percentage + (float)damage / lifeMax * 100, Targets + 1);
}

public readonly record struct ComboShakeFrame(Vector2 Offset, float Scale);

public readonly record struct FightComboFrame(int Hits, int Damage, float Percentage, float Slide,
    ComboShakeFrame CounterShake, ComboShakeFrame TextShake, int TextAge);

public readonly record struct FightComboFrames(FightComboFrame? First, FightComboFrame? Second);

internal readonly record struct ComboShake(int Time, float Frequency, float Phase, float Amplitude,
    float Scale, float Direction, float DirectionChange, float Decay)
{
    internal ComboShakeFrame At(int elapsed)
    {
        if (elapsed >= Time) return new(Vector2.Zero, 1);
        float decay = MathF.Pow((float)(Time - elapsed) / Time, Decay);
        const float radians = MathF.PI / 180;
        float wave = MathF.Sin((Phase + Frequency * elapsed) * radians) * decay;
        float angle = (Direction + DirectionChange * elapsed) * radians;
        var offset = (Amplitude * wave) * new Vector2(MathF.Cos(angle), -MathF.Sin(angle));
        return new(offset, MathF.Pow(Scale, wave));
    }
}

internal readonly record struct FightComboMotion(float Start, float ShowSpeed, float HideStep, int DisplayTime,
    ComboShake CounterShake, ComboShake TextShake);

/// <summary>The display clock for one attacking side, advanced at the fight screen's update boundary.</summary>
internal sealed class FightCombo(FightComboMotion motion)
{
    private float slide = motion.Start * 2;
    private int remaining, shownHits, shownDamage, textAge = int.MaxValue;
    private float shownPercentage;
    private bool newCombo;

    internal FightCombo Copy() => (FightCombo)MemberwiseClone();

    internal void Step(int teamHits, ComboTally received)
    {
        if (received.ReceivedHits < 2 && shownHits >= 2) newCombo = true;
        // Slide and consume display time from the previous sample before responding to this hit.
        if (remaining > 0)
        {
            slide -= slide / motion.ShowSpeed;
            if (Math.Abs(slide) < 1) slide = 0;
        }
        else if (teamHits < 2) slide = Math.Max(motion.Start * 2, slide - motion.HideStep);
        if (slide == 0) remaining--;

        if (textAge < int.MaxValue) textAge++;
        if (teamHits < 2 || !newCombo && shownHits == teamHits && shownDamage == received.Damage) return;
        if (newCombo || shownHits != teamHits) textAge = 0;
        remaining = motion.DisplayTime;
        shownHits = teamHits;
        shownDamage = received.Damage;
        shownPercentage = received.Targets > 0 ? received.Percentage / received.Targets : 0;
        newCombo = false;
    }

    internal FightComboFrame? Capture(bool hidden)
    {
        if (hidden || remaining <= 0 && slide == motion.Start * 2) return null;
        return new(shownHits, shownDamage, shownPercentage, slide,
            motion.CounterShake.At(textAge), motion.TextShake.At(textAge), textAge);
    }
}
