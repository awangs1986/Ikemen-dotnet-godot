// Ikemen GO v1.0.0 compiler_functions.go shaderSet and shaderSub.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private static string? CompileCharacterShaderName(Section section, int state)
    {
        if (section.Get("shader") is not { } shader) return null;
        if (shader.Text.Length < 2 || shader.Text[0] != '"' || shader.Text[^1] != '"')
            throw new StateCompileException(new(shader.Source, shader.Line, state, "shaderset", "shader", shader.Text,
                "Expected a quoted shader name."));
        return shader.Text[1..^1].ToLowerInvariant();
    }

    // Count the distinct authored keys, as native shaderSub does before parsing their numeric suffixes.
    private static int CountCharacterShaderParameters(Section section) => section.Fields
        .Where(field => field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal))
        .DistinctBy(field => field.Key)
        .Count();

    internal bool HasDeclaredCharacterShader(string name) => declaredCharacterShaders.Contains(name);

    internal SpriteAuxiliaryMixSource? GetCharacterAuxiliaryMix(string name) =>
        characterAuxiliaryMixShaders.TryGetValue(name, out var source) ? source : null;

    internal SpriteShaderKind? GetCharacterShader(string name) => explodShaders.TryGetValue(name, out var kind) ? kind : null;
}
