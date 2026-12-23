// Ikemen GO v1.0.0 bytecode.go shaderSet.Run and char.go shader lifetime.
// See THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private SpriteShaderKind? characterShader;
    internal string ActiveCharacterShaderName { get; private set; } = "";
    private CombatVector characterShaderParameters;
    private SpriteAuxiliaryMixSource? characterAuxiliaryMix;
    private IndexedSprite? staticShaderTexture;
    private bool animatedShaderTexture;
    // Never mutate the published array. Match checkpoints and forks share it until a write.
    private float[]? extendedShaderParameters;
    private int characterShaderTime;

    private void TickCharacterShader()
    {
        if (characterShaderTime > 0 && --characterShaderTime == 0)
        {
            ClearCharacterShader();
        }
    }

    private void ClearCharacterShader()
    {
        characterShader = null;
        ActiveCharacterShaderName = "";
        characterShaderParameters = default;
        characterAuxiliaryMix = null;
        staticShaderTexture = null;
        animatedShaderTexture = false;
        extendedShaderParameters = null;
    }

    internal SpriteShaderFrame? SampleCharacterShader()
    {
        if (characterAuxiliaryMix is { } mix)
        {
            // Native gives a valid animated tex1 precedence over static tex1.
            // Animated inputs are outside this restricted fragment lane.
            if (animatedShaderTexture || staticShaderTexture is not { } texture) return null;
            return new(SpriteShaderKind.StaticAuxiliaryMix, default, GameTime / 60f)
            {
                AuxiliaryMix = new(mix.Constant, extendedShaderParameters?[mix.Parameter] ?? 0, texture)
            };
        }
        return characterShader is { } kind ? new(kind, characterShaderParameters, GameTime / 60f) : null;
    }

    private void ApplyCharacterShader(StateController controller)
    {
        var fields = controller.Parameters;
        // Native redirect lookup stops at its initial scalar, before visiting any shader operands.
        if (fields.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        if (ResolveControllerTarget(fields) is not { } receiver) return;
        int duration = Read("time") ?? 1;
        if (controller.CharacterShaderName is { } name)
        {
            VisitScriptArgumentGroup(1);
            if (name.Length == 0)
            {
                receiver.characterShader = null;
                receiver.characterAuxiliaryMix = null;
                receiver.ActiveCharacterShaderName = "";
            }
            else if ((program.GetCharacterShader(name) ?? receiver.program.GetCharacterShader(name) ??
                      stateOwner.program.GetCharacterShader(name)) is { } shader)
            {
                receiver.characterShader = shader;
                receiver.characterAuxiliaryMix = null;
                // Distinct aliases can share one renderer implementation.
                receiver.ActiveCharacterShaderName = name;
            }
            else if ((program.GetCharacterAuxiliaryMix(name) ?? receiver.program.GetCharacterAuxiliaryMix(name) ??
                      stateOwner.program.GetCharacterAuxiliaryMix(name)) is { } mix)
            {
                receiver.characterShader = null;
                receiver.characterAuxiliaryMix = mix;
                receiver.ActiveCharacterShaderName = name;
            }
            else if (program.HasDeclaredCharacterShader(name) || receiver.program.HasDeclaredCharacterShader(name) ||
                     stateOwner.program.HasDeclaredCharacterShader(name))
            {
                // A valid original replacement outside our fragment subset must not
                // silently keep showing the material it was supposed to replace.
                receiver.characterShader = null;
                receiver.characterAuxiliaryMix = null;
                receiver.ActiveCharacterShaderName = "";
                receiver.Warn($"unsupported character shader source: {name}");
            }
            else receiver.Warn($"invalid or unsupported shader name: {name}");
        }

        // The compiler packs [count, index, value, ...] into a single shared scratch group.
        if (controller.CharacterShaderParameterCount is int count and > 0)
            VisitScriptArgumentGroup(1 + 2 * count);

        float[]? writes = null;
        for (int i = 0; i < 16; i++)
        {
            if (!fields.TryGetValue($"shaderparam.p{i}", out var parameter)) continue;
            float value = parameter(this).Single;
            writes ??= receiver.extendedShaderParameters is { } previousParameters
                ? (float[])previousParameters.Clone() : new float[16];
            writes[i] = value;
            var previous = receiver.characterShaderParameters;
            receiver.characterShaderParameters = i switch
            {
                0 => previous with { X = value },
                1 => previous with { Y = value },
                2 => previous with { Z = value },
                _ => previous,
            };
        }
        if (writes is not null) receiver.extendedShaderParameters = writes;
        if (Read("shadertex1.anim") is { } animation)
            receiver.animatedShaderTexture = animation == -2 || (animation >= 0 && receiver.RootCharacter.program.Actions.Find(animation) is not null);
        if (ReadSprite("shadertex1.spr") is { } sprite)
        {
            var found = receiver.RootCharacter.program.PaletteArchive?.Value.Find(sprite.Group, sprite.Number);
            receiver.staticShaderTexture = found is { IsTrueColor: false, PixelData.IsEmpty: false } ? found : null;
            if (receiver.characterAuxiliaryMix is not null && found is { IsTrueColor: true })
                receiver.Warn("restricted character shader tex1 requires an indexed SFF sprite");
        }
        Read("shadertex2.anim");
        ReadSprite("shadertex2.spr");
        receiver.characterShaderTime = duration;
        if (duration == 0) receiver.ClearCharacterShader();

        int? Read(string key)
        {
            if (!fields.TryGetValue(key, out var value)) return null;
            VisitScriptArgumentGroup(1);
            return value(this).Integer;
        }

        (int Group, int Number)? ReadSprite(string key)
        {
            if (!fields.TryGetValue(key + ".group", out var group)) return null;
            VisitScriptArgumentGroup(2);
            return (unchecked((ushort)group(this).Integer), unchecked((ushort)fields[key + ".index"](this).Integer));
        }
    }
}
