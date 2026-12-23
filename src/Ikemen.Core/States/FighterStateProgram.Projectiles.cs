// Ikemen GO v1.0.0 compiler_functions.go: projectile and hitDefSub.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record ProjectileActionScript(string Prefix, CnsExpression Action, CnsExpression? SoundNumber = null);

internal sealed record ProjectileDefinition(ExplodAnchor Anchor, Dictionary<string, CnsExpression[]> Arguments,
    Dictionary<string, string> AnimationPrefixes, HitDefinitionScript Hit,
    (int Index, CnsExpression Value)[] ShaderParameters);

public sealed partial class FighterStateProgram
{
    internal bool LegacyProjectilePause { get; private set; }

    private static readonly string[] ProjectileFields =
    [
        "postype", "projid", "projanim", "projhitanim", "projremanim", "projcancelanim", "projscale", "projremove",
        "projremovetime", "velocity", "remvelocity", "accel", "velmul", "projhits", "projmisstime", "projpriority",
        "projsprpriority", "projlayerno", "projedgebound", "projstagebound", "projheightbound", "projdepthbound", "offset", "projshadow", "projreflection",
        "pausemovetime", "supermovetime", "ownpal", "remappal", "projclsnscale", "projclsnangle", "projangle", "projxangle", "projyangle", "projwindow", "projxshear", "projprojection", "projfocallength"
    ];

    private static string[] ProjectileParameters => ["redirectid", .. ProjectileFields, .. HitDefParameters];

    private IReadOnlyDictionary<string, ProjectileActionScript> CompileModifiedProjectileActions(Section section, int state)
    {
        var actions = new Dictionary<string, ProjectileActionScript>(StringComparer.Ordinal);
        foreach (string key in new[] { "projanim", "projhitanim", "projremanim", "projcancelanim" })
        {
            if (section.Get(key) is not { } field) continue;
            string text = field.Text.Trim();
            string prefix = ReadFightEffectPrefix(ref text, "", section.Locals);
            if (prefix.Length == 0 && text.Length > 1 && text[0] is 'm' or 'M' && !char.IsAsciiLetter(text[1]))
            {
                text = text[1..].TrimStart();
                prefix = "m";
            }
            actions.Add(key, new(prefix, CompileValue(field with { Text = text }, state, "modifyprojectile",
                locals: section.Locals, integerConstant: true)));
        }
        foreach (string key in new[] { "hitsound", "guardsound", "sparkno", "guard.sparkno" })
        {
            if (section.Get(key) is not { } field) continue;
            string text = field.Text.Trim();
            string prefix = ReadFightEffectPrefix(ref text, "f", section.Locals);
            bool sound = key is "hitsound" or "guardsound";
            if (!sound && prefix is not ("f" or "s") && GetFightEffectPack(prefix)?.Visuals is null)
                throw new StateCompileException(new(field.Source, field.Line, state, "modifyprojectile", key, field.Text,
                    $"FightFX pack '{prefix}' has no animations for {key}."));
            if (!sound)
            {
                actions.Add(key, new(prefix, CompileValue(field with { Text = text }, state, "modifyprojectile",
                    locals: section.Locals, integerConstant: true)));
                continue;
            }
            var values = CompilePosition(field with { Text = text }, state, "modifyprojectile", section.Locals,
                maxComponents: 2);
            actions.Add(key, new(prefix, values[0], values.Length == 2 ? values[1] : null));
        }
        return actions;
    }

    private static CnsExpression CompileSpriteProjection(IniValue field, int state, string kind)
    {
        var mode = field.Text.Trim().ToLowerInvariant() switch
        {
            "orthographic" => FighterSpriteProjection.Orthographic,
            "perspective" => FighterSpriteProjection.Perspective,
            "perspective2" => FighterSpriteProjection.Perspective2,
            _ => throw new StateCompileException(new(field.Source, field.Line, state, kind, field.Key, field.Text,
                field.Key == "projection" ? "Invalid Explod projection type." : "Invalid projectile projection type."))
        };
        return _ => new((int)mode);
    }

