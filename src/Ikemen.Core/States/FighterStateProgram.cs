// Ikemen GO v1.0.0 compiler.go CharCompiler.Compile, stateCompileCNS, stateDef,
// compiler_functions.go controller parameters and char.go Char.load. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Commands;
using Ikemen.Core.Content;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

public sealed record StateDiagnostic(string Source, int SourceLine, int? State, string Controller,
    string Field, string Expression, string Message)
{
    // The CNS reader reports deferred operand failures at its section cursor.
    // Keep the authored field line for editor navigation and structured callers.
    public int? CompatibilityLine { get; init; }
    public int ReportedLine => CompatibilityLine ?? SourceLine;
    public string AuthoredLineSuffix => ReportedLine != SourceLine ? $" (field line {SourceLine})" : "";
}

public sealed class StateCompileException(StateDiagnostic diagnostic) : FormatException(
    $"{diagnostic.Source}:{diagnostic.ReportedLine}: state {diagnostic.State?.ToString(CultureInfo.InvariantCulture) ?? "?"} " +
    $"{diagnostic.Controller} {diagnostic.Field}: {diagnostic.Message}{diagnostic.AuthoredLineSuffix}")
{
    public StateDiagnostic Diagnostic { get; } = diagnostic;
}

public sealed record StateExecution(int ScriptState, string Controller, string Source, int SourceLine,
    IReadOnlyList<int> TriggerLines);

internal sealed class StateDefinition
{
    internal char Type = 'S', Move = 'I', Physics = 'N';
    internal CnsExpression[] Velocity = [];
    internal CnsExpression? Animation;
    internal CnsExpression? Control;
    internal CnsExpression? SpritePriority;
    internal CnsExpression? FaceP2;
    internal CnsExpression? MoveHitPersist;
    internal CnsExpression? HitDefPersist;
    internal CnsExpression? HitCountPersist;
    internal CnsExpression? JuggleCost;
    internal CnsExpression? PowerAdd;
    internal readonly List<StateStatement> Statements = new();
    internal int LocalCount;
}

internal sealed record Condition(int Line, CnsExpression Evaluate);
[Flags]
internal enum MovementAssertion : ulong
{
    None = 0, NoHardcodedKeys = 1, NoWalk = 2, NoBrake = 4, NoAutoTurn = 8, NoTurnTarget = 16,
    NoFaceP2 = 32, SizePushOnly = 64, NoJump = 128, NoGetUp = 256, NoFastRecover = 512,
    PostRoundInput = 1024, NoAiLevel = 4096, NoCrouch = 8192, NoJuggleCheck = 16384,
    NoCornerPush = 32768, Unguardable = 65536, NoAirJump = 131072, NoMakeDust = 262144, AutoGuard = 524288,
    NoStand = 1048576, NoDizzyPointsDamage = 2097152, NoGuardPointsDamage = 4194304,
    NoStandGuard = 8388608, NoCrouchGuard = 16777216, NoAirGuard = 33554432,
    NoGuardBarDisplay = 67108864, NoStunBarDisplay = 134217728, NoLifebarAction = 268435456, NoDestroySelf = 536870912,
    NoInput = 1073741824, NoScore = 1UL << 31, Invisible = 1UL << 32,
    NoKoFall = 1UL << 33, NoKoVelocity = 1UL << 34, NoRedLifeDamage = 1UL << 35,
    NoPowerBarDisplay = 1UL << 36, NoFaceDisplay = 1UL << 37, NoNameDisplay = 1UL << 38,
    NoWinIconDisplay = 1UL << 39, NoFallDefenseUp = 1UL << 40, NoShadow = 1UL << 41, NoComboDisplay = 1UL << 42,
    ProjectileTypeCollision = 1UL << 43, NoHitDamage = 1UL << 44, NoGuardDamage = 1UL << 45,
    NoKo = 1UL << 46, NoGuardKo = 1UL << 47,
    RunFirst = 1UL << 48, RunLast = 1UL << 49, AnimateHitPause = 1UL << 50, AnimFreeze = 1UL << 51,
    NoFallCount = 1UL << 52, NoFallHitFlag = 1UL << 53, NoIntroReset = 1UL << 54, NoLifeBarDisplay = 1UL << 55,
    NoAiButtonJam = 1UL << 56, NoAiCheat = 1UL << 57, DrawUnder = 1UL << 58,
}

internal abstract record StateStatement;

internal readonly record struct InputAssertion(InputBits Bits, bool Back = false, bool Forward = false)
{
    internal InputBits Resolve(int facing)
    {
        var resolved = Bits;
        if (Back) resolved |= facing > 0 ? InputBits.Left : InputBits.Right;
        if (Forward) resolved |= facing > 0 ? InputBits.Right : InputBits.Left;
        return resolved;
    }
}

internal sealed record StateController(int Number, string Kind, string Source, int Line, Condition[] All,
    Condition[][] Groups, Dictionary<string, CnsExpression> Parameters, int Persistent, MovementAssertion Assertions)
    : StateStatement
{
    internal MatchRestartScript? MatchRestart { get; init; }
    internal CharacterDataScript? CharacterData { get; init; }
    internal bool HasIgnoredProjectilePalette { get; init; }
    internal IReadOnlyDictionary<string, ProjectileActionScript>? ModifiedProjectileActions { get; init; }
    internal (int Index, CnsExpression Value)[] ModifiedProjectileShaderParameters { get; init; } = [];
    internal string? StoryboardPath { get; init; }
    internal string? CharacterShaderName { get; init; }
    internal int CharacterShaderParameterCount { get; init; }
    internal HitDefinitionScript? HitFields { get; init; }
    internal HitFilterDefinition? HitFilter { get; init; }
    internal HitAttributeFilter HitOverrideFilter { get; init; }
    internal CollisionBoxKind BoxGroup { get; init; }
    internal CnsExpression[] Rectangle { get; init; } = [];
    internal InputAssertion AssertedInput { get; init; }
    internal (InputBits Source, InputBits Destination) InputShift { get; init; }
    internal string? AssertedCommand { get; init; }
    internal RoundAssertion RoundAssertions { get; init; }
    internal ExplodAnchor HelperPosition { get; init; }
    internal HelperType SpawnType { get; init; } = HelperType.Normal;
    internal string? HelperName { get; init; }
    internal string? ModifiedDisplayName { get; init; }
    internal string? ModifiedLifebarName { get; init; }
    internal CnsExpression[] HelperKeyControlValues { get; init; } = [];
    internal (string Key, CnsExpression Value)[] HelperMaps { get; init; } = [];
    internal int[] HelperArgumentWidths { get; init; } = [];
    internal bool RunDuringHitPause { get; init; }
    internal string SoundPrefix { get; init; } = "";
    internal string LifebarCaption { get; init; } = "";
    internal bool LifebarUsesCharacterAnimation { get; init; }
    internal int[] LifebarArgumentWidths { get; init; } = [];
    internal Func<FighterStateMachine, Func<CharacterPalFxDefinition, CharacterPalFxDefinition>>? LifebarPalette { get; init; }
    internal BackgroundMusicLookup? MusicSource { get; init; }
    internal string? MusicFile { get; init; }
    internal bool UsesFightFxAnimation { get; init; }
    internal char AnimationPrefix { get; init; }
    internal string? MapName { get; init; }
    internal string? SpriteRemapPreset { get; init; }
    internal string[] MapResetExclusions { get; init; } = [];
    internal Func<FighterStateMachine, CharacterPalFx?, CharacterPalFxDefinition>? DefinePaletteEffect { get; init; }
    internal ExplodDefinition? Explod { get; init; }
    internal MakeDustPositions? DustPositions { get; init; }
    internal GameMakeAnimDefinition? GameMakeAnim { get; init; }
    internal ProjectileDefinition? Projectile { get; init; }
    internal ForceFeedbackDefinition? ForceFeedback { get; init; }
    internal CollisionExtentDefinition? CollisionExtent { get; init; }
    internal VariableWrite? Variable { get; init; }
    internal Func<FighterStateMachine, FighterTransparency>? Transparency { get; init; }
    internal Func<FighterStateMachine, AfterImageDefinition>? AfterImage { get; init; }
    internal CnsExpression[] TargetBindPosition { get; init; } = [];
    internal CnsExpression[] ZoomPosition { get; init; } = [];
    internal CnsExpression[] SpriteWindow { get; init; } = [];
    internal string StageCastLibrary { get; init; } = "";
    internal char TargetBindAnchor { get; init; } = 'f';
    internal string[]? DialogueLines { get; init; }
    internal ScriptConsoleMessage? ConsoleMessage { get; init; }
    internal FightTextDefinition? FightText { get; init; }
    internal StageBackgroundChange? StageBackgroundChange { get; init; }
}

/// <summary>One compiled character definition. Each fighter owns its command, state and AIR clocks.</summary>
public sealed partial class FighterStateProgram
{
    internal bool UsesForceFeedback { get; private set; }
    internal bool UsesLifebarActions { get; private set; }
    internal bool UsesSharedTrainingRules { get; private set; }
    internal string CharacterName { get; private init; } = "";
    private string fightEffectPrefix = "";

    // Char.loadFx and Char.playSound/getAnim: only the common F alias
    // participates. An explicit S, a named pack and an omitted prefix do not.
    internal string ResolveFightEffectPrefix(string prefix) =>
        prefix == "f" && fightEffectPrefix.Length != 0 ? fightEffectPrefix : prefix;
    internal string NameLowercase { get; private init; } = "";
    internal string DisplayNameLowercase { get; private init; } = "";
    internal string AuthorLowercase { get; private init; } = "";
    internal readonly Dictionary<int, StateDefinition> States = new();
    private readonly IReadOnlyDictionary<string, float> namedConstants;
    internal (int Major, int Minor, int Patch) IkemenVersion { get; private set; }
    internal (int Major, int Minor) MugenVersion { get; private set; } = (0, 5);
    internal bool UsesIkemenVersion => IkemenVersion.Major != 0 || IkemenVersion.Minor != 0;
    internal bool UsesMugen1Version => MugenVersion.Major == 1;
    internal int LocalCoordinateWidth { get; private init; } = 320;
    internal int LocalCoordinateHeight { get; private init; } = 240;
    internal float LocalCoordRatio => LocalCoordinateWidth / 320f;
    internal bool RoundsOpponentDistance => !UsesIkemenVersion && !UsesMugen1Version;
    internal const int VictoryQuoteCount = 100;
    internal IReadOnlyDictionary<int, string> VictoryQuotes { get; private set; } =
        new Dictionary<int, string>();
    internal IReadOnlyDictionary<int, (string Path, int Height)> CharacterFonts { get; private set; } =
        new Dictionary<int, (string, int)>();
    internal IReadOnlyDictionary<(FightFontScope Scope, int Index), SharedFightFont>? SharedFightFonts { get; private set; }
    internal IReadOnlyDictionary<int, string> MoveLists { get; private set; } = new Dictionary<int, string>();
    public AirActionTable Actions { get; }
    public FighterCommandSet Commands { get; }
    private HitPauseParameters? HitPause { get; init; }
    private IReadOnlyDictionary<int, MoveTimingParameters>? MoveTimings { get; init; }
    public SoundBank? Sounds { get; private set; }
    internal string DefinitionPath { get; private init; } = "";
    internal Lazy<IndexedSpriteArchive>? PaletteArchive { get; private init; }
    internal FighterSize AuthoredSize { get; }
    internal IReadOnlyDictionary<string, float> MapDefaults { get; private set; } =
        new Dictionary<string, float>(StringComparer.Ordinal);
    internal int CharacterVolume { get; private set; } = 256;
    internal int HitSoundChannel { get; private set; } = -1;
    internal int GuardSoundChannel { get; private set; } = -1;
    internal int IntPersistIndex { get; private set; } = int.MaxValue;
    internal int FloatPersistIndex { get; private set; } = int.MaxValue;
    internal CharacterScriptOptions ScriptOptions { get; private set; } = new();
    internal int JugglePointLimit { get; private set; } = 15;
    internal int LieDownTime { get; private init; }
    internal int AirJumpLimit { get; private init; }
    internal int PowerMax { get; private set; } = 3000;
    internal int FallDefenseUp { get; private set; } = 50;
    internal float FallDefenseFactor => (FallDefenseUp + 100f) / 100f;
    internal int KoEcho { get; private set; }
    internal int DizzyPointsMax { get; private set; }
    internal int GuardPointsMax { get; private set; }
    internal int BaseDefense { get; private set; } = 100;
    internal int BaseAttack { get; private set; } = 100;
    internal int BaseLife { get; private init; } = 1000;
    public IReadOnlyDictionary<string, float> Constants { get; }

    private FighterStateProgram(AirActionTable actions, FighterCommandSet commands,
        Dictionary<string, float> namedConstants, CharacterSection? velocity, FighterSize authoredSize)
    {
        Actions = actions;
        Commands = commands;
        this.namedConstants = namedConstants;
        AuthoredSize = authoredSize;
        var values = new Dictionary<string, float>(namedConstants, StringComparer.Ordinal);
        ReadLocomotionVelocities(values, velocity);
        Constants = new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(values);
    }

    public FighterStateMachine CreateFighter(int initialState = 5900, int seed = 1) => new(this, initialState, new CombatRandom(seed));

