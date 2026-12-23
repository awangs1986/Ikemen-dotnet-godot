using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private EnvironmentShakeSettings fallShake;

    internal EnvironmentShakeSettings ReceivedFallShake => fallShake;
    internal EnvironmentShakeSettings ShakeSettings => Shake?.Settings ?? EnvironmentShakeSettings.Idle;
    internal int ShakeTimeRemaining => Shake?.Remaining ?? 0;

    internal void StartContactShake(EnvironmentShakeSettings authored)
    {
        if (authored.Time <= 0) return;
        // Collisions occur after this frame's offset sample. The new waveform begins on the next tick.
        Shake?.Start(authored with { Amplitude = (int)(authored.Amplitude * LocalScale), DirectionStep = 0, Decay = 1 },
            keepSample: true);
    }

    private void StoreFallShake(EnvironmentShakeSettings authored, float localRatio) =>
        fallShake = authored with { Amplitude = (int)(authored.Amplitude * localRatio) };

    private void SetFallShakeVariables(FighterStateMachine target, Dictionary<string, CnsExpression> parameters, float scale)
    {
        // Commit each field before evaluating the next, in the original compiler's order.
        Write("fall.envshake.time", static (s, v) => s with { Time = v.Integer });
        Write("fall.envshake.freq", static (s, v) => s with { Frequency = v.Single });
        Write("fall.envshake.phase", static (s, v) => s with { Phase = v.Single });
        // VT_Int is applied only to constant expressions; a dynamic float is scaled before truncation.
        Write("fall.envshake.ampl", (s, v) => s with { Amplitude = (int)(v.Single * scale) });
        Write("fall.envshake.mul", static (s, v) => s with { Multiplier = v.Single });
        Write("fall.envshake.dir", static (s, v) => s with { Direction = v.Single });
        Write("fall.envshake.diradd", static (s, v) => s with { DirectionStep = v.Single });
        Write("fall.envshake.decay", static (s, v) => s with { Decay = v.Single });

        void Write(string key, Func<EnvironmentShakeSettings, CnsValue, EnvironmentShakeSettings> update)
        {
            if (parameters.TryGetValue(key, out var value)) target.fallShake = update(target.fallShake, value(this));
        }
    }

    private void ApplyFallShake(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target || target.fallShake.Time <= 0) return;
        var authored = target.fallShake;
        Shake?.Start(authored with { Amplitude = authored.Amplitude * LocalScale });
        target.fallShake = authored with { Time = 0 };
    }

    private void StartEnvironmentShake(Dictionary<string, CnsExpression> parameters)
    {
        int time = Read("time", new(0)).Integer;
        var defaults = EnvironmentShakeSettings.Idle;
        float amplitude = parameters.TryGetValue("ampl", out var ampl)
            ? (int)(ampl(this).Integer * LocalScale) : defaults.Amplitude;
        float phase = parameters.TryGetValue("phase", out var startPhase)
            ? Math.Clamp(startPhase(this).Single, -180, 180) : float.NaN;
        float frequency = Math.Max(0, Read("freq", CnsValue.Float(defaults.Frequency)).Single);
        float multiplier = Read("mul", new(1)).Single;
        float direction = Read("dir", new(0)).Single;
        float directionStep = Read("diradd", new(0)).Single;
        float decay = Read("decay", new(0)).Single;
        Shake?.Start(new EnvironmentShakeSettings(time, amplitude, phase, frequency, multiplier,
            direction, directionStep, decay));

        CnsValue Read(string key, CnsValue fallback) =>
            parameters.TryGetValue(key, out var expression) ? expression(this) : fallback;
    }
}