    private CnsExpression[] CompileProjectileHeightBounds(IniValue field, int state, string kind,
        IReadOnlyDictionary<string, int>? locals)
    {
        try
        {
            var pair = NewExpressionCompiler(field.Text, locals).CompilePair(integerConstants: true);
            return pair.Second is { } second ? [pair.First, second] : [pair.First];
        }
        catch (FormatException error)
        {
            throw new StateCompileException(new(field.Source, field.Line, state, kind, field.Key, field.Text, error.Message));
        }
    }

    private (int Index, CnsExpression Value)[] CompileModifiedProjectileShaderParameters(Section section, int state)
    {
        var parameters = new List<(int Index, CnsExpression Value)>();
        foreach (var field in section.Fields.DistinctBy(field => field.Key))
        {
            if (!field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal)) continue;
            try { parameters.Add(CompileProjectileShaderParameter(field, section.Locals)); }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, state, "modifyprojectile",
                    field.Key, field.Text, error.Message));
            }
        }
        return parameters.OrderBy(field => field.Index).ToArray();
    }

    private (int Index, CnsExpression Value) CompileProjectileShaderParameter(IniValue field,
        IReadOnlyDictionary<string, int>? locals)
    {
        if (!int.TryParse(field.Key.AsSpan(13), out int index) || index is < 0 or > 15)
            throw new FormatException("Shader parameter index must be p0 to p15.");
        var expressions = NewExpressionCompiler(field.Text.Trim(), locals).CompileArguments();
        if (expressions.Length != 1) throw new FormatException("Shader parameter requires one value.");
        return (index, expressions[0]);
    }

    private ProjectileDefinition CompileProjectile(Section section, int state)
    {
        var fields = new Dictionary<string, CnsExpression[]>(StringComparer.Ordinal);
        var animationPrefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        var shaderParameters = new List<(int Index, CnsExpression Value)>();
        ExplodAnchor anchor = ExplodAnchor.Player;
        foreach (var field in section.Fields.DistinctBy(field => field.Key))
        {
            bool shaderParameter = field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal);
            if (!shaderParameter && !ProjectileFields.Contains(field.Key)) continue;
            string text = field.Text.Trim();
            if (field.Key == "projprojection")
            {
                fields.Add(field.Key, [CompileSpriteProjection(field, state, "projectile")]);
                continue;
            }
            try
            {
                if (shaderParameter)
                {
                    shaderParameters.Add(CompileProjectileShaderParameter(field, section.Locals));
                    continue;
                }
                if (field.Key == "postype")
                {
                    anchor = ParseEffectAnchor(text, zss: section.Locals is not null);
                    continue;
                }
                if (field.Key is "projanim" or "projhitanim" or "projremanim" or "projcancelanim")
                    animationPrefixes.Add(field.Key, ReadFightEffectPrefix(ref text, "", section.Locals));
                var values = field.Key == "projheightbound"
                    ? CompileProjectileHeightBounds(field, state, "projectile", section.Locals)
                    : NewExpressionCompiler(text, section.Locals).CompileArguments();
                if (field.Key == "projwindow" && values.Length != 4)
                    throw new FormatException("Projectile projwindow needs four bounds.");
                int limit = field.Key switch
                {
                    "velocity" or "remvelocity" or "accel" or "velmul" or "offset" or "projshadow" => 3,
                    "projscale" or "projclsnscale" or "projheightbound" or "remappal" => 2, "projwindow" => 4, _ => 1
                };
                if (values.Length == 0 || values.Length > limit)
                    throw new FormatException($"Projectile {field.Key} needs one to {limit} values.");
                fields.Add(field.Key, values);
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, state, "projectile", field.Key, field.Text, error.Message));
            }
        }
        return new(anchor, fields, animationPrefixes, CompileHitDefinition(section, state, "projectile", section.Locals is not null),
            shaderParameters.OrderBy(field => field.Index).ToArray());
    }
}
