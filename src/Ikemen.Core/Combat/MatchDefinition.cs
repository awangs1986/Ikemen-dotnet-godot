using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using Ikemen.Core.Content;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;
using Ikemen.Core.Audio;
using Ikemen.Core.Commands;
using Ikemen.Core.Netplay;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public readonly record struct CombatVector(float X, float Y, float Z);
public readonly record struct StageSpawn(CombatVector Position, int Facing);

/// <summary>Overrides applied to a fighter at match startup, before any character state runs.</summary>
public readonly record struct FighterStartingStats(int? Life, int? LifeMax, int? Power, int? DizzyPoints, int? GuardPoints);

/// <summary>The active mode, match number and one-based home side selected before battle.</summary>
public readonly record struct MatchModeContext(int MatchNumber, int HomeTeam)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PersistLife { get; init; }

    /// <summary>Tries the campaign match's numbered music before the local round's music.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PersistMusic { get; init; }

    /// <summary>The preceding encounter on this stage ended in its ordinary round music phase.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ContinueRoundMusic { get; init; }

    [JsonIgnore]
    public bool KeepsRoundMusicAtStart => PersistMusic && MatchNumber > 1 && ContinueRoundMusic;

    /// <summary>The mode numbers rounds across encounters and omits the special Final Round cue.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PersistRounds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Player1StartingLife { get; init; }

    /// <summary>Starting life overrides indexed by the original player team selection order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int?>? Player1TeamStartingLife { get; init; }

    /// <summary>Power carried from the preceding encounter by one-based battle slot, before team meter sharing.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, int>? StartingPowerBySlot { get; init; }

    /// <summary>Starts the fight with full power and keeps script-driven power changes at the meter's maximum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MaximumPower { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterStartingStats? Player1StartingStats { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterStartingStats? Player2StartingStats { get; init; }

    /// <summary>Overrides for members after the leader, indexed by their one-based selection slot.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, FighterStartingStats>? TeamStartingStats { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, int>? QuickSelectNumbers { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatchWinCounts? QuickWinsRequired { get; init; }

    internal FighterStartingStats? StartingStatsFor(int side, int memberIndex) => (side, memberIndex) switch
    {
        (1, 0) => Player1StartingStats,
        (2, 0) => Player2StartingStats,
        _ when TeamStartingStats?.TryGetValue(side + memberIndex * 2, out var stats) == true => stats,
        _ => null
    };

    /// <summary>The count of leading Turns members already eliminated in the campaign.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Player1TurnsOffset { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressDialogue { get; init; }

    /// <summary>A direct host loaded the motif before battle without initializing the menu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DirectMotifLoaded { get; init; }

    // Older recordings have no direct-host marker and retain their original early CLI behavior.
    internal bool IsEarlyQuickVersus => Name == "quickvs" && SuppressDialogue && !DirectMotifLoaded;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public MatchScoreTotals InitialScores { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public MatchWinCounts InitialWinCounts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int InitialTimeTicks { get; init; }

    // A standalone match starts with NewSystem's matchNo=1 and zero-indexed home=0.
    internal static readonly MatchModeContext Standalone = new(1, 1);
}

/// <summary>Stage-local coordinates. The flat ground line uses the stage's own localcoord and zoffset.</summary>
public sealed record MatchStage(int Width, int Height, int GroundLine, float LeftBound, float RightBound,
    StageSpawn Player1, StageSpawn Player2)
{
    internal uint RollbackNameChecksum { get; init; }
    internal (string Name, string DisplayName, string Author) ScriptNames { get; init; } = ("", "", "");
    internal (int Major, int Minor, int Patch) IkemenVersion { get; init; }
    internal (int Major, int Minor) MugenVersion { get; init; }
    internal (int First, int Second) StartFacings { get; init; }
    internal IReadOnlyList<StageSpawn> PartnerSpawns { get; init; } = [];
    internal StageSpawn Spawn(int slot) => slot switch { 1 => Player1, 2 => Player2, _ => PartnerSpawns[slot - 3] };
    public int ScreenLeft { get; init; } = 15;
    public int ScreenRight { get; init; } = 15;
    public int CameraLeft { get; init; }
    public int CameraRight { get; init; }
    public int CameraStart { get; init; }
    internal float CameraZoomOut { get; init; } = 1;
    internal float CameraZoomIn { get; init; } = 1;
    internal float CameraStartZoom { get; init; } = 1;
    internal float CameraZoomInDelay { get; init; }
    internal float CameraZoomInSpeed { get; init; } = 1;
    internal float CameraZoomOutSpeed { get; init; } = 1;
    internal bool CameraZoomEnabled { get; init; }
    public bool CameraAutoZoom { get; internal init; }
    internal StageVerticalCameraSettings VerticalCamera { get; init; } = new();
    public int CameraTension { get; init; } = 50;
    public int OverdrawLow { get; init; }
    public int CutHigh { get; init; }
    public int CutLow { get; init; } = int.MinValue;
    public float CameraTensionVelocity { get; init; } = 1;
    public bool CameraAutoCenter { get; init; }
    public bool AutoTurn { get; init; } = true;
    public StageShadow Shadow { get; init; } = StageShadow.Default;
    public StageReflection Reflection { get; init; } = StageReflection.Disabled;
    public float TopBound { get; init; }
    public float BottomBound { get; init; }
    internal StageDepthPerspective DepthPerspective { get; init; } = StageDepthPerspective.Default;
    internal int GroundOffsetLink { get; init; } = -1;
    internal IReadOnlyList<StageBackgroundLayer> BackgroundLayers { get; init; } = [];
    internal Lazy<AirActionTable>? BackgroundActions { get; init; }
    internal IndexedSpriteArchive? BackgroundPalettes { get; init; }
    internal IReadOnlyList<StageBackgroundControl> BackgroundControls { get; init; } = [];
    internal StageModelManifest? ModelManifest { get; init; }
    public bool HasModelControls => ModelManifest is not null;
    internal bool ResetBackground { get; init; } = true;
    internal float XScale { get; init; } = 1;
    internal float YScale { get; init; } = 1;
    internal IReadOnlyDictionary<string, float>? Constants { get; init; }
    internal float ReadConstant(string key) => Constants?.GetValueOrDefault(key) ?? 0;
    public StageModelDefinition? Model { get; init; }
}

/// <summary>The authored lifebar caption and portrait source of a selected fighter.</summary>
public sealed class FightHudFighter
{
    private readonly Lazy<IndexedSpriteArchive>? sprites;

    internal FightHudFighter(string name, float portraitScale, Lazy<IndexedSpriteArchive>? sprites)
    {
        Name = name;
        PortraitScale = portraitScale;
        this.sprites = sprites;
    }

    public string Name { get; }
    public float PortraitScale { get; }
    public IndexedSpriteArchive? Sprites => sprites?.Value;
}

public readonly record struct MatchFighterSource(string DefinitionPath, int? Palette);

/// <summary>A neutral stage attachment from the legacy stage DEF.</summary>
public sealed record MatchStageAttachment(int Slot, MatchFighterSource Source, StateDiagnostic? CompileDiagnostic);

/// <summary>Authored animations and sprite data shared by the match and its presenter.</summary>
public sealed class MatchFighterArt
{
    private readonly Lazy<IndexedSpriteArchive>? sprites;

    internal MatchFighterArt(CharacterPackage package, FighterStateProgram program)
    {
        DefinitionPath = package.Definition;
        Name = package.Name;
        LocalCoordinate = package.LocalCoordinate;
        Actions = program.Actions;
        sprites = program.PaletteArchive;
    }

    public string DefinitionPath { get; }
    public string Name { get; }
    public IReadOnlyList<int> LocalCoordinate { get; }
    public AirActionTable Actions { get; }
    public IndexedSpriteArchive? Sprites => sprites?.Value;
}

/// <summary>Assets and initial settings that multiple independent fights can share.</summary>
public sealed class MatchDefinition
{
    internal sealed record Fighter(FighterStateProgram Program, int Width, int Life, float StandFriction,
        float CrouchFriction, float Gravity, FighterSize Size)
    {
        internal required string Name { get; init; }
        internal required string DisplayName { get; init; }
        internal uint RollbackNameChecksum { get; init; }
        internal required MatchFighterArt Art { get; init; }
        internal int? SharedPowerMax { get; init; }
    }

    internal sealed record LoadedFighter(Lazy<Fighter> Battle, FightHudFighter Hud, CharacterPackage Package,
        Lazy<IndexedSpriteArchive>? RawSprites);

    internal sealed record ReloadCache(MatchDefinition Previous, int Slots,
        IReadOnlyDictionary<string, byte[]> Resources, IReadOnlyDictionary<(int Slot, int Index), LoadedFighter> Fighters,
        bool ReloadStage = false, bool ReloadFightScreen = false);
    internal Func<MatchSetup, int, bool, bool, MatchDefinition> ReloadBattleAssets { get; private set; } = null!;

    internal sealed record Member(Lazy<Fighter> Battle, FightHudFighter Hud, MatchFighterSource Source, float AiLevel = 0)
    {
        internal Fighter Fighter => Battle.Value;
        internal int? Palette => Source.Palette;
        internal BackgroundMusic? Music { get; init; }
        internal BackgroundMusic? MusicParameters { get; init; }

        internal void PrepareBattle()
        {
            _ = Fighter;
            _ = Hud.Sprites;
        }
    }

    internal sealed class Side(int slot, TeamMode mode, Member[] members, int turnsOffset, int battleStartIndex)
    {
        internal MatchTeam Team { get; } = new(mode, members.Length - turnsOffset, slot);
        internal int TurnsOffset { get; } = turnsOffset;
        internal int BattleStartIndex { get; } = battleStartIndex;
        internal int MemberCount => members.Length;
        internal bool IsTurns => Team.Mode == TeamMode.Turns;
        internal bool IsSimul => Team.Mode == TeamMode.Simul;
        internal bool IsTag => Team.Mode == TeamMode.Tag;
        internal bool HasPartnerSlots => IsSimul || IsTag;
        internal IEnumerable<int> ActiveSlots() =>
            Enumerable.Range(0, HasPartnerSlots ? Team.Size : 1).Select(index => Team.Leader + index * 2);
        internal Member this[int index] => members[index];
        internal bool Any(Func<Member, bool> predicate) => members.Any(predicate);
    }

