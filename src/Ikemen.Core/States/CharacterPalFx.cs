// Ikemen GO v1.0.0 image.go PalFX.refresh, sinAdd, sinMul and tickTimers.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.States;

public readonly record struct PaletteEffectRgb(int Red, int Green, int Blue)
{
    internal PaletteEffectRgb Add(PaletteEffectRgb other) => new(Red + other.Red, Green + other.Green, Blue + other.Blue);
    internal PaletteEffectRgb Scale(double factor) => new((int)(Red * factor), (int)(Green * factor), (int)(Blue * factor));
}

/// <summary>Effective palette values for the current fighter draw. RGB multipliers use 256 as unity.</summary>
public readonly record struct FighterPaletteEffect(PaletteEffectRgb Add, PaletteEffectRgb Multiply,
    float Color, float Hue, bool Invert)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int InvertBlend { get; init; }

    // image.go PalFX.getSynFx and PalFX.synthesize. The blend is that of the draw,
    // not the palette being inherited.
    public static FighterPaletteEffect? WithAll(FighterPaletteEffect? local, FighterPaletteEffect? all,
        bool subtract = false, bool hasBlendAlpha = false, int? localBlend = null)
    {
        if (all is not { } global) return local;
        if (local is null && !subtract) return global;
        var own = local ?? new FighterPaletteEffect(default, new(256, 256, 256), 1, 0, false);
        int authoredBlend = localBlend ?? own.InvertBlend;
        int blend = own.InvertBlend;
        bool invert = own.Invert != global.Invert;
        if (global.Invert)
        {
            if (global.InvertBlend == 1)
            {
                if (hasBlendAlpha && authoredBlend > -3) invert = own.Invert;
                switch (authoredBlend)
                {
                    case 0: blend = 1; break;
                    case 1: blend = 0; break;
                    case -2:
                        blend = invert ? -2 : 3;
                        invert = false;
                        break;
                    case 2: invert = own.Invert; blend = -1; break;
                    case -1: invert = own.Invert; blend = 2; break;
                }
            }
            if (authoredBlend == -3) blend = invert ? 3 : -3;
        }

        var add = subtract
            ? new PaletteEffectRgb(ClampAdd(own.Add.Red, global.Add.Red), ClampAdd(own.Add.Green, global.Add.Green),
                ClampAdd(own.Add.Blue, global.Add.Blue))
            : own.Add.Add(global.Add);
        var multiply = new PaletteEffectRgb(
            Channel(own.Multiply.Red, global.Multiply.Red, global.Add.Red),
            Channel(own.Multiply.Green, global.Multiply.Green, global.Add.Green),
            Channel(own.Multiply.Blue, global.Multiply.Blue, global.Add.Blue));
        return new(add, multiply, own.Color * global.Color, own.Hue + global.Hue, invert) { InvertBlend = blend };

        int Channel(int own, int global, int add) =>
            (subtract ? Math.Clamp(unchecked(own - add), 0, 255) : own) * global / 256;
        static int ClampAdd(int own, int value) =>
            (int)Math.Clamp((long)own - Math.Abs((long)value), 0, 255);
    }
}

internal readonly record struct PaletteEffectRgbWave(PaletteEffectRgb Amplitude, int Period)
{
    internal PaletteEffectRgb At(long tick) => Amplitude.Scale(CharacterPalFx.Wave(tick, Period));
}

internal readonly record struct PaletteEffectScalarWave(int Amplitude, int Period)
{
    internal float At(long tick, double unit) => (float)(Amplitude / unit * CharacterPalFx.Wave(tick, Period));
}

internal readonly record struct CharacterPalFxDefinition(int Time, float Color, float Hue, PaletteEffectRgb Add,
    PaletteEffectRgb Multiply, PaletteEffectRgbWave SinAdd, PaletteEffectRgbWave SinMultiply,
    PaletteEffectScalarWave SinColor, PaletteEffectScalarWave SinHue, bool Invert)
{
    internal int InvertBlend { get; init; }

    internal FighterPaletteEffect Sample(long tick) => Sample(tick, tick, tick, tick);

    internal FighterPaletteEffect Sample(long add, long multiply, long color, long hue) =>
        new(Add.Add(SinAdd.At(add)), Multiply.Add(SinMultiply.At(multiply)),
            Color + SinColor.At(color, 256), Hue + SinHue.At(hue, 512), Invert)
        { InvertBlend = InvertBlend <= -2 && Invert ? 3 : InvertBlend };
}

