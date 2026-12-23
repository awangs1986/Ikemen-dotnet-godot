// Ikemen GO v1.0.0 compiler_functions.go: explod, explodSub, modifyExplod and removeExplod.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal enum ExplodAnchor { Default, Player, Opponent, Front, Back, Left, Right, None }
internal enum ExplodSpace { Default, Stage, Screen }

internal sealed class ExplodDefinition
{
    public ExplodAnchor Anchor { get; set; }
    public ExplodSpace Space { get; set; }
    public string EffectLibrary { get; set; } = "";
    public SpriteShaderKind? Shader { get; set; }
    public AirBlend? Blend { get; set; }
    public (int Source, int Destination) DefaultAlpha { get; set; }
    public (int Index, CnsExpression Value)[] ShaderParameters { get; set; } = [];
    public int[] ArgumentGroupWidths { get; set; } = [];
    public int ArtSelectorGroup { get; set; }
    public bool HasInterpolation { get; set; }
    public ReadPaletteField[] PaletteFields { get; set; } = [];
    public readonly Dictionary<string, CnsExpression[]> Arguments = new(StringComparer.Ordinal);
}

internal sealed record MakeDustPositions(CnsExpression[] First, CnsExpression[]? Second);
internal sealed record GameMakeAnimDefinition(CnsExpression[] Position, CnsExpression[] Random,
    CnsExpression Action, bool FightEffects);

public sealed partial class FighterStateProgram
{
    private MakeDustPositions CompileMakeDustPositions(Section section, int state)
    {
        CnsExpression[]? Position(string key) => section.Get(key) is { } field
            ? CompilePosition(field, state, "makedust", section.Locals) : null;
        return new(Position("pos") ?? [], Position("pos2"));
    }

    private GameMakeAnimDefinition CompileGameMakeAnim(Section section, int state)
    {
        const string controller = "gamemakeanim";
        CnsExpression[] Coordinates(string key) => section.Get(key) is { } field
            ? CompilePosition(field, state, controller, section.Locals) : [];
        if (section.Get("value") is not { } animation)
            return new(Coordinates("pos"), Coordinates("random"), _ => new(0), false);
        string text = animation.Text.Trim();
        bool shared = ReadEffectPrefix(ref text, defaultFightEffects: true);
        return new(Coordinates("pos"), Coordinates("random"),
            CompileValue(animation with { Text = text }, state, controller, locals: section.Locals), shared);
    }

    private static bool ReadEffectPrefix(ref string text, bool defaultFightEffects)
    {
        if (text.Length <= 1 || text[0] is not ('f' or 'F' or 's' or 'S') || char.IsAsciiLetter(text[1]))
            return defaultFightEffects;
        bool shared = text[0] is 'f' or 'F';
        text = text[1..].TrimStart();
        return shared;
    }

    private IReadOnlyDictionary<string, FightEffectPack> NamedFightEffects { get; init; } = null!;

    internal FightEffectPack? GetFightEffectPack(string prefix) => NamedFightEffects.GetValueOrDefault(prefix);

    private string ReadFightEffectPrefix(ref string text, string fallback, IReadOnlyDictionary<string, int>? locals)
    {
        if (text.Length < 2) return fallback;
        string prefix = text[0] switch { 'F' or 'f' => "f", 'S' or 's' => "s", _ => "" };
        foreach (string library in NamedFightEffects.Keys)
            if (library.Length > prefix.Length && text.StartsWith(library, StringComparison.OrdinalIgnoreCase))
                prefix = library;

        if (prefix.Length == 0 || prefix.Length == text.Length) return fallback;
        var value = text[prefix.Length..];
        if (char.IsAsciiLetter(value[0]))
        {
            // An attached identifier is a prefix only if the remainder is an expression.
            // This preserves unprefixed expressions such as Floor(...) and accepts GOConst(...).
            try { NewExpressionCompiler(value, locals).CompileArguments(); }
            catch (FormatException) { return fallback; }
        }
        text = value.TrimStart();
        return prefix;
    }

    private readonly Dictionary<string, SpriteShaderKind> explodShaders = new(StringComparer.Ordinal);

    private readonly Dictionary<string, SpriteAuxiliaryMixSource> characterAuxiliaryMixShaders = new(StringComparer.Ordinal);
    private readonly HashSet<string> declaredCharacterShaders = new(StringComparer.Ordinal);

    private void LoadExplodShaders(string gameRoot, CharacterPackage package)
    {
        foreach (var dependency in package.Dependencies)
        {
            if (dependency.Kind != CharacterResourceKind.SpriteShader) continue;
            var code = Encoding.UTF8.GetString(ReadVerified(gameRoot, dependency)).Replace("\r\n", "\n", StringComparison.Ordinal);
            declaredCharacterShaders.Add(dependency.Key);
            // This capability implements the fragment shipped in the frozen official package.
            // Check the source identity so a reused alias cannot select an unrelated material.
            const string officialWobble = "6860D657AF3492001093250364A88430139E1675178D5189707A47EFABB50B2F";
            string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
            if (digest == officialWobble) explodShaders.Add(dependency.Key, SpriteShaderKind.ScreenWobble);
            else if (SpriteAuxiliaryMixSource.Read(code) is { } mixing)
                characterAuxiliaryMixShaders.Add(dependency.Key, mixing);
        }
    }