    internal int FirstPlayerId { get; private init; }
    internal int ScriptConsoleRows { get; private init; }
    internal int HelperLimit { get; private init; }
    internal int ClutchThreshold { get; private init; }
    internal DialogueTiming Dialogue { get; private init; } = DialogueTiming.Disabled;
    internal float LowLifeMusicRatio { get; private init; } = 0.3f;
    internal bool LowLifeMusicAnyRound { get; private init; }
    internal bool AllowsAutomaticStageMusic { get; private init; }
    internal string ContentRoot { get; private init; } = "";
    internal BackgroundMusic? StageDefinitionMusic { get; private init; }
    internal BackgroundMusic? StageParameterMusic { get; private init; }
    internal BackgroundMusic? LaunchParameterMusic { get; private init; }
    internal BackgroundMusic? MotifMusic { get; private init; }
    internal Side FirstSide { get; }
    internal Side SecondSide { get; }
    internal Fighter First => FirstSide[FirstSide.BattleStartIndex].Fighter;
    internal Fighter Second => SecondSide[SecondSide.BattleStartIndex].Fighter;
    internal bool HasTurns => FirstSide.IsTurns || SecondSide.IsTurns;
    internal bool HasPartnerSlots => FirstSide.HasPartnerSlots || SecondSide.HasPartnerSlots;
    internal bool HasTag => FirstSide.IsTag || SecondSide.IsTag;
    internal bool TeamPowerShare { get; private init; }
    internal bool TeamLifeShare { get; private init; }
    internal bool SimulLoseOnKo { get; private init; }
    internal int SimulMatchWins { get; private init; }
    internal bool TagLoseOnKo { get; private init; }
    internal int TagMatchWins { get; private init; }
    internal int SingleMatchWins { get; private init; }
    public MatchStage Stage { get; }
    public RoundTiming Timing { get; }
    public int GameWidth { get; }
    /// <summary>The host's normal simulation rate, independent of rendering and hit slow motion.</summary>
    public int LogicTicksPerSecond { get; private set; } = 60;
    // System.applyFightAspect uses a fixed logical height independently of the window size.
    internal float FightWidth => FightAspect.LogicHeight * ScriptFightAspect;
    internal float ScriptFightAspect { get; private init; }
    internal int DisplayHeight { get; private init; } = 720;
    internal bool InterpolatesPositions { get; private init; } = true;
    public bool DialogueEnabled => Dialogue.LayoutEnabled;
    /// <summary>Whether the desktop match should prepare the next Turns fighters during the round.</summary>
    public bool PreloadsTurnsMembers { get; private init; }
    public bool HasTurnsReserves => FirstSide.IsTurns && FirstSide.Team.Size > 1 ||
        SecondSide.IsTurns && SecondSide.Team.Size > 1;
    public (int First, int Second) OfflineTeamSizes => (FirstSide.Team.Size, SecondSide.Team.Size);

    private bool HasOfflineTeamShape(TeamMode mode) =>
        FirstSide.Team.Mode == mode && FirstSide.Team.Size is >= 2 and <= 4 &&
        (SecondSide.Team.Mode == TeamMode.Single && SecondSide.Team.Size == 1 ||
            SecondSide.Team.Mode == mode && SecondSide.Team.Size is >= 2 and <= 4) &&
        ActivePlayerSlots.Count == FirstSide.Team.Size + SecondSide.Team.Size;

    /// <summary>Local Arcade Simul partners use independent CPU command input.</summary>
    public bool HasOfflineCpuSimulPartner => HasOfflineTeamShape(TeamMode.Simul) &&
        ActivePlayerSlots.Where(slot => slot > 2).All(slot => GetActiveMember(slot).AiLevel > 0);

    /// <summary>Human Tag partners share the lead input, while opposing partners use CPU input.</summary>
    public bool HasOfflineSharedTagPartner => HasOfflineTeamShape(TeamMode.Tag) &&
        ActivePlayerSlots.Where(slot => slot > 2)
            .All(slot => (slot & 1) != 0 ? GetActiveMember(slot).AiLevel == 0 : GetActiveMember(slot).AiLevel > 0);

    /// <summary>Local Challenger Tag partners share their own human lead's input.</summary>
    public bool HasOfflineTagChallengerPartners => HasOfflineTeamShape(TeamMode.Tag) &&
        ActivePlayerSlots.All(slot => GetActiveMember(slot).AiLevel == 0);
    public bool UsesOpeningForceFeedback => ActivePlayerSlots.Any(slot => GetActiveMember(slot).Fighter.Program.UsesForceFeedback);
    public bool UsesForceFeedback => FirstSide.Any(member => member.Fighter.Program.UsesForceFeedback) ||
        SecondSide.Any(member => member.Fighter.Program.UsesForceFeedback);
    public MatchSetup Setup { get; private set; }
    public IReadOnlyDictionary<string, string> AssetHashes { get; }
    public IReadOnlyList<int> ActivePlayerSlots { get; }

    /// <summary>Neutral actors that the simulation and presentation can address in this match.</summary>
    public IReadOnlyList<int> ActiveStageSlots { get; }

    /// <summary>The authored stage attachments, including a diagnostic for any unsupported program.</summary>
    public IReadOnlyList<MatchStageAttachment> StageAttachments { get; }
    private readonly IReadOnlyDictionary<int, Member> stageMembers;

    internal int SoundCapacity { get; private init; }
    public int SoundVoiceCapacity => SoundCapacity;
    internal bool StereoEffects { get; private init; }
    internal float PanningRange { get; private init; }
    internal SoundBank? FightEffects { get; private init; }
    public FightEffectVisuals? FightVisuals { get; private init; }
    public IReadOnlyList<CharacterDiagnostic> CharacterEffectWarnings { get; private init; } = [];
    private IReadOnlyDictionary<string, FightEffectPack> NamedFightEffects { get; init; } =
        new Dictionary<string, FightEffectPack>(StringComparer.Ordinal);
    public FightEffectVisuals? GetFightVisuals(string library) =>
        library.Equals("f", StringComparison.OrdinalIgnoreCase) ? FightVisuals : NamedFightEffects.GetValueOrDefault(library)?.Visuals;
    public FightScreenActions? FightActions { get; private init; }
    internal (FightComboMotion First, FightComboMotion Second)? ComboMotions { get; private init; }
    internal FightScreenScriptInfo ScriptFightScreenInfo { get; private init; } = FightScreenScriptInfo.Default;
    internal ScriptMotifValues? MotifVariables { get; private init; }
    internal ScriptGameOptions? GameOptions { get; private init; }
    internal int ExplodLimit { get; private init; }
    internal int ProjectileLimit { get; private init; }
    internal int AfterImageLimit { get; private init; }
    internal int TextLimit { get; private init; }
    internal OpposingDirectionResolution OpposingDirections { get; private init; }
    public FightHudFighter GetHudFighter(int slot) => GetActiveMember(slot).Hud;

    /// <summary>Returns the normalized DEF and selected palette of a simultaneous player slot.</summary>
    public MatchFighterSource GetFighterSource(int slot) => GetActiveMember(slot).Source;

    public FightHudFighter GetHudFighter(int slot, int memberIndex) => GetMember(slot, memberIndex).Hud;

    /// <summary>Returns the normalized DEF and selected palette of an active or reserve member.</summary>
    public MatchFighterSource GetFighterSource(int slot, int memberIndex) => GetMember(slot, memberIndex).Source;

    /// <summary>Returns art for the fighter initially assigned to a simultaneous player slot.</summary>
    public MatchFighterArt GetFighterArt(int slot) => GetActiveMember(slot).Fighter.Art;

    /// <summary>Returns art for the specified member of either side's lineup.</summary>
    public MatchFighterArt GetFighterArt(int slot, int memberIndex) => GetMember(slot, memberIndex).Fighter.Art;

    /// <summary>Counts the Turns teammates shown as knocked out for the supplied live fighter.</summary>
    public int GetTurnsHudKnockoutCount(int slot, int activeMemberIndex)
    {
        var side = GetSide(slot);
        return side.TurnsOffset + activeMemberIndex - side.BattleStartIndex;
    }