internal sealed class CharacterPalFx
{
    internal CharacterPalFx Copy() => (CharacterPalFx)MemberwiseClone();

    private CharacterPalFxDefinition definition;
    private int remaining;

    // Explod PalFX has a separate, ascending clock. It advances only on an
    // enabled PalFX tick, not on a draw or a toggle of the transform tween.
    private sealed record PaletteTween(int Duration, CharacterPalFxDefinition From, CharacterPalFxDefinition To);
    private PaletteTween? tween;
    private int tweenTime;
    internal bool Interpolating { get; set; }
    internal CharacterPalFxDefinition Coefficients => definition;

    internal void StartInterpolation(int duration, CharacterPalFxDefinition target)
    {
        tween = new(duration, definition, target);
        Interpolating = true;
        tweenTime = 0;
        definition = definition with { Add = default, Multiply = new(256, 256, 256), Color = 1, Hue = 0 };
        Refresh();
    }

    private CharacterPalFxDefinition EffectiveCoefficients()
    {
        if (!Interpolating || tween is not { } span) return definition;
        float progress = (float)tweenTime / span.Duration;
        var a = span.From;
        var b = span.To;
        var mul = definition.Multiply;
        return definition with
        {
            Add = definition.Add.Add(new((int)Blend(a.Add.Red, b.Add.Red),
                (int)Blend(a.Add.Green, b.Add.Green), (int)Blend(a.Add.Blue, b.Add.Blue))),
            Multiply = new(Scale(a.Multiply.Red, b.Multiply.Red, mul.Red),
                Scale(a.Multiply.Green, b.Multiply.Green, mul.Green),
                Scale(a.Multiply.Blue, b.Multiply.Blue, mul.Blue)),
            Color = Blend(a.Color, b.Color) * definition.Color,
            Hue = Blend(a.Hue, b.Hue) + definition.Hue
        };

        float Blend(float x, float y) => (1 - progress) * x + progress * y;
        int Scale(int x, int y, int factor) => (int)((float)(int)Blend(x, y) * factor / 256);
    }
    private int addTick, multiplyTick, colorTick, hueTick;
    internal FighterPaletteEffect? Presented { get; private set; }
    internal int Remaining { get => remaining; set => remaining = value; }

    internal void Replace(CharacterPalFxDefinition effect)
    {
        definition = effect;
        tween = null;
        Interpolating = false;
        remaining = effect.Time;
        addTick = multiplyTick = colorTick = hueTick = 0;
    }

    // Stage controllers overwrite coefficients, not time or the four independent
    // image.go sintime counters. A disabled cycle resumes from its saved phase.
    internal void Retune(CharacterPalFxDefinition effect) => definition = effect;

    // Unlike a fresh PalFX, ModifyExplod writes only supplied fields. Keep
    // the live countdown and all four independent wave phases across edits.
    internal void Amend(Func<CharacterPalFxDefinition, CharacterPalFxDefinition> edit)
    {
        definition = edit(definition with { Time = remaining });
        remaining = definition.Time;
    }

    internal void Refresh() =>
        Presented = remaining == 0 ? null : EffectiveCoefficients().Sample(addTick, multiplyTick, colorTick, hueTick);

    internal void Step()
    {
        Refresh();
        if (remaining == 0) return;
        addTick = Next(addTick, definition.SinAdd.Period);
        multiplyTick = Next(multiplyTick, definition.SinMultiply.Period);
        colorTick = Next(colorTick, definition.SinColor.Period);
        hueTick = Next(hueTick, definition.SinHue.Period);
        if (Interpolating && tween is { } span && tweenTime < span.Duration) tweenTime++;
        if (remaining > 0) remaining--;

        static int Next(int tick, int period)
        {
            int cycle = period < 0 ? unchecked(-period) : period;
            return cycle > 0 ? (tick + 1) % cycle : tick;
        }
    }

    internal static double Wave(long elapsed, int period)
    {
        int cycle = period < 0 ? unchecked(-period) : period;
        if (cycle <= 1) return 0;

        // A two-tick cycle uses an extra Pi/2 numerator before division by the period.
        double phase = 2 * Math.PI * (elapsed % cycle);
        if (cycle == 2) phase += Math.PI / 2;
        double value = Math.Sin(phase / cycle);
        return period < 0 ? -value : value;
    }
}