    // explodInterpolate is compiled for both controllers. Only the spawn
    // packet evaluates these operands; ModifyExplod only reads its final toggle.
    private static readonly string[] ExplodInterpolationFields =
    [
        "interpolation.time", "interpolation.animelem", "interpolation.scale", "interpolation.angle",
        "interpolation.alpha", "interpolation.offset", "interpolation.focallength", "interpolation.xshear",
        "interpolation.palfx.mul", "interpolation.palfx.add", "interpolation.palfx.color", "interpolation.palfx.hue"
    ];

    private static readonly string[] ExplodFields =
    [
        "redirectid", "anim", "remappal", "id", "postype", "space", "pos", "random", "angle", "trans", "alpha", "velocity", "vel", "accel", "friction", "scale",
        "facing", "vfacing", "bindid", "bindtime", "removetime", "ignorehitpause", "removeongethit", "removeonchangestate", "hidewithbars",
        "sprpriority", "layerno", "ontop", "shadow", "pausemovetime", "supermove", "supermovetime", "ownpal", "shader",
        "shadertime", "animplayerno", "spriteplayerno", "animelem", "animelemtime", "animfreeze",
        "projection", "xangle", "yangle", "xshear", "focallength", "window", "reflection",
        .. ExplodInterpolationFields
    ];

    private static readonly string[] ModifyExplodFields =
    [
        "redirectid", "index", "remappal", "id", "postype", "space", "pos", "random", "scale", "sprpriority", "angle", "anim", "trans", "alpha",
        "bindid", "bindtime", "removetime", "supermove", "supermovetime", "pausemovetime",
        "removeongethit", "removeonchangestate", "hidewithbars", "ignorehitpause", "vel", "velocity", "friction", "accel",
        "facing", "vfacing", "ontop", "layerno", "shadow",
        "projection", "xangle", "yangle", "xshear", "focallength", "window", "reflection",
        "animplayerno", "spriteplayerno", "animelem", "animelemtime", "animfreeze",
        .. ExplodInterpolationFields, "interpolation"
    ];

    internal bool Mugenversion11 { get; private set; }

    private static ExplodAnchor ParseEffectAnchor(string text, bool zss)
    {
        string value = text.ToLowerInvariant();
        if (!zss && value.Length > 0)
            value = value.StartsWith("p2", StringComparison.Ordinal) ? "p2" : value[..1];
        return value switch
        {
            "p1" => ExplodAnchor.Player, "p2" => ExplodAnchor.Opponent,
            "front" => ExplodAnchor.Front, "back" => ExplodAnchor.Back,
            "left" => ExplodAnchor.Left, "right" => ExplodAnchor.Right, "none" => ExplodAnchor.None,
            "p" when !zss => ExplodAnchor.Player, "f" when !zss => ExplodAnchor.Front,
            "b" when !zss => ExplodAnchor.Back, "l" when !zss => ExplodAnchor.Left,
            "r" when !zss => ExplodAnchor.Right, "n" when !zss => ExplodAnchor.None,
            _ => throw new FormatException("Unsupported effect postype.")
        };
    }

