// Ikemen GO v1.0.0 compiler_functions.go afterImageSub and compiler.go paramTrans.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private static readonly string[] AfterImageParameters =
    [
        "redirectid", "trans", "alpha", "time", "length", "timegap", "framegap", "palcolor", "palhue",
        "palinvertall", "palinvertblend", "palbright", "palcontrast", "palpostbright", "paladd", "palmul", "ignorehitpause"
    ];

    private Func<FighterStateMachine, AfterImageDefinition> CompileAfterImage(Section section, int state)
    {
        var trans = section.Get("trans");
        var (blend, src, dst) = (trans?.Text.ToLowerInvariant() ?? "default") switch
        {
            "default" => ((AfterImageBlendKind?)null, 255, 0),
            "none" => (AfterImageBlendKind.Opaque, 255, 0),
            "add" => (AfterImageBlendKind.Add, 255, 255),
            "add1" => (AfterImageBlendKind.Add, 255, 128),
            "addalpha" => (AfterImageBlendKind.Add, 255, 0),
            "sub" => (AfterImageBlendKind.Subtract, 255, 255),
            "subadd" => (AfterImageBlendKind.SubtractAdd, 255, 255),
            _ => throw new StateCompileException(new(trans!.Source, trans.Line, state,
                "afterimage", "trans", trans.Text, "Invalid AfterImage transparency."))
        };
        var alpha = Read("alpha", 2);
        if (trans is null && section.Get("alpha") is { } invalidAlpha)
            throw new StateCompileException(new(invalidAlpha.Source, invalidAlpha.Line, state,
                "afterimage", invalidAlpha.Key, invalidAlpha.Text, "AfterImage alpha requires a trans parameter."));
        if (!UsesIkemenVersion && blend == AfterImageBlendKind.Subtract) alpha = [];

        CnsExpression[] time = Read("time"), length = Read("length"), timeGap = Read("timegap"), frameGap = Read("framegap");
        CnsExpression[] color = Read("palcolor"), hue = Read("palhue"), invert = Read("palinvertall"), invertBlend = Read("palinvertblend");
        CnsExpression[] bright = Read("palbright", 3), contrast = Read("palcontrast", 3), postBright = Read("palpostbright", 3);
        CnsExpression[] add = Read("paladd", 3), multiply = Read("palmul", 3), ignore = Read("ignorehitpause");

        return fighter =>
        {
            int Value(CnsExpression[] values, int fallback, int index = 0) => Integer(values, fighter, index, fallback);
            PaletteEffectRgb Colors(CnsExpression[] values, int r, int g, int b) =>
                new(Value(values, r), Value(values, g, 1), Value(values, b, 2));
            float Factor(int index, float fallback) => index < multiply.Length ? multiply[index](fighter).Single : fallback;

            var blendMode = new AfterImageBlend(blend ?? AfterImageBlendKind.Opaque,
                Math.Clamp(Value(alpha, src), 0, 255), Math.Clamp(Value(alpha, dst, 1), 0, 255));
            int duration = Value(time, 1), count = Value(length, 20);
            int delay = Math.Max(1, Value(timeGap, 1)), spacing = Value(frameGap, 4);
            float saturation = Math.Clamp(Value(color, 256), 0, 256) / 256f;
            float hueShift = Math.Clamp(Value(hue, 0), -256, 256) / 512f;
            bool negative = invert.Length != 0 && invert[0](fighter).Boolean;
            int inversion = Value(invertBlend, !UsesIkemenVersion && Mugenversion11 ? -2 : 0);
            var palette = new FighterPaletteEffect(Colors(bright, 30, 30, 30), Colors(contrast, 120, 120, 220),
                saturation, hueShift, negative);
            var initial = Colors(postBright, 0, 0, 0);
            var increment = Colors(add, 10, 10, 25);
            var fade = new CombatVector(Factor(0, .65f), Factor(1, .65f), Factor(2, .75f));
            bool runWhilePaused = ignore.Length == 0 || ignore[0](fighter).Boolean;
            return new(duration, Math.Clamp(count, 0, 60), delay, spacing, palette, initial, increment, fade,
                blend.HasValue ? blendMode : null, inversion <= -2 && negative ? 3 : inversion, runWhilePaused);
        };

        CnsExpression[] Read(string key, int max = 1)
        {
            if (section.Get(key) is not { } field) return [];
            try
            {
                var values = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                if (values.Length < 1 || values.Length > max)
                    throw new FormatException($"AfterImage {key} needs one to {max} values.");
                return values;
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, state, "afterimage", key, field.Text, error.Message));
            }
        }
    }
}