    private Side GetSide(int slot) => slot switch
    {
        1 => FirstSide,
        2 => SecondSide,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    internal Member GetMember(int slot, int memberIndex)
    {
        var side = GetSide(slot);
        if (memberIndex < 0 || memberIndex >= side.MemberCount) throw new ArgumentOutOfRangeException(nameof(memberIndex));
        return side[memberIndex];
    }

    internal Member GetActiveMember(int slot)
    {
        if (slot >= 9 && stageMembers.TryGetValue(slot, out var attached)) return attached;
        if (slot is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(slot));
        var side = slot % 2 == 1 ? FirstSide : SecondSide;
        int index = (slot - 1) / 2;
        if (index > 0 && (!side.HasPartnerSlots || index >= side.Team.Size))
            throw new ArgumentOutOfRangeException(nameof(slot));
        return side[side.BattleStartIndex + index];
    }

    public SoundEntry? GetSound(int slot, int group, int number) => GetActiveMember(slot).Fighter.Program.Sounds?.Get(group, number);

    public SoundEntry? GetSound(CombatSoundEvent sound) => GetSound(sound, 0);

    public SoundEntry? GetSound(CombatSoundEvent sound, int memberIndex) => sound.FromFightEffects
        ? (sound.EffectLibrary is { } library ? NamedFightEffects.GetValueOrDefault(library)?.Sounds : FightEffects)
            ?.Get(sound.Group, sound.Number)
        : (sound.Slot > 2 ? GetActiveMember(sound.Slot) : GetMember(sound.Slot, memberIndex))
            .Fighter.Program.Sounds?.Get(sound.Group, sound.Number);

    public SoundEntry? GetLifebarActionSound(LifebarActionSound sound)
    {
        // s is an alias for fight-screen SND here, not a character-bank selector.
        var library = sound.Library switch
        {
            "" or "s" => null,
            "f" => FightEffects,
            _ => NamedFightEffects.GetValueOrDefault(sound.Library)?.Sounds,
        };
        return (library ?? FightActions?.Sounds)?.Get(sound.Group, sound.Number);
    }

    private MatchDefinition(Side first, Side second, MatchStage stage, RoundTiming timing, int gameWidth,
        MatchSetup setup, SortedDictionary<string, string> assetHashes, Dictionary<int, Member> stageMembers,
        List<MatchStageAttachment> stageAttachments)
    {
        this.stageMembers = new ReadOnlyDictionary<int, Member>(stageMembers);
        ActiveStageSlots = Array.AsReadOnly(stageMembers.Keys.Order().ToArray());
        StageAttachments = stageAttachments.AsReadOnly();
        FirstSide = first;
        SecondSide = second;
        Stage = stage;
        Timing = timing;
        GameWidth = gameWidth;
        Setup = setup;
        AssetHashes = new ReadOnlyDictionary<string, string>(assetHashes);
        ActivePlayerSlots = Array.AsReadOnly(first.ActiveSlots().Concat(second.ActiveSlots()).Order().ToArray());
    }

    public FightingMatch Start(int seed) => Start(seed, 0, 0);

    public FightingMatch Start(int seed, float player1Ai, float player2Ai) => new(this, seed, player1Ai, player2Ai);

    public FightingMatch Start(int seed, float player1Ai, float player2Ai, int? player1WinsRequired) =>
        Start(seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime: 0);

    /// <summary>Starts a new match using the supplied screenpack or synchronized session clock.</summary>
    public FightingMatch Start(int seed, float player1Ai, float player2Ai, int? player1WinsRequired, int preMatchTime) =>
        Start(seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime, default);

    public FightingMatch Start(int seed, float player1Ai, float player2Ai, int? player1WinsRequired, int preMatchTime,
        CombatMusicSetup music) => Start(seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime, music, synchronizedInput: false);

    /// <summary>Starts at the first playable frame, with optional public replay or delay-netplay input.</summary>
    public FightingMatch Start(int seed, float player1Ai, float player2Ai, int? player1WinsRequired, int preMatchTime,
        CombatMusicSetup music, bool synchronizedInput, Func<string, ScreenpackStoryboard?>? storyboardLoader = null) =>
        new(this, seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime: preMatchTime, music: music,
            synchronizedInput: synchronizedInput, storyboardLoader: storyboardLoader);

    /// <summary>Starts at the first introduction tick. Advance the introduction before Step consumes frame zero.</summary>
    public FightingMatch StartLive(int seed, float player1Ai = 0, float player2Ai = 0, int? player1WinsRequired = null) =>
        StartLive(seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime: 0);

    public FightingMatch StartLive(int seed, float player1Ai, float player2Ai, int? player1WinsRequired, int preMatchTime) =>
        StartLive(seed, player1Ai, player2Ai, player1WinsRequired, preMatchTime, default);

    public FightingMatch StartLive(int seed, float player1Ai, float player2Ai, int? player1WinsRequired, int preMatchTime,
        CombatMusicSetup music) => new(this, seed, player1Ai, player2Ai, player1WinsRequired,
            startAtIntro: true, preMatchTime: preMatchTime, music: music);

    /// <summary>Starts the live introduction with the connection time captured before the rollback handoff.</summary>
    public FightingMatch StartRollback(int seed, int preMatchTime, int connectionTime, float player1Ai = 0, float player2Ai = 0,
        int? player1WinsRequired = null) =>
        StartRollback(seed, preMatchTime, connectionTime, player1Ai, player2Ai, player1WinsRequired, default);

    public FightingMatch StartRollback(int seed, int preMatchTime, int connectionTime, float player1Ai, float player2Ai,
        int? player1WinsRequired, CombatMusicSetup music) => new(this, seed, player1Ai, player2Ai, player1WinsRequired,
            startAtIntro: true, preMatchTime: preMatchTime, rollbackStartTime: connectionTime, music: music);

    /// <summary>Opens a local training match with its own untimed, non-eliminating rules.</summary>
    public FightingMatch StartTraining(int seed, int difficulty = 5) => StartTraining(seed, difficulty, preMatchTime: 0);

    public FightingMatch StartTraining(int seed, int difficulty, int preMatchTime) =>
        StartTraining(seed, difficulty, preMatchTime, default);

    public FightingMatch StartTraining(int seed, int difficulty, int preMatchTime, CombatMusicSetup music) =>
        new(this, seed, 0, 0, startAtIntro: true, trainingDifficulty: difficulty, preMatchTime: preMatchTime, music: music);

    internal bool DebugRoundResetEnabled { get; private set; }

    /// <summary>Opt local debug matches into preserving the round origin even without a scripted MatchRestart.</summary>
    public MatchDefinition WithDebugRoundReset()
    {
        if (DebugRoundResetEnabled) return this;
        var copy = (MatchDefinition)MemberwiseClone();
        copy.DebugRoundResetEnabled = true;
        return copy;
    }

    /// <summary>Uses the actual scheduler rate when the host overrides the authored game options.</summary>
    public MatchDefinition WithLogicTicksPerSecond(int rate)
    {
        if (rate < 1) throw new ArgumentOutOfRangeException(nameof(rate));
        if (rate == LogicTicksPerSecond) return this;
        var copy = (MatchDefinition)MemberwiseClone();
        copy.LogicTicksPerSecond = rate;
        return copy;
    }

    /// <summary>Returns a match with the same content but a different initial maximum-power setting.</summary>
    public MatchDefinition WithMaximumPower(bool enabled)
    {
        var context = Setup.ModeContext ?? MatchModeContext.Standalone;
        if (context.MaximumPower == enabled) return this;
        var copy = (MatchDefinition)MemberwiseClone();
        copy.Setup = Setup with { ModeContext = context with { MaximumPower = enabled } };
        return copy;
    }

    public static MatchDefinition Load(string root, string player1Definition, string player2Definition,
        string stageDefinition, string fightDefinition, string? config = null, int? roundTimeTicks = null,
        int? matchWins = null, int? maxDraws = null, string? motifDefinition = null,
        double? roundTimeCounts = null)
        => Load(root, player1Definition, player2Definition, stageDefinition, fightDefinition, config,
            roundTimeTicks, matchWins, maxDraws, motifDefinition, roundTimeCounts, legacyDirectionalInput: false);

    internal static MatchDefinition Load(string root, string player1Definition, string player2Definition,
        string stageDefinition, string fightDefinition, string? config, int? roundTimeTicks,
        int? matchWins, int? maxDraws, string? motifDefinition, double? roundTimeCounts, bool legacyDirectionalInput,
        float? lifePercentage = null, int? player1Palette = null, int? player2Palette = null,
        MatchWinStreaks? initialWinStreaks = null, MatchModeContext? modeContext = null, bool? autoGuard = null,
        bool? dizzy = null, bool? guardBreak = null, float? turnsRecoveryBase = null, float? turnsRecoveryBonus = null,
        bool? redLife = null, DesktopConfiguration? sessionConfiguration = null,
        IReadOnlyList<TurnsReserve>? player1TurnsReserves = null, IReadOnlyList<TurnsReserve>? player2TurnsReserves = null,
        IReadOnlyList<SimulPartner>? player1SimulPartners = null, IReadOnlyList<SimulPartner>? player2SimulPartners = null,
        IReadOnlyList<TagPartner>? player1TagPartners = null, IReadOnlyList<TagPartner>? player2TagPartners = null,
        CombatParameters? combatParameters = null, MatchMusicOverrides? musicOverrides = null,
        CancellationToken cancellationToken = default, bool deferTurnsMembers = false, bool? turnsLoading = null,
        bool? stereoEffects = null, float? panningRange = null, ReloadCache? cache = null,
        PreparedFightMedia? preparedFightMedia = null, int? quickTagClockTeamSize = null,
        DesktopConfiguration? scriptConfiguration = null, float? quickCanvasAspect = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        combatParameters?.Validate();
        if (modeContext is { HomeTeam: not (1 or 2) })
            throw new ArgumentOutOfRangeException(nameof(modeContext), "The home team must be 1 or 2.");
        if (modeContext is { Player1TeamStartingLife: { } life } context)
            modeContext = context with { Player1TeamStartingLife = Array.AsReadOnly(life.ToArray()) };
        if (modeContext is { StartingPowerBySlot: { } power } poweredContext)
            modeContext = poweredContext with { StartingPowerBySlot = new ReadOnlyDictionary<int, int>(new Dictionary<int, int>(power)) };
        if (modeContext is { } selectedContext)
            modeContext = selectedContext with
            {
                TeamStartingStats = selectedContext.TeamStartingStats?.ToFrozenDictionary(),
                QuickSelectNumbers = selectedContext.QuickSelectNumbers?.ToFrozenDictionary()
            };
        musicOverrides = musicOverrides?.Freeze();

        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string Relative(string name) => Path.GetRelativePath(root, Path.Combine(root, name)).Replace('\\', '/');

        void Remember(string name, string hash)
        {
            var relative = Relative(name);
            if (hashes.TryGetValue(relative, out var previous) && previous != hash)
                throw new InvalidDataException($"Match content changed during loading: {relative}");
            hashes[relative] = hash;
        }

        var resources = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[] ReadResource(string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = Relative(path);
            byte[] bytes = cache?.Resources.GetValueOrDefault(relative) ?? DesktopMotifFile.Read(root, path);
            resources[relative] = bytes;
            Remember(path, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
            return bytes;
        }

        T ReadFightMedia<T>(string path, Func<byte[], T> decode, Func<string, byte[]>? read = null) where T : class
        {
            var bytes = read is null ? ReadResource(path) : read(path);
            return preparedFightMedia is null ? decode(bytes) : preparedFightMedia.Read(root, path, bytes, decode);
        }

        byte[]? motifBytes = motifDefinition is null ? null : ReadResource(motifDefinition);
        var motifSections = motifDefinition is null ? Array.Empty<CharacterSection>() :
            CharacterIni.Read(motifDefinition, motifBytes!).ToArray();
        var dialogue = motifDefinition is null || modeContext is { SuppressDialogue: true }
            ? DialogueTiming.Disabled : DialogueTiming.Read(motifSections);
        byte[]? configBytes = config is null ? null : ReadResource(config);
        var settings = config is null ? Array.Empty<CharacterSection>() :
            CharacterIni.Read(config, configBytes!).ToArray();
        var savedSound = Section(settings, "sound");
        var sessionSettings = sessionConfiguration is null ? null
            : ReadSessionSettings(sessionConfiguration, config ?? "public replay settings");
        int configArchive = config is null ? -1 : DesktopMotifFile.ArchiveSeparator(config);
        if (sessionSettings is not null)
            settings = sessionSettings;
        else if (config is not null && configArchive >= 0 &&
            !Directory.Exists(DesktopStartup.PhysicalPath(root, config[..configArchive])))
        {
            // Startup cannot persist merged defaults into a ZIP member. Reconstruct them
            // from the same hashed inputs on a cold match and on diagnostic replay.
            string? defaults = null;
            if (DesktopStartup.ExistingFile(root, "resources/defaultConfig.ini") is { } external)
            {
                using var reader = new StreamReader(new MemoryStream(ReadResource(external), writable: false));
                defaults = reader.ReadToEnd();
            }
            var merged = DesktopConfiguration.FromSources(defaults, Encoding.UTF8.GetString(configBytes!));
            settings = ReadSessionSettings(merged, config);
        }
        bool preloadTurnsMembers = turnsLoading ??
            CharacterImportSettings.ReadBool(Section(settings, "config"), "turnsloading", false);
        var opposingDirections = OpposingDirectionResolution.Neutral;
        if (!legacyDirectionalInput && int.TryParse(Section(settings, "input")?.Get("socdresolution")?.Text,
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode))
            opposingDirections = (OpposingDirectionResolution)Math.Clamp(mode, 0, 4);
        var options = Section(settings, "options");
        var soundSettings = Section(settings, "sound");
        bool stereo = stereoEffects ?? CharacterImportSettings.ReadBool(soundSettings, "stereoeffects", true);
        float panRange = panningRange ?? Math.Clamp(Float(soundSettings, "panningrange", 30), 0, 100);
        float configuredLife = lifePercentage ?? Float(options, "life", 100);
        float lifeScale = configuredLife / 100f;
        float singleVsTeamLifeScale = Float(options, "team.singlevsteamlife", 100) / 100f;
        bool sharePower = CharacterImportSettings.ReadBool(options, "team.powershare", true);
        bool shareLife = CharacterImportSettings.ReadBool(options, "team.lifeshare", false);
        var video = Section(settings, "video");
        int gameWidth = Int(video, "gamewidth", 640);
        var configuredAspect = (Int(video, "fightaspectwidth", -1), Int(video, "fightaspectheight", -1));
        float motifAspect = configuredAspect == (0, 0) && quickCanvasAspect is { } canvas
            ? canvas : Math.Max(Int(video, "gamewidth", 1280), 1) / (float)Math.Max(Int(video, "gameheight", 720), 1);
        var fightBytes = ReadResource(fightDefinition);
        var fight = CharacterIni.Read(fightDefinition, fightBytes);
        // loadFightScreen uses the first [Files] section as authored.
        var fightFiles = Section(fight, "files");
        var sharedTextFonts = new Dictionary<(FightFontScope, int), SharedFightFont>();
        string scriptLanguage = DesktopStartup.GetLanguage(Section(settings, "config")?.Get("language")?.Text ?? "en", null);
        RegisterTextFonts(FightFontScope.Lifebar, fightFiles, null, fightDefinition,
            FontCoordinateWidth(Section(fight, "info")), fightDefinition, motifDefinition ?? "", "", "data/");
        if (motifDefinition is not null)
            RegisterTextFonts(FightFontScope.Motif, Section(motifSections, "files"),
                Section(motifSections, scriptLanguage + ".files"), motifDefinition,
                FontCoordinateWidth(Section(motifSections, "info")), motifDefinition, "", "data/");

        static int FontCoordinateWidth(CharacterSection? info) => Math.Max(1,
            CharacterIni.ReadInteger((info?.Get("localcoord")?.Text ?? "320").Split(',', 2)[0]));

        void RegisterTextFonts(FightFontScope scope, CharacterSection? files, CharacterSection? localized, string definitionPath,
            int localWidth, params string[] roots)
        {
            IEnumerable<string> keys = files is null ? Enumerable.Empty<string>() : files.Values.Keys;
            if (localized is not null) keys = keys.Concat(localized.Values.Keys);
            foreach (string key in keys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!key.StartsWith("font", StringComparison.Ordinal) ||
                    !int.TryParse(key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int slot)) continue;
                var reference = localized?.Get(key) ?? files?.Get(key);
                if (reference is not { Text.Length: > 0 }) continue;
                string name = CharacterIni.Unquote(reference.Text, files: true).Replace('\\', '/');
                string? path = scope == FightFontScope.Motif
                    ? ScreenpackFont.ResolveDefinition(root, definitionPath, name)
                    : ScreenpackAssets.Search(root, name, "font/", roots);
                if (path is null) continue;
                int height = CharacterIni.ReadInteger((localized?.Get(key + ".height") ?? files?.Get(key + ".height"))?.Text ?? "");
                sharedTextFonts[(scope, slot)] = new(path, height == 0 ? -1 : height, localWidth);
            }
        }
        var fightSearch = new CharacterFileSearch(root);
        SoundBank? fightEffects = null;
        if (fightFiles?.Get("common.snd") is { Text.Length: > 0 } sound && FindFightMedia(sound) is { } soundPath)
            fightEffects = ReadFightMedia(soundPath, bytes => SoundBank.Read(Relative(soundPath), bytes));
        FightEffectVisuals? fightVisuals = null;
        if (fightFiles?.Get("fightfx.air") is { Text.Length: > 0 } animation &&
            fightFiles.Get("fightfx.sff") is { Text.Length: > 0 } archive)
        {
            var sprites = OptionalFightAsset.Read(FindFightMedia(archive),
                path => ReadFightMedia(path, bytes => IndexedSpriteArchive.Decode(bytes, Relative(path))));
            var actions = OptionalFightAsset.Read(FindFightMedia(animation),
                path => ReadFightMedia(path, bytes => AirActionTable.Read(Relative(path), bytes)));
            if (sprites is not null && actions is not null)
            {
                int localWidth = CharacterIni.ReadInteger((Section(fight, "info")?.Get("localcoord")?.Text ?? "320").Split(',')[0]);
                float scale = Float(Section(fight, "fightfx"), "scale", 1) * 320 / Math.Max(1, localWidth);
                fightVisuals = new(actions, sprites, scale);
            }
        }

        string? FindFightMedia(IniValue field) =>
            ScreenpackAssets.Search(root, CharacterIni.Unquote(field.Text, files: true).Replace('\\', '/'),
                "", fightDefinition, motifDefinition ?? "", "", "data/");
        // The fight screen's FX packs register before the config's common packs.
        var namedFightEffects = new Dictionary<string, FightEffectPack>(StringComparer.OrdinalIgnoreCase);
        for (int number = 1; number <= 3; number++)
            if (fightFiles?.Get($"fx{number}") is { Text.Length: > 0 } pack)
                LoadFightEffectPack(pack);
        var characterSettings = CharacterImportSettings.Read(fightSearch, config, motifDefinition, fightDefinition, sessionSettings);
        foreach (var pack in characterSettings.Common("fx")) LoadFightEffectPack(pack);

        var characterEffectWarnings = new List<CharacterDiagnostic>();

        void LoadCharacterEffects(CharacterPackage package, bool retained)
        {
            foreach (var setting in package.FightEffectFiles)
            {
                // A missing/bad character pack is optional. Publish its manifest
                // only after the whole pack resolves; digest conflicts are fatal.
                var pending = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                byte[] ReadPackFile(string path)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var saved = retained ? cache?.Resources.GetValueOrDefault(Relative(path)) : null;
                    return pending[path] = saved ?? DesktopMotifFile.Read(root, path);
                }
                try
                {
                    LoadFightEffectPack(setting, package.Definition, ReadPackFile);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or FormatException)
                {
                    characterEffectWarnings.Add(new(package.Name, setting.Source, setting.Line,
                        setting.Key, setting.Text, error.Message));
                    continue;
                }
                foreach (var (path, bytes) in pending)
                {
                    Remember(path, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
                    resources[Relative(path)] = bytes;
                }
            }
        }

        void LoadFightEffectPack(IniValue setting, string? character = null, Func<string, byte[]>? read = null)
        {
            var source = FightEffectSource.Read(root, fightDefinition, motifDefinition ?? "", setting, read ?? ReadResource, Relative, character);
            if (source is null || namedFightEffects.ContainsKey(source.Prefix)) return;

            // A failed character pack must not reserve a prefix needed by a later
            // pack. Legacy fight-screen art retains its optional-media behavior.
            T? Art<T>(string kind, Func<string, T> decode) where T : class =>
                character is null ? source.ReadOptionalArt(kind, decode) :
                source.Resolve(kind) is { } path ? decode(path) : null;
            var info = source.Info;
            var sprites = Art("sff", path => ReadFightMedia(path, bytes => IndexedSpriteArchive.Decode(bytes, Relative(path)), read));
            var actions = Art("air", path => ReadFightMedia(path, bytes => AirActionTable.Read(Relative(path), bytes), read));
            string? sound = source.Resolve("snd");
            FightEffectVisuals? visuals = null;
            if (actions is not null && sprites is not null)
            {
                var localCoord = info?.Get("localcoord") ?? Section(fight, "info")?.Get("localcoord") ??
                    Section(motifSections, "info")?.Get("localcoord");
                int width = CharacterIni.ReadInteger((localCoord?.Text ?? "320").Split(',')[0]);
                float scale = Float(info, "fx.scale", 1);
                if (width > 0) scale = scale * 320 / width;
                visuals = new(actions, sprites, scale);
            }

            namedFightEffects.Add(source.Prefix, new(visuals, sound is null ? null :
                ReadFightMedia(sound, bytes => SoundBank.Read(Relative(sound), bytes), read)));
        }
        var round = Section(fight, "round");
        var roundActions = AirActionTable.Read(fightDefinition, fightBytes);
        int timeCount = Int(options, "time", 99);
        var roundParameters = combatParameters?.Round;
        int perCount = roundParameters?.FramesPerCount ?? Int(Section(fight, "time"), "framespercount", 60);
        int tagTeamSize = quickTagClockTeamSize ?? (1 + Math.Max(player1TagPartners?.Count ?? 0, player2TagPartners?.Count ?? 0));
        if (tagTeamSize > 1)
        {
            // Quick versus takes the full team size. The menu uses the configured rate.
            double scale = modeContext?.Name == "quickvs" ? 1
                : Math.Max(0, Math.Round(Float(options, "tag.timescaling", 1), 6, MidpointRounding.AwayFromZero));
            perCount = checked((int)Math.Round(perCount * (1d + (tagTeamSize - 1) * scale),
                MidpointRounding.AwayFromZero));
        }
        if (roundTimeCounts is { } counts)
        {
            // setRoundTime converts the authored counts after applying the fight screen's scale and LegacyTime.
            roundTimeTicks = checked((int)Math.Max(-1, counts * perCount));
            if (roundTimeTicks > 0 && Int(Section(settings, "config"), "legacytime", 0) != 0)
                roundTimeTicks = checked(roundTimeTicks + perCount - 1);
        }
        int timeLimit = roundTimeTicks ?? (roundParameters?.FramesPerCount is null
            ? timeCount * perCount : checked(timeCount * perCount));
        var timing = RoundTiming.Read(round, Section(fight, "info"), roundActions, perCount, timeLimit, roundParameters);

        byte[] stageBytes = ReadResource(stageDefinition);
        var stage = CharacterIni.Read(stageDefinition, stageBytes);
        string language = DesktopStartup.GetLanguage(Section(settings, "config")?.Get("language")?.Text ?? "en", null);
        string? rawMotifText = motifBytes is null ? null : Encoding.UTF8.GetString(motifBytes);
        var scriptMotif = modeContext is { IsEarlyQuickVersus: true }
            ? ScriptMotifValues.Unloaded
            : new ScriptMotifValues(rawMotifText is null ? new DesktopConfiguration() :
                DesktopConfiguration.Parse(ScreenpackInfoBox.ReadRawTextSections(rawMotifText), firstWins: true), language);
        CharacterSection? LocalizedStageSection(string name) => Section(stage, language + "." + name) ?? Section(stage, name);
        var info = LocalizedStageSection("stageinfo");
        var stageIdentity = LocalizedStageSection("info");
        var players = LocalizedStageSection("playerinfo");
        var camera = LocalizedStageSection("camera");
        bool explicitVerticalTension = camera?.Get("tensionlow") is { Text.Length: > 0 };
        var borders = LocalizedStageSection("bound");
        var (cameraZoomIn, cameraZoomOut, cameraAutoZoom) = ReadStageZoom(camera, Section(settings, "debug"));
        string[] coord = StageCastCsv.Parts(info?.Get("localcoord")?.Text);
        // Empty components retain the stage defaults, including after an early stop.
        int width = coord is [var x, ..] && x.Length > 0 ? CharacterIni.ReadInteger(x) : 320;
        int height = coord is [_, var y, ..] && y.Length > 0 ? CharacterIni.ReadInteger(y) : 240;
        if (width <= 0 || height <= 0 || gameWidth <= 0)
            throw new InvalidDataException("The match requires positive stage and game dimensions.");
        float ratio = width / 320f;
        StageSpawn Spawn(int slot, StageSpawn fallback) => new(new(
            StageNumber.Int(players, $"p{slot}startx", (int)fallback.Position.X),
            StageNumber.Int(players, $"p{slot}starty", (int)fallback.Position.Y),
            StageNumber.Int(players, $"p{slot}startz", (int)fallback.Position.Z)),
            StageNumber.Int(players, $"p{slot}facing", fallback.Facing));
        var player1Spawn = Spawn(1, new(new((int)(-70 * ratio), 0, 0), 1));
        var player2Spawn = Spawn(2, new(new((int)(70 * ratio), 0, 0), -1));
        var partnerSpawns = new StageSpawn[6];
        if (players is not null)
        {
            int spacing = StageNumber.Int(players, "partnerspacing", (int)(25 * ratio));
            for (int i = 0; i < partnerSpawns.Length; i++)
            {
                var leader = i % 2 == 0 ? player1Spawn : player2Spawn;
                var previous = i < 2 ? leader : partnerSpawns[i - 2];
                int direction = i % 2 == 0 ? 1 : -1;
                partnerSpawns[i] = Spawn(i + 3, new(leader.Position with { X = previous.Position.X - spacing * direction }, direction));
            }
        }
        var modelSection = LocalizedStageSection("model");
        var background = LocalizedStageSection("bgdef");
        MatchStage? retainedStage = cache is not null && !cache.ReloadStage &&
            Relative(stageDefinition).Equals(cache.Previous.Setup.Stage, StringComparison.OrdinalIgnoreCase) ? cache.Previous.Stage : null;
        var stageModel = retainedStage is null ? StageModelDefinition.Read(root, stageDefinition, background,
            modelSection, LocalizedStageSection("camera")) : retainedStage.Model;
        int ground = StageNumber.Int(info, "zoffset", 0);
        if (modelSection is not null && stageModel is not null) ground = stageModel.GroundLine(height, ground);
        bool hires = StageNumber.Int(info, "hires", 0) != 0;
        var backgroundLayers = ScreenpackBackground.ReadStageLayers(stage, hires);
        var backgroundControls = ScreenpackBackground.ReadStageControls(stage, backgroundLayers);
        int groundLink = StageNumber.Int(info, "zoffsetlink", -1);
        float stageYScale = ReadStageScale(info, "yscale", hires);
        // The linked start moves the authored ground once at load; the layer's changing
        // position and sine offsets are applied separately by StageBackgroundState.
        if (groundLink >= 0)
            foreach (var layer in backgroundLayers)
                if (layer.Id == groundLink)
                {
                    ground += (int)(layer.Start.Y * stageYScale);
                    break;
                }

        string StageText(string key, string fallback = "") => stageIdentity?.Get(key) is { } value
            ? CharacterIni.Unquote(value.Text, files: false).ToLowerInvariant() : fallback;
        string stageName = StageText("name", stageIdentity is null ? "" : stageDefinition.ToLowerInvariant());
        var stageIkemen = CharacterIni.ReadIkemenVersion(stageIdentity?.Get("ikemenversion")?.Text);
        var stageMugen = stageIdentity is null ? (0, 0) : CharacterIni.ReadMugenVersion(stageIdentity.Get("mugenversion")?.Text);
        // BGDef loads after Scaling, but before Shadow. Both StageVar and Shadow must
        // use the resulting version, without changing the declared version used by Scaling.
        if (retainedStage is null && stageMugen != (1, 1) && background?.Get("spr") is { Text.Length: > 0 } spr &&
            ScreenpackAssets.ResolveBeside(root, stageDefinition, spr.Text) is { } spritePath &&
            IndexedSpriteArchive.IsVersion201(DesktopMotifFile.Read(root, spritePath, 16)))
            stageMugen = (1, 1);
        if (stageModel is not null && (stageIkemen.Major, stageIkemen.Minor) == (0, 0))
            stageIkemen = (1, 0, stageIkemen.Patch);
        IndexedSpriteArchive? ReadStagePalettes()
        {
            if (!backgroundControls.Any(control => control.Action == StageBackgroundAction.Remap)) return null;
            string reference = ScreenpackAssets.NormalizeReference(background?.Get("spr")?.Text ?? "");
            if (reference.Length == 0)
                reference = ScreenpackAssets.NormalizeReference(Section(stage, language + ".files")?.Get("spr")?.Text ??
                    Section(stage, "files")?.Get("spr")?.Text ?? "");
            if (reference.Length == 0) return null;
            string path = ScreenpackAssets.ResolveBeside(root, stageDefinition, reference)
                ?? throw new FileNotFoundException($"{stageDefinition}: stage sprite archive '{reference}' was not found.");
            // Capture the table with the other match resources. No sprite pixels
            // are needed during simulation, nor any filesystem access on rollback.
            byte[] bytes = ReadResource(path);
            return retainedStage?.BackgroundPalettes ??
                IndexedSpriteArchive.Decode(bytes, Relative(path), new HashSet<(int, int)>());
        }
        var stagePalettes = ReadStagePalettes();
        var placement = retainedStage ?? new MatchStage(width, height, ground,
            StageNumber.Float(players, "leftbound", -1000 * ratio), StageNumber.Float(players, "rightbound", 1000 * ratio),
            player1Spawn, player2Spawn)
        {
            RollbackNameChecksum = IkemenCrc32.Name(stageIdentity is null ? "" : stageIdentity.NameBytes ??
                Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(stageDefinition))),
            ScriptNames = (stageName, StageText("displayname", stageName), StageText("author")),
            IkemenVersion = stageIkemen, MugenVersion = stageMugen,
            // A missing facing is 0 in the raw stage data even when entry facing is inferred.
            StartFacings = (StageNumber.Int(players, "p1facing", 0), StageNumber.Int(players, "p2facing", 0)),
            PartnerSpawns = Array.AsReadOnly(partnerSpawns),
            AutoTurn = StageNumber.Int(info, "autoturn", 1) != 0,
            GroundOffsetLink = groundLink,
            BackgroundLayers = Array.AsReadOnly(backgroundLayers),
            BackgroundControls = Array.AsReadOnly(backgroundControls),
            BackgroundPalettes = stagePalettes,
            BackgroundActions = new(() => AirActionTable.Read(stageDefinition, stageBytes)),
            Model = stageModel,
            ModelManifest = stageModel is null ? null : StageModelManifest.Read(root, stageModel.Path,
                ScreenpackBackground.ReadStageModelControls(stage)),
            ResetBackground = StageNumber.Int(info, "resetbg", 1) != 0,
            XScale = ReadStageScale(info, "xscale", hires),
            YScale = stageYScale,
            Constants = LocalizedStageSection("constants")?.Values.ToFrozenDictionary(pair => pair.Key,
                pair => FighterStateProgram.ReadFloat(pair.Value.Text), StringComparer.Ordinal),
            Shadow = StageShadow.Read(LocalizedStageSection("shadow"),
                (stageIkemen.Major, stageIkemen.Minor) == (0, 0) && stageMugen == (1, 1)),
            Reflection = LocalizedStageSection("reflection") is { } reflective
                ? StageReflection.Read(reflective) : StageReflection.Disabled with { Color = 0xffffff },
            TopBound = StageNumber.Float(players, "topbound", 0), BottomBound = StageNumber.Float(players, "botbound", 0),
            DepthPerspective = StageDepthPerspective.Read(LocalizedStageSection("info"), LocalizedStageSection("scaling")),
            CameraStart = StageNumber.Int(camera, "startx", 0), CameraLeft = StageNumber.Int(camera, "boundleft", 0),
            CameraRight = StageNumber.Int(camera, "boundright", 0),
            CameraZoomOut = cameraZoomOut, CameraZoomIn = cameraZoomIn, CameraAutoZoom = cameraAutoZoom,
            CameraStartZoom = StageNumber.Float(camera, "startzoom", 1),
            CameraZoomInDelay = StageNumber.Float(camera, "zoomindelay", cameraAutoZoom ? 25 : 0),
            CameraZoomInSpeed = StageNumber.Float(camera, "zoominspeed", cameraAutoZoom ? .4f : 1),
            CameraZoomOutSpeed = StageNumber.Float(camera, "zoomoutspeed", cameraAutoZoom ? .4f : 1),
            CameraZoomEnabled = CharacterImportSettings.ReadBool(Section(settings, "config"), "zoomactive", true),
            VerticalCamera = new()
            {
                Start = StageNumber.Int(camera, "starty", 0),
                BoundHigh = StageNumber.Int(camera, "boundhigh", 0),
                BoundLow = StageNumber.Int(camera, "boundlow", 0),
                Follow = StageNumber.Float(camera, "verticalfollow", .2f),
                FloorTension = StageNumber.Int(camera, "floortension", 0),
                TensionEnabled = explicitVerticalTension,
                TensionLow = StageNumber.Int(camera, "tensionlow", 0),
                TensionHigh = explicitVerticalTension ? StageNumber.Int(camera, "tensionhigh", 0) : 0,
                FollowZoomDelta = StageNumber.Float(camera, "verticalfollowzoomdelta", 0),
                BoundHighZoomDelta = StageNumber.Float(camera, "boundhighzoomdelta", cameraAutoZoom ? 1 : 0),
                ScrollSpeed = StageNumber.Float(camera, "yscrollspeed", 1),
                // Stage DEF uses ReadBool (numeric prefix), not the broader config setting syntax.
                LowestCap = StageNumber.Int(camera, "lowestcap", 0) != 0,
                AnchorBottom = camera?.Get("zoomanchor") is { } anchor
                    ? CharacterIni.Unquote(anchor.Text, files: false).Equals("bottom", StringComparison.OrdinalIgnoreCase)
                    : cameraAutoZoom,
            },
            OverdrawLow = StageNumber.Int(camera, "overdrawlow", 0), CutHigh = StageNumber.Int(camera, "cuthigh", 0), CutLow = StageNumber.Int(camera, "cutlow", int.MinValue),
            CameraTension = StageNumber.Int(camera, "tension", 50), CameraTensionVelocity = StageNumber.Float(camera, "tensionvel", 1),
            CameraAutoCenter = StageNumber.Int(camera, "autocenter", 0) != 0,
            ScreenLeft = StageNumber.Int(borders, "screenleft", (int)(15 * ratio)),
            ScreenRight = StageNumber.Int(borders, "screenright", (int)(15 * ratio))
        };

        bool allowsRoundMusic = modeContext?.Name != "demo" || motifSections.Any(section =>
            section.Name == "demo " && section.Subname == "mode" && section.Get("fight.playbgm")?.Text.ToLowerInvariant() is "1" or "t" or "true");
        var musicSection = LocalizedStageSection("music");
        var stageDefinitionMusic = BackgroundMusic.ForStage(root, stageDefinition, stageBytes, musicSection?.Name ?? "music");
        var stageMusic = stageDefinitionMusic.WithRosterOptions(musicOverrides?.Stage ?? [], replace: false);
        var musicByRosterLine = new Dictionary<int, (IReadOnlyList<string> Entries, BackgroundMusic Music)>();

        IReadOnlyList<string> MemberMusicParameters(int side, int index)
        {
            if (musicOverrides is null) return [];
            return (side == 1 ? musicOverrides.FirstTeam : musicOverrides.SecondTeam) is { } team
                ? team[index].Entries
                : index == 0 ? side == 1 ? musicOverrides.Player1 : musicOverrides.Player2 : [];
        }

        BackgroundMusic MemberMusic(int side, int index)
        {
            int row = ((side == 1 ? musicOverrides?.FirstTeam : musicOverrides?.SecondTeam)?[index])?.RosterLine ?? 0;
            var entries = MemberMusicParameters(side, index);
            // Ikemen shares candidate objects when two picks use the same row of select.def.
            if (row > 0 && musicByRosterLine.TryGetValue(row, out var shared))
            {
                if (!shared.Entries.SequenceEqual(entries))
                    throw new InvalidDataException($"Conflicting music for roster line {row}.");
                return shared.Music;
            }
            var music = stageMusic.WithRosterOptions(entries, replace: true,
                    onlyScope: musicOverrides?.CharacterVictoryOnly == true ? "victory" : null)
                .WithRosterOptions(musicOverrides?.Launch ?? [], replace: true);
            if (row > 0) musicByRosterLine.Add(row, (entries, music));
            return music;
        }

        var loadedFighters = new Dictionary<string, LoadedFighter>(StringComparer.Ordinal);
        var loadedSlots = new Dictionary<(int Slot, int Index), LoadedFighter>();
        var retainedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        bool keepSprites = CharacterImportSettings.ReadBool(Section(settings, "debug"), "keepspritesonreload", false);

        LoadedFighter ReadFighter(string definition, int slot, int memberIndex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = (slot, memberIndex);
            var previous = cache?.Fighters.GetValueOrDefault(key);
            bool reload = cache is not null && ((cache.Slots & (1 << (slot - 1))) != 0 || (cache.ReloadStage && slot >= 9));
            bool same = previous is not null &&
                Relative(definition).Equals(previous.Package.Definition, StringComparison.OrdinalIgnoreCase);
            if (same && !reload)
            {
                loadedSlots.Add(key, previous!);
                LoadCharacterEffects(previous!.Package, retained: true);
                // A retained slot may still run an older immutable generation of a shared file.
                retainedHashes.TryAdd(previous!.Package.Definition, previous.Package.DefinitionSha256);
                foreach (var dependency in previous.Package.SelectionReads.Concat(previous.Package.Dependencies))
                    retainedHashes.TryAdd(dependency.Path, dependency.Sha256);
                return previous;
            }
            if (loadedFighters.TryGetValue(definition, out var loaded))
            {
                loadedSlots.Add(key, loaded);
                return loaded;
            }
            var importer = sessionSettings is null
                ? new CharacterPackageImporter(root, definition, config, motifDefinition, fightDefinition)
                : new CharacterPackageImporter(root, definition, characterSettings);
            var package = importer.Reload();
            cancellationToken.ThrowIfCancellationRequested();
            package = package with
            {
                ScriptOptions = package.ScriptOptions with
                {
                    AutoGuardEnabled = autoGuard ?? package.ScriptOptions.AutoGuardEnabled,
                    DizzyEnabled = dizzy ?? package.ScriptOptions.DizzyEnabled,
                    GuardBreakEnabled = guardBreak ?? package.ScriptOptions.GuardBreakEnabled,
                    RedLifeEnabled = redLife ?? package.ScriptOptions.RedLifeEnabled,
                    TurnsRecoveryBase = turnsRecoveryBase ?? package.ScriptOptions.TurnsRecoveryBase,
                    TurnsRecoveryBonus = turnsRecoveryBonus ?? package.ScriptOptions.TurnsRecoveryBonus,
                }
            };
            Remember(package.Definition, package.DefinitionSha256);
            LoadCharacterEffects(package, retained: false);
            if (package.ConfigurationHashes is not null)
                foreach (var pair in package.ConfigurationHashes) Remember(pair.Key, pair.Value);
            foreach (var resource in package.SelectionReads.Concat(package.Dependencies))
                Remember(resource.Path, resource.Sha256);
            var sprite = package.Dependencies.FirstOrDefault(entry => entry.Kind == CharacterResourceKind.Sprites);
            Lazy<IndexedSpriteArchive>? rawSprites = sprite is null ? null :
                FindRetainedSprites(sprite.Path) ?? new(() => IndexedSpriteArchive.Load(root, package));
            Lazy<IndexedSpriteArchive>? sprites = rawSprites is null ? null :
                new(() => IndexedSpriteArchive.WithCharacterPalettes(root, package, rawSprites.Value));
            var hud = new FightHudFighter(package.LifebarName, package.PortraitScale, sprites);
            var constants = package.Dependencies.FirstOrDefault(r => r.Kind == CharacterResourceKind.Constants);
            var entry = new LoadedFighter(new Lazy<Fighter>(Compile), hud, package, rawSprites);
            loadedFighters.TryAdd(definition, entry);
            loadedSlots.Add(key, entry);
            return entry;

            Lazy<IndexedSpriteArchive>? FindRetainedSprites(string path)
            {
                if (cache is null) return null;
                foreach (var (oldKey, old) in cache.Fighters)
                {
                    if (!keepSprites && (cache.Slots & (1 << (oldKey.Slot - 1))) != 0) continue;
                    if (old.RawSprites is { IsValueCreated: true } retained &&
                        old.Package.Dependencies.Any(resource => resource.Kind == CharacterResourceKind.Sprites &&
                            resource.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                        return retained;
                }
                return null;
            }

            Fighter Compile()
            {
                var program = FighterStateProgram.Load(root, package, namedFightEffects, combatParameters, sprites, sharedTextFonts);
                var sections = constants is null ? Array.Empty<CharacterSection>() :
                    CharacterIni.Read(constants.Path, FighterStateProgram.ReadVerified(root, constants)).ToArray();
                var movement = Section(sections, "movement");
                return new(program, package.LocalCoordinate[0], program.BaseLife,
                    Float(movement, "stand.friction", .85f), Float(movement, "crouch.friction", .82f),
                    program.Constants["movement.yaccel"], program.AuthoredSize)
                {
                    Name = package.Name, DisplayName = package.DisplayName,
                    RollbackNameChecksum = IkemenCrc32.Name(package.RollbackNameBytes),
                    Art = new(package, program)
                };
            }
        }

        Side LoadSide(int slot, string definition, int? palette, IReadOnlyList<TurnsReserve>? reserves,
            IReadOnlyList<SimulPartner>? simulPartners, IReadOnlyList<TagPartner>? tagPartners,
            bool enemyTeam, out IReadOnlyList<TurnsReserve>? resolvedReserves,
            out IReadOnlyList<SimulPartner>? resolvedSimulPartners, out IReadOnlyList<TagPartner>? resolvedTagPartners)
        {
            int? partnerCount = simulPartners?.Count ?? tagPartners?.Count;
            if (partnerCount.HasValue && (reserves is not null || simulPartners is not null && tagPartners is not null ||
                partnerCount > 3))
                throw new InvalidDataException($"Side {slot} must use one team mode and at most three Simul or Tag partners.");

            var mode = tagPartners is not null ? TeamMode.Tag : simulPartners is not null ? TeamMode.Simul :
                reserves is not null ? TeamMode.Turns : TeamMode.Single;
            var members = new Member[1 + (partnerCount ?? reserves?.Count ?? 0)];
            int turnsOffset = slot == 1 ? modeContext?.Player1TurnsOffset ?? 0 : 0;
            if (turnsOffset < 0 || turnsOffset >= members.Length || turnsOffset > 0 && mode != TeamMode.Turns)
                throw new ArgumentException("The starting Turns member must exist in the player's Turns lineup.", nameof(modeContext));
            // In v1.0.0 the preload path starts from selection zero. Survival's
            // offset still controls the HUD and reduces the number of available rounds.
            int battleStartIndex = preloadTurnsMembers ? 0 : turnsOffset;
            if (slot == 1 && modeContext?.Player1TeamStartingLife is { } persistedLife && persistedLife.Count != members.Length)
                throw new ArgumentException("Starting life overrides must match the player lineup.", nameof(modeContext));
            members[0] = LoadMember(definition, palette, 0, 0);
            var normalizedReserves = reserves is null ? null : new TurnsReserve[reserves.Count];
            var normalizedSimul = simulPartners is null ? null : new SimulPartner[simulPartners.Count];
            var normalizedTag = tagPartners is null ? null : new TagPartner[tagPartners.Count];
            for (int index = 1; index < members.Length; index++)
            {
                if (partnerCount.HasValue)
                {
                    var simul = simulPartners?[index - 1];
                    var tag = tagPartners?[index - 1];
                    string? character = simul?.Character ?? tag?.Character;
                    float ai = simul?.AiLevel ?? tag?.AiLevel ?? 0;
                    if (string.IsNullOrWhiteSpace(character) || !float.IsFinite(ai) || ai is < 0 or > 8)
                        throw new InvalidDataException($"{mode} partner {index} of side {slot} requires a character DEF and an AI level from 0 to 8.");
                    members[index] = LoadMember(character, simul?.Palette ?? tag?.Palette, ai, index);
                    string path = members[index].Source.DefinitionPath;
                    if (simul is not null) normalizedSimul![index - 1] = simul with { Character = path };
                    if (tag is not null) normalizedTag![index - 1] = tag with { Character = path };
                }
                else
                {
                    var reserve = reserves![index - 1];
                    if (string.IsNullOrWhiteSpace(reserve?.Character))
                        throw new InvalidDataException($"Turns reserve {index} of side {slot} requires a character DEF.");
                    members[index] = LoadMember(reserve.Character, reserve.Palette, 0, index);
                    normalizedReserves![index - 1] = reserve with { Character = members[index].Source.DefinitionPath };
                }
            }
            resolvedReserves = normalizedReserves is null ? null : Array.AsReadOnly(normalizedReserves);
            resolvedSimulPartners = normalizedSimul is null ? null : Array.AsReadOnly(normalizedSimul);
            resolvedTagPartners = normalizedTag is null ? null : Array.AsReadOnly(normalizedTag);

            float? sharedLife = null;
            int? sharedPowerMax = null;
            if (mode is TeamMode.Simul or TeamMode.Tag)
            {
                if (shareLife)
                {
                    float total = 0;
                    for (int index = 0; index < members.Length; index++)
                        total += BaseLife(members[index].Fighter, index) * configuredLife / 100f;
                    sharedLife = total / members.Length;
                }
                // SetupCharRoundStart assigns every member's max each time it visits a slot.
                if (sharePower) sharedPowerMax = Math.Max(members[0].Fighter.Program.PowerMax, members[^1].Fighter.Program.PowerMax);
            }
            var addressedTeam = slot == 1 ? musicOverrides?.FirstTeam : musicOverrides?.SecondTeam;
            if (addressedTeam is not null && addressedTeam.Count != members.Length)
                throw new InvalidDataException($"Music selection for side {slot} must include all {members.Length} members.");
            for (int index = 0; index < members.Length; index++)
            {
                var member = members[index];
                int memberIndex = index;
                var battle = new Lazy<Fighter>(() => ScaleFighter(member.Fighter, memberIndex));
                if (!deferTurnsMembers || mode != TeamMode.Turns || index == battleStartIndex) _ = battle.Value;
                members[index] = member with
                {
                    Battle = battle,
                    Music = MemberMusic(slot, index),
                    MusicParameters = BackgroundMusic.ForScriptParameters(root, member.Source.DefinitionPath,
                        MemberMusicParameters(slot, index)),
                };
            }
            return new(slot, mode, members, turnsOffset, battleStartIndex);

            int BaseLife(Fighter fighter, int index) => modeContext?.StartingStatsFor(slot, index)?.LifeMax is int life && life > 0
                ? life : fighter.Life;

            Fighter ScaleFighter(Fighter fighter, int index)
            {
                float maxLife = sharedLife ?? BaseLife(fighter, index) * lifeScale;
                if (mode == TeamMode.Single && enemyTeam) maxLife *= singleVsTeamLifeScale;
                if (mode == TeamMode.Turns && fighter.Program.ScriptOptions.TeamLifeShare) maxLife /= members.Length - turnsOffset;
                int life = Math.Max(1, (int)MathF.Floor(maxLife));
                return life != fighter.Life || sharedPowerMax.HasValue
                    ? fighter with { Life = life, SharedPowerMax = sharedPowerMax } : fighter;
            }

            Member LoadMember(string path, int? memberPalette, float aiLevel, int index)
            {
                int physicalSlot = mode is TeamMode.Simul or TeamMode.Tag ? slot + 2 * index : slot;
                var loaded = ReadFighter(path, physicalSlot, index);
                return new(loaded.Battle, loaded.Hud, new(loaded.Package.Definition, memberPalette), aiLevel);
            }
        }

        var first = LoadSide(1, player1Definition, player1Palette, player1TurnsReserves, player1SimulPartners, player1TagPartners,
            player2TurnsReserves is not null || player2SimulPartners is not null || player2TagPartners is not null,
            out var firstReserves, out var firstPartners, out var firstTagPartners);
        var second = LoadSide(2, player2Definition, player2Palette, player2TurnsReserves, player2SimulPartners, player2TagPartners,
            player1TurnsReserves is not null || player1SimulPartners is not null || player1TagPartners is not null,
            out var secondReserves, out var secondPartners, out var secondTagPartners);
        FightScreenActions? fightActions = null;
        if ((first.IsTurns || second.IsTurns ||
                first.Any(member => member.Fighter.Program.UsesLifebarActions) ||
                second.Any(member => member.Fighter.Program.UsesLifebarActions)) &&
            Section(fight, "action") is { } actionSection)
        {
            IndexedSpriteArchive? actionSprites = null;
            // The original match continues when only the HUD sprite bank is missing.
            // Keep fight actions and their timing; without the bank there is nothing to draw.
            if (fightFiles?.Get("sff") is { Text.Length: > 0 } actionArchive &&
                FindFightMedia(actionArchive) is { } archivePath)
                actionSprites = OptionalFightAsset.Read(archivePath, path =>
                    ReadFightMedia(path, bytes => IndexedSpriteArchive.Decode(bytes, Relative(path))));
            var actionSounds = fightFiles?.Get("snd") is { Text.Length: > 0 } soundArchive
                ? OptionalFightAsset.Read(FindFightMedia(soundArchive),
                    path => ReadFightMedia(path, bytes => SoundBank.Read(Relative(path), bytes))) : null;
            fightActions = FightScreenActions.Read(actionSection, Section(fight, "info"), Section(motifSections, "info"),
                actionSprites, AirActionTable.Read(fightDefinition, fightBytes)) with { Sounds = actionSounds };
        }
        var setup = new MatchSetup(first[0].Source.DefinitionPath, second[0].Source.DefinitionPath, Relative(stageDefinition),
            Relative(fightDefinition), config is null ? null : Relative(config), roundTimeTicks)
        {
            MatchWins = matchWins, MaxDraws = maxDraws, LifePercentage = lifePercentage,
            Player1Palette = player1Palette, Player2Palette = player2Palette,
            Player1TurnsReserves = firstReserves, Player2TurnsReserves = secondReserves,
            Player1SimulPartners = firstPartners, Player2SimulPartners = secondPartners,
            Player1TagPartners = firstTagPartners, Player2TagPartners = secondTagPartners,
            InitialWinStreaks = initialWinStreaks, AutoGuard = autoGuard, Dizzy = dizzy, GuardBreak = guardBreak, RedLife = redLife,
            ModeContext = modeContext, TurnsRecoveryBase = turnsRecoveryBase, TurnsRecoveryBonus = turnsRecoveryBonus,
            TurnsLoading = modeContext is { Player1TurnsOffset: > 0 } ? preloadTurnsMembers : null,
            Motif = motifDefinition is null ? null : Relative(motifDefinition),
            // Diagnostic replays retain the active mixer options when they differ from the saved INI.
            StereoEffects = stereo == CharacterImportSettings.ReadBool(savedSound, "stereoeffects", true) ? null : stereo,
            PanningRange = panRange == Math.Clamp(Float(savedSound, "panningrange", 30), 0, 100) ? null : panRange,
            CombatParameters = combatParameters,
            MusicOverrides = musicOverrides,
        };
        (FightComboMotion, FightComboMotion)? comboMotions = null;
        if (Section(fight, "combo") is { } combo)
        {
            var fightInfo = Section(fight, "info");
            var motifSize = FightScreenContent.ReadLocalSize(Section(motifSections, "info"), new(320, 240));
            var localSize = FightScreenContent.ReadLocalSize(fightInfo, motifSize);
            comboMotions = (FightScreenCombos.ReadMotion(combo, fightInfo, localSize, 1),
                FightScreenCombos.ReadMotion(combo, fightInfo, localSize, 2));
        }
        var stageMembers = new Dictionary<int, Member>();
        var stageAttachments = new List<MatchStageAttachment>();
        if (stageIdentity is not null)
        {
            foreach (var attachment in stageIdentity.Values.Values)
            {
                const string key = "attachedchar";
                if (!attachment.Key.StartsWith(key, StringComparison.Ordinal)) continue;
                var suffix = attachment.Key.AsSpan(key.Length);
                if (!suffix.IsEmpty)
                {
                    // strconv.Atoi uses native signed width and does not accept whitespace.
                    var digits = suffix[0] is '+' or '-' ? suffix[1..] : suffix;
                    if (digits.IsEmpty || digits.IndexOfAnyExceptInRange('0', '9') >= 0 ||
                        !long.TryParse(suffix, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                        continue;
                }
                if (stageAttachments.Count == 4) break;
                string name = CharacterIni.Unquote(attachment.Text, files: true).Replace('\\', '/');
                // stage.go loadStage: try the normal name and stages/ under each
                // context before moving on, including within stage archives.
                if (string.IsNullOrWhiteSpace(name) ||
                    ScreenpackAssets.Search(root, name, "stages/", stageDefinition, "", "data/") is not { } path) continue;

                int slot = 9 + stageAttachments.Count;
                var priorAssetPaths = hashes.Keys.ToHashSet(StringComparer.Ordinal);
                var priorEffects = namedFightEffects.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var loaded = ReadFighter(DesktopStartup.PhysicalPath(root, path), slot, 0);
                var source = new MatchFighterSource(loaded.Package.Definition, 1);
                StateDiagnostic? diagnostic = null;
                try
                {
                    _ = loaded.Battle.Value;
                    stageMembers.Add(slot, new Member(loaded.Battle, loaded.Hud, source)
                    {
                        Music = stageMusic.WithRosterOptions(musicOverrides?.Launch ?? [], replace: true),
                    });
                }
                catch (StateCompileException error)
                {
                    // Keep otherwise usable stages available while their attachment uses unsupported script features.
                    diagnostic = error.Diagnostic;
                    // Unsupported attachments do not alter the asset manifest used by existing replays.
                    foreach (string prefix in namedFightEffects.Keys.Where(key => !priorEffects.Contains(key)).ToArray())
                        namedFightEffects.Remove(prefix);
                    foreach (string introduced in hashes.Keys.Where(asset => !priorAssetPaths.Contains(asset)).ToArray())
                        hashes.Remove(introduced);
                }
                stageAttachments.Add(new(slot, source, diagnostic));
            }
        }
        var scriptMotifSize = FightScreenContent.ReadLocalSize(Section(motifSections, "info"), new(320, 240));
        // The original pre-scans the first info section for coordinate dimensions,
        // but the final info section supplies the script-visible metadata strings.
        var scriptFightSize = FightScreenLifeBars.IntegerVector(Section(fight, "info")?.Get("localcoord"), scriptMotifSize);
        var scriptFightInfo = fight.LastOrDefault(section => section.Name == "info");
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (path, hash) in retainedHashes) hashes.TryAdd(path, hash);
        var result = new MatchDefinition(first, second, placement, timing, gameWidth, setup, hashes, stageMembers, stageAttachments)
        {
            FirstPlayerId = Math.Max(1, Int(Section(settings, "config"), "helpermax", 56)),
            ScriptConsoleRows = Math.Max(0, Int(Section(settings, "debug"), "consolerows", 15)),
            HelperLimit = Math.Max(0, Int(Section(settings, "config"), "helpermax", 56)),
            ClutchThreshold = Int(round, "clutch.threshold", 10),
            Dialogue = dialogue,
            LogicTicksPerSecond = DesktopGameplayOptions.CalculateMatchTicksPerSecond(
                Int(options, "gamespeed", 0), Int(options, "gamespeedstep", 5)),
            AllowsAutomaticStageMusic = allowsRoundMusic,
            ContentRoot = Path.GetFullPath(root),
            StageDefinitionMusic = stageDefinitionMusic,
            StageParameterMusic = BackgroundMusic.ForScriptParameters(root, stageDefinition, musicOverrides?.Stage),
            LaunchParameterMusic = BackgroundMusic.ForScriptParameters(root, stageDefinition, musicOverrides?.Launch),
            MotifMusic = motifDefinition is null ? null : BackgroundMusic.ForMotif(root, motifDefinition,
                DesktopConfiguration.Parse(rawMotifText!, firstWins: false), language),
            MotifVariables = scriptMotif,
            GameOptions = (scriptConfiguration ?? sessionConfiguration) is { } active
                ? ScriptGameOptions.FromSession(active) : characterSettings.ScriptOptions.GameOptions,
            LowLifeMusicRatio = Float(musicSection, "bgmratio", 0.3f),
            LowLifeMusicAnyRound = Int(musicSection, "bgmtrigger", 0) == 1,
            SoundCapacity = Math.Clamp(Int(soundSettings, "wavchannels", 32), 1, 256),
            StereoEffects = stereo,
            PanningRange = panRange,
            FightEffects = fightEffects,
            FightVisuals = fightVisuals,
            PreloadsTurnsMembers = preloadTurnsMembers,
            NamedFightEffects = namedFightEffects,
            CharacterEffectWarnings = characterEffectWarnings.AsReadOnly(),
            FightActions = fightActions,
            ComboMotions = comboMotions,
            ScriptFightScreenInfo = new((int)scriptFightSize.X, (int)scriptFightSize.Y,
                CharacterIni.Unquote(scriptFightInfo?.Get("name")?.Text ?? "", false).ToLowerInvariant(),
                CharacterIni.Unquote(scriptFightInfo?.Get("author")?.Text ?? "", false).ToLowerInvariant()),
            ExplodLimit = Math.Max(0, Int(Section(settings, "config"), "explodmax", 512)),
            ProjectileLimit = Math.Max(0, Int(Section(settings, "config"), "projectilemax", 256)),
            AfterImageLimit = Math.Max(0, Int(Section(settings, "config"), "afterimagemax", 512)),
            TextLimit = Math.Max(0, Int(Section(settings, "config"), "textmax", 128)),
            DisplayHeight = Math.Max(Int(video, "gameheight", 720), 1),
            InterpolatesPositions = CharacterImportSettings.ReadBool(Section(settings, "config"), "tickinterpolation", true),
            ScriptFightAspect = FightAspect.Resolve(configuredAspect, motifAspect, placement).Ratio,
            OpposingDirections = opposingDirections,
            TeamPowerShare = sharePower,
            TeamLifeShare = shareLife,
            SimulLoseOnKo = CharacterImportSettings.ReadBool(options, "simul.loseonko", true),
            SimulMatchWins = Int(options, "simul.match.wins", 2),
            TagLoseOnKo = CharacterImportSettings.ReadBool(options, "tag.loseonko", false),
            TagMatchWins = Int(options, "tag.match.wins", 2),
            SingleMatchWins = Int(options, "match.wins", 2)
        };
        result.ReloadBattleAssets = (selection, slots, reloadStage, reloadFightScreen) => Load(root, selection.Player1, selection.Player2, selection.Stage,
            fightDefinition, config, roundTimeTicks, matchWins, maxDraws, motifDefinition, null, legacyDirectionalInput,
            lifePercentage, selection.Player1Palette, selection.Player2Palette, initialWinStreaks, modeContext, autoGuard, dizzy,
            guardBreak, turnsRecoveryBase, turnsRecoveryBonus, redLife, sessionConfiguration, selection.Player1TurnsReserves,
            selection.Player2TurnsReserves, selection.Player1SimulPartners, selection.Player2SimulPartners, selection.Player1TagPartners,
            selection.Player2TagPartners, combatParameters, musicOverrides, deferTurnsMembers: deferTurnsMembers, turnsLoading: turnsLoading,
            stereoEffects: stereo, panningRange: panRange,
            cache: new(result, slots,
                reloadStage || reloadFightScreen ? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) : resources,
                loadedSlots, reloadStage, reloadFightScreen),
            preparedFightMedia: preparedFightMedia, scriptConfiguration: scriptConfiguration, quickCanvasAspect: quickCanvasAspect);
        // Deferred character compiles should never retain the previous attempt's cache.
        cache = null;
        return result;
    }

    private static CharacterSection[] ReadSessionSettings(DesktopConfiguration configuration, string source)
    {
        string[] sectionNames = ["common", "config", "debug", "input", "options", "sound", "video"];
        return sectionNames.Select(name =>
        {
            var section = new CharacterSection(name);
            foreach (var (key, _) in configuration.SectionEntries(name))
            {
                string normalized = key.ToLowerInvariant();
                section.Values[normalized] = new(normalized, configuration.GetValue(name, key), source, 0);
            }
            return section;
        }).ToArray();
    }

    private static CharacterSection? Section(IEnumerable<CharacterSection> sections, string name)
        => sections.FirstOrDefault(section => section.Name == name);

    private static int Int(CharacterSection? section, string key, int fallback)
        => section?.Get(key) is { } value && value.Text.Length > 0
            ? CharacterIni.ReadInteger(value.Text) : fallback;

    private static (float ZoomIn, float ZoomOut, bool AutoZoom) ReadStageZoom(CharacterSection? camera, CharacterSection? debug)
    {
        if (camera is null) return (1, 1, false);
        float zoomIn = StageNumber.Float(camera, "zoomin", 1), zoomOut = StageNumber.Float(camera, "zoomout", 1);
        float forceIn = Float(debug, "forcestagezoomin", 0), forceOut = Float(debug, "forcestagezoomout", 0);
        if (zoomIn == 1 && zoomOut == 1)
        {
            if (forceIn > 0) zoomIn = forceIn;
            if (forceOut > 0) zoomOut = forceOut;
        }
        bool autoZoom = camera.Get("autozoom") is { Text.Length: > 0 }
            ? StageNumber.Int(camera, "autozoom", 0) != 0
            : CharacterImportSettings.ReadBool(debug, "forcestageautozoom", false) &&
                (zoomIn == 1 || forceIn > 0) && (zoomOut == 1 || forceOut > 0);
        // Legacy defaults apply only while loading the stage, not to later
        // ModifyStageVar writes. Camera.Reset clamps its private copy of zoomin.
        if (autoZoom && zoomOut == 1) zoomOut = .625f;
        return (zoomIn, zoomOut, autoZoom);
    }

    private static float ReadStageScale(CharacterSection? info, string key, bool hires)
    {
        float authored = StageNumber.Float(info, key, float.NaN);
        // In a hires stage only the scales explicitly supplied in the DEF double.
        if (float.IsNaN(authored)) return 1;
        return hires ? authored * 2 : authored;
    }

    private static float Float(CharacterSection? section, string key, float fallback)
        => section?.Get(key) is { } value && value.Text.Length > 0
            ? FighterStateProgram.ReadFloat(value.Text) : fallback;
}
