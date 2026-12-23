// Ikemen GO v1.0.0 compiler_functions.go palFXSub and bytecode.go palFX.runSub.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.States;

// Read one field in the caller's context. A bulk ModifyExplod traverses
// matching instances inside each field, not once for an entire packet.
internal delegate Func<CharacterPalFxDefinition, CharacterPalFxDefinition> ReadPaletteField(FighterStateMachine actor);

public sealed partial class FighterStateProgram
{
    // HitDef, Text, LifebarAction and Explod all emit the same palFXSub("palfx.") packet.
    private static readonly string[] PaletteSubParameters =
        ["palfx.time", "palfx.color", "palfx.hue", "palfx.add", "palfx.mul", "palfx.sinadd", "palfx.sinmul",
         "palfx.sincolor", "palfx.sinhue", "palfx.invertall", "palfx.invertblend"];

    private Func<FighterStateMachine, Func<CharacterPalFxDefinition, CharacterPalFxDefinition>>?
        CompilePaletteEdit(Section section, int state, string kind, List<int>? groupWidths = null)
    {
        var readers = CompilePaletteFields(section, state, kind, groupWidths);
        if (readers.Length == 0) return null;
        return actor =>
        {
            var edits = Array.ConvertAll(readers, read => read(actor));
            return prior =>
            {
                foreach (var edit in edits) prior = edit(prior);
                return prior;
            };
        };
    }

