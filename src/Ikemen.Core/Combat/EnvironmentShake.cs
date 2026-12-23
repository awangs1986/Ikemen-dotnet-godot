// Ikemen GO v1.0.0 system.go EnvShake and bytecode.go envShake.Run.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Combat;

internal readonly record struct EnvironmentShakeSettings(int Time, float Amplitude, float Phase, float Frequency,
    float Multiplier, float Direction, float DirectionStep, float Decay)
{
    public static EnvironmentShakeSettings Idle { get; } = new(0, -4, float.NaN, 60, 1, 0, 0, 0);
}

internal sealed class EnvironmentShake
{
    internal EnvironmentShake Copy() => (EnvironmentShake)MemberwiseClone();

    public EnvironmentShakeSettings Settings { get; private set; } = EnvironmentShakeSettings.Idle;
    public int Remaining { get; private set; }
    public CombatVector Offset { get; private set; }

    public void Start(EnvironmentShakeSettings value, bool keepSample = false)
    {
        if (value.Time <= 0)
        {
            Clear();
            return;
        }
        if (!keepSample) Offset = default;
        float phase = float.IsNaN(value.Phase) ? value.Frequency >= 90 ? 90 : 0 : value.Phase;
        Settings = value with { Phase = phase };
        Remaining = value.Time;
    }

    public void Clear()
    {
        Settings = EnvironmentShakeSettings.Idle;
        Remaining = 0;
        Offset = default;
    }

    public void Advance()
    {
        var settings = Settings;
        if (Remaining <= 0)
        {
            if (settings.Time > 0) Clear();
            return;
        }

        float elapsed = settings.Time - Remaining;
        float phase = settings.Phase + settings.Frequency * elapsed;
        float direction = settings.Direction + settings.DirectionStep * elapsed;
        double factor = 1;
        if (settings.Multiplier is not (0 or 1))
            factor *= Math.Pow(settings.Multiplier, Math.Floor((double)(settings.Frequency * elapsed) / 360));
        if (settings.Decay != 0)
            factor *= Math.Pow((double)Remaining / settings.Time, settings.Decay);

        double amplitude = settings.Amplitude * factor;
        if (amplitude == 0) Offset = default;
        else
        {
            double directionRadians = direction * Math.PI / 180;
            double offset = amplitude * Math.Sin(phase * Math.PI / 180);
            Offset = new((float)(offset * Math.Sin(-directionRadians)),
                (float)(offset * Math.Cos(-directionRadians)), 0);
        }
        Remaining--;
    }
}