    public static FighterStateProgram Load(string gameRoot, CharacterPackage package) =>
        Load(gameRoot, package, new Dictionary<string, FightEffectPack>(StringComparer.Ordinal));

    internal static FighterStateProgram Load(string gameRoot, CharacterPackage package,
        IReadOnlyDictionary<string, FightEffectPack> namedFightEffects, CombatParameters? combatParameters = null,
        Lazy<IndexedSpriteArchive>? sprites = null,
        IReadOnlyDictionary<(FightFontScope Scope, int Index), SharedFightFont>? sharedFightFonts = null)
    {
        var constants = ReadConstants(gameRoot, package, out var velocity, out var size, out int life, out int spark, out int guardSpark,
            out int lieDownTime, out int airJumpLimit);
        var program = new FighterStateProgram(AirActionTable.Load(gameRoot, package),
            FighterCommandSet.Load(gameRoot, package, combatParameters?.Commands), constants, velocity,
            FighterSize.Read(size, package.LocalCoordinate[0]))
        {
            BaseLife = life, DefaultSpark = spark, DefaultGuardSpark = guardSpark,
            LieDownTime = lieDownTime, AirJumpLimit = airJumpLimit,
            CharacterName = package.Name, DefinitionPath = package.Definition,
            CharacterContentRoot = Path.GetFullPath(gameRoot),
            NameLowercase = package.Name.ToLowerInvariant(),
            DisplayNameLowercase = package.DisplayName.ToLowerInvariant(),
            AuthorLowercase = package.Author.ToLowerInvariant(),
            PaletteArchive = package.Dependencies.Any(entry => entry.Kind == CharacterResourceKind.Sprites)
                ? sprites ?? new(() => IndexedSpriteArchive.LoadCharacter(gameRoot, package)) : null,
            LocalCoordinateWidth = package.LocalCoordinate[0], LocalCoordinateHeight = package.LocalCoordinate[1],
            ScriptOptions = package.ScriptOptions,
            CharacterFonts = package.Fonts,
            SharedFightFonts = sharedFightFonts,
            HitPause = combatParameters?.HitPause,
            MoveTimings = combatParameters?.Moves?.Where(move => move.Character == package.Definition)
                .ToDictionary(move => move.State),
            NamedFightEffects = namedFightEffects,
            MapDefaults = package.MapDefaults.ToDictionary(pair => pair.Key, pair => ReadFloat(pair.Value), StringComparer.Ordinal)
        };
        byte[] definitionBytes = CharacterFileSearch.ReadContent(gameRoot, package.Definition);
        if (!Convert.ToHexString(SHA256.HashData(definitionBytes)).Equals(package.DefinitionSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{package.Definition} changed after the character package was imported.");
        var definition = CharacterIni.Read(package.Definition, definitionBytes);
        var moveLists = new Dictionary<int, string>();
        foreach (var entry in package.Dependencies.Where(entry => entry.Kind == CharacterResourceKind.MoveList))
            moveLists[CharacterMoveLists.Index(entry.Key)] = CharacterMoveLists.Decode(ReadVerified(gameRoot, entry));
        program.MoveLists = moveLists;
        var info = definition.FirstOrDefault(section => section.Name == "info");
        var effectInfo = definition.FirstOrDefault(section => section.Name == package.Language + ".info") ?? info;
        program.fightEffectPrefix = CharacterIni.Unquote(effectInfo?.Get("fightfx.prefix")?.Text ?? "", files: false)
            .ToLowerInvariant();
        program.IkemenVersion = CharacterIni.ReadIkemenVersion(info?.Get("ikemenversion")?.Text);
        program.MugenVersion = program.UsesIkemenVersion ? (1, 1) : CharacterIni.ReadMugenVersion(info?.Get("mugenversion")?.Text);
        program.LegacyProjectilePause = program.MugenVersion.Major == 0;
        program.Mugenversion11 = program.MugenVersion == (1, 1);
        program.LoadExplodShaders(gameRoot, package);
        foreach (var entry in package.Dependencies)
        {
            if (entry.Kind == CharacterResourceKind.Sound)
                program.Sounds = SoundBank.Read(entry.Path, ReadVerified(gameRoot, entry));
            if (entry.Kind == CharacterResourceKind.Constants)
            {
                var sections = CharacterIni.Read(entry.Path, ReadVerified(gameRoot, entry));
                program.ReadVictoryQuotes(sections, package.Language);
                program.ReadSpriteRemapPresets(sections, package.Language);
                var data = sections.FirstOrDefault(s => s.Name == "data");
                if (data?.Get("ko.echo") is { Text.Length: > 0 } echo) program.KoEcho = CharacterIni.ReadInteger(echo.Text);
                // Char.load reads volume first, then reuses the same ReadI32 destination for volumescale.
                int volume = 0;
                if (data?.Get("volume") is { Text.Length: > 0 } vol)
                {
                    volume = CharacterIni.ReadInteger(vol.Text);
                    program.CharacterVolume = volume / 2 + 256;
                }
                if (data?.Get("volumescale") is { Text.Length: > 0 } scale)
                {
                    if (scale.Text[0] != ',') volume = CharacterIni.ReadInteger(scale.Text);
                    program.CharacterVolume = unchecked(volume * 64) / 25;
                }
                program.HitSoundChannel = ReadSoundChannel(data, "hitsound.channel", program.HitSoundChannel);
                program.GuardSoundChannel = ReadSoundChannel(data, "guardsound.channel", program.GuardSoundChannel);
                if (data?.Get("airjuggle") is { Text.Length: > 0 } juggle) program.JugglePointLimit = CharacterIni.ReadInteger(juggle.Text);
                if (data?.Get("power") is { Text.Length: > 0 } power) program.PowerMax = CharacterIni.ReadInteger(power.Text);
                if (data is not null)
                {
                    // Char.load initializes these maxima only when it encounters a CNS [Data] section.
                    program.DizzyPointsMax = data.Get("dizzypoints") is { Text.Length: > 0 } stun
                        ? CharacterIni.ReadInteger(stun.Text) : program.BaseLife;
                    program.GuardPointsMax = data.Get("guardpoints") is { Text.Length: > 0 } guard
                        ? CharacterIni.ReadInteger(guard.Text) : program.BaseLife;
                }
                if (data?.Get("defence") is { Text.Length: > 0 } defence) program.BaseDefense = CharacterIni.ReadInteger(defence.Text);
                if (data?.Get("attack") is { Text.Length: > 0 } attack) program.BaseAttack = CharacterIni.ReadInteger(attack.Text);
                if (data?.Get("fall.defence_up") is { Text.Length: > 0 } fallDefense)
                    program.FallDefenseUp = CharacterIni.ReadInteger(fallDefense.Text);
                if (data?.Get("intpersistindex") is { } intIndex) program.IntPersistIndex = CharacterIni.ReadInteger(intIndex.Text);
                if (data?.Get("floatpersistindex") is { } floatIndex) program.FloatPersistIndex = CharacterIni.ReadInteger(floatIndex.Text);
            }
            if (entry.Kind is not (CharacterResourceKind.States or CharacterResourceKind.CommandStates
                or CharacterResourceKind.CommonStates)) continue;
            // A loaded [Common] States list owns training, including an author's decision to
            // omit or replace training.zss. Keep the native fallback for compatibility fixtures
            // without global state entries; a character-local stcommon is not one.
            bool shared = entry.Kind == CharacterResourceKind.CommonStates && entry.Key != "stcommon";
            program.UsesSharedTrainingRules |= shared;
            byte[] contents = ReadVerified(gameRoot, entry);
            if (entry.Path.EndsWith(".zss", StringComparison.OrdinalIgnoreCase))
            {
                new ZssCompiler(program, entry.Path, contents).Compile();
                continue;
            }
            bool appendNegatives = program.UsesIkemenVersion || shared;
            program.CompileFile(entry.Path, contents, appendNegatives);
        }
        return program;
    }

    // ReadI32 leaves the previously loaded channel alone when the first component is blank.
    private static int ReadSoundChannel(CharacterSection? data, string key, int fallback)
    {
        string? first = data?.Get(key)?.Text.Split(',', 2)[0].Trim();
        return string.IsNullOrEmpty(first) ? fallback : CharacterIni.ReadInteger(first);
    }

    private void ReadVictoryQuotes(IEnumerable<CharacterSection> sections, string language)
    {
        // Char.load reads the first base section, then overlays keys from the first matching locale.
        // A localized section encountered first also prevents later base values from being read.
        string localizedName = language + ".quotes";
        var values = new SortedDictionary<int, string>();
        bool readBase = false;
        foreach (var section in sections)
        {
            bool localized = section.Name == localizedName;
            if (!localized && (section.Name != "quotes" || readBase)) continue;
            for (int index = 0; index < VictoryQuoteCount; index++)
            {
                if (section.Get("victory" + index.ToString(CultureInfo.InvariantCulture)) is not { Text.Length: > 0 } field)
                    continue;
                string text = CharacterIni.Unquote(field.Text, files: false);
                if (text.Length == 0) values.Remove(index);
                else values[index] = text;
            }
            if (localized) break;
            readBase = true;
        }
        VictoryQuotes = values;
    }

    internal static byte[] ReadVerified(string root, CharacterDependency dependency)
    {
        byte[] bytes = CharacterFileSearch.ReadContent(root, dependency.Path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(dependency.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{dependency.Path} changed after the character package was imported.");
        return bytes;
    }

    private static Dictionary<string, float> ReadConstants(string root, CharacterPackage package,
        out CharacterSection? velocity, out CharacterSection? size, out int life, out int spark, out int guardSpark,
        out int lieDownTime, out int airJumpLimit)
    {
        // Char.initConstants scales defaults into the character's local units before reading overrides.
        float ratio = package.LocalCoordinate[0] / 320f;
        float gravity = .44f * ratio;
        var values = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            ["data.liedown.time"] = 60, ["movement.air.gethit.trip.groundlevel"] = 15f * ratio,
            ["movement.air.gethit.groundlevel"] = 25f * ratio,
            ["movement.air.gethit.groundrecover.ground.threshold"] = -20f * ratio,
            ["movement.air.gethit.groundrecover.groundlevel"] = 10f * ratio,
            ["movement.air.gethit.airrecover.threshold"] = -ratio,
            ["movement.air.gethit.airrecover.yaccel"] = .35f * ratio,
            ["movement.airjump.num"] = 0, ["movement.airjump.height"] = 0,
            ["movement.stand.friction"] = .85f, ["movement.crouch.friction"] = .82f,
            ["movement.stand.friction.threshold"] = 2f * ratio, ["movement.crouch.friction.threshold"] = 0,
            ["movement.down.friction.threshold"] = .05f * ratio,
            ["movement.down.gethit.offset.x"] = 0, ["movement.down.gethit.offset.y"] = 15f * ratio,
            ["movement.down.bounce.offset.x"] = 0, ["movement.down.bounce.offset.y"] = 20f * ratio,
            ["movement.down.bounce.yaccel"] = .4f * ratio, ["movement.down.bounce.groundlevel"] = 12f * ratio,
            ["velocity.air.gethit.groundrecover.x"] = -.15f * ratio, ["velocity.air.gethit.groundrecover.y"] = -3.5f * ratio,
            ["velocity.air.gethit.airrecover.mul.x"] = .5f, ["velocity.air.gethit.airrecover.mul.y"] = .2f,
            ["velocity.air.gethit.airrecover.add.x"] = 0, ["velocity.air.gethit.airrecover.add.y"] = -4.5f * ratio,
            ["velocity.air.gethit.airrecover.back"] = -ratio, ["velocity.air.gethit.airrecover.fwd"] = 0,
            ["velocity.air.gethit.airrecover.up"] = -2f * ratio, ["velocity.air.gethit.airrecover.down"] = 1.5f * ratio,
            ["input.pauseonhitpause"] = 1,
            ["default.attack.lifetopowermul"] = .7f, ["default.gethit.lifetopowermul"] = .6f,
            ["super.attack.lifetopowermul"] = 0, ["super.gethit.lifetopowermul"] = .6f,
            ["default.lifetodizzypointsmul"] = 1.8f, ["super.lifetodizzypointsmul"] = 0,
            ["default.lifetoguardpointsmul"] = 1.5f, ["super.lifetoguardpointsmul"] = -.33f
        };
        velocity = size = null;
        bool readCharacterDefaults = false;
        life = 1000;
        lieDownTime = 60;
        airJumpLimit = 0;
        string localizedVelocity = package.Language + ".velocity";
        string localizedMovement = package.Language + ".movement";
        foreach (string type in new[] { "ground", "air" })
        {
            string key = $"velocity.{type}.gethit.ko.";
            values[key + "add.x"] = -2.5f * ratio;
            values[key + "add.y"] = -2f * ratio;
            values[key + "ymin"] = (type == "air" ? -3 : -6) * ratio;
        }
        values["velocity.ground.gethit.ko.xmul"] = .66f;
        spark = 2;
        guardSpark = 40;
        foreach (var entry in package.Dependencies)
        {
            if (entry.Kind is not (CharacterResourceKind.Constants or CharacterResourceKind.CommonConstants)) continue;
            var sections = CharacterIni.Read(entry.Path, ReadVerified(root, entry));
            if (entry.Kind == CharacterResourceKind.Constants && !readCharacterDefaults)
            {
                size = sections.FirstOrDefault(section => section.Name == "size");
                if (sections.FirstOrDefault(section => section.Name == "data")?.Get("life") is { Text.Length: > 0 } authoredLife)
                    life = CharacterIni.ReadInteger(authoredLife.Text);
                readCharacterDefaults = true;
            }
            var constants = entry.Kind == CharacterResourceKind.CommonConstants ? sections.FirstOrDefault()
                : sections.FirstOrDefault(section => section.Name == "constants");
            if (constants is not null)
                foreach (var property in constants.Values.Values)
                    // These two dimensionless movement opcodes use [Movement], never [Constants].
                    if (property.Key is not ("movement.stand.friction" or "movement.crouch.friction"))
                        values[property.Key] = ReadFloat(property.Text);
            if (entry.Kind == CharacterResourceKind.Constants &&
                sections.FirstOrDefault(section => section.Name == "data") is { } data)
            {
                if (data.Get("sparkno") is { Text.Length: > 0 } hitSpark) spark = CharacterIni.ReadInteger(hitSpark.Text);
                if (data.Get("guard.sparkno") is { Text.Length: > 0 } blockSpark) guardSpark = CharacterIni.ReadInteger(blockSpark.Text);
                if (data.Get("liedown.time") is { Text.Length: > 0 } lieTime) lieDownTime = CharacterIni.ReadInteger(lieTime.Text);
            }
            if (entry.Kind == CharacterResourceKind.Constants &&
                sections.FirstOrDefault(section => section.Name == "movement" || section.Name == localizedMovement) is { } movement)
            {
                if (movement.Get("yaccel") is { Text.Length: > 0 } acceleration) gravity = ReadFloat(acceleration.Text);
                if (movement.Get("airjump.num") is { Text.Length: > 0 } airJumpCount)
                    airJumpLimit = CharacterIni.ReadInteger(airJumpCount.Text);
                foreach (string key in new[] { "airjump.height", "air.gethit.trip.groundlevel", "stand.friction", "crouch.friction", "stand.friction.threshold",
                                               "crouch.friction.threshold", "down.friction.threshold", "air.gethit.groundlevel",
                                               "air.gethit.groundrecover.ground.threshold", "air.gethit.groundrecover.groundlevel",
                                               "air.gethit.airrecover.threshold", "air.gethit.airrecover.yaccel",
                                               "down.bounce.yaccel", "down.bounce.groundlevel" })
                    if (movement.Get(key) is { Text.Length: > 0 } field)
                        values["movement." + key] = ReadFloat(field.Text);
                ReadVectorConstant(values, movement, "movement", "down.gethit.offset");
                ReadVectorConstant(values, movement, "movement", "down.bounce.offset");
            }
            if (entry.Kind == CharacterResourceKind.Constants &&
                sections.FirstOrDefault(s => s.Name == "velocity" || s.Name == localizedVelocity) is { } characterVelocity)
            {
                velocity = characterVelocity;
                foreach (string type in new[] { "ground", "air" })
                {
                    string key = type + ".gethit.ko.";
                    if (velocity.Get(key + "add") is { } add)
                    {
                        var pair = add.Text.Split(',');
                        values["velocity." + key + "add.x"] = ReadFloat(pair[0]);
                        if (pair.Length > 1) values["velocity." + key + "add.y"] = ReadFloat(pair[1]);
                    }
                    if (velocity.Get(key + "ymin") is { } ymin) values["velocity." + key + "ymin"] = ReadFloat(ymin.Text);
                }
                if (velocity.Get("ground.gethit.ko.xmul") is { } xmul)
                    values["velocity.ground.gethit.ko.xmul"] = ReadFloat(xmul.Text);
                ReadVectorConstant(values, velocity, "velocity", "air.gethit.groundrecover");
                ReadVectorConstant(values, velocity, "velocity", "air.gethit.airrecover.mul");
                ReadVectorConstant(values, velocity, "velocity", "air.gethit.airrecover.add");
                foreach (string direction in new[] { "back", "fwd", "up", "down" })
                {
                    string key = "air.gethit.airrecover." + direction;
                    if (velocity.Get(key) is { Text.Length: > 0 } field)
                        values["velocity." + key] = ReadFloat(field.Text);
                }
            }
        }
        values["movement.yaccel"] = gravity;
        values["data.liedown.time"] = lieDownTime;
        values["movement.airjump.num"] = airJumpLimit;
        return values;
    }

    private static void ReadVectorConstant(Dictionary<string, float> values, CharacterSection section, string group, string key)
    {
        if (section.Get(key) is not { } field) return;
        var axes = field.Text.Split(',', StringSplitOptions.TrimEntries);
        if (axes[0].Length > 0) values[$"{group}.{key}.x"] = ReadFloat(axes[0]);
        if (axes.Length > 1 && axes[1].Length > 0) values[$"{group}.{key}.y"] = ReadFloat(axes[1]);
    }

    // Char.load reads locomotion in character coordinates. Omitted components keep their
    // defaults, with running and air jumps inheriting the normal jump before reading overrides.
    private static void ReadLocomotionVelocities(Dictionary<string, float> constants, CharacterSection? section)
    {
        void Read(string key, string? verticalKey = null, float defaultX = 0, float defaultY = 0)
        {
            string[] axes = section?.Get(key)?.Text.Split(',') ?? [];
            constants["velocity." + key + ".x"] = Axis(axes, 0, defaultX);
            if (verticalKey is not null) constants["velocity." + verticalKey] = Axis(axes, 1, defaultY);
        }

        static float Axis(string[] axes, int index, float fallback) =>
            index < axes.Length && !string.IsNullOrWhiteSpace(axes[index]) ? ReadFloat(axes[index]) : fallback;

        Read("walk.fwd");
        Read("walk.back");
        Read("run.fwd", "run.fwd.y");
        Read("run.back", "run.back.y");
        Read("jump.neu", "jump.y");
        Read("jump.fwd");
        Read("jump.back");
        float jumpY = constants["velocity.jump.y"];
        float jumpForward = constants["velocity.jump.fwd.x"];
        float jumpBackward = constants["velocity.jump.back.x"];
        Read("runjump.fwd", "runjump.y", jumpForward, jumpY);
        Read("runjump.back", "runjump.back.y", jumpBackward, jumpY);
        Read("airjump.neu", "airjump.y", constants["velocity.jump.neu.x"], jumpY);
        Read("airjump.fwd", defaultX: jumpForward);
        Read("airjump.back", defaultX: jumpBackward);

        foreach (string key in new[] { "walk.up", "walk.down", "run.up", "run.down", "jump.up", "jump.down",
                                      "runjump.up", "runjump.down", "airjump.up", "airjump.down" })
        {
            var axes = section?.Get(key)?.Text.Split(',') ?? [];
            constants[$"velocity.{key}.x"] = Axis(axes, 0, 0);
            constants[$"velocity.{key}.y"] = Axis(axes, 1, 0);
            constants[$"velocity.{key}.z"] = Axis(axes, 2, 0);
        }
    }

    // common.go Atof accepts a numeric prefix. Its exponent-sign test uses the original
    // signed string while the mantissa scan uses the sign-stripped string.
    internal static float ReadFloat(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return 0;
        var digits = text.AsSpan(text[0] is '+' or '-' ? 1 : 0);
        double value = 0;
        int index = 0, point = 0;
        for (; index < digits.Length; index++)
        {
            char c = digits[index];
            if (c == '.' && point == 0) point = index + 1;
            else if (char.IsAsciiDigit(c)) value = value * 10 + (c - '0');
            else break;
        }
        int exponent = 0;
        if (index + 1 < digits.Length && digits[index] is 'E' or 'e')
        {
            int e = index + 1;
            if (digits[e] is '+' or '-') e++;
            while (e < digits.Length && char.IsAsciiDigit(digits[e]))
                exponent = Math.Min(100_000, 10 * exponent + digits[e++] - '0');
            if (exponent != 0)
            {
                if (text[index + 1] == '-') exponent = -exponent;
                if (point == 0) point = index;
            }
        }
        if (point > 0) value *= Math.Pow(10, point - index + exponent);
        return (float)(text[0] == '-' ? -value : value);
    }

    private sealed record Section(string Header, int Line)
    {
        internal readonly List<IniValue> Fields = new();
        internal int? CnsCompatibilityLine { get; set; }
        internal int? ZssControllerEndLine { get; set; }
        internal IniValue? Get(string field) => Fields.Find(p => p.Key == field);
        internal IReadOnlyDictionary<string, int>? Locals { get; init; }
    }

    private static IEnumerable<Section> Sections(string path, byte[] bytes)
    {
        Section? block = null;
        string[] lines = Encoding.Latin1.GetString(bytes).Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            var raw = CharacterIni.DecodeValue(Encoding.Latin1.GetBytes(lines[index])).TrimStart('\uFEFF');
            int comment = raw.IndexOf(';');
            string line = (comment >= 0 ? raw[..comment] : raw).Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                if (block is not null)
                {
                    // Header index is zero-based; the native cursor points to the preceding line.
                    block.CnsCompatibilityLine = index;
                    yield return block;
                }
                block = new(line[1..^1].Trim(), index + 1);
            }
            else if (block is not null)
            {
                int equal = VariableFieldSeparator(line);
                if (equal > 0)
                    block.Fields.Add(new(line[..equal].Trim().ToLowerInvariant(), line[(equal + 1)..].Trim(), path, index + 1));
            }
        }
        if (block is not null)
        {
            // Split includes the trailing empty line, just as the native reader does.
            block.CnsCompatibilityLine = lines.Length + 1;
            yield return block;
        }
    }

    private void CompileFile(string path, byte[] contents, bool appendNegatives)
    {
        var seen = new HashSet<int>();
        StateDefinition? current = null;
        int number = 0;
        foreach (var section in Sections(path, contents))
        {
            if (section.Header.StartsWith("statedef ", StringComparison.OrdinalIgnoreCase))
            {
                number = ReadCnsStateNumber(path, section.Line, section.Header[9..].Trim());
                current = null;
                if (!seen.Add(number)) continue;
                if (!States.TryGetValue(number, out StateDefinition? previous))
                    States[number] = current = new();
                else if (number < 0 && appendNegatives)
                    current = previous;
                else
                    current = new(); // The compiler still validates duplicate states in subsequent files.
                CompileDefinition(path, number, section, current);
            }
            else if (section.Header.StartsWith("state ", StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null)
                {
                    current.Statements.Add(CompileController(path, number, section));
                }
            }
            else current = null;
        }
    }

    // The native CNS loader consumes the state-number token, not the remainder of
    // the bracketed header. ZSS checks the next token, so it must stay strict.
    private int ReadCnsStateNumber(string source, int line, string text)
    {
        int start = 0;
        bool positive = text.StartsWith('+');
        if (positive || text.StartsWith('-')) start++;
        if (positive)
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        int end = start;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        if (end > start && (end == text.Length || char.IsWhiteSpace(text[end])))
        {
            string token = positive ? "+" + text[start..end] : text[..end];
            return ReadStateNumber(source, line, token);
        }
        return ReadStateNumber(source, line, text);
    }

    private int ReadStateNumber(string source, int line, string text)
    {
        int open = text.IndexOf('(');
        if (open > 0 && text[..open].Trim().Equals("const", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            string key = text[(open + 1)..^1].Trim().ToLowerInvariant();
            if (!namedConstants.TryGetValue(key, out var value))
                throw new StateCompileException(new(source, line, null, "statedef", "number", text,
                    $"StateDef constant not found: {key}"));
            return (int)value;
        }
        if (text.StartsWith('+'))
        {
            // scanStateDef reads the next token after '+' even across whitespace.
            // Rejoin only a complete decimal number. Extra ZSS header text is invalid.
            string digits = text[1..].TrimStart();
            if (digits == "1") return PostStateNumber;
            if (digits.Length != 0 && digits.All(char.IsAsciiDigit))
                text = "+" + digits;
        }
        // scanStateDef accepts signed numbers independently of which negative states the runtime schedules.
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            return number;
        throw new StateCompileException(new(source, line, null, "statedef", "number", text,
            "Unsupported state number or post-state syntax."));
    }

    internal bool UsesSelfCommand { get; private set; }
    internal bool UsesLegacyCommand { get; private set; }

    private CnsExpressionCompiler NewExpressionCompiler(string text, IReadOnlyDictionary<string, int>? locals = null,
        bool strictScript = false, bool eagerLogicalOperands = false) =>
        new(text, !UsesIkemenVersion && !UsesMugen1Version, locals, strictScript, eagerLogicalOperands, ValidateCommand,
            value => InternScriptString(value));

    private bool ValidateCommand(string name, bool self)
    {
        if (Commands.Ordinal(name) < 0) return false;
        if (self) UsesSelfCommand = true;
        else if (name != "recovery" && !UsesIkemenVersion) UsesLegacyCommand = true;
        return true;
    }

    private static int[] HelperPacketWidths(Section section, Dictionary<string, CnsExpression> fields,
        int keyControlWidth, int mapCount)
    {
        var widths = new List<int>();
        foreach (string key in new[] { "redirectid", "helpertype", "clsnproxy", "name", "postype", "ownpal",
            "size.xscale", "size.yscale", "size.ground.back", "size.ground.front", "size.air.back", "size.air.front",
            "size.height", "size.proj.doscale", "size.head.pos", "size.mid.pos", "size.shadowoffset", "size.depth",
            "size.weight", "size.pushfactor", "stateno", "keyctrl", "id", "pos", "facing", "pausemovetime",
            "supermovetime", "remappal", "extendsmap", "inheritjuggle", "inheritchannels", "immortal",
            "kovelocity", "preserve", "standby", "ownclsnscale", "ownprojectile" })
        {
            if (section.Get(key) is null) continue;
            widths.Add(key switch
            {
                "keyctrl" => keyControlWidth,
                "pos" => fields.ContainsKey("pos.z") ? 3 : fields.ContainsKey("pos.y") ? 2 : 1,
                "remappal" => fields.ContainsKey("remappal.number") ? 2 : 1,
                "size.head.pos" or "size.mid.pos" or "size.depth" => fields.ContainsKey(key + ".y") ? 2 : 1,
                _ => 1
            });
        }
        for (int i = 0; i < mapCount; i++) widths.Add(2);
        return widths.ToArray();
    }

    private CnsExpression CompileValue(IniValue field, int? number, string controller, string? part = null,
        IReadOnlyDictionary<string, int>? locals = null, bool integerConstant = false, bool legacyTriggerLine = false)
    {
        try
        {
            return NewExpressionCompiler(part ?? field.Text, locals,
                strictScript: field.Source.EndsWith(".zss", StringComparison.OrdinalIgnoreCase),
                eagerLogicalOperands: legacyTriggerLine)
                .Compile(integerConstant);
        }
        catch (FormatException error)
        {
            throw new StateCompileException(new(field.Source, field.Line, number, controller, field.Key,
                field.Text, error.Message));
        }
    }

    private void CompileDefinition(string source, int number, Section section, StateDefinition state)
    {
        foreach (var field in section.Fields.DistinctBy(p => p.Key))
        {
            char code = field.Text.Length > 0 ? char.ToUpperInvariant(field.Text[0]) : '\0';
            switch (field.Key)
            {
                case "type" when "SCALU".Contains(code): state.Type = code; break;
                case "movetype" when "IAHU".Contains(code): state.Move = code; break;
                case "physics" when "SCANU".Contains(code): state.Physics = code; break;
                case "anim": state.Animation = CompileValue(field, number, "statedef"); break;
                case "ctrl": state.Control = CompileValue(field, number, "statedef"); break;
                case "sprpriority": state.SpritePriority = CompileValue(field, number, "statedef"); break;
                case "facep2": state.FaceP2 = CompileValue(field, number, "statedef"); break;
                case "movehitpersist": state.MoveHitPersist = CompileValue(field, number, "statedef"); break;
                case "hitdefpersist": state.HitDefPersist = CompileValue(field, number, "statedef"); break;
                case "hitcountpersist": state.HitCountPersist = CompileValue(field, number, "statedef"); break;
                case "poweradd": state.PowerAdd = CompileValue(field, number, "statedef"); break;
                case "juggle": state.JuggleCost = CompileValue(field, number, "statedef"); break;
                case "velset":
                    var axes = field.Text.Split(',');
                    if (axes.Length > 3) throw new StateCompileException(new(source,field.Line,number,
                        "statedef",field.Key,field.Text,"velset expects at most three coordinates"));
                    state.Velocity = axes.Select(x => CompileValue(field, number, "statedef", x)).ToArray();
                    break;
                default: throw new StateCompileException(new(source, field.Line, number, "statedef",
                    field.Key, field.Text, "Unsupported StateDef property or value in the CNS slice."));
            }
        }
    }

    private StateController CompileController(string source, int number, Section section, bool implicitTrigger = false)
    {
        const string digitalKeys = "UDLRabcxyzsdwm"; // Original absolute input bit order.
        string kind = section.Get("type")?.Text.ToLowerInvariant() ?? "";
        bool isHitDefinition = kind is "hitdef" or "reversaldef" or "modifyhitdef" or "modifyreversaldef";
        string[] supported = kind switch
        {
            "changestate" => ["redirectid", "value", "ctrl", "anim", "continue", "readplayerid"],
            "selfstate" => ["redirectid", "value", "ctrl", "anim", "continue", "readplayerid"],
            "savefile" or "loadfile" => ["redirectid", "path", "savedata", "maps", "maps.include"],
            "changeanim" or "changeanim2" => ["redirectid", "animplayerno", "spriteplayerno", "readplayerid", "value", "elem", "elemtime"],
            "statetypeset" => ["redirectid", "statetype", "movetype", "physics", "value"],
            "forcefeedback" => ["redirectid", "waveform", "time", "freq", "ampl", "self", "lo", "hi"],
            "ctrlset" => ["redirectid", "value"],
            "defencemulset" => ["redirectid", "value", "multype", "onhit"],
            "attackmulset" => ["redirectid", "value", "damage", "redlife", "dizzypoints", "guardpoints"],
            "lifeadd" => ["redirectid", "absolute", "kill", "value"],
            "redlifeadd" => ["redirectid", "absolute", "value"],
            "redlifeset" => ["redirectid", "value"],
            "hitadd" or "scoreadd" or "victoryquote" or "changemovelist" => ["redirectid", "value"],
            "modifyplayer" => ["redirectid", "lifemax", "powermax", "dizzypointsmax", "guardpointsmax",
                "teamside", "displayname", "lifebarname", "helpername", "helpervar.id", "movehit", "moveguarded", "movereversed", "movecountered", "hitpausetime",
                "pausemovetime", "supermovetime", "unhittabletime", "attack", "defence", "alive", "ailevel"],
            "dizzyset" or "guardbreakset" => ["redirectid", "value"],
            "dizzypointsset" or "guardpointsset" => ["redirectid", "value"],
            "dizzypointsadd" or "guardpointsadd" => ["redirectid", "absolute", "value"],
            "turn" => ["redirectid"],
            "savestate" or "loadstate" => [],
            "gravity" or "movehitreset" => ["redirectid"],
            "attackdist" => ["redirectid", "value", "width", "height", "depth"],
            "matchrestart" => MatchRestartParameters,
            "roundtimeadd" or "roundtimeset" => ["redirectid", "value"],
            "varrandom" => ["redirectid", "v", "range"],
            "camera" => ["followid", "view", "pos"],
            "zoom" => ["pos", "scale", "lag", "endlag", "camerabound", "time", "stagebound"],
            "envshake" => ["time", "ampl", "phase", "freq", "mul", "dir", "diradd", "decay"],
            "fallenvshake" or "hitfalldamage" or "hitfallvel" => ["redirectid"],
            "hitfallset" => ["redirectid", "value", "xvel", "yvel"],
            "gethitvarset" => ["redirectid", "airtype", "animtype", "attr", "chainid", "crouch.friction", "ctrltime", "damage", "dizzypoints", "down.recover", "down.recovertime", "fall", "fall.damage",
                "fall.envshake.time", "fall.envshake.freq", "fall.envshake.phase", "fall.envshake.ampl", "fall.envshake.mul", "fall.envshake.dir",
                "fall.envshake.diradd", "fall.envshake.decay", "fall.kill", "fall.recover", "fall.recovertime",
                "fall.xvel", "fall.yvel", "fall.zvel", "fallcount", "groundtype", "guardcount", "guarded", "guardpoints", "hitcount", "hitshaketime", "hittime",
                "playerid", "playerno", "projid", "redlife", "stand.friction", "slidetime", "teamside", "xvel", "xaccel", "yaccel", "zaccel", "yvel", "zvel"],
            "playsnd" => ["redirectid", "value", "channel", "pan", "abspan", "volume", "volumescale", "loop",
                "lowpriority", "priority", "stopongethit", "stoponchangestate", "freqmul", "startposition", "loopstart", "loopend", "loopcount"],
            "stopsnd" => ["redirectid", "channel"],
            "playbgm" => ["redirectid", "source", "bgm", "volume", "loop", "loopstart", "loopend", "startposition",
                "freqmul", "loopcount"],
            "modifybgm" => ["volume", "loopstart", "loopend", "position", "freqmul"],
            "sndpan" => ["redirectid", "channel", "pan", "abspan"],
            "modifysnd" => ["redirectid", "channel", "pan", "abspan", "volume", "volumescale", "priority",
                "stopongethit", "stoponchangestate", "freqmul", "position", "loop", "loopcount", "loopstart", "loopend"],
            "explod" => [.. ExplodFields, .. PaletteSubParameters],
            "modifyexplod" => [.. ModifyExplodFields, .. PaletteSubParameters],
            "makedust" => ["redirectid", "spacing", "pos", "pos2"],
            "gamemakeanim" => ["redirectid", "pos", "random", "under", "value"],
            "projectile" => ProjectileParameters,
            "modifyprojectile" => ["redirectid", "id", "index", "projid", "projremove", "projremovetime", "projshadow", "projreflection", "projmisstime",
                "projhits", "projpriority", "velocity", "velmul", "remvelocity", "accel", "projscale", "projclsnscale",
                "projclsnangle", "projsprpriority", "projlayerno", "projstagebound", "projedgebound", "projheightbound",
                "projdepthbound", "supermovetime", "pausemovetime", "projanim", "projhitanim", "projremanim",
                "projcancelanim", "projangle", "projxangle", "projyangle", "projwindow", "projxshear", "projprojection", "projfocallength", "attr", "guardflag", "hitflag", "damage", "kill", "guard.kill", "fall.kill",
                "hitonce", "air.juggle", "numhits", "getpower", "givepower", "affectteam", "teamside", "chainid", "nochainid", "priority", "ground.type",
                "air.type", "animtype", "air.animtype", "fall.animtype", "p1stateno", "p2stateno", "p2getp1state",
                "p2sprpriority", "forcestand", "forcenofall", "fall.damage", "fall.xvelocity", "fall.yvelocity",
                "fall.zvelocity", "fall.recover", "fall.recovertime", "down.recover", "down.recovertime",
                "down.hittime", "p2facing", "air.hittime", "fall", "air.fall", "down.bounce", "down.velocity",
                "ground.hittime", "guard.hittime", "guard.dist", "guard.dist.width", "guard.dist.height", "guard.dist.depth",
                "pausetime", "guard.pausetime", "air.velocity", "airguard.velocity", "ground.slidetime", "guard.slidetime",
                "guard.ctrltime", "airguard.ctrltime", "ground.velocity", "guard.velocity", "xaccel", "yaccel", "zaccel", .. PaletteSubParameters,
                "hitsound", "hitsound.channel", "guardsound", "guardsound.channel", "sparkno", "sparkangle", "guard.sparkno", "guard.sparkangle", "sparkxy",
                "envshake.time", "envshake.ampl", "envshake.freq", "envshake.phase", "envshake.mul", "envshake.dir",
                "envshake.diradd", "envshake.decay", "fall.envshake.time", "fall.envshake.ampl", "fall.envshake.freq",
                "fall.envshake.phase", "fall.envshake.mul", "fall.envshake.dir",
                "dizzypoints", "guardpoints", "redlife", "score", "p2clsncheck", "p2clsnrequire", "attack.depth"],
            "removeexplod" => ["redirectid", "id", "index"],
            "explodbindtime" => section.Get("time") is null ? ["redirectid", "id", "value"] : ["redirectid", "id", "time"],
            "width" => ["redirectid", "value", "edge", "player"],
            "height" => ["redirectid", "value"],
            "depth" => ["redirectid", "value", "edge", "player"],
            "sprpriority" => ["redirectid", "layerno", "value"],
            "pause" => ["redirectid", "time", "movetime", "pausebg", "endcmdbuftime"],
            "superpause" => ["redirectid", "time", "movetime", "pausebg", "endcmdbuftime", "darken",
                "brightness", "anim", "pos", "p2defmul", "poweradd", "unhittable", "sound"],
            "screenbound" => ["redirectid", "value", "movecamera", "stagebound"],
            "targetbind" => ["redirectid", "id", "index", "time"],
            "bindtotarget" => ["redirectid", "id", "index", "time", "posz"],
            "bindtoparent" or "bindtoroot" => ["redirectid", "time", "facing"],
            "targetfacing" or "targetstate" => ["redirectid", "id", "index", "value"],
            "targetlifeadd" => ["redirectid", "id", "index", "absolute", "kill", "dizzy", "redlife", "value"],
            "targetpoweradd" => ["redirectid", "id", "index", "value"],
            "targetscoreadd" => ["redirectid", "id", "value"],
            "targetdizzypointsadd" or "targetguardpointsadd" or "targetredlifeadd" => ["redirectid", "id", "absolute", "value"],
            "targetvelset" or "targetveladd" => ["redirectid", "id", "index", "x", "y", "z"],
            "targetadd" => ["redirectid", "playerid"],
            "targetdrop" => ["redirectid", "excludeid", "keepone"],
            "varset" or "varadd" or "parentvarset" or "parentvaradd" or "rootvarset" or "rootvaradd" =>
                ["redirectid", "value", "v", "fv", "sysv", "sysfv"],
            "varrangeset" => ["redirectid", "first", "last", "value", "fvalue"],
            "dialogue" => ["redirectid", "hidebars", "force"],
            "helper" => ["redirectid", "stateno", "id", "facing", "ownpal", "pausemovetime", "supermovetime", "extendsmap",
                "inheritchannels", "inheritjuggle", "size.ground.back", "size.ground.front", "size.height", "standby", "immortal", "kovelocity", "preserve",
                "ownprojectile", "clsnproxy", "ownclsnscale", "size.xscale", "size.yscale", "size.air.back", "size.air.front",
                "size.proj.doscale", "size.head.pos", "size.mid.pos", "size.depth", "size.shadowoffset", "size.weight", "size.pushfactor"],
            "destroyself" => ["redirectid", "recursive", "removeexplods", "removetexts"],
            "lifebaraction" => ["redirectid", "top", "timemul", "time", "anim", "spr", "snd", "text",
                "font.no", "font.bank", "font.align", .. PaletteSubParameters, "font.color", "refreshtype"],
            "printtoconsole" or "displaytoclipboard" or "appendtoclipboard" => ["redirectid", "text", "params"],
            "text" or "modifytext" => FightTextParameters(kind),
            "removetext" => ["redirectid", "id", "index"],
            "clearclipboard" => ["redirectid"],
            "offset" => ["redirectid", "x", "y"],
            "groundleveloffset" => ["redirectid", "value"],
            "transformclsn" => ["redirectid", "scale", "angle"],
            "overrideclsn" => ["redirectid", "index", "group", "rect"],
            "angleadd" or "anglemul" or "angleset" => ["redirectid", "value", "xangle", "yangle"],
            "angledraw" => ["redirectid", "value", "xangle", "yangle", "scale"],
            "modifyshadow" or "modifyreflection" => ["redirectid", "animplayerno", "spriteplayerno", "anim", "animelem",
                "color", "intensity", "keeptransform", "offset", "window",
                "xscale", "xshear", "yscale", "angle", "xangle", "yangle", "focallength", "projection"],
            "posadd" or "posset" => ["redirectid", "x", "y", "z"],
            "posfreeze" => ["redirectid", "value"],
            "velset" or "veladd" or "velmul" => ["redirectid", "x", "y", "z"],
            "hitvelset" => ["redirectid", "x", "y", "z"],
            "tagin" => ["redirectid", "self", "partner", "stateno", "memberno", "partnerstateno", "ctrl", "partnerctrl", "leader"],
            "tagout" => ["redirectid", "self", "partner", "stateno", "memberno", "partnerstateno"],
            "assertspecial" => ["redirectid", "enabled"],
            "assertinput" => ["redirectid"],
            "assertcommand" => ["redirectid", "buffer.time"],
            "assertanalogvector" => ["redirectid", "leftx", "lefty", "rightx", "righty", "lefttrigger", "righttrigger"],
            "shiftinput" => ["redirectid"],
            "hitdef" or "modifyhitdef" => ["redirectid", .. HitDefParameters],
            "reversaldef" or "modifyreversaldef" => ["redirectid", .. ReversalDefParameters],
            "hitoverride" => ["redirectid", "attr", "slot", "stateno", "time", "forceair", "keepstate",
                "forceguard", "guardflag", "guardflag.not"],
            "palfx" => ["redirectid", "invertblend", .. PalFxParameters],
            "allpalfx" => ["invertblend", .. PalFxParameters],
            "bgpalfx" => ["id", "index", "invertblend", .. PalFxParameters],
            "envcolor" => ["value", "time", "under"],
            "modifystagevar" => ["camera.boundleft", "camera.boundright", "camera.boundhigh", "camera.boundlow",
                "camera.verticalfollow", "camera.floortension", "camera.tensionhigh", "camera.tensionlow",
                "camera.tension", "camera.tensionvel", "camera.cuthigh", "camera.cutlow",
                "camera.startzoom", "camera.zoomout", "camera.zoomin",
                "camera.zoomindelay", "camera.zoominspeed", "camera.zoomoutspeed", "camera.yscrollspeed", "camera.ytension.enable",
                "camera.autocenter", "camera.lowestcap",
                "playerinfo.leftbound", "playerinfo.rightbound", "playerinfo.topbound", "playerinfo.botbound",
                "playerinfo.p1startx", "playerinfo.p1starty", "playerinfo.p2startx", "playerinfo.p2starty",
                "playerinfo.p1startz", "playerinfo.p2startz", "playerinfo.p1facing", "playerinfo.p2facing",
                "scaling.topz", "scaling.botz", "scaling.topscale", "scaling.botscale",
                "bound.screenleft", "bound.screenright", "stageinfo.autoturn", "stageinfo.resetbg",
                "stageinfo.zoffset", "stageinfo.zoffsetlink"],
            "modifybgctrl" => ["id", "time", "value", "x", "y", "source", "dest", "add", "mul", "sinadd", "sinmul",
                "sincolor", "sinhue", "invertall", "invertblend", "color", "hue"],
            "modifybgctrl3d" => ["id", "time", "value"],
            "storyboard" => ["path"],
            "shaderset" => ["redirectid", "time", "shader", "shadertex1.anim", "shadertex1.spr",
                "shadertex2.anim", "shadertex2.spr"],
            "modifystagebg" => ["id", "index", "actionno", "delta.x", "delta.y", "pos.x", "pos.y",
                "start.x", "start.y", "trans", "alpha", "velocity.x", "velocity.y"],
            "remappal" => ["redirectid", "source", "dest"],
            "remapsprite" => ["redirectid", "reset", "preset", "source", "dest"],
            "trans" => ["redirectid", "trans", "alpha"],
            "transformsprite" => ["redirectid", "window", "xshear", "focallength", "projection"],
            "afterimage" => AfterImageParameters,
            "afterimagetime" => ["redirectid", "time", "value"],
            "mapreset" => ["redirectid", "exclude", "exclude2", "exclude3", "exclude4", "exclude5", "exclude6", "exclude7", "exclude8"],
            "mapset" or "mapadd" or "parentmapset" or "parentmapadd" or "rootmapset" or "rootmapadd" =>
                ["redirectid", "value", "priority"],
            "playerpush" => ["redirectid", "value", "priority", "affectteam"],
            "teammapset" or "teammapadd" or "lifeset" or "powerset" or "poweradd" => ["redirectid", "value"],
            "hitby" or "nothitby" => ["redirectid", "attr", "value", "value2", "slot", "stack", "time", "playerno", "playerid"],
            "null" => [],
            _ => throw new StateCompileException(new(source, section.Get("type")?.Line ?? section.Line,
                number, kind, "type", kind, "Unsupported state controller in the ported slice."))
        };
        if (kind == "lifebaraction") UsesLifebarActions = true;
        if (kind == "matchrestart") UsesMatchRestart = true;
        var all = new List<Condition>();
        var groups = new Dictionary<int, List<Condition>>();
        int contiguousTriggers = 0;
        var parameters = new Dictionary<string, CnsExpression>();
        CnsExpression[] targetBindPosition = [];
        CnsExpression[] zoomPosition = [];
        CnsExpression[] spriteWindow = [];
        CollisionBoxKind boxGroup = CollisionBoxKind.None;
        CnsExpression[] rectangle = [];
        char targetBindAnchor = 'f';
        var dialogueLines = kind == "dialogue" ? new SortedDictionary<int, string>() : null;
        var ordinaryFields = new HashSet<string>(StringComparer.Ordinal);
        var helperPosition = ExplodAnchor.Player;
        var helperType = HelperType.Normal;
        string? helperName = null, modifiedDisplayName = null, modifiedLifebarName = null;
        CnsExpression[] helperKeyControl = [];
        SortedDictionary<string, CnsExpression>? helperMaps = null;
        bool isHitFilter = kind is "hitby" or "nothitby";
        bool isMapWrite = kind is "mapset" or "mapadd" or "parentmapset" or "parentmapadd" or
            "rootmapset" or "rootmapadd" or "teammapset" or "teammapadd";
        bool isVariableWrite = kind is "varset" or "varadd" or "parentvarset" or "parentvaradd" or "rootvarset" or "rootvaradd";
        bool hasScriptText = kind is "printtoconsole" or "displaytoclipboard" or "appendtoclipboard";
        bool isFightText = kind is "text" or "modifytext";
        string? mapName = null;
        string? spriteRemapPreset = null;
        List<string>? mapExclusions = null;
        int persistent = 1;
        var assertions = MovementAssertion.None;
        var roundAssertions = RoundAssertion.None;
        bool runDuringHitPause = false;
        var assertedInput = new InputAssertion();
        InputBits? shiftSource = null, shiftDestination = null;
        string? assertedCommand = null;
        string soundPrefix = kind == "superpause" ? "f" : "";
        string lifebarCaption = "";
        bool lifebarUsesCharacterAnimation = false;
        BackgroundMusicLookup? musicSource = null;
        string? musicFile = null;
        char animationPrefix = 'f';
        string stageCastLibrary = "";
        bool usesFightFxAnimation = false;
        foreach (var field in section.Fields)
        {
            int group = 0;
            bool numbered = field.Key.StartsWith("trigger", StringComparison.Ordinal) &&
                int.TryParse(field.Key.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out group)
                && group is >= 1 and <= 65536;
            if (!numbered && field.Key != "triggerall" && !ordinaryFields.Add(field.Key)) continue;
            if (field.Key == "type" || (kind == "null" && implicitTrigger)) continue;
            if (implicitTrigger && (numbered || field.Key is "triggerall" or "persistent"))
                throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                    "ZSS conditions and persistence belong on statement blocks."));
            if (field.Key == "persistent")
            {
                if (number >= 0)
                {
                    int ticks = CharacterIni.ReadInteger(field.Text);
                    persistent = ticks > 128 ? 1 : ticks <= 0 ? int.MaxValue : ticks;
                }
            }
            else if (!implicitTrigger && field.Key == "ignorehitpause" &&
                     (isHitDefinition || isHitFilter || isVariableWrite || isMapWrite || kind is "mapreset" or "helper" or "explod" or "modifyexplod" or "explodbindtime" or "removeexplod" or
                         "gravity" or "movehitreset" or "hitadd" or "modifyprojectile" or "attackdist" or "width" or "height" or "depth" or "varrandom" or "targetvelset" or "targetveladd" or
                         "roundtimeadd" or "roundtimeset" or "matchrestart" or "playerpush" or "targetadd" or "targetdrop" or
                         "varrangeset" or "changestate" or "selfstate" or "changeanim" or "changeanim2" or "sprpriority" or "statetypeset" or
                         "forcefeedback" or "lifeadd" or "lifeset" or "redlifeadd" or "redlifeset" or "powerset" or "poweradd" or
                         "targetbind" or "bindtotarget" or "bindtoparent" or "bindtoroot" or "targetfacing" or "targetstate" or "targetlifeadd" or
                         "targetpoweradd" or "targetscoreadd" or "targetdizzypointsadd" or "targetguardpointsadd" or "targetredlifeadd" or
                         "camera" or "zoom" or "trans" or "afterimage" or "afterimagetime" or "fallenvshake" or "hitfalldamage" or "makedust" or
                         "attackmulset" or "defencemulset" or "dizzyset" or "guardbreakset" or "dizzypointsset" or "guardpointsset" or
                         "dizzypointsadd" or "guardpointsadd" or "printtoconsole" or "gamemakeanim" or
                         "hitfallvel" or "hitfallset" or "gethitvarset" or "scoreadd" or "victoryquote" or "changemovelist" or "lifebaraction" or "displaytoclipboard" or "appendtoclipboard" or
                         "clearclipboard" or "text" or "modifytext" or "removetext" or "modifybgctrl" or "modifybgctrl3d" or "storyboard" or "shaderset" or "modifystagebg" or "modifystagevar" or "remappal" or "remapsprite" or "transformclsn" or "overrideclsn" or
                         "angleadd" or "anglemul" or "angleset" or "angledraw" or "transformsprite" or
                         "modifyshadow" or "modifyreflection" or "groundleveloffset" or "envcolor" or
                         "assertspecial" or "assertcommand" or "assertinput" or "assertanalogvector" or "shiftinput" or "null"))
                runDuringHitPause = CharacterIni.ReadInteger(field.Text) != 0;
            else if (kind == "assertspecial" && field.Key is
                     "flag" or "flag2" or "flag3" or "flag4" or "flag5" or "flag6" or "flag7" or "flag8")
            {
                string flag = field.Text.ToLowerInvariant();
                var roundFlag = ScriptAssertions.Round(flag);
                var characterFlag = ScriptAssertions.Character(flag);
                if (roundFlag == RoundAssertion.None && characterFlag == MovementAssertion.None)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key,
                        field.Text, "Unsupported AssertSpecial flag in the ported slice."));
                roundAssertions |= roundFlag;
                assertions |= characterFlag;
            }
            else if (kind == "assertinput" && field.Key is "flag" or "flag2" or "flag3" or "flag4" or "flag5" or "flag6" or "flag7" or "flag8")
            {
                int index = field.Text.Length == 1 ? digitalKeys.IndexOf(field.Text[0]) : -1;
                assertedInput = field.Text switch
                {
                    "B" => assertedInput with { Back = true },
                    "F" => assertedInput with { Forward = true },
                    _ when index >= 0 => assertedInput with { Bits = assertedInput.Bits | (InputBits)(1 << index) },
                    _ => throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Invalid AssertInput flag."))
                };
            }
            else if (kind == "shiftinput" && field.Key is "input" or "output")
            {
                int index = field.Text.Length == 1 ? digitalKeys.IndexOf(field.Text[0]) : -1;
                InputBits bit = index >= 0 ? (InputBits)(1 << index) : InputBits.None;
                if (index < 0 && !field.Text.Equals("none", StringComparison.OrdinalIgnoreCase))
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        field.Text is "B" or "F" ? "Use L or R for absolute directions." : "Invalid ShiftInput key."));
                if (field.Key == "input") shiftSource = bit;
                else shiftDestination = bit;
            }
            else if (kind == "assertcommand" && field.Key == "name")
            {
                if (field.Text.Length < 2 || field.Text[0] != '"' || field.Text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected quoted command name."));
                assertedCommand = field.Text[1..^1];
            }
            else if (field.Key == "triggerall")
                all.Add(new(field.Line, CompileValue(field, number, kind, legacyTriggerLine: true)));
            else if (numbered)
            {
                // CNS tolerates a nonempty malformed trigger only if an earlier group
                // has not compiled yet at this line. Never register the ignored line.
                if (string.IsNullOrWhiteSpace(field.Text))
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key,
                        field.Text, $"{field.Key} cannot be empty"));
                }
                bool usedSelfCommand = UsesSelfCommand, usedLegacyCommand = UsesLegacyCommand;
                CnsExpression expression;
                try
                {
                    expression = CompileValue(field, number, kind, legacyTriggerLine: true);
                }
                catch (StateCompileException) when (!implicitTrigger && group - 1 > contiguousTriggers)
                {
                    UsesSelfCommand = usedSelfCommand;
                    UsesLegacyCommand = usedLegacyCommand;
                    continue;
                }
                if (!groups.TryGetValue(group, out var conditions)) groups.Add(group, conditions = new());
                conditions.Add(new(field.Line, expression));
                while (contiguousTriggers < int.MaxValue && groups.ContainsKey(contiguousTriggers + 1))
                    contiguousTriggers++;
            }
            else if (kind == "null")
            {
                // The original keeps the enclosing CNS trigger block and ignores the controller operands.
                continue;
            }
            else if (kind == "playbgm" && field.Key is "source" or "bgm")
            {
                if (field.Text.Length < 2 || field.Text[0] != '"' || field.Text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected a quoted music source or filename."));
                string text = field.Text[1..^1];
                if (field.Key == "bgm") musicFile = text;
                else
                {
                    int dot = text.IndexOf('.');
                    string origin = dot < 0 ? text : text[..dot];
                    var library = origin.ToLowerInvariant() switch
                    {
                        "match" => BackgroundMusicSource.Match,
                        "stagedef" => BackgroundMusicSource.StageDef,
                        "charparams" => BackgroundMusicSource.CharParams,
                        "stageparams" => BackgroundMusicSource.StageParams,
                        "launchparams" => BackgroundMusicSource.LaunchParams,
                        "motif" => BackgroundMusicSource.Motif,
                        _ => throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                            $"Unknown music source '{origin}'.")),
                    };
                    musicSource = new(library, dot < 0 ? "" : text[(dot + 1)..]);
                }
            }
            else if (((kind is "changeanim" or "changeanim2") && field.Key == "value") ||
                     ((kind is "changestate" or "selfstate") && field.Key == "anim"))
            {
                string value = field.Text.Trim();
                string library = ReadFightEffectPrefix(ref value, "", section.Locals);
                usesFightFxAnimation = library == "f";
                if (!usesFightFxAnimation && library is not ("" or "s"))
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        $"Fight effect animation '{library}' is not supported by this controller."));
                parameters.Add(field.Key, CompileValue(field, number, kind, value, section.Locals));
            }
            else if ((kind == "playsnd" && field.Key == "value") || (kind == "superpause" && field.Key == "sound") ||
                     (kind == "lifebaraction" && field.Key == "snd"))
            {
                string value = field.Text.Trim();
                try
                {
                    soundPrefix = ReadFightEffectPrefix(ref value, soundPrefix, section.Locals);
                    var pair = NewExpressionCompiler(value, section.Locals).CompilePair();
                    parameters.Add(field.Key, pair.First);
                    if (pair.Second is not null) parameters.Add(kind == "lifebaraction" ? "snd.number" : "number", pair.Second);
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "superpause" && field.Key == "anim")
            {
                string value = field.Text.Trim();
                if (value.Length > 1 && value[0] is 's' or 'S' or 'f' or 'F' && !char.IsAsciiLetter(value[1]))
                {
                    animationPrefix = char.ToLowerInvariant(value[0]);
                    value = value[1..].TrimStart();
                }
                parameters.Add("anim", CompileValue(field, number, kind, value, section.Locals));
            }
            else if ((kind, field.Key) is ("superpause", "pos") or ("modifyshadow" or "modifyreflection", "color") or ("envcolor", "value"))
            {
                var coordinates = CompilePosition(field, number, kind, section.Locals);
                if (kind == "envcolor" && coordinates.Length != 3)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Specify three EnvColor channels."));
                for (int axis = 0; axis < coordinates.Length; axis++)
                    parameters.Add(field.Key + "." + "xyz"[axis], coordinates[axis]);
            }
            else if (kind == "mapreset" && field.Key.StartsWith("exclude", StringComparison.Ordinal) && supported.Contains(field.Key))
            {
                string text = field.Text;
                if (text.Length < 2 || text[0] != '"' || text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, text,
                        "Expected a quoted map exclusion."));
                if (text.Length > 2) (mapExclusions ??= []).Add(text[1..^1].ToLowerInvariant());
            }
            else if (isMapWrite && field.Key == "map")
            {
                if (field.Text.Length < 3 || field.Text[0] != '"' || field.Text[^1] != '"' || mapName is not null)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected one quoted map name."));
                mapName = field.Text[1..^1].ToLowerInvariant();
            }
            else if (isMapWrite && field.Key.StartsWith("map(", StringComparison.Ordinal) && field.Key.EndsWith(')'))
            {
                string key = field.Key[4..^1].Trim();
                if (key.Length == 0 || mapName is not null || parameters.ContainsKey("value"))
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected one map assignment."));
                mapName = key;
                parameters.Add("value", CompileValue(field, number, kind, locals: section.Locals));
            }
            else if (dialogueLines is not null && field.Key.StartsWith("text", StringComparison.Ordinal) &&
                     int.TryParse(field.Key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int lineNumber))
            {
                if (field.Text.Length < 2 || field.Text[0] != '"' || field.Text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected quoted dialogue text."));
                if (field.Key == $"text{lineNumber}") dialogueLines.TryAdd(lineNumber, field.Text[1..^1]);
            }
            else if (kind == "statetypeset" && field.Key is "statetype" or "movetype" or "physics" or "value")
            {
                if (field.Key == "value" && section.Get("statetype") is not null)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "StateTypeSet uses either statetype or its value alias."));
                string component = field.Key == "value" ? "statetype" : field.Key;
                char code = CnsStateType.Parse(component, field.Text.Trim());
                if (code == '\0') throw new StateCompileException(new(source, field.Line, number, kind,
                    field.Key, field.Text, $"Invalid {component} value."));
                parameters.Add(component, _ => new(code));
            }
            else if (kind == "remapsprite" && field.Key == "preset")
            {
                if (field.Text.Length < 2 || field.Text[0] != '"' || field.Text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Expected a quoted sprite remap preset."));
                spriteRemapPreset = field.Text[1..^1];
            }
            else if (kind == "helper" && field.Key.StartsWith("map.", StringComparison.Ordinal))
            {
                if (field.Key.Length == 4)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Empty map key in helper parameters"));
                // Upstream sorts map.* packets by key, not declaration order. Their
                // value expressions may consume RNG or read a previous map packet.
                helperMaps ??= new(StringComparer.Ordinal);
                helperMaps.Add(field.Key[4..], CompileValue(field, number, kind, locals: section.Locals));
            }
            else if (kind is ("remappal" or "remapsprite") && field.Key is "source" or "dest" ||
                     kind == "helper" && field.Key == "remappal")
            {
                try
                {
                    var key = NewExpressionCompiler(field.Text, section.Locals).CompilePair(integerConstants: kind is "remapsprite" or "helper");
                    parameters.Add(field.Key, key.First);
                    if (key.Second is { } numberValue) parameters.Add(field.Key + ".number", numberValue);
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if ((kind, field.Key) is ("screenbound", "movecamera") or ("transformclsn" or "angledraw", "scale")
                or ("helper", "size.head.pos" or "size.mid.pos" or "size.depth"))
            {
                try
                {
                    var axes = NewExpressionCompiler(field.Text, section.Locals).CompilePair(integerConstants: kind == "helper");
                    parameters.Add(field.Key, axes.First);
                    if (axes.Second is { } vertical) parameters.Add(field.Key + ".y", vertical);
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "modifyprojectile" && field.Key is "projanim" or "projhitanim" or "projremanim" or "projcancelanim"
                or "hitsound" or "guardsound" or "sparkno" or "guard.sparkno")
            {
                // Animation and hit-resource expressions retain their library prefix below.
                continue;
            }
            else if (kind == "modifyprojectile" && field.Key == "projprojection")
                parameters.TryAdd(field.Key, CompileSpriteProjection(field, number, kind));
            else if (kind == "modifyprojectile" && field.Key is "attr" or "guardflag" or "hitflag")
            {
                try
                {
                    int mask = field.Key == "attr" ? HitFilterDefinition.ReadAttributes(field.Text, lastPostureOnly: true) :
                        (int)ReadHitFlags(field.Text);
                    parameters.TryAdd(field.Key, _ => new(mask));
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if ((kind == "playerpush" && field.Key == "affectteam") ||
                (kind == "modifyprojectile" && field.Key is "ground.type" or "air.type" or "animtype" or "air.animtype"
                    or "fall.animtype" or "affectteam" or "p2clsncheck" or "p2clsnrequire"))
            {
                int value = field.Key switch
                {
                    "affectteam" => char.ToLowerInvariant(field.Text.FirstOrDefault()) switch
                    {
                        'e' => 1, 'b' => 0, 'f' => -1, _ => int.MinValue
                    },
                    "ground.type" or "air.type" => ReadReaction("nhlt", ["none", "high", "low", "trip"]),
                    "animtype" or "air.animtype" or "fall.animtype" =>
                        ReadReaction("lmhbud", ["light", "medium", "hard", "heavy", "back", "up", "diagup"]),
                    _ => CollisionBoxGroups.Parse(field.Text) is { } box ? (int)box : int.MinValue,
                };
                if (value == int.MinValue)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        kind == "playerpush" ? "Expected PlayerPush affectteam E, F or B." :
                            "Invalid projectile hit reaction or filter."));
                parameters.TryAdd(field.Key, _ => new(value));

                int ReadReaction(string initials, string[] words)
                {
                    string text = field.Text.Trim().ToLowerInvariant();
                    int index = text.Length == 0 ? -1 : initials.IndexOf(text[0]);
                    return index >= 0 && (!implicitTrigger || Array.IndexOf(words, text) >= 0) ? index : int.MinValue;
                }
            }
            else if (kind == "modifyprojectile" && field.Key is "priority" or "ground.velocity")
            {
                try
                {
                    var expression = NewExpressionCompiler(field.Text, section.Locals);
                    if (field.Key == "priority")
                    {
                        var (value, trade) = expression.CompileHitPriority();
                        parameters.TryAdd("priority", value);
                        parameters.TryAdd("priority.trade", _ => new((int)trade));
                    }
                    else
                    {
                        var axes = expression.CompileGroundVelocity();
                        for (int axis = 0; axis < axes.Length; axis++)
                            if (axes[axis] is { } value) parameters.TryAdd("ground.velocity." + "xyz"[axis], value);
                    }
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "modifyprojectile" && field.Key == "projshadow")
            {
                var color = CompilePosition(field, number, kind, section.Locals, maxComponents: 3);
                for (int i = 0; i < color.Length; i++)
                    parameters.Add(field.Key + "." + "rgb"[i], color[i]);
            }
            else if (kind == "modifyprojectile" && field.Key == "projwindow")
            {
                var bounds = CompilePosition(field, number, kind, section.Locals, maxComponents: 4);
                if (bounds.Length != 4)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "ModifyProjectile projwindow needs four bounds."));
                for (int i = 0; i < bounds.Length; i++)
                    parameters.Add(field.Key + "." + "ltrb"[i], bounds[i]);
            }
            else if (kind == "modifyprojectile" && field.Key == "nochainid")
            {
                CnsExpression[] values;
                try
                {
                    values = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                    if (values.Length == 0 || values.Length > HitDefinition.MaxChainExclusions)
                        throw new FormatException($"Expected one to {HitDefinition.MaxChainExclusions} arguments.");
                }
                catch (FormatException err)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, err.Message));
                }
                for (int i = 0; i < values.Length; i++) parameters.Add($"nochainid.{i}", values[i]);
            }
            else if (kind == "modifyprojectile" && field.Key is "damage" or "getpower" or "givepower"
                or "pausetime" or "guard.pausetime" or "guard.dist" or "guard.dist.width" or "guard.dist.height"
                or "guard.dist.depth" or "redlife" or "score" or "attack.depth" or "sparkxy")
            {
                var values = CompilePosition(field, number, kind, section.Locals, maxComponents: 2);
                parameters.TryAdd(field.Key, values[0]);
                if (values.Length > 1) parameters.TryAdd(field.Key + ".y", values[1]);
            }
            else if (kind == "modifyprojectile" && field.Key is
                "velocity" or "velmul" or "remvelocity" or "accel" or "projscale" or "projclsnscale" or "projheightbound"
                or "air.velocity" or "airguard.velocity" or "guard.velocity" or "down.velocity")
            {
                bool spatial = field.Key is "velocity" or "velmul" or "remvelocity" or "accel" or
                    "air.velocity" or "airguard.velocity" or "guard.velocity" or "down.velocity";
                var values = field.Key == "projheightbound"
                    ? CompileProjectileHeightBounds(field, number, kind, section.Locals)
                    : CompilePosition(field, number, kind, section.Locals, maxComponents: spatial ? 3 : 2);
                parameters.Add(field.Key, values[0]);
                if (values.Length > 1) parameters.Add(field.Key + ".y", values[1]);
                if (values.Length > 2) parameters.Add(field.Key + ".z", values[2]);
            }
            else if (kind == "helper" && field.Key == "keyctrl")
            {
                try
                {
                    helperKeyControl = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                    if (helperKeyControl.Length is < 1 or > 4)
                        throw new FormatException("Helper keyctrl needs one to four values.");
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "modifyplayer" && field.Key is "displayname" or "lifebarname" or "helpername")
            {
                if (field.Text.Length < 2 || field.Text[0] != '"' || field.Text[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        field.Key == "helpername" ? "Expected a quoted helper name." : "Expected a double-quoted name."));
                string name = field.Text[1..^1];
                switch (field.Key)
                {
                    case "displayname": modifiedDisplayName = name; break;
                    case "lifebarname": modifiedLifebarName = name; break;
                    default: helperName = name; break;
                }
            }
            else if (kind == "helper" && field.Key is "helpertype" or "name" or "postype" or "pos")
            {
                if (field.Key == "helpertype")
                {
                    helperType = field.Text.ToLowerInvariant() switch
                    {
                        "normal" => HelperType.Normal,
                        "player" => HelperType.Player,
                        "projectile" => HelperType.Projectile,
                        var text when !implicitTrigger && text.StartsWith("proj", StringComparison.Ordinal) => HelperType.Projectile,
                        _ => throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                            "Invalid Helper type.")),
                    };
                }
                else if (field.Key == "name")
                {
                    if (field.Text.Length >= 2 && field.Text[0] == '"' && field.Text[^1] == '"')
                        helperName = field.Text[1..^1];
                    else if (implicitTrigger)
                        throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                            "Expected a quoted helper name."));
                }
                else if (field.Key == "postype")
                {
                    helperPosition = field.Text.ToLowerInvariant() switch
                    {
                        "p1" => ExplodAnchor.Player, "p2" => ExplodAnchor.Opponent,
                        "front" => ExplodAnchor.Front, "back" => ExplodAnchor.Back,
                        "left" => ExplodAnchor.Left, "right" => ExplodAnchor.Right, "none" => ExplodAnchor.None,
                        _ => throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                            "Invalid Helper position anchor.")),
                    };
                }
                else
                {
                    var coordinates = CompilePosition(field, number, kind, section.Locals);
                    for (int i = 0; i < coordinates.Length; i++) parameters["pos." + "xyz"[i]] = coordinates[i];
                }
            }
            else if (kind == "gethitvarset" && field.Key == "attr")
            {
                try
                {
                    int attributes = HitFilterDefinition.ReadGetHitVarSetAttributes(field.Text, implicitTrigger, out var ignored);
                    if (ignored is not null)
                        Console.Error.WriteLine($"{source}:{field.Line}: state {number} {kind} attr: Invalid attr value: {ignored}");
                    parameters.Add("attr", _ => new(attributes));
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "lifebaraction" && field.Key == "font.color")
            {
                var color = CompileTextColor(field, section, number, kind);
                for (int i = 0; i < color.Length; i++) parameters.Add("font.color." + "rgba"[i], color[i]);
            }
            else if (kind is ("lifebaraction" or "modifyprojectile") && PaletteSubParameters.Contains(field.Key))
            {
                // The prefixed PalFX packets are compiled together below in upstream field order.
            }
            else if (kind == "lifebaraction" && field.Key == "anim")
            {
                string value = field.Text.Trim();
                string prefix = ReadFightEffectPrefix(ref value, "", section.Locals);
                if (prefix is not ("" or "s"))
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        $"Fight effect animation '{prefix}' is not supported by this controller."));
                lifebarUsesCharacterAnimation = prefix == "s";
                parameters.Add("anim", CompileValue(field, number, kind, value, section.Locals));
            }
            else if (kind == "lifebaraction" && field.Key == "text")
            {
                string literal = field.Text.Trim();
                if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"')
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "LifebarAction text must be enclosed in quotation marks."));
                lifebarCaption = literal[1..^1];
            }
            else if (kind == "lifebaraction" && field.Key == "spr")
            {
                string value = field.Text;
                if (value.Length > 1 && char.ToLowerInvariant(value[0]) is 'f' or 's' or 'm' && !char.IsAsciiLetter(value[1]))
                    value = value[1..];
                try
                {
                    var sprite = NewExpressionCompiler(value, section.Locals).CompilePair();
                    parameters.Add("spr", sprite.First);
                    if (sprite.Second is { } numberValue) parameters.Add("spr.number", numberValue);
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (!implicitTrigger && (kind, field.Key) is
                     ("hitdef", "air.pausetime" or "juggle") or ("projectile", "air.pausetime") or
                     ("velset", "time") or ("explod", "life"))
            {
                // Fixed Go stateSec warns about these confirmed legacy CNS leftovers and
                // never evaluates them. Do not drop other keys: a missing port may support them in Go.
                Console.Error.WriteLine($"{source}:{field.Line}: state {number} {kind} {field.Key}: " +
                    "Unknown state controller parameter (ignored in CNS).");
            }
            else if (!implicitTrigger && kind == "posfreeze" && field.Key is "x" or "y")
            {
                // The pinned release tolerates these legacy CNS leftovers without evaluating them.
                continue;
            }
            else if (!implicitTrigger && kind is "changestate" or "selfstate" && field.Key == "physics")
            {
                // Go's changeStateSub leaves physics unread in legacy CNS. The destination
                // StateDef supplies its own physics after the transition.
                continue;
            }
            else if (kind == "attackdist" && field.Key is "value" or "width" or "height" or "depth" ||
                     kind == "varrandom" && field.Key == "range")
            {
                try
                {
                    var pair = NewExpressionCompiler(field.Text, section.Locals).CompilePair();
                    parameters.Add(field.Key, pair.First);
                    if (pair.Second is { } secondValue) parameters.Add(field.Key + ".second", secondValue);
                }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind is ("explod" or "modifyexplod") && field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal))
            {
                // Validated and compiled with the other Explod packet operands.
                continue;
            }
            else if (kind == "shaderset" && field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal))
            {
                if (!int.TryParse(field.Key.AsSpan(13), out int shaderIndex) || shaderIndex is < 0 or > 15)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Shader parameter index must be p0 to p15."));
                parameters.TryAdd($"shaderparam.p{shaderIndex}", CompileValue(field, number, kind, locals: section.Locals));
            }
            else if (kind is ("projectile" or "modifyprojectile") && field.Key.StartsWith("shaderparam.p", StringComparison.Ordinal))
            {
                // Compile with the Projectile payload, not as a generic controller field.
                continue;
            }
            else if (kind == "shaderset" && field.Key is "shadertex1.spr" or "shadertex2.spr")
            {
                var components = CompilePosition(field, number, kind, section.Locals, maxComponents: 2);
                if (components.Length != 2)
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Shader sprite requires both group and index."));
                parameters.Add(field.Key + ".group", components[0]);
                parameters.Add(field.Key + ".index", components[1]);
            }
            else if (kind is ("modifybgctrl" or "modifybgctrl3d") && field.Key is ("time" or "value") ||
                     kind == "modifybgctrl" && field.Key is ("source" or "dest" or "add" or "mul" or "sinadd" or "sinmul" or "sincolor" or "sinhue"))
            {
                int max = field.Key switch
                {
                    "sinadd" or "sinmul" => 4,
                    "source" or "dest" or "sincolor" or "sinhue" => 2,
                    _ => 3,
                };
                var components = CompilePosition(field, number, kind, section.Locals, maxComponents: max);
                for (int i = 0; i < components.Length; i++)
                    parameters.Add($"{field.Key}.{i}", components[i]);
            }
            else if (kind == "overrideclsn" && field.Key == "group")
                boxGroup = CollisionBoxGroups.Parse(field.Text) ?? throw new StateCompileException(new(source, field.Line,
                    number, kind, field.Key, field.Text, "Expected none, clsn1, clsn2 or size."));
            else if (kind == "overrideclsn" && field.Key == "rect")
                rectangle = CompilePosition(field, number, kind, section.Locals, maxComponents: 4);
            else if (kind is ("modifyshadow" or "modifyreflection") && field.Key == "anim")
            {
                string value = field.Text.Trim();
                stageCastLibrary = ReadFightEffectPrefix(ref value, "", section.Locals);
                parameters.Add("anim", CompileValue(field, number, kind, value, section.Locals));
            }
            else if (kind is ("modifyshadow" or "modifyreflection") && field.Key == "offset")
            {
                var offset = CompilePosition(field, number, kind, section.Locals, maxComponents: 2);
                parameters.Add("offset.x", offset[0]);
                if (offset.Length > 1) parameters.Add("offset.y", offset[1]);
            }
            else if (kind is ("transformsprite" or "modifyshadow" or "modifyreflection") && field.Key == "window")
                spriteWindow = CompilePosition(field, number, kind, section.Locals, maxComponents: 4);
            else if (kind is ("transformsprite" or "modifyshadow" or "modifyreflection") && field.Key == "projection")
            {
                var projection = field.Text.Trim().ToLowerInvariant() switch
                {
                    "orthographic" => FighterSpriteProjection.Orthographic,
                    "perspective" => FighterSpriteProjection.Perspective,
                    "perspective2" => FighterSpriteProjection.Perspective2,
                    _ => throw new StateCompileException(new(source, field.Line, number, kind,
                        field.Key, field.Text, "Invalid projection type.")),
                };
                parameters.Add(field.Key, _ => new((int)projection));
            }
            else if (kind == "camera" && field.Key == "view")
            {
                string view = field.Text.Trim().ToLowerInvariant();
                if (view.Length == 0) continue;
                CameraView mode = view switch
                {
                    "fighting" => CameraView.Fighting,
                    "follow" => CameraView.Follow,
                    "free" => CameraView.Free,
                    _ => throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Invalid camera view."))
                };
                parameters.Add(field.Key, _ => new((int)mode));
            }
            else if ((kind, field.Key) is ("camera", "pos"))
            {
                var position = CompilePosition(field, number, kind, section.Locals, maxComponents: 2);
                parameters.Add("pos", position[0]);
                if (position.Length > 1) parameters.Add("pos.y", position[1]);
            }
            else if (kind == "zoom" && field.Key == "pos")
                zoomPosition = CompilePosition(field, number, kind, section.Locals, maxComponents: 2);
            else if (kind is ("targetbind" or "bindtoparent" or "bindtoroot") && field.Key == "pos")
                targetBindPosition = CompilePosition(field, number, kind, section.Locals);
            else if (kind == "bindtotarget" && field.Key == "pos")
            {
                try { (targetBindPosition, targetBindAnchor) = NewExpressionCompiler(field.Text, section.Locals).CompileTargetAnchor(); }
                catch (FormatException error)
                {
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, error.Message));
                }
            }
            else if (kind == "defencemulset" && field.Key == "multype")
            {
                int multiplierType = CharacterIni.ReadInteger(field.Text);
                if (multiplierType is not (0 or 1))
                    throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                        "Invalid mulType value."));
                parameters.Add(field.Key, _ => new(multiplierType));
            }
            // Native CNS handles VelSet operands only after reading the controller section.
            // ZSS keeps the regular expression path and rejects explicit blank axes.
            else if (!implicitTrigger && kind == "velset" && field.Key is ("redirectid" or "x" or "y" or "z"))
                continue;
            // The stage's ctrlid is not a controller operand. Check the required id
            // before reporting a leftover ctrlid in ZSS. CNS tolerates the leftover.
            else if (kind == "modifybgctrl3d" && field.Key == "ctrlid")
                continue;
            else if (supported.Contains(field.Key) ||
                     (isVariableWrite && !implicitTrigger && TryVariableField(field.Key, out _, out _)))
            {
                if ((!isVariableWrite || field.Key == "redirectid") &&
                    (kind is not ("afterimage" or "trans") || field.Key == "redirectid") &&
                    (!isHitDefinition || field.Key == "redirectid") &&
                    kind != "allpalfx" && (kind != "palfx" || field.Key == "redirectid") &&
                    (kind != "projectile" || field.Key == "redirectid") &&
                    (kind is not ("width" or "height" or "depth") || field.Key == "redirectid") &&
                    !(kind == "bgpalfx" && field.Key is not ("id" or "index")) &&
                    kind is not ("modifystagebg" or "matchrestart" or "storyboard") &&
                    !(kind == "shaderset" && field.Key == "shader") &&
                    !(kind is ("savefile" or "loadfile") && field.Key != "redirectid") &&
                    !(kind is ("explod" or "modifyexplod") && field.Key != "redirectid") &&
                    !(kind == "makedust" && field.Key is "pos" or "pos2") &&
                    !(kind == "gamemakeanim" && field.Key is "pos" or "random" or "value") &&
                    !(hasScriptText && field.Key is "text" or "params") &&
                    !(isFightText && IsStructuredFightTextField(field.Key)) &&
                    !(kind == "forcefeedback" && field.Key is "waveform" or "freq" or "ampl") &&
                    !(isHitFilter && field.Key is "attr" or "value" or "value2") &&
                    !(kind == "hitoverride" && field.Key is "attr" or "guardflag" or "guardflag.not"))
                    parameters.TryAdd(field.Key, CompileValue(field, number, kind, locals: section.Locals,
                        integerConstant: kind == "remapsprite" || kind == "modifystagevar" && field.Key is
                            ("camera.boundleft" or "camera.boundright" or "camera.boundhigh" or "camera.boundlow" or
                             "camera.floortension" or "camera.tensionhigh" or "camera.tensionlow" or "camera.tension" or
                             "camera.cuthigh" or "camera.cutlow" or "camera.zoomindelay" or
                             "bound.screenleft" or "bound.screenright" or
                             "playerinfo.p1startx" or "playerinfo.p1starty" or "playerinfo.p2startx" or "playerinfo.p2starty" or
                             "playerinfo.p1startz" or "playerinfo.p2startz" or "playerinfo.p1facing" or "playerinfo.p2facing" or
                             "stageinfo.zoffset" or "stageinfo.zoffsetlink") ||
                            kind == "gethitvarset" && field.Key is ("fall" or "fall.envshake.ampl") || kind == "helper" && field.Key is
                            ("size.ground.back" or "size.ground.front" or "size.air.back" or "size.air.front" or
                             "size.height" or "size.shadowoffset" or "size.weight" or "size.proj.doscale")));
            }
            else throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                "Unsupported CNS controller parameter in the ported slice."));
        }
        if (!implicitTrigger && !groups.ContainsKey(1))
            throw new StateCompileException(new StateDiagnostic(source, section.Line, number, kind,
                "trigger1", "", "Missing trigger1.") { CompatibilityLine = section.CnsCompatibilityLine });
        if (!implicitTrigger && kind == "velset")
        {
            foreach (string key in new[] { "redirectid", "x", "y", "z" })
            {
                IniValue? field = section.Get(key);
                if (field is null || (key != "redirectid" && field.Text.Length == 0)) continue;
                try
                {
                    parameters.Add(key, CompileValue(field, number, kind, locals: section.Locals));
                }
                catch (StateCompileException error)
                {
                    throw new StateCompileException(error.Diagnostic with
                    {
                        CompatibilityLine = section.CnsCompatibilityLine,
                    });
                }
            }
        }
        if (kind == "varrandom" && !parameters.ContainsKey("v"))
            throw new StateCompileException(new(source, section.Line, number, kind, "v", "", "Missing variable index."));
        if (kind == "targetadd" && !parameters.ContainsKey("playerid"))
            throw new StateCompileException(new(source, section.Line, number, kind, "playerid", "", "Missing target player ID."));
        if (kind == "modifybgctrl" && !parameters.ContainsKey("id"))
            throw new StateCompileException(new(source, section.Line, number, kind, "id", "", "Missing stage background controller ID."));
        if (kind == "modifybgctrl3d")
        {
            if (!parameters.ContainsKey("id"))
                throw new StateCompileException(new StateDiagnostic(source, section.Line, number, kind, "id", "",
                    "Missing model controller target ID.") { CompatibilityLine = section.CnsCompatibilityLine ?? section.ZssControllerEndLine });
            if (implicitTrigger && section.Get("ctrlid") is { } extra)
                throw new StateCompileException(new StateDiagnostic(source, extra.Line, number, kind, extra.Key, extra.Text,
                    "Unknown state controller parameter: ctrlid.") { CompatibilityLine = section.ZssControllerEndLine });
        }
        if ((kind is "stopsnd" or "sndpan") && !parameters.ContainsKey("channel"))
            throw new StateCompileException(new(source, section.Line, number, kind, "channel", "", "Missing channel."));
        if (kind == "assertspecial" && !ordinaryFields.Contains("flag"))
            throw new StateCompileException(new StateDiagnostic(source, section.Line, number, kind, "flag", "",
                "AssertSpecial flag not specified.") { CompatibilityLine = section.CnsCompatibilityLine ?? section.ZssControllerEndLine });
        if (kind == "assertinput" && assertedInput == default)
            throw new StateCompileException(new(source, section.Line, number, kind, "flag", "", "Missing AssertInput flag."));
        if (kind == "assertcommand" && assertedCommand is null)
            throw new StateCompileException(new(source, section.Line, number, kind, "name", "", "Missing AssertCommand name."));
        if (kind == "shiftinput" && (shiftSource is null || shiftDestination is null))
            throw new StateCompileException(new(source, section.Line, number, kind,
                shiftSource is null ? "input" : "output", "", "Missing ShiftInput key."));
        if (kind is "changestate" or "selfstate" or "changeanim" or "changeanim2" or "ctrlset" or "playsnd" or "targetstate" or "targetlifeadd" or "lifeadd" or
            "targetpoweradd" or "targetscoreadd" or "targetdizzypointsadd" or "targetguardpointsadd" or "targetredlifeadd" or
            "defencemulset" or "dizzyset" or "guardbreakset" or "dizzypointsset" or "guardpointsset" or "dizzypointsadd" or
            "guardpointsadd" or "hitadd" or "roundtimeset" or "roundtimeadd" or "scoreadd" or "lifeset" or "redlifeadd" or "redlifeset" or "powerset" or "poweradd" or
            "groundleveloffset" &&
            !parameters.ContainsKey("value"))
            throw new StateCompileException(new(source, section.Line, number, kind, "value", "", "Missing value."));
        if (kind == "remappal" && !parameters.ContainsKey("dest"))
            throw new StateCompileException(new(source, section.Line, number, kind, "dest", "", "Missing destination palette."));
        if (kind == "varrangeset" && parameters.ContainsKey("value") == parameters.ContainsKey("fvalue"))
            throw new StateCompileException(new(source, section.Line, number, kind, "value", "", "Specify either value or fvalue."));
        if (isMapWrite && (mapName is null || !parameters.ContainsKey("value")))
            throw new StateCompileException(new(source, section.Line, number, kind, "map", "", "Missing map name or value."));
        if (kind == "transformclsn" && !parameters.ContainsKey("scale") && !parameters.ContainsKey("angle"))
            throw new StateCompileException(new(source, section.Line, number, kind, "scale", "", "Specify a collision scale or angle."));
        if (kind == "transformsprite" && spriteWindow.Length == 0 && !parameters.Keys.Any(key => key != "redirectid"))
            throw new StateCompileException(new StateDiagnostic(source, section.Line, number, kind, "", "",
                "Must specify at least one TransformSprite parameter.")
                { CompatibilityLine = section.CnsCompatibilityLine ?? section.ZssControllerEndLine });
        if (kind == "playerpush" && !parameters.Keys.Any(key => key != "redirectid"))
            throw new StateCompileException(new(source, section.Line, number, kind, "value", "", "Specify player push value, priority or affectteam."));
        if (kind == "attackmulset" && !parameters.Keys.Any(key => key != "redirectid"))
            throw new StateCompileException(new(source, section.Line, number, kind, "value", "", "Expected at least one attack multiplier."));
        var ordered = new List<Condition[]>();
        if (implicitTrigger) ordered.Add([]);
        for (int group = 1; groups.TryGetValue(group, out var conditions); group++)
            ordered.Add(conditions.ToArray());
        Func<FighterStateMachine, Func<CharacterPalFxDefinition, CharacterPalFxDefinition>>? actionPalette = null;
        int[] actionWidths = [];
        if (kind == "lifebaraction")
        {
            // Retain native packet widths for the shared workBe scratch buffer. The
            // animation, sprite and sound packets each carry a resource prefix.
            var widths = new List<int>();
            foreach (string key in new[] { "redirectid", "top", "timemul", "time" })
                if (parameters.ContainsKey(key)) widths.Add(1);
            if (parameters.ContainsKey("anim")) widths.Add(2);
            if (parameters.ContainsKey("spr")) widths.Add(parameters.ContainsKey("spr.number") ? 3 : 2);
            if (parameters.ContainsKey("snd")) widths.Add(parameters.ContainsKey("snd.number") ? 3 : 2);
            if (section.Get("text") is not null) widths.Add(1);
            foreach (string key in new[] { "font.no", "font.bank", "font.align" })
                if (parameters.ContainsKey(key)) widths.Add(1);
            actionPalette = CompilePaletteEdit(section, number, kind, widths);
            if (parameters.ContainsKey("font.color.r"))
                widths.Add("rgba".Count(channel => parameters.ContainsKey("font.color." + channel)));
            if (parameters.ContainsKey("refreshtype")) widths.Add(1);
            actionWidths = widths.ToArray();
        }
        return new(number, kind, source, section.Line, all.ToArray(), ordered.ToArray(), parameters, persistent, assertions)
        {
            // projectileSub validates palfx.* in ModifyProjectile too. Its Run
            // callback resolves the target, but only dispatches AfterImage in
            // the default branch (bytecode.go:9515), not palFX.runSub.
            HasIgnoredProjectilePalette = kind == "modifyprojectile" && CompilePaletteEdit(section, number, kind) is not null,
            ModifiedProjectileActions = kind == "modifyprojectile" ? CompileModifiedProjectileActions(section, number) : null,
            ModifiedProjectileShaderParameters = kind == "modifyprojectile" ? CompileModifiedProjectileShaderParameters(section, number) : [],
            StoryboardPath = kind == "storyboard" ? CompileStoryboardPath(section, number) : null,
            CharacterShaderName = kind == "shaderset" ? CompileCharacterShaderName(section, number) : null,
            CharacterShaderParameterCount = kind == "shaderset" ? CountCharacterShaderParameters(section) : 0,
            MatchRestart = kind == "matchrestart" ? CompileMatchRestart(source, number, section) : null,
            CharacterData = kind is "savefile" or "loadfile" ? CompileCharacterData(source, section, number, kind) : null,
            HitFields = isHitDefinition ? CompileHitDefinition(section, number, kind, implicitTrigger) : null,
            HitFilter = isHitFilter ? CompileHitFilter(section, number, kind, implicitTrigger) : null,
            HitOverrideFilter = kind == "hitoverride" ? CompileHitOverrideFilter(section, number) : default,
            BoxGroup = boxGroup, Rectangle = rectangle,
            DefinePaletteEffect = kind is "palfx" or "bgpalfx" or "allpalfx" ? CompilePalFx(section, number, kind) : null,
            Transparency = kind == "trans" ? CompileTransparency(section, number, zss: implicitTrigger) : null,
            AfterImage = kind == "afterimage" ? CompileAfterImage(section, number) : null,
            AssertedInput = assertedInput,
            InputShift = (shiftSource.GetValueOrDefault(), shiftDestination.GetValueOrDefault()),
            AssertedCommand = assertedCommand,
            RoundAssertions = roundAssertions,
            HelperPosition = helperPosition,
            SpawnType = helperType,
            HelperName = helperName,
            ModifiedDisplayName = modifiedDisplayName,
            ModifiedLifebarName = modifiedLifebarName,
            HelperKeyControlValues = helperKeyControl,
            HelperMaps = helperMaps?.Select(pair => (pair.Key, pair.Value)).ToArray() ?? [],
            HelperArgumentWidths = kind == "helper" ? HelperPacketWidths(section, parameters,
                helperKeyControl.Length, helperMaps?.Count ?? 0) : [],
            DialogueLines = dialogueLines?.Values.ToArray(),
            ConsoleMessage = hasScriptText ? CompileConsoleMessage(source, section, number, kind) : null,
            FightText = isFightText ? CompileFightText(source, section, number, kind) : null,
            StageBackgroundChange = kind == "modifystagebg" ? CompileStageBackgroundChange(source, section, number) : null,
            RunDuringHitPause = runDuringHitPause,
            SoundPrefix = soundPrefix,
            LifebarCaption = lifebarCaption,
            LifebarUsesCharacterAnimation = lifebarUsesCharacterAnimation,
            LifebarPalette = actionPalette,
            LifebarArgumentWidths = actionWidths,
            MusicSource = musicSource,
            MusicFile = musicFile,
            AnimationPrefix = animationPrefix, UsesFightFxAnimation = usesFightFxAnimation,
            Explod = kind is "explod" or "modifyexplod" ? CompileExplod(section, number, kind, zss: implicitTrigger) : null,
            DustPositions = kind == "makedust" ? CompileMakeDustPositions(section, number) : null,
            GameMakeAnim = kind == "gamemakeanim" ? CompileGameMakeAnim(section, number) : null,
            Projectile = kind == "projectile" ? CompileProjectile(section, number) : null,
            ForceFeedback = kind == "forcefeedback" ? CompileForceFeedback(section, number) : null,
            CollisionExtent = kind is "width" or "height" or "depth" ? CompileCollisionExtent(source, section, number, kind) : null,
            Variable = isVariableWrite ? CompileVariableWrite(source, number, section, kind, implicitTrigger) : null,
            TargetBindPosition = targetBindPosition,
            ZoomPosition = zoomPosition,
            SpriteWindow = spriteWindow,
            StageCastLibrary = stageCastLibrary,
            TargetBindAnchor = targetBindAnchor,
            MapName = mapName,
            SpriteRemapPreset = spriteRemapPreset,
            MapResetExclusions = mapExclusions?.ToArray() ?? [],
        };
    }
}