    private ReadPaletteField[] CompilePaletteFields(Section section, int state, string kind, List<int>? groupWidths)
    {
        var readers = new List<ReadPaletteField>();
        Add("time", 1, 1, (p, x) => p with { Time = x[0].Integer });
        Add("color", 1, 1, (p, x) => p with { Color = x[0].Single / 256 });
        Add("hue", 1, 1, (p, x) => p with { Hue = x[0].Single / 512 });
        Add("add", 3, 3, (p, x) => p with { Add = Rgb(x) });
        Add("mul", 3, 3, (p, x) => p with { Multiply = Rgb(x) });
        AddGroup<PaletteEffectRgbWave>("sinadd", 3, 4, ReadRgbWave,
            (p, wave, count) => p with { SinAdd = count == 4 ? wave : wave with { Period = p.SinAdd.Period } });
        AddGroup<PaletteEffectRgbWave>("sinmul", 3, 4, ReadRgbWave,
            (p, wave, count) => p with { SinMultiply = count == 4 ? wave : wave with { Period = p.SinMultiply.Period } });
        AddGroup<PaletteEffectScalarWave>("sincolor", 2, 2, ReadScalarWave, (p, wave, _) => p with { SinColor = wave });
        AddGroup<PaletteEffectScalarWave>("sinhue", 2, 2, ReadScalarWave, (p, wave, _) => p with { SinHue = wave });
        Add("invertall", 1, 1, (p, x) => p with { Invert = x[0].Boolean });
        Add("invertblend", 1, 1, (p, x) => p with { InvertBlend = Math.Clamp(x[0].Integer, -1, 2) });
        return readers.ToArray();

        void Add(string suffix, int minimum, int maximum, Func<CharacterPalFxDefinition, CnsValue[], CharacterPalFxDefinition> edit) =>
            AddGroup<CnsValue[]>(suffix, minimum, maximum, ScriptConsoleMessage.Evaluate, (p, values, _) => edit(p, values));

        void AddGroup<T>(string suffix, int minimum, int maximum, Func<CnsExpression[], FighterStateMachine, T> evaluate,
            Func<CharacterPalFxDefinition, T, int, CharacterPalFxDefinition> edit)
        {
            string key = "palfx." + suffix;
            if (section.Get(key) is not { } field) return;
            try
            {
                var expressions = NewExpressionCompiler(field.Text, section.Locals,
                    strictScript: field.Source.EndsWith(".zss", StringComparison.OrdinalIgnoreCase)).CompileArguments();
                if (expressions.Length < minimum || expressions.Length > maximum)
                    throw new FormatException($"Expected {minimum} to {maximum} PalFX values.");
                groupWidths?.Add(expressions.Length);
                readers.Add(actor =>
                {
                    var values = evaluate(expressions, actor);
                    return current => edit(current, values, expressions.Length);
                });
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, state, kind, key, field.Text, error.Message));
            }
        }

        static PaletteEffectRgb Rgb(CnsValue[] x) => new(x[0].Integer, x[1].Integer, x[2].Integer);
    }

    // palFX.runSub evaluates the cycle expression twice BEFORE any amplitudes.
    // Do not cache the first result: assignments and random draws are observable.
    // If the two reads change sign, Go ignores the resulting nonpositive cycle;
    // the renderer also accepts authored negative periods, so disable that cycle here.
    private static (int Side, int Period) ReadWaveCycle(CnsExpression[] fields, int index, FighterStateMachine actor)
    {
        if (index >= fields.Length) return (1, 0);
        int side = fields[index](actor).Integer < 0 ? -1 : 1;
        return (side, Math.Max(0, unchecked(side * fields[index](actor).Integer)));
    }

    private static PaletteEffectRgbWave ReadRgbWave(CnsExpression[] fields, FighterStateMachine actor)
    {
        if (fields.Length == 0) return default;
        var (side, period) = ReadWaveCycle(fields, 3, actor);
        var amplitude = Rgb(fields, actor);
        return new(new(unchecked(side * amplitude.Red), unchecked(side * amplitude.Green), unchecked(side * amplitude.Blue)), period);
    }

    private static PaletteEffectScalarWave ReadScalarWave(CnsExpression[] fields, FighterStateMachine actor)
    {
        if (fields.Length == 0) return default;
        var (side, period) = ReadWaveCycle(fields, 1, actor);
        return new(unchecked(side * fields[0](actor).Integer), period);
    }

    private static readonly string[] PalFxParameters =
        ["time", "color", "hue", "add", "mul", "sinadd", "sinmul", "sincolor", "sinhue", "invertall"];

    private Func<FighterStateMachine, CharacterPalFx?, CharacterPalFxDefinition> CompilePalFx(Section section, int number, string controller)
    {
        var time = Read("time", 1);
        var color = Read("color", 1);
        var hue = Read("hue", 1);
        var add = Read("add", 3);
        var mul = Read("mul", 3);
        var sinAdd = Read("sinadd", 3, 4);
        var sinMul = Read("sinmul", 3, 4);
        var sinColor = Read("sincolor", 2);
        var sinHue = Read("sinhue", 2);
        var invert = Read("invertall", 1);
        var invertBlend = Read("invertblend", 1);

        return (fighter, target) =>
        {
            // PalFX.clearWithNeg resets the definition before the time expression,
            // but retains the last effective channels until actionFinish.
            if (target is not null) target.Remaining = 0;
            int duration = Integer(time, fighter);
            if (target is not null) target.Remaining = duration;
            // The original exposes the newly assigned duration to subsequent parameter expressions.
            if (controller == "allpalfx") fighter.BackgroundPalette?.SetAllDuration(duration);
            var effect = new CharacterPalFxDefinition(
                duration,
                color.Length == 0 ? 1 : color[0](fighter).Single / 256,
                hue.Length == 0 ? 0 : hue[0](fighter).Single / 512,
                Rgb(add, fighter), Rgb(mul, fighter, 256),
                ReadRgbWave(sinAdd, fighter), ReadRgbWave(sinMul, fighter),
                ReadScalarWave(sinColor, fighter), ReadScalarWave(sinHue, fighter),
                invert.Length != 0 && invert[0](fighter).Boolean);
            if (controller == "palfx" && fighter.UsesMugen11StateRules)
                effect = effect with { InvertBlend = -2 };
            // BgPalFX evaluates the authored expression, then forces stage invert blending.
            if (invertBlend.Length != 0)
            {
                int mode = invertBlend[0](fighter).Integer;
                if (controller == "palfx") effect = effect with { InvertBlend = Math.Clamp(mode, -1, 2) };
                if (controller == "allpalfx") effect = effect with { InvertBlend = Math.Clamp(mode, 0, 1) };
            }
            return controller == "bgpalfx" ? effect with { InvertBlend = -2 } : effect;
        };

        CnsExpression[] Read(string key, int min, int max = 0)
        {
            if (section.Get(key) is not { } field) return [];
            try
            {
                var expressions = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                if (expressions.Length < min || expressions.Length > Math.Max(min, max))
                    throw new FormatException("Incorrect number of PalFX values.");
                return expressions;
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, number, controller, key, field.Text, error.Message));
            }
        }
    }

    private static int Integer(CnsExpression[] values, FighterStateMachine fighter, int index = 0, int fallback = 0) =>
        index < values.Length ? values[index](fighter).Integer : fallback;

    private static PaletteEffectRgb Rgb(CnsExpression[] values, FighterStateMachine fighter, int fallback = 0) =>
        values.Length == 0 ? new(fallback, fallback, fallback)
            : new(values[0](fighter).Integer, values[1](fighter).Integer, values[2](fighter).Integer);
}
