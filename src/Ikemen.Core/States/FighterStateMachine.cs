// Ikemen GO v1.0.0 char.go CharList.action, Char.actionPrepare/actionRun,
// stateChange1/2/changeStateEx, bytecode.go StateBlock.Run and controller Run methods.
// Normal-speed, player-owned flat-stage state slice. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Commands;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal float HomeLocalScale { get; }
    internal float LocalScale => stateOwner.HomeLocalScale;
    private float gameLocalScale => LocalScale;
    private readonly FighterStateProgram program;
    private readonly float gameWidth;
    private FighterStateMachine stateOwner;
    private FighterStateMachine animationOwner, spriteOwner;
    private FighterStateMachine? executingStateOwner;
    // Per actor, not per controller. -4, -2 and the post state (+1) run with
    // the actor's own state bank/coordinate basis even inside borrowed states.
    private bool inHomeStatePhase;
    internal FighterStateMachine StateOwner => stateOwner;
    internal FighterStateMachine ExecutingStateOwner => executingStateOwner ?? stateOwner;
    internal int VictoryQuoteIndex { get; private set; } = -1;
    private int moveListIndex;
    internal string MoveList => program.MoveLists.GetValueOrDefault(moveListIndex) ?? program.MoveLists.GetValueOrDefault(0) ?? "";
    internal int AuthoredLife => program.BaseLife;
    internal int AuthoredFallDefenseUp => program.FallDefenseUp;
    internal float AuthoredFallDefenseMultiplier => 1f / program.FallDefenseFactor;
    internal int AuthoredSpark => program.DefaultSpark;
    internal int AuthoredGuardSpark => program.DefaultGuardSpark;
    internal int AuthoredKoEcho => program.KoEcho;
    internal int AuthoredVolume => program.CharacterVolume;
    internal int AuthoredIntPersistIndex => program.IntPersistIndex;
    internal int AuthoredFloatPersistIndex => program.FloatPersistIndex;
    internal int AuthoredJuggleLimit => program.JugglePointLimit;
    internal int AuthoredLieDownTime => program.LieDownTime;
    internal int AuthoredAirJumpLimit => program.AirJumpLimit;
    internal int AuthoredAttack => program.BaseAttack;
    internal int AuthoredDefense => program.BaseDefense;
    private int? attackBaseOverride, defenseBaseOverride;
    private string? displayNameOverride, lifebarNameOverride;
    internal string? LiveDisplayName => RootCharacter.displayNameOverride;
    internal string? LiveLifebarName => RootCharacter.lifebarNameOverride;
    // The original stores these bases in mutable per-player data shared by helpers.
    internal int AttackBase => RootCharacter.attackBaseOverride ?? program.BaseAttack;
    internal int DefenseBase => RootCharacter.defenseBaseOverride ?? program.BaseDefense;
    internal int AuthoredLocalWidth => program.LocalCoordinateWidth;
    internal int AuthoredLocalHeight => program.LocalCoordinateHeight;
    internal bool HasOwnState(int number) => program.States.ContainsKey(number);
    internal int AuthoredPower => program.PowerMax;
    internal float ReadConstant(string key, float fallback) => program.Constants.GetValueOrDefault(key, fallback);
    internal float ScaleResolutionConstant(int referenceWidth, float value) =>
        (float)stateOwner.program.LocalCoordinateWidth / referenceWidth * value;
    internal CnsVariables Variables { get; private set; } = new();
    internal CharacterScriptOptions ScriptOptions => program.ScriptOptions;
    internal ScriptGameOptions? MatchGameOptions { get; set; }
    internal bool UsesSharedTrainingRules => program.UsesSharedTrainingRules;
    internal FighterSize AuthoredSize => helperSize ?? program.AuthoredSize;
    private MatchSoundChannels sounds;
    private CharacterPalFx paletteEffect = new();
    private readonly int playerSlot;
    private readonly OpposingDirectionResolution commandDirections;
    private float aiLevel;
    private bool scriptControlsAi;
    private CpuCommandInput? scriptCpu;
    internal float AiLevel => RootCharacter.aiLevel;
    internal bool ScriptControlsAi => RootCharacter.scriptControlsAi;

    internal CpuCommandInput? SelectInputCpu(CpuCommandInput? defaultCpu)
    {
        if (!scriptControlsAi) return defaultCpu;
        if (aiLevel == 0) return null;
        // Once copied, this slot retains its held AI input even while temporarily human.
        var selected = scriptCpu ??= defaultCpu?.Copy() ?? new(aiLevel);
        selected.Level = aiLevel;
        return selected;
    }
    private Dictionary<string, float> characterMap;
    internal IReadOnlyDictionary<string, float> CharacterMap => characterMap;
    internal CnsValue ReadAiLevel(bool fractional)
    {
        if (assertions.HasFlag(MovementAssertion.NoAiLevel) || IsHelper && program.UsesMugen1Version) return new(0);
        float level = AiLevel;
        return fractional ? CnsValue.Float(level) : new((int)level);
    }

    internal void SetAiLevel(float level, bool fromScript = false)
    {
        var owner = RootCharacter;
        owner.aiLevel = level;
        owner.scriptControlsAi = fromScript;
        if (!fromScript) owner.scriptCpu = null;
        if (level == 0)
        {
            owner.ReleaseCommandCpu();
            if (owner.Roster is { } roster)
                foreach (var helper in roster.Helpers(owner, -1, matchZeroId: false))
                    helper.ReleaseCommandCpu();
        }
    }

    internal void AssertAbsoluteInput(InputBits input) => assertedInput |= input;

    internal float ReadCharacterMap(string key) => characterMap.GetValueOrDefault(key);
    internal float SetCharacterMap(string key, float value) => characterMap[key] = value;

    private void WriteControllerMap(string kind, string key, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters, "MapSet", scriptConsole: true) is not { } target) return;
        // Redirection selects the recipient. Evaluate the RHS once on the character running the controller.
        float value = parameters["value"](this).Single;
        bool add = kind.EndsWith("add", StringComparison.Ordinal);
        if (kind is "teammapset" or "teammapadd")
        {
            if (target.Roster is { } roster)
                foreach (var member in roster.TeamMapRecipients(target.TeamSide)) Write(member);
            else Write(target.RootCharacter);
        }
        else if (target.VariableOwner(kind) is { } owner) Write(owner);

        void Write(FighterStateMachine recipient) =>
            recipient.SetCharacterMap(key, add ? recipient.ReadCharacterMap(key) + value : value);
    }

    private FighterStateMachine? VariableOwner(string kind)
    {
        switch (kind)
        {
            case "parentmapset" or "parentmapadd" or "parentvarset" or "parentvaradd":
                return ReadAncestor(toParent: true);
            case "rootmapset" or "rootmapadd" or "rootvarset" or "rootvaradd":
                return ReadAncestor(toParent: false);
            default:
                return this;
        }
    }

    internal void Warn(string message) =>
        Console.WriteLine($"{GameTime}: WARNING: {HelperName ?? program.CharacterName} ({ScriptId}) in state {StateNumber}: {message}");

    // char.go Char.warn / sys.appendToConsole: the selected actor and the round's
    // simulation tick, not the script caller's GameTime or the process console.
    internal void AppendScriptWarning(string message) =>
        AppendConsoleLine?.Invoke(FormattableString.Invariant(
            $"{RoundTime}: WARNING: {HelperName ?? program.CharacterName} ({ScriptId}) in state {StateNumber}: {message}"));

    private void ResetCharacterMap(string[] exclusions)
    {
        // Original MapReset preserves every key containing an exclusion, including authored defaults.
        var restored = IsHelper ? new Dictionary<string, float>(StringComparer.Ordinal)
            : new Dictionary<string, float>(program.MapDefaults, StringComparer.Ordinal);
        foreach (string key in restored.Keys.Where(Excluded).ToArray()) restored.Remove(key);
        foreach (var pair in characterMap)
            if (Excluded(pair.Key)) restored[pair.Key] = pair.Value;
        characterMap = restored;

        bool Excluded(string key) => Array.Exists(exclusions, text => key.Contains(text, StringComparison.Ordinal));
    }

    internal void RestoreRoundPersistentState(FighterStateMachine previous)
    {
        Variables.RestoreForNextRound(previous.Variables, program.IntPersistIndex, program.FloatPersistIndex);
        spriteRemaps = previous.spriteRemaps?.Copy();
        moveListIndex = previous.moveListIndex;
        lastActiveOpponentId = previous.lastActiveOpponentId;
        TeamSide = previous.TeamSide;
        if (previous.scriptControlsAi)
        {
            scriptControlsAi = true;
            aiLevel = previous.aiLevel;
            scriptCpu = previous.scriptCpu?.Copy();
        }
        attackBaseOverride = previous.attackBaseOverride;
        defenseBaseOverride = previous.defenseBaseOverride;
        displayNameOverride = previous.displayNameOverride;
        lifebarNameOverride = previous.lifebarNameOverride;
        FinalDefense = DefenseBase / 100d;
    }
    internal void RestoreMatchRestartVariables(FighterStateMachine previous)
    {
        Variables.RestoreMatchRestartVariables(previous.Variables);
        characterMap = new(previous.characterMap, StringComparer.Ordinal);
    }

    internal SoundChannelFrame[] SoundChannels => sounds.Snapshot(playerSlot, ScriptId);
    internal SoundChannelFrame? SoundChannel(int channel) => sounds.Get(playerSlot, ScriptId, channel);
    internal int SoundPriority(int channel) => sounds.Priority(playerSlot, ScriptId, channel);
    internal int SoundPosition(int channel) => sounds.Position(playerSlot, ScriptId, channel);
    internal int SoundRemainingWraps(int channel) => sounds.RemainingWraps(playerSlot, ScriptId, channel);
    internal CombatRandom Random { get; private set; }
    private Dictionary<StateStatement, int> persistent = new(ReferenceEqualityComparer.Instance);
    private CnsValue[] stateLocals = [];
    private int activeFunctions;
    private MovementAssertion assertions;
    private int airJumpsTaken;
    internal int AirJumpCount => airJumpsTaken;
    internal RoundAssertions? MatchAssertions { private get; set; }
    internal bool GlobalNoKo => MatchAssertions?.Has(RoundAssertion.GlobalNoKo) ?? false;
    internal MatchDialogue? Dialogue { private get; set; }
    internal LifebarActionQueue? LifebarActions { private get; set; }
    internal bool HideLifebarActions => assertions.HasFlag(MovementAssertion.NoLifebarAction);
    internal bool HideCombo => assertions.HasFlag(MovementAssertion.NoComboDisplay);
    internal bool SuppressesAiButtonJam => assertions.HasFlag(MovementAssertion.NoAiButtonJam);
    internal bool IsCommandActive(string name) => Commands.IsActive(name, !assertions.HasFlag(MovementAssertion.NoAiCheat));
    internal bool HideLifeBar => assertions.HasFlag(MovementAssertion.NoLifeBarDisplay);
    internal bool HidePowerBar => assertions.HasFlag(MovementAssertion.NoPowerBarDisplay);
    internal bool HideFace => assertions.HasFlag(MovementAssertion.NoFaceDisplay);
    internal bool HideName => assertions.HasFlag(MovementAssertion.NoNameDisplay);
    internal bool Invisible => assertions.HasFlag(MovementAssertion.Invisible);
    internal bool DrawUnder => assertions.HasFlag(MovementAssertion.DrawUnder);
    internal bool HideShadow => assertions.HasFlag(MovementAssertion.NoShadow);
    internal bool PlayerPush { get; private set; }
    internal int PushPriority { get; private set; }
    internal int PushAffectTeam { get; private set; } = 1; // Enemies +1, both 0, friends -1.
    internal float GroundOffset { get; private set; }
    internal EnvironmentShake? Shake { private get; set; }
    internal Action<EnvironmentColorFrame>? SetEnvironmentColor { private get; set; }
    internal Action<ForceFeedbackRequest>? RequestFeedback { private get; set; }
    internal Action<CombatMusicCommand>? RequestMusic { private get; set; }
    internal Func<bool>? ReadMusicController { private get; set; }
    internal Func<FighterStateMachine, BackgroundMusicLookup?, string?, BackgroundMusicTrack>? ReadScriptMusic { private get; set; }
    private InputBits assertedInput;
    private Dictionary<InputBits, InputBits>? inputShift;
    private bool needsInitialization;
    private bool trackRequestedStateDefinition;
    private bool canEnterStateBeforeContinuation;
    private bool executingPositiveState;
    private bool continuedEntryPending;
    public FighterCommandBuffer Commands { get; private set; }
    internal AnalogAxes AnalogInput { get; set; }
    public int StateNumber { get; private set; }
    public int PreviousState { get; private set; }
    public int StateTime { get; private set; }
    public int RoundState { get; private set; }
    internal int RoundNumber { get; set; } = 1;
    internal int RoundsExisted { get; set; }
    internal Func<bool>? ReadMatchOver { private get; set; }
    internal bool MatchOver => ReadMatchOver?.Invoke() ?? false;
    internal Func<MatchWinStreaks>? ReadWinStreaks { private get; set; }
    internal int ConsecutiveWins => ReadWinStreaks?.Invoke().ForSide(TeamSide) ?? 0;
    internal MatchScore? Scores { private get; set; }
    internal float Score => Scores?.Current(TeamSide) ?? 0;
    internal float ScoreTotal => Scores?.Total(TeamSide) ?? 0;

    internal bool AddScore(float value)
    {
        if (assertions.HasFlag(MovementAssertion.NoScore)) return false;
        Scores?.Add(TeamSide, value);
        return true;
    }
    internal MatchModeContext ModeContext { get; set; } = MatchModeContext.Standalone;
    internal Func<RoundDecision>? ReadRoundDecision { private get; set; }
    internal RoundDecision RoundDecision => ReadRoundDecision?.Invoke() ?? default;
    internal Func<int>? ReadTimeTotal { private get; set; }
    internal int TimeTotal => ReadTimeTotal?.Invoke() ?? 0;
    internal Func<(int Remaining, int Elapsed)>? ReadRoundTimer { private get; set; }
    internal Action<int>? SetRoundTimer { private get; set; }
    internal int TimeRemaining => ReadRoundTimer?.Invoke().Remaining ?? -1;
    internal int TimeElapsed => ReadRoundTimer?.Invoke().Elapsed ?? 0;
    internal Func<int>? ReadKnockoutSlowTime { private get; set; }
    internal int KnockoutSlowTime => ReadKnockoutSlowTime?.Invoke() ?? 0;
    internal int GameTime { get; set; }
    internal Func<int>? ReadFightTime { private get; set; }
    internal int FightTime => ReadFightTime?.Invoke() ?? GameTime;
    internal int LogicTicksPerSecond => DebugMode.LogicRate;
    internal Func<int>? ReadLastPlayerId { private get; set; }
    internal int LastPlayerId => ReadLastPlayerId?.Invoke() ?? ScriptId;
    internal Func<int>? ReadSynchronizedHostSlot { private get; set; }
    internal bool IsSynchronizedHost => ReadSynchronizedHostSlot?.Invoke() == PlayerNumber;
    internal string MatchRestartDefinition => program.DefinitionPath;
    internal Action<ScriptCheckpointRequest>? RequestScriptCheckpoint { private get; set; }
    internal Action<string>? StartStoryboard { private get; set; }
    internal Action<string>? AppendConsoleLine { private get; set; }
    internal Action<MatchRestartRequest>? RequestMatchRestart { private get; set; }
    internal Func<ScriptDebugMode>? ReadDebugMode { private get; set; }
    internal ScriptDebugMode DebugMode => ReadDebugMode?.Invoke() ?? ScriptDebugMode.Standalone;
    internal Func<int>? ReadRoundTime { private get; set; }
    internal int RoundTime => ReadRoundTime?.Invoke() ?? 0;
    internal bool FirstAttack => MatchAssertions?.FirstAttack(TeamSide, PlayerNumber) ?? false;
    public int Facing { get; private set; } = 1;
    private CombatVector matchPosition;
    internal CombatVector MatchPosition
    {
        get => matchPosition;
        set
        {
            if (value.X != matchPosition.X || value.Z != matchPosition.Z) Roster?.InvalidateP2(this);
            matchPosition = value;
        }
    }
    // Native collision push updates position before calling setPosX/Z with the same value.
    internal void SetPushPosition(CombatVector value) => matchPosition = value;
    internal (float Left, float Right)? PushWidth { get; private set; }
    internal (float Top, float Bottom)? PushHeight { get; private set; }
    private bool bodyWidthWritten, bodyHeightWritten;
    internal WidthOffsets EdgeWidth { get; private set; }
    private bool edgeWidthWritten;
    internal bool ScreenBound { get; private set; } = true;
    internal bool StageBound { get; private set; } = true;
    internal bool TracksCameraX { get; private set; } = true;
    internal bool TracksCameraY { get; private set; } = true;
    internal float? ScriptedCameraY { get; private set; }
    internal bool PositionFrozen { get; private set; }
    private float cameraCenterX;
    internal float CameraCenterX
    {
        get => ScriptCamera?.ScriptCenterOverride is { } x ? x / LocalScale : cameraCenterX;
        set => cameraCenterX = value;
    }
    internal Func<float>? ReadCameraZoom { private get; set; }
    internal float CameraZoom => ReadCameraZoom?.Invoke() ?? 1;
    internal Func<bool>? ShouldFaceOpponent { get; set; }
    internal bool StageAutoTurn { get; set; }
    internal MatchStage? ScriptStage => ScriptCamera?.Stage;
    internal HorizontalMatchCamera? ScriptCamera { get; set; }
    internal StageBackgroundState? ScriptBackgrounds { get; set; }

    internal int ReadStageDistance(int value, int stageWidth) => (int)ReadStageCoordinate(value, stageWidth);
    internal float ReadStageCoordinate(float value, int stageWidth) => value * (gameWidth / stageWidth) / LocalScale;
    internal string NameLowercase => program.NameLowercase;
    internal string DisplayNameLowercase => program.DisplayNameLowercase;
    internal string AuthorLowercase => program.AuthorLowercase;
    internal bool NoTurnTarget => assertions.HasFlag(MovementAssertion.NoTurnTarget);
    internal bool SizePushOnly => assertions.HasFlag(MovementAssertion.SizePushOnly);
    internal bool NoCornerPush => assertions.HasFlag(MovementAssertion.NoCornerPush);
    internal FighterTransparency? Transparency { get; private set; }
    internal bool UsesIkemenStateRules => stateOwner.program.UsesIkemenVersion;
    internal bool UsesMugen11StateRules => !UsesIkemenStateRules && stateOwner.program.Mugenversion11;
    internal (int Major, int Minor) MugenVersion => program.MugenVersion;
    internal (int Major, int Minor, int Patch) IkemenVersion => program.IkemenVersion;
    internal bool UsesLegacyExponentBits => ExecutingStateOwner.program.RoundsOpponentDistance;
    internal bool IsAsserted(MovementAssertion character, RoundAssertion round) =>
        (assertions & character) != 0 || MatchAssertions?.Has(round) == true;

    private const MovementAssertion RunOrderFlags = MovementAssertion.RunFirst | MovementAssertion.RunLast;
    internal int RunOrder { get; private set; } = -1;
    // Matching priority requests cancel, and the ordinary tie break is always instance ID.
    internal int RunPriority => (assertions & RunOrderFlags) switch
    {
        MovementAssertion.RunFirst => 100, MovementAssertion.RunLast => -100,
        _ => MoveType == 'A' ? 5 : (IsRootCharacter ? 3 : 1) + (MoveType == 'I' ? 1 : 0),
    };

    internal void SetRunOrder(int order)
    {
        RunOrder = order;
        assertions &= ~RunOrderFlags;
    }

    internal bool AnimatesInHitPause => assertions.HasFlag(MovementAssertion.AnimateHitPause);
    private bool standby;
    internal bool Standby
    {
        get => standby;
        private set
        {
            standby = value;
            if (IsPlayerType) Roster?.InvalidateP2(this);
        }
    }
    private bool controlEnabled;
    public bool Control { get => controlEnabled && !Standby && !Dizzy && !GuardBroken; private set => controlEnabled = value; }
    public char StateType { get; private set; } = 'S';
    public char MoveType { get; private set; } = 'I';
    internal char PreviousStateType { get; private set; }
    internal char PreviousMoveType { get; private set; }
    private bool preserveMoveTypeHistoryOnInit;

    private void ChangeStateType(char type)
    {
        PreviousStateType = StateType;
        StateType = type;
    }

    private void ChangeMoveType(char type)
    {
        PreviousMoveType = MoveType;
        MoveType = type;
    }
    public char Physics { get; private set; } = 'N';
    public float VelocityX { get; private set; }
    public float VelocityY { get; private set; }
    public float VelocityZ { get; private set; }
    public int ActionNumber { get; private set; }
    internal int PreviousActionNumber { get; private set; }
    private bool animationUsesFightFx;
    internal int AnimationPlayerNumber => animationUsesFightFx ? 0 : animationOwner.PlayerNumber;
    internal int SpritePlayerNumber => animationUsesFightFx ? 0 : spriteOwner.PlayerNumber;
    public int SpritePriority { get; private set; }
    public int SpriteLayer { get; private set; }
    internal int? CharacterId { private get; set; }
    internal int ScriptId => CharacterId ?? -1;
    public AirCursor? Animation { get; private set; }
    private (int Action, AirFrameSample Frame, FighterStateMachine AnimationOwner, FighterStateMachine SpriteOwner, bool FightFx)? pausedDrawing;
    private AirFrameSample? AuthoredPresentation => pausedDrawing?.Frame ?? Animation?.Presented;
    internal AirFrameSample? PresentedAnimation => SpriteNumberRemaps.Apply(spriteRemaps, AuthoredPresentation);
    internal int? PausedDrawAction => pausedDrawing?.Action;
    internal float AnimationLocalScale => animationUsesFightFx ? HomeLocalScale : animationOwner.HomeLocalScale;
    internal bool PresentedFightFx => pausedDrawing?.FightFx ?? animationUsesFightFx;
    internal float? PresentedFightFxScale => PresentedFightFx && fightVisuals is { } fx
        ? fx.Scale * program.LocalCoordRatio * HomeLocalScale : null;
    internal FighterStateMachine PresentedAnimationOwner => pausedDrawing?.AnimationOwner ?? animationOwner;
    internal FighterStateMachine PresentedSpriteOwner => pausedDrawing?.SpriteOwner ?? spriteOwner;

    internal FighterDrawScale? PresentedAirOffsetScale
    {
        get
        {
            // cueDraw computes the AIR offset fix from the current AIR slot even
            // when hit pause still draws the previous animation's sprite.
            if (animationUsesFightFx) return null;
            var owner = animationOwner.RootCharacter;
            if (owner.PlayerNumber == PlayerNumber) return null;
            var home = RootCharacter;
            float ratio = owner.HomeLocalScale / home.HomeLocalScale;
            return new(ratio * owner.AuthoredSize.ScaleX / home.AuthoredSize.ScaleX,
                ratio * owner.AuthoredSize.ScaleY / home.AuthoredSize.ScaleY);
        }
    }
    public FighterPaletteEffect? PaletteEffect => paletteEffect.Presented;

    /// <summary>Optional debugging observer. Receives only the group that actually fired.</summary>
    public event Action<StateExecution>? ControllerExecuted;

    internal FighterStateMachine(FighterStateProgram program, int initialState, CombatRandom random,
        MatchSoundChannels? sounds = null, int slot = 1,
        OpposingDirectionResolution opposingDirections = OpposingDirectionResolution.Neutral,
        float aiLevel = 0, IReadOnlyDictionary<string, float>? previousMap = null, float gameLocalScale = 1,
        int? matchLifeMax = null, float? gameWidth = null, int? teamSide = null)
    {
        this.program = program;
        this.gameWidth = gameWidth ?? program.LocalCoordinateWidth;
        this.sounds = sounds ?? new(32);
        playerSlot = slot;
        TeamSide = teamSide ?? ((slot - 1) % 2 + 1);
        this.aiLevel = aiLevel;
        HomeLocalScale = gameLocalScale;
        FinalDefense = program.BaseDefense / 100d;
        DizzyPoints = program.DizzyPointsMax;
        GuardPoints = program.GuardPointsMax;
        stateOwner = animationOwner = spriteOwner = this;
        GuardDistance = DefaultGuardDistance;
        FallVelocity = DefaultFallVelocity();
        HitAcceleration = new(0, DefaultHitGravity, 0);
        LifeMax = matchLifeMax ?? Math.Max(1, program.BaseLife);
        RestoreFullLife();
        characterMap = new(previousMap ?? program.MapDefaults, StringComparer.Ordinal);
        Random = random;
        commandDirections = opposingDirections;
        Commands = program.Commands.CreatePlayer(opposingDirections);
        Animation = program.Actions.Find(0)?.CreateCursor();
        RequestState(initialState);
    }

    /// <summary>Char.actionPrepare. Call after updating both players' commands and before their state programs.</summary>
    public void Prepare(int roundState, int facing)
    {
        if (facing is not (1 or -1)) throw new ArgumentOutOfRangeException(nameof(facing));
        Facing = facing;
        RoundState = roundState;
        explodOwnerHitPaused = false;
        ScriptedCameraY = null;
        PreparePause();
        DropRecoveredHitTargets();
        if (UnhittableTime > 0) UnhittableTime--;
        if (PausedByController) return;
        ShadowStyle = ReflectionStyle = null;
        spriteTransform = DefaultSpriteTransform;
        // Prepare clears the multiplier. The applied scale stays until TransformClsn or a new animation.
        collisionScaleMultiplier = (1, 1);
        CollisionAngle = 0;
        ClearBoxOverrides();
        // Go actionPrepare runs with minus == 3: stWgi reads the body, even in a borrowed state.
        // WinMUGEN keeps Offset, AngleDraw and Trans through hit pause.
        if (HitPauseTime == 0 || program.UsesIkemenVersion || program.UsesMugen1Version)
        {
            RuntimeOffset = default;
            ResetAngleDraw();
            Transparency = null;
        }
        // Command sampling consumes last tick's assertions before state execution can set them again.
        assertedInput = InputBits.None;
        inputShift?.Clear();
        var previousAssertions = assertions;
        assertions &= ~MovementAssertion.AnimateHitPause;
        if (HitPauseTime == 0)
        {
            assertions = MovementAssertion.None;
            TickHitFilters();
            TickHitOverrides();
            TickCharacterShader();
            bodyWidthWritten = bodyHeightWritten = false;
            edgeWidthWritten = false;
            bodyDepthWritten = edgeDepthWritten = false;
            // Defeated teammates at rest retain stage bounds but leave the camera bounds.
            ScreenBound = TracksCameraX = IsPlayerType && (Alive || StateNumber != 5150 || PartnerCount == 0);
            TracksCameraY = TracksCameraX && TeamSide != 0;
            StageBound = true;
            // A knocked-out team member remains in the scene but no longer pushes by default.
            PlayerPush = IsPlayerType && roundState is > 0 and < 4 && (Alive || PartnerCount == 0);
            PushPriority = 0;
            PushAffectTeam = 1;
            PositionFrozen = false;
        }
        else if (program.UsesIkemenVersion || program.UsesMugen1Version)
        {
            // Modern characters reassert their own flags on each unpaused actionPrepare,
            // including hitpause. Run order is consumed separately by CharList.updateRunOrder.
            assertions &= RunOrderFlags;
        }
        if (StateType != 'A') airJumpsTaken = 0;
        if ((IsHelper && (!HasHelperInputControl || RootCharacter.AiLevel > 0)) ||
            (previousAssertions & MovementAssertion.NoHardcodedKeys) != 0) return;
        bool forward = Commands.InputTime("F") > 0;
        bool backward = Commands.InputTime("B") > 0;
        if (Control && Guarding && InGuardDistance && !InGuardState && StateType != 'L' && backward)
            RequestState(120);
        else if (Control && StateType == 'S')
        {
            if (!previousAssertions.HasFlag(MovementAssertion.NoJump) && Commands.InputTime("U") > 0)
            {
                if (StateNumber != 40) RequestState(40);
            }
            else if (!previousAssertions.HasFlag(MovementAssertion.NoCrouch) && Commands.InputTime("D") > 0)
            {
                if (StateNumber != 10)
                {
                    if (StateNumber != 100) VelocityX = 0;
                    RequestState(10);
                }
            }
            else if ((previousAssertions & MovementAssertion.NoWalk) == 0 && StateNumber != 20 &&
                     forward != ((!InGuardDistance || previousAssertions.HasFlag(MovementAssertion.NoStandGuard)) && backward))
                RequestState(20);
        }
        else if (Control && StateType == 'A' && !previousAssertions.HasFlag(MovementAssertion.NoAirJump) &&
                 Commands.InputTime("U") == 1 && (StateNumber != 45 || StateTime > 0) &&
                 airJumpsTaken < AuthoredAirJumpLimit &&
                 MatchPosition.Y <= -program.Constants["movement.airjump.height"])
        {
            airJumpsTaken++;
            RequestState(45);
        }
        else if (Control && StateType == 'C' && !previousAssertions.HasFlag(MovementAssertion.NoStand) &&
                 Commands.InputTime("D") <= 0 && StateNumber != 12)
            RequestState(12);
        if ((previousAssertions & MovementAssertion.NoBrake) == 0 && StateNumber == 20 && forward == backward)
            RequestState(0);
    }

    public void RunControllers()
    {
        for (int negative = -4; negative <= (PausedByController ? -4 : -1); negative++)
        {
            if (DestroyRequested) return;
            bool ownsState = stateOwner == this || IsHelper && stateOwner.PlayerNumber == PlayerNumber;
            if ((!IsHelper || RunsHelperNegativeState(negative)) && (negative is -4 or -2 || ownsState) &&
                program.States.TryGetValue(negative, out var script))
                Run(script, this, homeStatePhase: negative is -4 or -2);
        }

        if (!PausedByController && !DestroyRequested) RunCurrentState();
    }

    internal void RunPostStateControllers()
    {
        if (DestroyRequested) return;
        bool changed = program.States.TryGetValue(FighterStateProgram.PostStateNumber, out var script) &&
            Run(script, this, homeStatePhase: true);
        if (!PausedByController && (changed || continuedEntryPending && needsInitialization)) RunCurrentState();
    }

    private void RunCurrentState(bool inlineEntry = false)
    {
        // Char.changeStateEx runs a new positive state's controllers in this tick.
        for (int changes = 0; ; changes++)
        {
            bool initialize = needsInitialization && HitPauseTime == 0;
            stateOwner.program.States.TryGetValue(StateNumber, out var script);
            if (initialize)
            {
                continuedEntryPending = false;
                if (executingStateOwner is not null) consoleStringProgram = stateOwner.program;
                activeExplods.RemoveAll(effect => effect.RemoveOnChangeState);
                if (script is not null) Initialize(script);
                else
                {
                    // A missing StateDef installs a blank state and has no packets.
                    needsInitialization = trackRequestedStateDefinition = false;
                }
                sounds.Stop(playerSlot, ScriptId, -1, SoundStopTrigger.StateEntry);
            }
            if (script is null) return;
            bool previousImmediateEntry = canEnterStateBeforeContinuation;
            bool previousPositive = executingPositiveState;
            canEnterStateBeforeContinuation = changes == 0 && !inlineEntry;
            executingPositiveState = true;
            bool transitioned;
            try { transitioned = Run(script, stateOwner, canChangeState: changes < MaximumLoopIterations); }
            finally
            {
                canEnterStateBeforeContinuation = previousImmediateEntry;
                executingPositiveState = previousPositive;
            }
            if (!transitioned || !needsInitialization) return;
        }
    }

    /// <summary>Commit state time and the AIR cursor after the tick's motion and controllers.</summary>
    public void FinishTick()
    {
        ClearContactFrameFlags();
        UpdateDefense();
        if (!PausedByController)
        {
            StepPaletteEffect();
            if (HitPauseTime == 0) FinishStateTick();
            if (HitPauseTime == 0 || AnimatesInHitPause) TickAnimation(acted: HitPauseTime == 0);
            AdvanceDustSpacing();
            StepHitPauseTimer();
        }
        AdvanceExplods(unchecked(GameTime + 1));
        GameTime = unchecked(GameTime + 1);
    }

    internal void FinishStateTick()
    {
        StateTime++;
        if (contactTime > 0) contactTime++;
    }
    internal void TickAnimation(bool acted)
    {
        pausedDrawing = null;
        if (!assertions.HasFlag(MovementAssertion.AnimFreeze)) Animation?.Advance();
        else if (acted) Animation?.RefreshPresentation();
        else return;
        SampleDrawSprite();
    }
    internal void StepPaletteEffect()
    {
        if (ownsPalette) paletteEffect.Step();
    }

    public void Step(InputBits input, int facing, int roundState)
    {
        sounds.BeginTick(sounds.Tick + 1);
        SampleCommands(input, facing, BufferDuringHitPause);
        Prepare(roundState, facing);
        RunControllers();
        RunPostStateControllers();
        FinishControllerBounds();
        FinishTick();
        if (!PausedByController)
        {
            ResetGroundOffset();
            AdvanceProjectileContactTime();
        }
    }

    internal void SampleCommands(InputBits input, int facing, bool hitPauseBuffer = false, bool pauseEndBuffer = false)
    {
        // commandUpdate consumes the previous logic tick's NoInput before actionPrepare resets the flag.
        if (SuppressesInput)
        {
            ResetCommandBanks();
            return;
        }
        InputBits resolved = ApplyInputShift(input | assertedInput);
        // stWgi() is the current state author, not the input owner or the command
        // definition. All of the subject's foreign banks share this decision.
        bool winMugen = !stateOwner.program.UsesIkemenVersion && !stateOwner.program.UsesMugen1Version;
        Commands.Step(resolved, facing, hitPauseBuffer, pauseEndBuffer, winMugen);
        if (foreignCommandBanks is null) return;
        foreach (var bank in foreignCommandBanks.Values)
        {
            // The CPU selects one ordinal against the root's current state owner. Every
            // command table interprets that same ordinal against its own definitions.
            var cpu = RootCharacter.Commands;
            if (cpu.IsCpuControlled) bank.SetCpuCommand(cpu.CpuCommandIndex);
            else bank.ReleaseCpuControl();
            bank.Step(resolved, facing, hitPauseBuffer, pauseEndBuffer, winMugen);
        }
    }

    private InputBits ApplyInputShift(InputBits input)
    {
        if (inputShift is null) return input;
        InputBits remaining = input, shifted = InputBits.None;
        foreach (var (source, destination) in inputShift)
        {
            if ((input & source) == 0) continue;
            remaining &= ~source;
            shifted |= destination;
        }
        return remaining | shifted;
    }

    internal void ResetRoundMovement() => (VelocityX, VelocityY, VelocityZ) = (0, 0, 0);

    internal void SetFacing(int direction)
    {
        if (direction == 0 || (direction < 0) == (Facing < 0)) return;
        Facing = -Facing;
        VelocityX = -VelocityX;
    }

    internal bool AllowsPostRoundInput => assertions.HasFlag(MovementAssertion.PostRoundInput);
    internal bool SuppressesInput => assertions.HasFlag(MovementAssertion.NoInput);

    internal void TurnBeforeCommands(int roundState = 2)
    {
        if ((Control || roundState > 2) && (StateNumber is 0 or 11 or 20 || StateNumber == 52 &&
            (Animation?.State.AnimTime == 0 || program.UsesIkemenVersion)))
            AutoTurn();
    }

    private void AutoTurn()
    {
        if (!StageAutoTurn || ScriptStage?.AutoTurn == false || assertions.HasFlag(MovementAssertion.NoAutoTurn) ||
            ShouldFaceOpponent?.Invoke() != true) return;
        if (StateType == 'S' && ActionNumber != 5) SetAction(5);
        if (StateType == 'C' && ActionNumber != 6) SetAction(6);
        SetFacing(-Facing);
    }

    // Called after gravity and movement, before committing state time (Char.actionRun).
    internal void LandOnFlatGround()
    {
        if (Physics != 'A' || VelocityY <= 0 || MatchPosition.Y - GroundOffset < 0 || StateNumber == 105) return;
        RequestState(52);
        RunCurrentState();
    }

    // Char.actionRun clears this after movement, even during hit pause. A full pause retains it.
    internal void ResetGroundOffset() => GroundOffset = 0;

    internal void ResetSkippedIntro()
    {
        ClearRoundAttackEffects();
        Control = false;
        RequestState(0);
    }

    internal void ClearRoundAttackEffects()
    {
        targets.Clear();
        activeExplods.Clear();
        Explods = [];
        Projectiles.Clear();
    }

    internal bool KeepsIntroState => assertions.HasFlag(MovementAssertion.NoIntroReset);

    internal void EnableRoundControl()
    {
        Control = true;
        if (StateNumber != 0 && !KeepsIntroState) RequestState(0);
    }

    internal void FinishControllerBounds()
    {
        // Go's Explod reads the owner's acttmp from actionRun, not the
        // remaining hitpause after this tick's collision and countdown.
        explodOwnerHitPaused = HitPauseTime > 0;
        // Edge distance triggers can read last tick's width until this tick writes a new width.
        if (HitPauseTime == 0 && !edgeWidthWritten) EdgeWidth = default;
        if (HitPauseTime == 0 && !bodyWidthWritten) PushWidth = null;
        if (HitPauseTime == 0 && !bodyHeightWritten) PushHeight = null;
        if (HitPauseTime == 0 && !bodyDepthWritten) bodyDepthOffset = default;
        if (HitPauseTime == 0 && !edgeDepthWritten) EdgeDepth = default;
    }

    private void ApplyWidth(CollisionExtentDefinition definition, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        float ratio = HomeLocalScale / target.HomeLocalScale;
        if (definition.Both is { } both)
        {
            var amount = Read(both);
            SetBodyWidth(amount);
            target.EdgeWidth = amount;
            target.edgeWidthWritten = true;
            return;
        }
        if (definition.Edge is { } edge)
        {
            target.EdgeWidth = Read(edge);
            target.edgeWidthWritten = true;
        }
        if (definition.Player is { } player) SetBodyWidth(Read(player));

        WidthOffsets Read(CnsExpression[] values) =>
            new(values[0](this).Single * ratio, values.Length > 1 ? values[1](this).Single * ratio : 0);

        void SetBodyWidth(WidthOffsets amount)
        {
            var box = target.AuthoredSize.AuthoredBox(target.StateType);
            float scale = target.HomeLocalScale / target.LocalScale;
            float left = box.Left * scale - amount.Back, right = box.Right * scale + amount.Front;
            target.PushWidth = (Math.Min(left, right), Math.Max(left, right));
            target.bodyWidthWritten = true;
        }
    }

    private void ApplyHeight(CnsExpression[] values, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        float redirectScale = HomeLocalScale / target.HomeLocalScale;
        float topOffset = values[0](this).Single * redirectScale;
        float bottomOffset = values.Length > 1 ? values[1](this).Single * redirectScale : 0;
        var box = target.AuthoredSize.AuthoredBox(target.StateType);
        float scale = target.HomeLocalScale / target.LocalScale;
        float top = box.Top * scale - topOffset, bottom = box.Bottom * scale + bottomOffset;
        target.PushHeight = (Math.Min(top, bottom), Math.Max(top, bottom));
        target.bodyHeightWritten = true;
    }

    internal void ApplyMovementPhysics(float standing, float crouching, float gravity, float originScale)
    {
        switch (Physics)
        {
            case 'S':
                standing = GetMovementFriction(crouching: false, standing);
                VelocityX *= standing;
                VelocityZ *= standing;
                if (Math.Abs(VelocityX) < 1f / originScale) VelocityX = 0;
                if (Math.Abs(VelocityZ) < 1f / originScale) VelocityZ = 0;
                break;
            case 'C':
                crouching = GetMovementFriction(crouching: true, crouching);
                VelocityX *= crouching;
                VelocityZ *= crouching;
                break;
            case 'A':
                VelocityY += gravity;
                break;
        }
    }

    private void RequestState(int number, FighterStateMachine? owner = null, bool trackDefinitionPackets = false)
    {
        owner ??= this;
        if (stateOwner != owner)
        {
            float ratio = LocalScale / owner.HomeLocalScale;
            stateOwner = owner;
            if (ratio != 1) RescaleState(ratio);
        }
        PreviousState = StateNumber;
        StateNumber = Math.Max(0, number);
        StateTime = 0;
        persistent.Clear();
        needsInitialization = true;
        trackRequestedStateDefinition = trackDefinitionPackets;
    }

    private bool executionDisabled;
    // Shared SCF_disabled flag. Both a debug player toggle and the post-match
    // screen affect targeting, actor execution, input and rendering.
    internal bool ExecutionDisabled
    {
        get => executionDisabled;
        set
        {
            executionDisabled = value;
            if (IsPlayerType) Roster?.InvalidateP2(this);
        }
    }

    internal bool TryEnterPresentationState(int number)
    {
        if (!program.States.ContainsKey(number)) return false;
        RequestState(number);
        return true;
    }

    internal void RequestTargetState(int number, FighterStateMachine owner)
    {
        RequestState(number, owner);
        Control = false;
    }

    private void RescaleState(float ratio)
    {
        MatchPosition = Scale(MatchPosition, ratio);
        RescaleTargetBinding(ratio);
        HitVelocity = Scale(HitVelocity, ratio);
        // As in Char.stateChange1, rescale the applied motion, not GetHitVar's
        // historical velocity alternatives or the already-computed KO delta.
        (VelocityX, VelocityY, VelocityZ) = (VelocityX * ratio, VelocityY * ratio, VelocityZ * ratio);
        HitAcceleration = Scale(HitAcceleration, ratio);
        FallVelocity = Scale(FallVelocity, ratio);
        (cameraCenterX, CameraLeftX) = (cameraCenterX * ratio, CameraLeftX * ratio);
        if (PushWidth is { } width) PushWidth = (width.Left * ratio, width.Right * ratio);
        if (PushHeight is { } height) PushHeight = (height.Top * ratio, height.Bottom * ratio);
        EdgeWidth = new(EdgeWidth.Front * ratio, EdgeWidth.Back * ratio);
        bodyDepthOffset = bodyDepthOffset.Scale(ratio);
        EdgeDepth = EdgeDepth.Scale(ratio);
    }

    private static CombatVector Scale(CombatVector vector, float ratio) =>
        new(vector.X * ratio, vector.Y * ratio, vector.Z * ratio);

    internal MatchFighterArt? HomeArt { get; set; }

    private void SetAction(int number, FighterStateMachine? airOwner = null, FighterStateMachine? sffOwner = null,
        bool fightFx = false)
    {
        if (number < 0 && number != -2) number = 0;
        airOwner ??= this;
        sffOwner ??= RootCharacter;
        var actions = fightFx ? fightVisuals?.Actions : airOwner.program.Actions;
        var action = number == -2 ? null : actions?.Find(number);
        if (number != -2 && action is null) return;
        PreviousActionNumber = ActionNumber;
        ActionNumber = number;
        animationUsesFightFx = fightFx;
        animationOwner = airOwner;
        spriteOwner = sffOwner;
        if (!fightFx && action is not null && ownsPalette && sffOwner.PlayerNumber != PlayerNumber)
            sffOwner.SelectBorrowedSpritePalette();
        Animation = action?.CreateCursor();
        sampledSprite = null;
        AppliedCollisionScale = collisionScaleMultiplier;
        pausedDrawing = null;
    }

    internal bool HasOwnAnimation(int number) => program.Actions.Find(number) is not null;

    internal bool HasCurrentTableAnimation(int number) =>
        (Roster is { } roster ? roster.Player(AnimationPlayerNumber) ?? this : animationOwner).HasOwnAnimation(number);

    private void ChangeAnimation(StateController controller, bool borrowed)
    {
        var parameters = controller.Parameters;
        // The redirect pre-scan stops at an explicit scalar. Otherwise it reaches
        // the last packet, containing both the library prefix and animation number.
        VisitScriptArgumentGroup(parameters.ContainsKey("redirectid") ? 1 : 2);
        if (ResolveControllerTarget(parameters, borrowed ? "ChangeAnim2" : "ChangeAnim", scriptConsole: true) is not { } target) return;

        int Number(string key, bool evaluate = true)
        {
            if (!parameters.TryGetValue(key, out var value)) return 0;
            VisitScriptArgumentGroup(1);
            return evaluate ? value(this).Integer : 0;
        }

        // ChangeAnim2 reaches these groups but ignores both expressions.
        int airSlot = Number("animplayerno", evaluate: !borrowed);
        int spriteSlot = Number("spriteplayerno", evaluate: !borrowed);
        FighterStateMachine? legacyOwner = null;
        if (parameters.TryGetValue("readplayerid", out var readPlayer))
        {
            VisitScriptArgumentGroup(1);
            legacyOwner = FindCharacterById(readPlayer(this).Integer)?.RootCharacter;
            if (legacyOwner is null) return;
        }

        var airOwner = target.ResolveAnimationSlot(airSlot);
        var sffOwner = target.ResolveAnimationSlot(spriteSlot);
        if (borrowed)
            airOwner = legacyOwner ?? target.stateOwner.RootCharacter;
        else if (airSlot <= 0 && spriteSlot <= 0 && legacyOwner is not null)
            airOwner = sffOwner = legacyOwner;
        bool hasElement = parameters.ContainsKey("elem") || parameters.ContainsKey("elemtime");
        int element = Number("elem"), elapsed = Number("elemtime");
        VisitScriptArgumentGroup(2);
        target.ApplyAnimationChange(parameters["value"](this).Integer, airOwner, sffOwner,
            controller.UsesFightFxAnimation, hasElement, element, elapsed);
    }

    private FighterStateMachine ResolveAnimationSlot(int slot)
    {
        if (slot <= 0 || slot == PlayerNumber) return RootCharacter;
        if (Roster is { } roster) return roster.Player(slot) ?? RootCharacter;
        return Opponent is { } other && other.PlayerNumber == slot ? other.RootCharacter : RootCharacter;
    }

    private FighterStateMachine? FindCharacterById(int id)
    {
        if (Roster is { } roster) return roster.PlayerById(id);
        if (CharacterId == id) return this;
        return Opponent?.CharacterId == id ? Opponent : null;
    }

    private void ApplyAnimationChange(int number, FighterStateMachine airOwner, FighterStateMachine sffOwner,
        bool fightFx, bool hasElement, int element, int elapsed)
    {
        var before = Animation;
        int previousAction = PausedDrawAction ?? ActionNumber;
        var previousFrame = AuthoredPresentation;
        var previousAirOwner = PresentedAnimationOwner;
        var previousSpriteOwner = PresentedSpriteOwner;
        bool previousFightFx = PresentedFightFx;
        SetAction(number, airOwner, sffOwner, fightFx);
        if (hasElement)
        {
            Animation?.SetElement(element, elapsed);
            SampleDrawSprite();
            pausedDrawing = null;
        }
        else if (HitPauseTime > 0 && ActionNumber >= 0 && before != Animation &&
                 previousFrame is { Element: not null } frame)
        {
            // The new AIR has no drawn element until the next active animation tick.
            pausedDrawing = (previousAction, frame, previousAirOwner, previousSpriteOwner, previousFightFx);
        }
    }

    private void Initialize(StateDefinition script)
    {
        needsInitialization = false;
        bool trackPackets = trackRequestedStateDefinition;
        trackRequestedStateDefinition = false;
        void Visit(int width) { if (trackPackets) VisitScriptArgumentGroup(width); }

        if (script.Type != 'U') ChangeStateType(script.Type);
        if (script.Move != 'U')
        {
            if (preserveMoveTypeHistoryOnInit) MoveType = script.Move;
            else ChangeMoveType(script.Move);
        }
        // Go clears the one-shot latch even when the new StateDef inherits MoveType.
        preserveMoveTypeHistoryOnInit = false;
        if (script.Physics != 'U') Physics = script.Physics;
        // Go emits one scalar packet for each persistence flag even when omitted.
        Visit(1);
        if (script.HitCountPersist?.Invoke(this).Boolean != true) ClearHitCount();
        Visit(1);
        if (script.MoveHitPersist?.Invoke(this).Boolean != true) ClearMoveHit();
        Visit(1);
        if (script.HitDefPersist?.Invoke(this).Boolean != true)
        {
            ActiveHit = null;
            GuardDistance = DefaultGuardDistance;
        }
        if (script.SpritePriority is { } priority)
        {
            Visit(1);
            (SpritePriority, SpriteLayer) = (priority(this).Integer, 0);
        }
        if (script.FaceP2 is not null) Visit(1);
        if (script.FaceP2?.Invoke(this).Boolean == true && !assertions.HasFlag(MovementAssertion.NoFaceP2)
            && ShouldFaceOpponent?.Invoke() == true)
            SetFacing(-Facing);
        if (script.JuggleCost is { } cost)
        {
            Visit(1);
            juggleCost = cost(this).Integer;
        }
        if (script.Velocity.Length > 0) Visit(script.Velocity.Length);
        if (script.Velocity.Length > 0) VelocityX = script.Velocity[0](this).Single;
        if (script.Velocity.Length > 1) VelocityY = script.Velocity[1](this).Single;
        if (script.Velocity.Length > 2) VelocityZ = script.Velocity[2](this).Single;
        if (script.Animation is { } animation)
        {
            Visit(2); // Library prefix and action.
            int number = animation(this).Integer;
            if (number != -1) SetAction(number);
        }
        if (script.Control is not null) Visit(1);
        if (script.Control is { } ctrl) Control = ctrl(this).Boolean;
        if (script.PowerAdd is not null) Visit(1);
        if (script.PowerAdd is { } addedPower) AddPower(addedPower(this).Integer);
    }

    private bool Matches(Condition[] conditions)
    {
        foreach (var test in conditions)
            if (!test.Evaluate(this).Boolean) return false;
        return true;
    }

    private bool Run(StateDefinition state, FighterStateMachine owner, bool canChangeState = true,
        bool homeStatePhase = false)
    {
        var previousOwner = executingStateOwner;
        var previousLocals = stateLocals;
        bool previousHomePhase = inHomeStatePhase;
        executingStateOwner = owner;
        consoleStringProgram = owner.program;
        inHomeStatePhase = homeStatePhase;
        if (state.LocalCount > 0) stateLocals = new CnsValue[state.LocalCount];
        try { return RunStatements(state.Statements, canChangeState) == StatementFlow.ChangeState; }
        finally
        {
            stateLocals = previousLocals;
            executingStateOwner = previousOwner;
            if (previousOwner is null) consoleStringProgram = null;
            inHomeStatePhase = previousHomePhase;
        }
    }

    internal CnsValue ReadStateLocal(int slot) => stateLocals[slot];

    private enum StatementFlow { Next, ChangeState, Break, Continue }
    private const int MaximumLoopIterations = 2500;

    private StatementFlow RunStatements(List<StateStatement> statements, bool canChangeState, bool ignoreHitPause = false)
    {
        foreach (var statement in statements)
        {
            if (HitPauseTime > 0 && !ignoreHitPause && !StateBranch.RunsInHitPause(statement)) continue;
            switch (statement)
            {
                case StateController controller:
                    if (RunController(controller, canChangeState)) return StatementFlow.ChangeState;
                    break;
                case StateBranch branch:
                    var flow = RunBranch(branch, canChangeState, ignoreHitPause || branch.IgnoreHitPause);
                    if (flow != StatementFlow.Next) return flow;
                    break;
                case StateExpressionStatement expression:
                    expression.Value(this);
                    break;
                case StateLocalAssignment assignment:
                    var value = assignment.Value(this);
                    if (assignment.Slot >= 0) stateLocals[assignment.Slot] = value;
                    break;
                case StateFunctionCall call:
                    if (RunFunction(call, canChangeState)) return StatementFlow.ChangeState;
                    break;
                case StateLoopControl control:
                    return control.Break ? StatementFlow.Break : StatementFlow.Continue;
            }
        }
        return StatementFlow.Next;
    }

    private bool RunFunction(StateFunctionCall call, bool canChangeState)
    {
        // Ikemen treats undefined functions or mismatched argument/return arity as skipped calls.
        if (!ExecutingStateOwner.program.Functions.TryGetValue(call.Name, out var function) ||
            call.Arguments.Length != function.ArgumentCount ||
            (call.Returns.Length != 0 && call.Returns.Length != function.ReturnCount))
            return false;
        if (activeFunctions == 256)
            throw new InvalidOperationException("ZSS function nesting exceeds 256 calls.");
        var previousLocals = stateLocals;
        var callLocals = new CnsValue[function.LocalCount];
        for (int i = 0; i < call.Arguments.Length; i++)
            callLocals[i] = call.Arguments[i](this);
        stateLocals = callLocals;
        activeFunctions++;
        try
        {
            if (RunStatements(function.Body, canChangeState, ignoreHitPause: true) == StatementFlow.ChangeState)
                return true;
            for (int i = 0; i < call.Returns.Length; i++)
                if (call.Returns[i] >= 0) previousLocals[call.Returns[i]] = callLocals[function.ArgumentCount + i];
            return false;
        }
        finally
        {
            activeFunctions--;
            stateLocals = previousLocals;
        }
    }

    // StateBlock.Run counts visits before the trigger, but only arms an interval after the true body runs.
    private bool PersistenceReady(StateStatement statement, int interval)
    {
        if (interval == 1 || !persistent.TryGetValue(statement, out int remaining) || remaining <= 1) return true;
        if (remaining != int.MaxValue) persistent[statement] = remaining - 1;
        return false;
    }

    private StatementFlow RunBranch(StateBranch branch, bool canChangeState, bool ignoreHitPause)
    {
        if (!PersistenceReady(branch, branch.Persistent)) return StatementFlow.Next;
        if (branch.ForLoop is { } loop) return RunForLoop(loop, branch, canChangeState, ignoreHitPause);
        StatementFlow flow;
        if (branch.WhileCondition is { } condition)
            flow = RunWhileLoop(condition, branch.WhenTrue, canChangeState, ignoreHitPause);
        else
        {
            if (branch.Test is { } test && !test(this).Boolean)
                return RunStatements(branch.WhenFalse, canChangeState, ignoreHitPause);
            flow = RunStatements(branch.WhenTrue, canChangeState, ignoreHitPause);
        }
        if (flow != StatementFlow.Next) return flow;
        if (branch.Persistent != 1) persistent[branch] = branch.Persistent;
        return StatementFlow.Next;
    }

    private StatementFlow RunWhileLoop(CnsExpression condition, List<StateStatement> body, bool canChangeState, bool ignoreHitPause)
    {
        for (int iteration = 0; iteration < MaximumLoopIterations; iteration++)
        {
            if (!condition(this).Boolean) return StatementFlow.Next;
            var flow = RunStatements(body, canChangeState, ignoreHitPause);
            if (flow == StatementFlow.ChangeState) return flow;
            if (flow == StatementFlow.Break) return StatementFlow.Next;
        }
        Warn($"loop automatically stopped after {MaximumLoopIterations} iterations");
        return StatementFlow.Next;
    }

    private StatementFlow RunForLoop(StateForLoop loop, StateBranch branch, bool canChangeState, bool ignoreHitPause)
    {
        var start = loop.Start(this);
        int current = start.Integer;
        int? slot = loop.ControlSlot;
        if (slot is { } initialSlot) stateLocals[initialSlot] = start;
        int end = loop.End(this).Integer, step = loop.Step(this).Integer;
        bool InRange(int value) => step > 0 ? value <= end : step == 0 || value >= end;
        if (!InRange(current)) return StatementFlow.Next;

        // bytecode.go StateBlock.Run evaluates the bounds once and caps the loop at MaxLoop.
        for (int iteration = 0; iteration < MaximumLoopIterations; iteration++)
        {
            var flow = RunStatements(branch.WhenTrue, canChangeState, ignoreHitPause);
            if (flow == StatementFlow.ChangeState) return flow;
            if (flow == StatementFlow.Break) break;
            current = unchecked((slot is { } control ? stateLocals[control].Integer : current) + step);
            if (!InRange(current)) break;
            if (slot is { } nextSlot) stateLocals[nextSlot] = new(current);
            // The original checks the cap after taking the next in-range step.
            if (iteration == MaximumLoopIterations - 1)
                Warn($"loop automatically stopped after {MaximumLoopIterations} iterations");
        }
        if (branch.Persistent != 1) persistent[branch] = branch.Persistent;
        return StatementFlow.Next;
    }

    private void ApplyPlayerEdits(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } player) return;
        // The compiler emits these parameters in a fixed order. Every expression reads the
        // caller's context, including earlier edits visible through the redirect target.
        if (parameters.TryGetValue("lifemax", out var lifeLimit))
        {
            player.LifeMax = Math.Max(1, lifeLimit(this).Integer);
            player.life = Math.Clamp(player.life, 0, player.LifeMax);
        }
        if (parameters.TryGetValue("powermax", out var powerLimit))
        {
            player.scriptPowerMax = Math.Max(0, powerLimit(this).Integer);
            player.power = Math.Clamp(player.power, 0, player.PowerMax);
        }
        if (parameters.TryGetValue("dizzypointsmax", out var dizzyLimit))
        {
            player.scriptDizzyPointsMax = Math.Max(0, dizzyLimit(this).Integer);
            player.DizzyPoints = Math.Clamp(player.DizzyPoints, 0, player.DizzyPointsMax);
        }
        if (parameters.TryGetValue("guardpointsmax", out var guardLimit))
        {
            player.scriptGuardPointsMax = Math.Max(0, guardLimit(this).Integer);
            player.GuardPoints = Math.Clamp(player.GuardPoints, 0, player.GuardPointsMax);
        }
        if (parameters.TryGetValue("teamside", out var teamSide))
        {
            int side = teamSide(this).Integer;
            if (side is >= 0 and <= 2 && side != player.TeamSide)
            {
                player.TeamSide = side;
                // ModifyPlayer changes target eligibility within the same script tick.
                player.Roster?.InvalidateP2(player);
            }
        }
        // The legacy DisplayName trigger still compares the separately compiled lowercase name.
        if (controller.ModifiedDisplayName is { } displayName) player.RootCharacter.displayNameOverride = displayName;
        if (controller.ModifiedLifebarName is { } lifebarName) player.RootCharacter.lifebarNameOverride = lifebarName;
        if (player.IsHelper)
        {
            if (controller.HelperName is { } helperName) player.HelperName = helperName;
            if (parameters.TryGetValue("helpervar.id", out var helperId))
                player.HelperId = Math.Max(0, helperId(this).Integer);
        }
        SetContact("movehit", ContactType.Hit);
        SetContact("moveguarded", ContactType.Guarded);
        SetContact("movereversed", ContactType.Reversed);
        if (parameters.TryGetValue("movecountered", out var counter))
            player.counterHit = counter(this).Boolean;
        if (parameters.TryGetValue("hitpausetime", out var hitPause))
            player.HitPauseTime = Math.Max(0, hitPause(this).Integer);
        if (parameters.TryGetValue("pausemovetime", out var pauseMove))
            player.pauseMoveTime = Math.Max(0, pauseMove(this).Integer);
        if (parameters.TryGetValue("supermovetime", out var superMove))
            player.superMoveTime = Math.Max(0, superMove(this).Integer);
        if (parameters.TryGetValue("unhittabletime", out var protection))
            player.UnhittableTime = Math.Max(0, protection(this).Integer);
        if (parameters.TryGetValue("attack", out var attack))
            player.RootCharacter.attackBaseOverride = attack(this).Integer;
        if (parameters.TryGetValue("defence", out var defence))
            player.RootCharacter.defenseBaseOverride = defence(this).Integer;
        if (parameters.TryGetValue("alive", out var alive))
        {
            // ModifyPlayer only changes the KO flags. It does not simulate lethal damage,
            // initiate a reaction state, or grant control when a character is made alive.
            player.Alive = alive(this).Boolean;
            if (player.Alive) player.OverKo = false;
            else player.Control = false;
        }
        if (parameters.TryGetValue("ailevel", out var ai))
            player.SetAiLevel(ai(this).Single, fromScript: true);

        void SetContact(string name, ContactType type)
        {
            if (!parameters.TryGetValue(name, out var time)) return;
            // A redirected trigger inside the operand sees the new type and previous timer.
            player.contactType = type;
            player.contactTime = Math.Max(0, time(this).Integer);
        }
    }

    private bool RunController(StateController controller, bool canChangeState)
    {
        if (!PersistenceReady(controller, controller.Persistent) || !Matches(controller.All)) return false;
        foreach (var group in controller.Groups)
        {
            if (!Matches(group)) continue;
            if (controller.Kind != "null" && ControllerExecuted is { } observe)
                observe(new(activeFunctions == 0 ? controller.Number : StateNumber, controller.Kind, controller.Source, controller.Line,
                    Array.AsReadOnly(controller.All.Concat(group).Select(c => c.Line).ToArray())));
            if (Apply(controller, canChangeState)) return true;
            if (controller.Persistent != 1) persistent[controller] = controller.Persistent;
            break;
        }
        return false;
    }

    private void QueueDialogue(StateController controller)
    {
        if (Dialogue is not { AllowsControllers: true } dialogue) return;
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } speaker) return;
        bool? hideBars = parameters.TryGetValue("hidebars", out var hide)
            ? dialogue.LayoutEnabled && hide(this).Boolean : null;
        bool force = parameters.TryGetValue("force", out var forced) && forced(this).Boolean;
        dialogue.Queue(speaker.RootCharacter.playerSlot, controller.DialogueLines!, hideBars, force);
    }

    private void SetSpritePriority(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        // Go evaluates layerno before value. Both expressions read the caller.
        int layer = parameters.TryGetValue("layerno", out var layerValue) ? layerValue(this).Integer : 0;
        int priority = parameters.TryGetValue("value", out var priorityValue) ? priorityValue(this).Integer : 0;
        (target.SpritePriority, target.SpriteLayer) = (priority, layer);
    }

    private void SetVariableRange(Dictionary<string, CnsExpression> parameters)
    {
        bool redirected = parameters.ContainsKey("redirectid");
        parameters.TryGetValue("first", out var from);
        parameters.TryGetValue("last", out var to);
        // Go's discovery pass visits either the first redirect packet or all scalar
        // packets without evaluating the bounds or the required value.
        if (redirected) VisitScriptArgumentGroup(1);
        else
        {
            if (from is not null) VisitScriptArgumentGroup(1);
            if (to is not null) VisitScriptArgumentGroup(1);
            VisitScriptArgumentGroup(1);
        }
        if (ResolveControllerTarget(parameters, "VarRangeSet", scriptConsole: true) is not { } target) return;

        // Execution revisits the redirect packet without reevaluating its expression.
        if (redirected) VisitScriptArgumentGroup(1);
        int first = 0, last = 59;
        if (from is not null)
        {
            VisitScriptArgumentGroup(1);
            first = from(this).Integer;
        }
        if (to is not null)
        {
            VisitScriptArgumentGroup(1);
            last = to(this).Integer;
        }
        VisitScriptArgumentGroup(1);
        bool reachedLimit = parameters.TryGetValue("value", out var value)
            ? target.Variables.SetRange(CnsVariableBank.Var, first, last, value(this))
            : target.Variables.SetRange(CnsVariableBank.FVar, first, last, parameters["fvalue"](this));
        if (reachedLimit)
            target.AppendScriptWarning(FormattableString.Invariant(
                $"VarRangeSet limit reached after setting {CnsVariables.MaxRangeWrites} variables"));
    }

    private FighterStateMachine? ResolveControllerTarget(Dictionary<string, CnsExpression> parameters,
        string? redirectDiagnosticName = null, bool scriptConsole = false)
    {
        if (!parameters.TryGetValue("redirectid", out var redirect)) return this;
        int id = redirect(this).Integer;
        var target = FindCharacterById(id);
        if (target is null && redirectDiagnosticName is not null)
        {
            if (scriptConsole)
                AppendScriptWarning(FormattableString.Invariant($"invalid RedirectID for {redirectDiagnosticName}: {id}"));
            else Warn($"invalid RedirectID for {redirectDiagnosticName}: {id}");
        }
        return target;
    }

    private void AssertAnalogVector(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters, "AssertAnalogVector") is not { } target) return;
        target.AnalogInput = new(
            ReadAxis("leftx", -1), ReadAxis("lefty", -1), ReadAxis("rightx", -1), ReadAxis("righty", -1),
            ReadAxis("lefttrigger", 0), ReadAxis("righttrigger", 0));

        float ReadAxis(string axis, float minimum) =>
            parameters.TryGetValue(axis, out var expression) ? Math.Clamp(expression(this).Single, minimum, 1f) : 0;
    }

    private void ApplyCamera(Dictionary<string, CnsExpression> parameters)
    {
        if (ScriptCamera is not { } camera) return;
        // The Go compiler emits followid before view regardless of their order in the script.
        if (parameters.TryGetValue("followid", out var id) && FindCharacterById(id(this).Integer) is { } target)
            camera.FollowTarget = target;
        if (parameters.TryGetValue("view", out var view)) camera.SetView((CameraView)view(this).Integer, this);
        if (parameters.TryGetValue("pos", out var x)) camera.ScriptCenterOverride = x(this).Single * LocalScale;
        if (parameters.TryGetValue("pos.y", out var y)) camera.Vertical.ScriptPositionOverride = y(this).Single * LocalScale;
    }

    private void ApplyScreenBound(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        target.ScreenBound = parameters.TryGetValue("value", out var value) && value(this).Boolean;
        target.TracksCameraX = parameters.TryGetValue("movecamera", out var horizontal) && horizontal(this).Boolean;
        target.TracksCameraY = parameters.TryGetValue("movecamera.y", out var vertical) && vertical(this).Boolean;
        if (parameters.TryGetValue("stagebound", out var stage)) target.StageBound = stage(this).Boolean;
    }

    private bool ApplyStateTransition(StateController controller, bool canChangeState)
    {
        bool selfState = controller.Kind == "selfstate";
        var parameters = controller.Parameters;
        // Without an explicit redirect, the pre-scan reaches all packets.
        VisitScriptArgumentGroup(parameters.ContainsKey("redirectid") || !parameters.ContainsKey("anim") ? 1 : 2);
        if (ResolveControllerTarget(parameters, selfState ? "SelfState" : "ChangeState", scriptConsole: true) is not { } target)
            return false;
        bool sameFighter = ReferenceEquals(this, target);

        // Evaluate the packet in the caller before the target can turn.
        VisitScriptArgumentGroup(1);
        int value = parameters["value"](this).Integer;
        int Read(string key, int width, int fallback)
        {
            if (!parameters.TryGetValue(key, out var operand)) return fallback;
            VisitScriptArgumentGroup(width);
            return operand(this).Integer;
        }
        int ctrl = Read("ctrl", 1, -1);
        int anim = Read("anim", 2, -1);
        bool continueOldBlock = !sameFighter;
        if (parameters.TryGetValue("continue", out var continuation))
        {
            VisitScriptArgumentGroup(1);
            continueOldBlock = continuation(this).Boolean;
        }
        FighterStateMachine? readStateOwner = null;
        if (parameters.TryGetValue("readplayerid", out var readPlayer))
        {
            VisitScriptArgumentGroup(1);
            // ChangeState accepts and visits the packet, but only SelfState evaluates it.
            if (selfState) readStateOwner = FindCharacterById(readPlayer(this).Integer)?.RootCharacter;
        }

        target.TurnForLegacyStateTransition();
        if (anim != -1) target.SetAction(anim, fightFx: controller.UsesFightFxAnimation);
        if (ctrl >= 0) target.Control = ctrl != 0;
        if (canChangeState)
        {
            target.RequestState(value, selfState ? readStateOwner ?? target : target.stateOwner, trackDefinitionPackets: true);
            if (sameFighter && continueOldBlock && executingPositiveState)
            {
                if (canEnterStateBeforeContinuation && HitPauseTime == 0) RunCurrentState(inlineEntry: true);
                else continuedEntryPending = true;
            }
        }
        // A different fighter enters on its own action turn, not by recursively running it here.
        return !continueOldBlock;
    }

    private void TurnForLegacyStateTransition()
    {
        if (!stateOwner.program.UsesIkemenVersion && Control && RoundState <= 2 && StateType is 'S' or 'C'
            && !assertions.HasFlag(MovementAssertion.NoFaceP2)) AutoTurn();
    }

    private void SetStateTypes(Dictionary<string, CnsExpression> parameters)
    {
        // A bare StateTypeSet emits no packet, but an authored redirect is its own scalar.
        if (parameters.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        if (ResolveControllerTarget(parameters) is not { } target) return;
        if (Read("statetype") is { } state) target.ChangeStateType(state);
        if (Read("movetype") is { } move) target.ChangeMoveType(move);
        if (Read("physics") is { } physics) target.Physics = physics;

        char? Read(string key)
        {
            if (!parameters.TryGetValue(key, out var value)) return null;
            VisitScriptArgumentGroup(1);
            return (char)value(this).Integer;
        }
    }

    private void ApplyForceFeedback(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } target) return;
        var definition = controller.ForceFeedback!;
        uint ticks = unchecked((uint)Read("time", 60).Integer);
        foreach (var frequency in definition.Frequency) _ = frequency(this);
        float[] amplitude = definition.Amplitude.Select(value => value(this).Single).ToArray();
        bool self = Read("self", 1).Boolean;
        ushort low = unchecked((ushort)Read("lo", 0).Integer);
        ushort high = unchecked((ushort)Read("hi", 0).Integer);
        bool direct = parameters.ContainsKey("lo") || parameters.ContainsKey("hi");
        var receiver = direct || self ? target : target.Opponent;
        // The original marks AI controller numbers negative, so neither can resolve to a local device.
        if (target.AiLevel != 0 || receiver is null || receiver.AiLevel != 0) return;
        ForceFeedbackEnvelope? envelope = direct ? null : new(amplitude.Length > 0 ? amplitude[0] : 128,
            amplitude.Length > 1 ? amplitude[1] : 0, amplitude.Length > 2 ? amplitude[2] : 0);
        RequestFeedback?.Invoke(new(target.playerSlot, receiver.playerSlot, ticks, low, high, envelope));

        CnsValue Read(string key, int fallback) => parameters.TryGetValue(key, out var expression) ? expression(this) : new(fallback);
    }

    private void SetPosition(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        float ratio = LocalScale / target.LocalScale;
        // PosSet evaluates on the invoking fighter and commits X, Y and Z in order.
        // In particular, the Y expression may read the target's new X on the same tick.
        if (parameters.TryGetValue("x", out var x))
        {
            float center = ScriptCamera is { } camera
                ? (camera.ScriptCenterOverride ?? camera.Center) / target.LocalScale : CameraCenterX * ratio;
            float position = center + x(this).Single * ratio;
            target.MatchPosition = target.MatchPosition with { X = position };
            target.WriteBindingPositionAdd('x', position);
        }
        if (parameters.TryGetValue("y", out var y))
        {
            float position = y(this).Single * ratio + target.GroundOffset;
            target.MatchPosition = target.MatchPosition with { Y = position };
            target.ScriptedCameraY = position * target.LocalScale;
            target.WriteBindingPositionAdd('y', position);
        }
        if (parameters.TryGetValue("z", out var z))
        {
            float position = z(this).Single * ratio;
            target.MatchPosition = target.MatchPosition with { Z = position };
            target.WriteBindingPositionAdd('z', position);
        }
    }

    private void AddPosition(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        // posAdd evaluates and applies each coordinate before reading the next expression.
        float ratio = gameLocalScale / target.gameLocalScale;
        if (parameters.TryGetValue("x", out var x))
        {
            float delta = x(this).Single * ratio;
            target.MatchPosition = target.MatchPosition with { X = target.MatchPosition.X + delta * target.Facing };
            target.WriteBindingPositionAdd('x', delta);
        }
        if (parameters.TryGetValue("y", out var y))
        {
            float delta = y(this).Single * ratio;
            target.MatchPosition = target.MatchPosition with { Y = target.MatchPosition.Y + delta };
            target.WriteBindingPositionAdd('y', delta);
        }
        if (parameters.TryGetValue("z", out var z))
        {
            float delta = z(this).Single * ratio;
            target.MatchPosition = target.MatchPosition with { Z = target.MatchPosition.Z + delta };
            // The pinned PosAdd writes its Z displacement to the X bind offset.
            target.WriteBindingPositionAdd('x', delta);
        }
    }

    private void ApplyVelocity(string kind, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        float ratio = kind == "velmul" ? 1 : LocalScale / target.LocalScale;
        target.VelocityX = Apply("x", target.VelocityX);
        target.VelocityY = Apply("y", target.VelocityY);
        target.VelocityZ = Apply("z", target.VelocityZ);

        float Apply(string axis, float current)
        {
            if (!parameters.TryGetValue(axis, out var expression)) return current;
            float amount = expression(this).Single * ratio;
            return kind switch
            {
                "veladd" => current + amount,
                "velmul" => current * amount,
                _ => amount,
            };
        }
    }

    internal int DefaultImpactSoundChannel(bool guarded) =>
        guarded ? program.GuardSoundChannel : program.HitSoundChannel;

    internal void PlayImpactSound(HitResource sound, int channel, FighterStateMachine recipient)
    {
        if (sound.Group < 0 || sound.Number < 0) return;
        int gain = sound.Library.Length == 0 ? program.CharacterVolume : 256;
        // The attacker owns the cue and its channel. Position it at the fighter receiving the hit.
        PlayEffectSound(sound.Library, sound.Group, sound.Number, channel, gain, 0, false, 0,
            recipient.SoundAtPosition());
    }

    internal void PlayKnockoutSound()
    {
        if (MatchAssertions?.Has(RoundAssertion.NoKoSound) == true) return;
        PlayEffectSound("", 11, 0, -1, program.CharacterVolume, 0, false, 0, SoundAtPosition());
    }

    private SoundPlacement SoundAtPosition(float pan = 0) =>
        new(pan * Facing * LocalScale, ScriptId, LocalScale, MatchPosition.X);

    private void PlayEffectSound(string prefix, int group, int number, int channel,
        int gain, int wraps, bool lowPriority, int priority, SoundPlacement placement = default,
        SoundStopTrigger stopTriggers = SoundStopTrigger.None, float frequency = 1, long startPosition = 0,
        long loopStart = 0, long loopEnd = 0)
    {
        // Resolve against the actual performer, before inherited channels
        // move ownership. Keep the resolved bank on the event for the host.
        prefix = program.ResolveFightEffectPrefix(prefix);
        var bank = prefix switch
        {
            "" or "s" => program.Sounds,
            "f" => sounds.FightEffects,
            _ => program.GetFightEffectPack(prefix)?.Sounds
        };
        bool shared = prefix is not ("" or "s");
        var channelOwner = inheritChannels switch
        {
            1 => Parent ?? this,
            2 => RootCharacter,
            _ => this,
        };
        sounds.Play(channelOwner.playerSlot, channelOwner.ScriptId, bank?.Get(group, number), channel, gain,
            wraps, lowPriority, priority, shared, shared && prefix != "f" ? prefix : null, placement, stopTriggers,
            frequency, startPosition, loopStart, loopEnd);
    }

    private bool Apply(StateController controller, bool canChangeState)
    {
        var parameters = controller.Parameters;
        switch (controller.Kind)
        {
            case "playsnd":
                if (ResolveControllerTarget(parameters) is not { } performer) break;
                int Number(string key, int fallback = 0) => parameters.TryGetValue(key, out var expr) ? expr(this).Integer : fallback;
                int group = Number("value");
                int number = Number("number");
                int channel = Number("channel", -1);
                bool lowPriority = parameters.TryGetValue("lowpriority", out var low) && low(this).Boolean;
                // PlaySnd follows its performer with a zero offset when no pan is authored.
                float pan = parameters.TryGetValue("pan", out var relativePan) ? relativePan(this).Single : 0;
                SoundPlacement placement = performer.SoundAtPosition(pan);
                if (parameters.TryGetValue("abspan", out var absolutePan))
                    placement = new(absolutePan(this).Single * performer.Facing, null, 1, 0);
                int volume = 100 + (int)((long)Number("volume") * 25 / 128);
                bool hasVolumeScale = parameters.TryGetValue("volumescale", out var volumeScale);
                if (hasVolumeScale) volume = volumeScale!(this).Integer;
                // Match compiler_functions.go packet order. The operands can
                // assign variables or draw random values even for a silent voice.
                float frequency = parameters.TryGetValue("freqmul", out var playFrequency) ? playFrequency(this).Single : 1;
                bool loop = parameters.TryGetValue("loop", out var playLoop) && playLoop(this).Boolean;
                int priority = Number("priority");
                long? SampleIndex(string key) => parameters.TryGetValue(key, out var value) ? value(this).Integer64 : null;
                long loopStart = SampleIndex("loopstart") ?? 0;
                long loopEnd = SampleIndex("loopend") ?? 0;
                long startPosition = SampleIndex("startposition") ?? 0;
                int loopCount = Number("loopcount");
                int wraps = loopCount > 0 ? loopCount - 1 : loopCount < 0 || loop ? -1 : 0;
                bool stopOnHit = parameters.TryGetValue("stopongethit", out var hitStop)
                    ? hitStop(this).Boolean : channel == 0;
                bool stopOnStateEntry = parameters.TryGetValue("stoponchangestate", out var stateStop)
                    && stateStop(this).Boolean;
                var stopTriggers = (stopOnHit ? SoundStopTrigger.Hit : SoundStopTrigger.None) |
                    (stopOnStateEntry ? SoundStopTrigger.StateEntry : SoundStopTrigger.None);
                // This legacy rule belongs to the author of the executing state.
                if (loopCount == 0 && loop && !hasVolumeScale && !UsesIkemenStateRules) volume = 100;
                volume = Math.Clamp(volume, -25600, 25600);
                int gain = controller.SoundPrefix.Length == 0 ? performer.program.CharacterVolume * volume / 100 : volume * 64 / 25;
                performer.PlayEffectSound(controller.SoundPrefix, group, number, channel, gain, wraps,
                    lowPriority, priority, placement, stopTriggers, frequency, startPosition, loopStart, loopEnd);
                break;
            case "projectile":
                SpawnProjectile(controller);
                break;
            case "modifyprojectile":
                ModifyProjectile(parameters, controller.ModifiedProjectileActions!, controller.ModifiedProjectileShaderParameters,
                    controller.HasIgnoredProjectilePalette);
                break;
            case "explod":
                SpawnExplod(controller);
                break;
            case "modifyexplod":
                ModifyExplods(controller.Explod!, parameters);
                break;
            case "makedust":
                MakeDust(controller.DustPositions!, parameters);
                break;
            case "gamemakeanim":
                SpawnGameMakeAnimation(controller.GameMakeAnim!, parameters);
                break;
            case "removeexplod":
                if (ResolveControllerTarget(parameters) is not { } effectOwner) break;
                int id = parameters.TryGetValue("id", out var filterId) ? filterId(this).Integer : -1;
                int index = parameters.TryGetValue("index", out var filterIndex) ? filterIndex(this).Integer : -1;
                effectOwner.RemoveExplods(id, index);
                break;
            case "explodbindtime":
                if (ResolveControllerTarget(parameters) is not { } bindingOwner) break;
                int effectId = parameters.TryGetValue("id", out var idValue) ? idValue(this).Integer : -1;
                int bindTime = (parameters.GetValueOrDefault("time") ?? parameters.GetValueOrDefault("value"))?.Invoke(this).Integer ?? 0;
                bindingOwner.SetExplodBindTime(effectId, bindTime);
                break;
            case "camera":
                ApplyCamera(parameters);
                break;
            case "zoom":
                StartCameraZoom(controller.ZoomPosition, parameters);
                break;
            case "envshake":
                StartEnvironmentShake(parameters);
                break;
            case "fallenvshake":
                ApplyFallShake(parameters);
                break;
            case "modifyplayer":
                ApplyPlayerEdits(controller);
                break;
            case "gethitvarset":
                SetGetHitVariables(parameters);
                break;
            case "hitfallset":
                ApplyHitFallSet(parameters);
                break;
            case "hitfallvel":
                if (ResolveControllerTarget(parameters) is { } fallingTarget) fallingTarget.ApplyHitFallVelocity();
                break;
            case "redlifeadd" or "redlifeset":
                ApplyRedLifeController(controller.Kind, parameters);
                break;
            case "lifeadd":
                AddScriptLife(parameters);
                break;
            case "lifeset":
                if (ResolveControllerTarget(parameters, "LifeSet", scriptConsole: true) is { } lifeTarget)
                {
                    int life = parameters["value"](this).Integer;
                    if (!lifeTarget.Alive || !lifeTarget.ProtectRoundDamage)
                        lifeTarget.Life = Math.Clamp(life, 0, lifeTarget.LifeMax);
                }
                break;
            case "powerset" or "poweradd":
                if (ResolveControllerTarget(parameters, controller.Kind == "poweradd" ? "PowerAdd" : "PowerSet",
                    scriptConsole: true) is { } powerTarget)
                {
                    int power = parameters["value"](this).Integer;
                    // The original resolves the pool from the recipient's live TeamSide,
                    // which need not be its root's side after ModifyPlayer.
                    if (controller.Kind == "poweradd") powerTarget.AddPower(power);
                    else powerTarget.SetScriptPower(power);
                }
                break;
            case "hitfalldamage":
                ApplyFallDamage(parameters);
                break;
            case "dialogue":
                QueueDialogue(controller);
                break;
            case "text":
                SpawnFightText(controller);
                break;
            case "modifytext":
                ModifyFightText(controller);
                break;
            case "removetext":
                ApplyRemoveFightText(parameters);
                break;
            case "helper":
                CreateHelper(controller);
                break;
            case "destroyself":
                return DestroyHelper(controller);
            case "victoryquote":
                if (ResolveControllerTarget(parameters) is { } winner)
                    winner.VictoryQuoteIndex = Number("value", -1);
                break;
            case "changemovelist":
                if (ResolveControllerTarget(parameters) is { } fighter)
                {
                    int listNumber = Number("value", 0);
                    if (fighter.program.MoveLists.ContainsKey(listNumber)) fighter.moveListIndex = listNumber;
                    else fighter.Warn($"changed to invalid movelist: {listNumber}");
                }
                break;
            case "scoreadd":
                if (ResolveControllerTarget(parameters, "ScoreAdd", scriptConsole: true) is { } recipient)
                    recipient.AddScore(parameters["value"](this).Single);
                break;
            case "lifebaraction":
                RunLifebarAction(controller);
                break;
            case "stopsnd":
                if (ResolveControllerTarget(parameters) is not { } stopper) break;
                int stoppedChannel = parameters["channel"](this).Integer;
                if (stoppedChannel == -1) sounds.StopAll();
                else sounds.Stop(stopper.playerSlot, stopper.ScriptId, stoppedChannel);
                break;
            case "playbgm":
                if (ResolveControllerTarget(parameters) is not { } musician ||
                    ReadScriptMusic is not { } readMusic || RequestMusic is not { } requestMusic) break;
                var selectedTrack = readMusic(musician.RootCharacter, controller.MusicSource, controller.MusicFile);
                int trackVolume = Number("volume", selectedTrack.Volume);
                // Without a replacement track, later operands in this same
                // PlayBGM already observe the new volume through BgmVar.
                if (selectedTrack.FileName.Length == 0 && parameters.ContainsKey("volume"))
                    requestMusic(new CombatMusicCommand.SetVolume(trackVolume));
                var track = selectedTrack with
                {
                    Volume = trackVolume,
                    Loop = Number("loop", selectedTrack.Loop),
                    LoopStart = Number("loopstart", selectedTrack.LoopStart),
                    LoopEnd = Number("loopend", selectedTrack.LoopEnd),
                    StartPosition = Number("startposition", selectedTrack.StartPosition),
                    LoopCount = Number("loopcount", selectedTrack.LoopCount),
                    Frequency = parameters.TryGetValue("freqmul", out var bgmRate) ? bgmRate(this).Single : selectedTrack.Frequency,
                };
                if (track.FileName.Length != 0)
                    requestMusic(new CombatMusicCommand.Play(track));
                else if (controller.MusicFile is "") requestMusic(new CombatMusicCommand.Stop());
                break;
            case "modifybgm":
                // Stop and a failed replacement leave an existing controller available to the script.
                if (ReadMusicController?.Invoke() != true) break;
                RequestMusic?.Invoke(new CombatMusicCommand.Modify(
                    parameters.TryGetValue("volume", out var musicVolume) ? musicVolume(this).Integer : null,
                    SampleIndex("loopstart"), SampleIndex("loopend"),
                    Frequency: parameters.TryGetValue("freqmul", out var musicFrequency) ? musicFrequency(this).Single : null,
                    Position: SampleIndex("position")));
                break;
            case "sndpan":
                if (ResolveControllerTarget(parameters) is not { } emitter) break;
                int pannedChannel = parameters["channel"](this).Integer;
                float offset = parameters.TryGetValue("pan", out var relativeOffset) ? relativeOffset(this).Single : 0;
                SoundPlacement newPlacement = emitter.SoundAtPosition(offset);
                if (parameters.TryGetValue("abspan", out var absoluteOffset))
                {
                    // Unlike PlaySnd's absolute coordinate, SndPan scales this offset in the emitter's local coordinates.
                    float scaledOffset = absoluteOffset(this).Single * emitter.Facing * emitter.LocalScale;
                    newPlacement = new(scaledOffset, null, emitter.LocalScale, 0);
                }
                sounds.Modify(emitter.playerSlot, emitter.ScriptId, pannedChannel, placement: newPlacement);
                break;
            case "modifysnd":
                if (ResolveControllerTarget(parameters) is not { } receiver) break;
                int modifiedChannel = Number("channel", -1);
                SoundPlacement? modifiedPlacement = null;
                float? rawPan = null;
                if (parameters.TryGetValue("pan", out var modifiedPan))
                {
                    rawPan = modifiedPan(this).Single;
                    modifiedPlacement = receiver.SoundAtPosition(rawPan.Value);
                }
                if (parameters.TryGetValue("abspan", out var modifiedAbsolutePan))
                {
                    rawPan = modifiedAbsolutePan(this).Single;
                    modifiedPlacement = new(rawPan.Value * receiver.Facing, null, 1, 0);
                }
                float? modifiedGain = null;
                if (parameters.TryGetValue("volume", out var modifiedVolume))
                    modifiedGain = (100 + modifiedVolume(this).Integer * (25f / 128)) * (128f / 25);
                if (parameters.TryGetValue("volumescale", out var modifiedScale))
                {
                    // ModifySnd converts using the recipient's [Data] volume even for common sounds.
                    modifiedGain = unchecked(receiver.program.CharacterVolume * modifiedScale(this).Integer) / 100;
                }
                float? modifiedRate = parameters.TryGetValue("freqmul", out var modifiedFrequency)
                    ? modifiedFrequency(this).Single : null;
                int? modifiedPriority = parameters.TryGetValue("priority", out var soundPriority)
                    ? soundPriority(this).Integer : null;
                long? modifiedStart = SampleIndex("loopstart");
                long? modifiedEnd = SampleIndex("loopend");
                long? seek = SampleIndex("position");
                int? modifiedWraps = parameters.TryGetValue("loop", out var modifiedLoop)
                    ? (modifiedLoop(this).Boolean ? -1 : 0) : null;
                if (parameters.TryGetValue("loopcount", out var modifiedLoopCount))
                {
                    int count = modifiedLoopCount(this).Integer;
                    modifiedWraps = count < 0 ? -1 : Math.Max(0, count - 1);
                }
                sounds.Modify(receiver.playerSlot, receiver.ScriptId, modifiedChannel,
                    modifiedPlacement, modifiedGain, modifiedPriority,
                    parameters.TryGetValue("stopongethit", out var modifiedHitStop) ? modifiedHitStop(this).Boolean : null,
                    parameters.TryGetValue("stoponchangestate", out var modifiedStateStop) ? modifiedStateStop(this).Boolean : null,
                    modifiedRate, seek, modifiedWraps, modifiedStart, modifiedEnd, rawPan: rawPan);
                break;
            case "hitdef" or "reversaldef" or "modifyhitdef" or "modifyreversaldef":
                ApplyHitDefinition(controller);
                break;
            case var _ when controller.MapName is { } key:
                WriteControllerMap(controller.Kind, key, parameters);
                break;
            case "mapreset":
                ResolveControllerTarget(parameters, "MapReset", scriptConsole: true)?.ResetCharacterMap(controller.MapResetExclusions);
                break;
            case "playerpush":
                if (ResolveControllerTarget(parameters) is { } pushTarget)
                {
                    if (parameters.TryGetValue("value", out var pushEnabled)) pushTarget.PlayerPush = pushEnabled(this).Boolean;
                    if (parameters.TryGetValue("priority", out var pushPriority)) pushTarget.PushPriority = pushPriority(this).Integer;
                    if (parameters.TryGetValue("affectteam", out var pushTeam)) pushTarget.PushAffectTeam = pushTeam(this).Integer;
                }
                break;
            case "trans":
                if (ResolveControllerTarget(parameters) is { } transTarget && controller.Transparency is { } transparency)
                    transTarget.Transparency = transparency(this);
                break;
            case "afterimage" or "afterimagetime":
                RunAfterImageController(controller);
                break;
            case "remappal":
                ApplyPaletteRemap(parameters);
                break;
            case "remapsprite":
                ApplySpriteRemap(controller);
                break;
            case "modifystagevar":
                ModifyStageVariables(parameters);
                break;
            case "modifybgctrl":
            case "modifybgctrl3d":
                ModifyBackgroundControl(parameters, controller.Kind == "modifybgctrl3d");
                break;
            case "modifystagebg":
                ScriptBackgrounds?.Modify(controller.StageBackgroundChange!, this);
                break;
            case "allpalfx":
                BackgroundPalette?.SetAllDuration(0);
                var allPalette = controller.DefinePaletteEffect!(this, null);
                BackgroundPalette?.ApplyAll(allPalette);
                break;
            case "bgpalfx":
                ApplyBackgroundPalette(controller);
                break;
            case "envcolor":
                var fill = new PaletteEffectRgb(Number("value.x", 255), Number("value.y", 255), Number("value.z", 255));
                int fillTime = Number("time", 1);
                bool fillUnder = parameters.TryGetValue("under", out var under) && under(this).Boolean;
                SetEnvironmentColor?.Invoke(new(fill, fillTime, fillUnder));
                break;
            case "palfx":
                if (ResolveControllerTarget(parameters, "PalFX") is { OwnsPalette: true } paletteTarget)
                    // The script still reads from its caller and retains the existing version defaults.
                    paletteTarget.paletteEffect.Replace(controller.DefinePaletteEffect!(this, paletteTarget.paletteEffect));
                break;
            case "hitoverride":
                SetHitOverride(controller);
                break;
            case "hitby" or "nothitby":
                SetHitFilter(controller);
                break;
            case "changestate" or "selfstate":
                return ApplyStateTransition(controller, canChangeState);
            case "ctrlset":
                // Discovery reaches the mandatory scalar value or an explicit redirect first.
                // A failed redirect still visits its packet without evaluating the value.
                VisitScriptArgumentGroup(1);
                if (ResolveControllerTarget(parameters, "CtrlSet") is { } controlTarget)
                    controlTarget.Control = parameters["value"](this).Boolean;
                break;
            case "defencemulset":
                SetDefenseMultiplier(parameters);
                break;
            case "attackmulset":
                SetAttackMultipliers(parameters);
                break;
            case "dizzyset" or "guardbreakset":
                SetStunFlag(controller.Kind == "dizzyset", parameters);
                break;
            case "dizzypointsset" or "guardpointsset" or "dizzypointsadd" or "guardpointsadd":
                ApplyStunMeterController(controller.Kind, parameters);
                break;
            case "tagin" or "tagout":
                ApplyTagParticipation(controller.Kind == "tagout", parameters);
                break;
            case "changeanim" or "changeanim2":
                ChangeAnimation(controller, borrowed: controller.Kind == "changeanim2");
                break;
            case "statetypeset":
                SetStateTypes(parameters);
                break;
            case "forcefeedback":
                ApplyForceFeedback(controller);
                break;
            case "velset" or "veladd" or "velmul":
                ApplyVelocity(controller.Kind, parameters);
                break;
            case "hitvelset":
                if (ResolveControllerTarget(parameters, "HitVelSet") is { } hitVelocityTarget)
                {
                    // Evaluate the switches in the caller and use the receiver's stored hit velocity.
                    var received = hitVelocityTarget.HitVelocity;
                    if (parameters.TryGetValue("x", out var hitX) && hitX(this).Boolean)
                        hitVelocityTarget.VelocityX = received.X * hitVelocityTarget.Facing;
                    if (parameters.TryGetValue("y", out var hitY) && hitY(this).Boolean)
                        hitVelocityTarget.VelocityY = received.Y;
                    if (parameters.TryGetValue("z", out var hitZ) && hitZ(this).Boolean)
                        hitVelocityTarget.VelocityZ = received.Z;
                }
                break;
            case "varrangeset":
                SetVariableRange(parameters);
                break;
            case "varrandom":
            {
                bool redirected = parameters.ContainsKey("redirectid");
                parameters.TryGetValue("range", out var firstBound);
                parameters.TryGetValue("range.second", out var secondBound);
                int rangeWidth = firstBound is null ? 0 : secondBound is null ? 1 : 2;

                // Go's redirect scan stops at redirectid, or visits v and range without
                // evaluating either. A failed redirect never visits the remaining packets.
                VisitScriptArgumentGroup(1);
                if (!redirected && rangeWidth != 0) VisitScriptArgumentGroup(rangeWidth);
                if (ResolveControllerTarget(parameters, "VarRandom", scriptConsole: true) is not { } randomOwner) break;

                // The execution pass revisits redirectid without reevaluating it.
                if (redirected) VisitScriptArgumentGroup(1);
                VisitScriptArgumentGroup(1);
                int slot = parameters["v"](this).Integer;
                int minimum = 0, maximum = 1000;
                if (firstBound is not null)
                {
                    VisitScriptArgumentGroup(rangeWidth);
                    maximum = firstBound(this).Integer;
                }
                if (secondBound is not null) (minimum, maximum) = (maximum, secondBound(this).Integer);
                int draw = Random.Range(minimum, maximum);
                if (slot < 0)
                    randomOwner.AppendScriptWarning(FormattableString.Invariant($"var index {slot} must be positive"));
                else
                    randomOwner.Variables.Write(CnsVariableBank.Var, slot, new(draw));
                break;
            }
            case var _ when controller.Variable is { } variable:
                // VarSet.Run (also shared by the parent/root and add forms) visits only scalar
                // packets. Even a failed redirect reaches its first scalar; an inline
                // assignment is not this controller and does not visit the scratch buffer.
                VisitScriptArgumentGroup(1);
                if (ResolveControllerTarget(parameters, "VarSet", scriptConsole: true) is { } target)
                {
                    int variableIndex = variable.Index(this).Integer;
                    var valueToStore = variable.Value(this);
                    if (target.VariableOwner(controller.Kind) is not { } variableOwner) break;
                    if (controller.Kind.EndsWith("add", StringComparison.Ordinal))
                        variableOwner.Variables.Add(variable.Bank, variableIndex, valueToStore);
                    else variableOwner.Variables.Write(variable.Bank, variableIndex, valueToStore);
                }
                break;
            case "gravity":
                if (ResolveControllerTarget(parameters) is { } falling)
                    falling.VelocityY += falling.program.Constants["movement.yaccel"] * (falling.HomeLocalScale / falling.LocalScale);
                break;
            case "attackdist":
                SetAttackDistance(parameters);
                break;
            case "movehitreset":
                ResolveControllerTarget(parameters)?.ClearMoveHit();
                break;
            case "shaderset":
                ApplyCharacterShader(controller);
                break;
            case "storyboard":
                if (controller.StoryboardPath is { } story) StartStoryboard?.Invoke(story);
                break;
            case "savefile":
            case "loadfile":
                RunCharacterData(controller, save: controller.Kind == "savefile");
                break;
            case "savestate":
                VisitScriptArgumentGroup(0);
                RequestScriptCheckpoint?.Invoke(ScriptCheckpointRequest.Save);
                break;
            case "loadstate":
                VisitScriptArgumentGroup(0);
                RequestScriptCheckpoint?.Invoke(ScriptCheckpointRequest.Load);
                break;
            case "matchrestart":
                RequestMatchRestart?.Invoke(controller.MatchRestart!.Evaluate(this));
                break;
            case "roundtimeset" or "roundtimeadd":
                // Both upstream controllers operate on the match clock. They skip the
                // value expression for infinite rounds and do not evaluate redirectid.
                int remainingTime = TimeRemaining;
                if (remainingTime >= 0)
                {
                    int ticks = parameters["value"](this).Integer;
                    SetRoundTimer?.Invoke(controller.Kind == "roundtimeadd" ? unchecked(remainingTime + ticks) : ticks);
                }
                break;
            case "hitadd":
                if (ResolveControllerTarget(parameters) is { } hitCounterOwner)
                    hitCounterOwner.AddScriptHits(parameters["value"](this).Integer);
                break;
            case "targetbind" or "bindtotarget" or "targetfacing" or "targetstate" or "targetlifeadd" or "targetvelset" or "targetveladd" or
                "targetadd" or "targetdrop" or "targetpoweradd" or "targetscoreadd" or
                "targetdizzypointsadd" or "targetguardpointsadd" or "targetredlifeadd":
                RunTargetController(controller);
                break;
            case "bindtoparent" or "bindtoroot":
                BindToAncestor(controller);
                break;
            case "sprpriority":
                SetSpritePriority(parameters);
                break;
            case "width":
                ApplyWidth(controller.CollisionExtent!, parameters);
                break;
            case "height":
                ApplyHeight(controller.CollisionExtent!.Both!, parameters);
                break;
            case "depth":
                ApplyDepth(controller.CollisionExtent!, parameters);
                break;
            case "pause" or "superpause":
                ApplyPause(controller);
                break;
            case "screenbound":
                ApplyScreenBound(parameters);
                break;
            case "offset":
                ApplyOffset(parameters);
                break;
            case "groundleveloffset":
                if (ResolveControllerTarget(parameters) is { } groundTarget)
                    groundTarget.GroundOffset = parameters["value"](this).Single * (LocalScale / groundTarget.LocalScale);
                break;
            case "overrideclsn":
                OverrideCollisionBox(controller);
                break;
            case "transformclsn":
                ApplyCollisionTransform(parameters);
                break;
            case "angleadd" or "anglemul" or "angleset" or "angledraw":
                ApplyDrawAngleController(controller.Kind, parameters);
                break;
            case "transformsprite":
                ApplySpriteTransform(controller);
                break;
            case "modifyshadow" or "modifyreflection":
                ApplyStageEffectStyle(controller, controller.Kind == "modifyreflection");
                break;
            case "posadd":
                AddPosition(parameters);
                break;
            case "posfreeze":
                if (ResolveControllerTarget(parameters) is { } frozen &&
                    (!parameters.TryGetValue("value", out var freeze) || freeze(this).Boolean))
                    frozen.PositionFrozen = true;
                break;
            case "posset":
                SetPosition(parameters);
                break;
            case "turn":
                if (ResolveControllerTarget(parameters, "Turn") is { } turnTarget)
                    turnTarget.SetFacing(-turnTarget.Facing);
                break;
            case "assertspecial":
                if (ResolveControllerTarget(parameters) is not { } assertionTarget) break;
                bool enabled = !parameters.TryGetValue("enabled", out var condition) || condition(this).Boolean;
                var flags = controller.Assertions;
                var roundFlags = controller.RoundAssertions;
                // NoKO's scope follows the caller's active version, even when
                // continuing a borrowed block after returning to a home state.
                if (flags.HasFlag(MovementAssertion.NoKo) &&
                    !(executingPositiveState ? stateOwner : this).program.UsesIkemenVersion)
                {
                    flags &= ~MovementAssertion.NoKo;
                    roundFlags |= RoundAssertion.GlobalNoKo;
                }
                assertionTarget.assertions = enabled ? assertionTarget.assertions | flags : assertionTarget.assertions & ~flags;
                MatchAssertions?.Apply(roundFlags, enabled);
                break;
            case "printtoconsole":
                PrintToConsole(controller);
                break;
            case "displaytoclipboard" or "appendtoclipboard" or "clearclipboard":
                ApplyDebugClipboard(controller);
                break;
            case "assertinput":
                if (ResolveControllerTarget(parameters) is { } inputTarget)
                    inputTarget.AssertAbsoluteInput(controller.AssertedInput.Resolve(inputTarget.Facing));
                break;
            case "assertcommand":
                if (ResolveControllerTarget(parameters) is { } commandTarget)
                {
                    int duration = parameters.TryGetValue("buffer.time", out var buffer) ? buffer(this).Integer : 1;
                    commandTarget.AssertCommandBanks(controller.AssertedCommand!, duration, Random);
                }
                break;
            case "assertanalogvector":
                AssertAnalogVector(parameters);
                break;
            case "shiftinput":
                // The original validates redirectID but stores the mapping on the executing character.
                if (ResolveControllerTarget(parameters, "ShiftInput") is null) break;
                var (source, destination) = controller.InputShift;
                if (source != InputBits.None)
                    (inputShift ??= new())[source] = destination;
                else if (destination == InputBits.None)
                    inputShift?.Clear();
                break;
        }
        return false;
    }
}