    private ExplodDefinition CompileExplod(Section section, int state, string controller, bool zss)
    {
        bool modifying = controller == "modifyexplod";
        if (modifying && section.Get("vel") is not null && section.Get("velocity") is { } duplicate)
            throw new StateCompileException(new(duplicate.Source, duplicate.Line, state, controller,
                duplicate.Key, duplicate.Text, "Unknown state controller parameter(s): velocity"));
        var supported = modifying ? ModifyExplodFields : ExplodFields;
        var result = new ExplodDefinition();
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        var shaderParameters = new List<(int Index, CnsExpression Value)>();
        foreach (var field in section.Fields)
        {
            bool shaderParameter = field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal);
            if (field.Key == "redirectid" || (!shaderParameter && !supported.AsSpan().Contains(field.Key)) ||
                !occupied.Add(field.Key)) continue;
            try
            {
                var text = field.Text.Trim();
                if (shaderParameter)
                {
                    if (!int.TryParse(field.Key.AsSpan(13), out int index) || index is < 0 or > 15)
                        throw new FormatException("Shader parameter index must be p0 to p15.");
                    var expressions = NewExpressionCompiler(text, section.Locals).CompileArguments();
                    if (expressions.Length != 1) throw new FormatException("Shader parameter requires one value.");
                    shaderParameters.Add((index, expressions[0]));
                    continue;
                }
                if (field.Key == "projection")
                {
                    result.Arguments.Add(field.Key, [CompileSpriteProjection(field, state, controller)]);
                    continue;
                }
                if (field.Key == "postype")
                {
                    result.Anchor = ParseEffectAnchor(text, zss);
                    continue;
                }
                if (field.Key == "space")
                {
                    result.Space = text.ToLowerInvariant() switch
                    {
                        "stage" => ExplodSpace.Stage, "screen" => ExplodSpace.Screen,
                        _ => throw new FormatException("Unsupported Explod space.")
                    };
                    continue;
                }
                if (field.Key == "shader")
                {
                    if (text.Length < 2 || text[0] != '"' || text[^1] != '"')
                        throw new FormatException("Explod shader name must be quoted.");
                    string alias = text[1..^1].ToLowerInvariant();
                    if (alias.Length == 0) continue;
                    if (!explodShaders.TryGetValue(alias, out var shader))
                        throw new FormatException($"Explod shader '{alias}' is missing or its fragment source has no supported render capability.");
                    result.Shader = shader;
                    continue;
                }
                if (field.Key == "anim")
                {
                    string library = ReadFightEffectPrefix(ref text, "", section.Locals);
                    result.EffectLibrary = library == "s" ? "" : library;
                }

                if (field.Key == "trans")
                {
                    (result.Blend, result.DefaultAlpha) = text.ToLowerInvariant() switch
                    {
                        "default" => ((AirBlend?)null, (255, 0)),
                        "none" => (AirBlend.Opaque, (255, 0)),
                        "add" => (AirBlend.Add, (255, 255)),
                        "add1" => (AirBlend.Add, (255, 128)),
                        "addalpha" => (AirBlend.Add, (255, 0)),
                        "sub" => (AirBlend.Subtract, (255, 255)),
                        "subadd" => (AirBlend.SubtractAdd, (255, 255)),
                        _ => throw new FormatException("Unsupported Explod transparency type.")
                    };
                    result.Arguments.Add("trans", []);
                    continue;
                }
                if (field.Key == "alpha" && section.Get("trans") is null)
                    throw new FormatException("Explod alpha requires trans.");

                if (field.Key.StartsWith("interpolation.", StringComparison.Ordinal)) result.HasInterpolation = true;
                var values = NewExpressionCompiler(text, section.Locals).CompileArguments();
                int limit = field.Key switch
                {
                    "pos" or "random" or "velocity" or "vel" or "accel" or "friction" or "shadow" => 3,
                    "interpolation.angle" or "interpolation.offset" or "interpolation.palfx.mul" or "interpolation.palfx.add" => 3,
                    "interpolation.alpha" or "interpolation.scale" => 2,
                    "window" => 4, "scale" or "alpha" or "remappal" => 2, _ => 1
                };
                if (field.Key == "interpolation.alpha" && values.Length != 2)
                    throw new FormatException("Explod interpolation.alpha requires source and destination.");
                if (values.Length == 0 || values.Length > limit)
                    throw new FormatException($"Explod {field.Key} needs one to {limit} values.");
                result.Arguments.Add(field.Key, values);
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, state, controller, field.Key, field.Text, error.Message));
            }
        }
        shaderParameters.Sort((first, second) => first.Index.CompareTo(second.Index));
        result.ShaderParameters = shaderParameters.ToArray();
        result.ArgumentGroupWidths = ExplodArgumentGroupWidths(section, result, state, controller);
        return result;
    }

    // Native explodSub order for the fields this Explod compiler accepts. In particular,
    // anim (scope + action) and other trailing fields can become the final scratch group.
    private int[] ExplodArgumentGroupWidths(Section section, ExplodDefinition explod, int state, string controller)
    {
        var widths = new List<int>();
        Scalars("redirectid");
        if (controller == "modifyexplod") Scalars("index");
        Groups("remappal");
        Scalars("id", "postype", "space", "facing", "vfacing");
        Groups("pos", "random", explod.Arguments.ContainsKey("vel") ? "vel" : "velocity", "friction", "accel", "projection", "scale");
        Scalars("shadertime", "shader");
        if (explod.ShaderParameters.Length > 0) widths.Add(1 + 2 * explod.ShaderParameters.Length);
        Groups("bindid", "bindtime", "removetime", "supermove", "supermovetime", "pausemovetime", "sprpriority",
            "ontop", "layerno", "shadow", "reflection", "removeongethit", "removeonchangestate", "hidewithbars");
        if (explod.Arguments.ContainsKey("trans")) widths.Add(3); // alpha source, alpha destination, blend
        Groups("ownpal");
        explod.PaletteFields = CompilePaletteFields(section, state, controller, widths);
        Groups("window");
        explod.ArtSelectorGroup = widths.Count;
        Groups("animplayerno", "spriteplayerno");
        if (explod.Arguments.ContainsKey("anim")) widths.Add(2);
        Groups("animelem", "animelemtime", "animfreeze", "angle", "yangle", "xangle", "xshear", "focallength");
        Groups(ExplodInterpolationFields);
        Groups("ignorehitpause", "interpolation");
        return widths.ToArray();

        void Scalars(params string[] keys)
        {
            foreach (string key in keys)
                if (section.Get(key) is not null) widths.Add(1);
        }

        void Groups(params string[] keys)
        {
            foreach (string key in keys)
                if (explod.Arguments.TryGetValue(key, out var values)) widths.Add(values.Length);
        }
    }
}
