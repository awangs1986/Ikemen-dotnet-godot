// Ikemen GO v1.0.0 bytecode.go parseInterpolation, char.go commitExplod, update and cueDraw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    // The native angle packet is ordered Z, X, Y, unlike the separate controller
    // parameters (angle, yangle, xangle). Keep this wire order through sampling.
    private readonly record struct ExplodPose(CombatVector Offset, CombatVector Scale,
        CombatVector Angles, float Focal, float Shear, int SourceAlpha, int DestinationAlpha);

    private sealed record ExplodInterpolation(int Duration, int First, int Last, ExplodPose From, ExplodPose To);

    private ExplodInterpolation? ReadExplodInterpolation(ExplodDefinition definition, int removeTime, int element,
        CharacterPalFx? palette, ExplodPose start)
    {
        if (!definition.HasInterpolation) return null;
        var fields = definition.Arguments;
        int duration = Int("interpolation.time", 0);
        if (duration < 0) duration = removeTime;
        // Even an inactive or invalid Explod evaluates the authored expressions.
        int target = Int("interpolation.animelem", -1);
        var scale = Vector("interpolation.scale", start.Scale);
        var angles = Vector("interpolation.angle", start.Angles);
        int source = start.SourceAlpha, destination = start.DestinationAlpha;
        if (fields.TryGetValue("interpolation.alpha", out var alpha))
        {
            source = Math.Clamp(alpha[0](this).Integer, 0, 255);
            destination = Math.Clamp(alpha[1](this).Integer, 0, 255);
        }
        var offset = Vector("interpolation.offset", default);
        float focal = Number("interpolation.focallength", start.Focal);
        float shear = Number("interpolation.xshear", start.Shear);
        var tint = palette?.Coefficients ?? default;
        var multiply = Rgb("interpolation.palfx.mul", tint.Multiply);
        var add = Rgb("interpolation.palfx.add", tint.Add);
        float color = Number("interpolation.palfx.color", tint.Color * 256) / 256;
        float hue = Number("interpolation.palfx.hue", tint.Hue * 512) / 512;
        if (duration > 0 && palette is not null)
            palette.StartInterpolation(duration, tint with { Multiply = multiply, Add = add, Color = color, Hue = hue });
        return duration > 0 ? new(duration, element, target, start,
            new(offset, scale, angles, focal, shear, source, destination)) : null;

        PaletteEffectRgb Rgb(string key, PaletteEffectRgb fallback) => fields.TryGetValue(key, out var values)
            ? new(values[0](this).Integer, values.Length > 1 ? values[1](this).Integer : fallback.Green,
                values.Length > 2 ? values[2](this).Integer : fallback.Blue)
            : fallback;
        int Int(string key, int fallback) => fields.TryGetValue(key, out var values) ? values[0](this).Integer : fallback;
        float Number(string key, float fallback) => fields.TryGetValue(key, out var values) ? values[0](this).Single : fallback;
        CombatVector Vector(string key, CombatVector fallback) => fields.TryGetValue(key, out var values)
            ? new(values[0](this).Single, values.Length > 1 ? values[1](this).Single : fallback.Y,
                values.Length > 2 ? values[2](this).Single : fallback.Z)
            : fallback;
    }

    private sealed partial class ActiveExplod
    {
        // Only the immutable endpoints are shared by rollback copies. The current
        // sample, elapsed clock, and AIR cursor belong to this specific instance.
        private ExplodInterpolation? interpolation;
        private ExplodPose sampled = new(default, new(1, 1, 1), default, 0, 0, 0, 0);
        private bool interpolating;
        private int remaining, firstElement, startElement;
        private bool InterpolatingElements => interpolating && remaining > 0 && interpolation is { Last: >= 0 };

        public void StartInterpolation(ExplodInterpolation settings)
        {
            interpolation = settings;
            startElement = selectedElement;
            firstElement = settings.First;
            interpolating = true;
            remaining = settings.Duration;
            sampled = settings.From;
            // Subsequent ModifyExplod values multiply/add to the captured pose.
            // XShear remains the raw script property even when the draw uses its tween.
            Scale = new(1, 1, 1);
            Angle = XAngle = YAngle = FocalLength = 0;
            if (Transparency is { } display)
                Transparency = display with { SourceAlpha = 255, DestinationAlpha = 255 };
        }

        public void ToggleInterpolation(bool enabled)
        {
            if (interpolation is null || enabled == interpolating) return;
            firstElement = startElement;
            remaining = interpolation.Duration;
            interpolating = enabled;
            if (LocalPalette is not null) LocalPalette.Interpolating = enabled;
        }

        // ExplodVar reads the stored samples even when the draw toggle is off.
        private CombatVector ScriptAngles => Add(new(Angle, XAngle, YAngle), sampled.Angles);
        private CombatVector ScriptScale => new(Scale.X * sampled.Scale.X, Scale.Y * sampled.Scale.Y, Scale.Z);

        public ExplodPose DrawTransform(bool advance)
        {
            int source = Transparency?.SourceAlpha ?? -1, destination = Transparency?.DestinationAlpha ?? 0;
            if (!interpolating || interpolation is not { } track)
                return new(default, Scale, new(Angle, XAngle, YAngle), FocalLength, XShear, source, destination);

            if (advance)
            {
                float t = (float)remaining / track.Duration;
                var from = track.From;
                var to = track.To;
                if (track.Last >= 0)
                {
                    // The selected element is consumed by the following update,
                    // not by the AIR frame already presented on this tick.
                    int lo = Math.Min(firstElement, track.Last), hi = Math.Max(firstElement, track.Last);
                    float phase = firstElement > track.Last ? t : 1 - t;
                    selectedElement = Math.Clamp((int)MathF.Ceiling(Lerp(lo - 1, hi, phase)), lo, hi);
                }
                sampled = new(Blend(to.Offset, default, t), Blend(to.Scale, from.Scale, t),
                    Blend(to.Angles, from.Angles, t), Lerp(to.Focal, from.Focal, t), Lerp(to.Shear, from.Shear, t),
                    Math.Clamp((int)Lerp(to.SourceAlpha, from.SourceAlpha, t), 0, 255),
                    Math.Clamp((int)Lerp(to.DestinationAlpha, from.DestinationAlpha, t), 0, 255));
                if (remaining > 0) remaining--;
            }
            return new(default, ScriptScale, ScriptAngles, FocalLength + sampled.Focal, sampled.Shear,
                (int)(sampled.SourceAlpha * (source / 255f)), (int)(sampled.DestinationAlpha * (destination / 255f)));

            static float Lerp(float x, float y, float t) => (1 - t) * x + t * y;
            static CombatVector Blend(CombatVector x, CombatVector y, float t) =>
                new(Lerp(x.X, y.X, t), Lerp(x.Y, y.Y, t), Lerp(x.Z, y.Z, t));
        }
    }
}
