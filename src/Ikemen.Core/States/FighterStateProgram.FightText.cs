// Ikemen GO v1.0.0 compiler_functions.go textSub and bytecode.go Text.Run / ModifyText.Run.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal enum FightFontScope { Character, Lifebar, Motif }
internal readonly record struct SharedFightFont(string Path, int Height, int LocalWidth);

internal sealed record FightTextDefinition(string? Template, CnsExpression[]? Arguments,
    (CnsExpression First, CnsExpression? Second)? Coordinate, (CnsExpression First, CnsExpression? Second)? Spacing,
    (CnsExpression First, CnsExpression? Second)? Position, (CnsExpression First, CnsExpression? Second)? Velocity,
    (CnsExpression First, CnsExpression? Second)? MaxDistance, (CnsExpression First, CnsExpression? Second)? Friction,
    (CnsExpression First, CnsExpression? Second)? Acceleration, (CnsExpression First, CnsExpression? Second)? Scale,
    CnsExpression[]? Color, CnsExpression? Font, FightFontScope FontScope, ScreenpackProjection? Projection,
    Func<FighterStateMachine, Func<CharacterPalFxDefinition, CharacterPalFxDefinition>>? PaletteEdit, int[] ArgumentGroupWidths);

public sealed partial class FighterStateProgram
{
    private static string[] FightTextParameters(string kind)
    {
        string[] fields = ["redirectid", "id", "removetime", "layerno", "params", "text", "font", "localcoord", "bank",
            "align", "textspacing", "textdelay", "pos", "velocity", "maxdist", "friction", "accel", "scale",
            "angle", "xangle", "yangle", "color", "projection", "focallength",
            "xshear", "hidewithbars"];
        return kind == "modifytext" ? [.. fields, .. PaletteSubParameters, "index"] : [.. fields, .. PaletteSubParameters];
    }

    private static bool IsStructuredFightTextField(string field) => field.StartsWith("palfx.", StringComparison.Ordinal) ||
        field is "params" or "text" or "font" or "localcoord" or "textspacing" or "pos" or "velocity" or "maxdist" or "friction" or
            "accel" or "scale" or "color" or "projection";

    private FightTextDefinition CompileFightText(string source, Section section, int state, string kind)
    {
        CnsExpression? font = null;
        FightFontScope scope = FightFontScope.Character;
        if (section.Get("font") is { } fontField)
        {
            try
            {
                string value = fontField.Text.Trim();
                bool strict = fontField.Source.EndsWith(".zss", StringComparison.OrdinalIgnoreCase);
                CnsExpression Compile(string expression) =>
                    NewExpressionCompiler(expression, section.Locals, strictScript: strict).Compile(integerConstant: true);
                // A complete unprefixed expression such as floor(...) or fvar(...)
                // is not a lifebar reference. Try that interpretation before f/m aliases.
                try { font = Compile(value); }
                catch (FormatException) when (value.Length > 1 && (value[0] is 'f' or 'F' or 'm' or 'M'))
                {
                    scope = char.ToLowerInvariant(value[0]) == 'f' ? FightFontScope.Lifebar : FightFontScope.Motif;
                    font = Compile(value[1..].TrimStart());
                }
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(source, fontField.Line, state, kind, fontField.Key, fontField.Text, error.Message));
            }
        }

        ScreenpackProjection? projection = null;
        if (section.Get("projection") is { } proj)
            projection = proj.Text.Trim().ToLowerInvariant() switch
            {
                "orthographic" => ScreenpackProjection.Orthographic,
                "perspective" => ScreenpackProjection.Perspective,
                "perspective2" => ScreenpackProjection.Perspective2,
                _ => throw new StateCompileException(new(source, proj.Line, state, kind, proj.Key, proj.Text,
                    "Invalid projection type: " + proj.Text))
            };
        string? template = section.Get("text") is null ? null : CompileScriptTemplate(source, section, state, kind);
        var arguments = CompileScriptArguments(source, section, state, kind);
        if (template is not null) InternScriptString(template);
        var coordinate = ReadPair("localcoord");
        var spacing = ReadPair("textspacing");
        var position = ReadPair("pos");
        var velocity = ReadPair("velocity");
        var maxDistance = ReadPair("maxdist");
        var friction = ReadPair("friction");
        var acceleration = ReadPair("accel");
        var scale = ReadPair("scale");
        var color = section.Get("color") is { } fieldColor ? CompileTextColor(fieldColor, section, state, kind) : null;
        var paletteWidths = new List<int>();
        var palette = CompilePaletteEdit(section, state, kind, paletteWidths);

        // Text and ModifyText share textSub; ModifyText adds index ahead of id.
        var widths = new List<int>();
        Scalars("redirectid");
        if (kind == "modifytext") Scalars("index");
        Scalars("id", "removetime", "layerno");
        if (arguments is not null) widths.Add(arguments.Length);
        if (template is not null) widths.Add(1);
        if (font is not null) widths.Add(2); // scope prefix, then font index
        Pair(coordinate);
        Scalars("bank", "align");
        Pair(spacing);
        Scalars("textdelay");
        Pair(position);
        Pair(velocity);
        Pair(maxDistance);
        Pair(friction);
        Pair(acceleration);
        Pair(scale);
        Scalars("angle", "xangle", "yangle");
        widths.AddRange(paletteWidths);
        if (color is not null) widths.Add(color.Length);
        Scalars("xshear", "projection", "focallength", "hidewithbars");
        return new(template, arguments, coordinate, spacing, position, velocity, maxDistance, friction, acceleration,
            scale, color, font, scope, projection, palette, widths.ToArray());

        void Scalars(params string[] keys)
        {
            foreach (string key in keys)
                if (section.Get(key) is not null) widths.Add(1);
        }

        void Pair((CnsExpression First, CnsExpression? Second)? pair)
        {
            if (pair is { } present) widths.Add(present.Second is null ? 1 : 2);
        }

        (CnsExpression First, CnsExpression? Second)? ReadPair(string key)
        {
            if (section.Get(key) is not { } field) return null;
            try { return NewExpressionCompiler(field.Text, section.Locals).CompilePair(); }
            catch (FormatException error)
            {
                throw new StateCompileException(new(source, field.Line, state, kind, key, field.Text, error.Message));
            }
        }
    }

    private CnsExpression[] CompileTextColor(IniValue field, Section section, int state, string kind)
    {
        try
        {
            var channels = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
            if (channels.Length is < 1 or > 4) throw new FormatException("Expected one to four text color channels.");
            return channels;
        }
        catch (FormatException error)
        {
            throw new StateCompileException(new(field.Source, field.Line, state, kind, field.Key, field.Text, error.Message));
        }
    }
}
