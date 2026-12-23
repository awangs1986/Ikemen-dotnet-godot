using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Commands;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

/// <summary>Command and contact values at entry to Char.actionRun, before the negative and current state controllers.</summary>
public sealed record FighterScriptFrame(int State, int StateTime, int MoveHit, int MoveGuarded, int HitPauseTime, int Facing,
    IReadOnlyList<string> Commands, IReadOnlyList<string> CompletedCommands);

public readonly record struct FighterMeterFrame(int Points, int Maximum, bool Hidden);

/// <summary>The character script's horizontal and vertical sprite scale for this pose.</summary>
public readonly record struct FighterDrawScale(float X, float Y)
{
    internal static readonly FighterDrawScale Identity = new(1, 1);
}

/// <summary>Sprite rotation in degrees around the three axes, with facing already applied.</summary>
public readonly record struct FighterDrawAngles(float Z, float X, float Y);

/// <summary>Per-fighter color and intensity overrides for a shadow or reflection.</summary>
public readonly record struct FighterStageEffectStyle(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Intensity)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FighterStageCastTransform Transform { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterCastArt? Artwork { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float OffsetX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float OffsetY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FighterSpriteWindow Window { get; init; }

    // char.go cueDraw multiplies offsets by the recipient's localscl, whereas
    // anim.go interprets the redirected window directly in stage coordinates.
    internal FighterStageEffectStyle InStageUnits(float scale) =>
        this with { OffsetX = OffsetX * scale, OffsetY = OffsetY * scale };
}

/// <summary>The active member's zero-based roster index and current identity in a team match.</summary>
public readonly record struct FighterTeamFrame(int MemberIndex, int CharacterId, int RoundsExisted);

/// <summary>Tag participation and current order for an authored member slot.</summary>
public readonly record struct FighterTagFrame(int LeaderSlot, int Order, bool Standby);

public sealed record FighterFrame(int Slot, int RunOrder, int State, int StateTime, int Action,
    AirFrameSample? Animation, AirFrameSample? Presented, CombatVector Position, CombatVector Velocity,
    int Facing, float StageScale, int Life, int HitPauseTime, bool Control, IReadOnlyList<string> Commands)
{
    public FighterRoundFrame Recovery { get; init; } = new();
    public int MaximumLife { get; init; }
    /// <summary>Whether the fighter is in a hit reaction at the fight-screen update, before new contacts.</summary>
    [JsonIgnore]
    public bool ReceivingHitForHud { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterTeamFrame? Team { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterTagFrame? Tag { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideLifeBar { get; init; }
    [JsonIgnore]
    public FighterMeterFrame PowerMeter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterMeterFrame? GuardMeter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterMeterFrame? StunMeter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideFace { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideName { get; init; }
    [JsonIgnore]
    public string? LiveDisplayName { get; init; }
    [JsonIgnore]
    public string? LiveLifebarName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TargetBindingFrame? TargetBinding { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? TargetIds { get; init; }
    internal float Score { get; init; }
    [JsonIgnore]
    public int VictoryQuoteIndex { get; internal init; } = -1;
    internal int? PaletteNumber { get; init; }
    internal bool ExecutionDisabled { get; init; }
    [JsonIgnore]
    public float ScoreTotal { get; init; }
    [JsonIgnore]
    public float AiLevel { get; init; }
    internal bool ScriptControlsAi { get; init; }
    public FighterHitMemory Hit { get; init; } = new();
    internal HitCheckBoxes? BeforePushBoxes { get; init; }
    // Stage-bound updates later in the tick can replace the boxes in Hit.
    internal HitCheckBoxes? CheckedBoxes { get; init; }
    public FighterScriptFrame? ScriptStart { get; init; }
    public CombatBoxTransform CollisionTransform { get; init; }
    public IReadOnlyList<SoundChannelFrame> SoundChannels { get; init; } = [];
    public float LocalScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? SpriteStageScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawScale? SpriteAirOffsetScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawScale? DrawScale { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDrawAngles? DrawAngles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterSpriteTransform? SpriteTransform { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterDepthProjection? DepthProjection { get; init; }
    /// <summary>Scripted Offset in stage units for this frame.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CombatVector SpriteOffset { get; init; }
    /// <summary>Horizontal hit reaction offset in stage units, applied only to the drawn pose.</summary>
    [JsonIgnore]
    public float HitShakeDrawOffsetX { get; init; }
    [JsonIgnore]
    public CombatVector SpriteOrigin => DepthProjection is { } depth
        ? new(depth.X + HitShakeDrawOffsetX, depth.Y, Position.Z * StageScale)
        : new(Position.X * StageScale + SpriteOffset.X + HitShakeDrawOffsetX,
            Position.Y * StageScale + SpriteOffset.Y, Position.Z * StageScale);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoreSuperPauseDarkening { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Invisible { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DrawUnder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ForeignAnimationSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ForeignSpriteSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FightFxArt { get; init; }
    public AirBox SizeBox { get; init; }
    public float ScreenLeft { get; init; }
    public float ScreenRight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterPaletteEffect? PaletteEffect { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterTransparency? Transparency { get; init; }
    [JsonIgnore]
    public SpriteShaderFrame? SpriteShader { get; init; }
    [JsonIgnore]
    public FighterTransparency DrawTransparency => FighterTransparency.ForDraw(Transparency, Presented);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpritePaletteMap? PaletteRemap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SpritePriority { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SpriteLayer { get; init; }
    [JsonIgnore]
    public float ShadowOffset { get; init; }
    /// <summary>The ground used for shadow fading, including drawing and depth offsets in stage units.</summary>
    [JsonIgnore]
    public float ShadowGround { get; init; }
    [JsonIgnore]
    public float ShadowDepthOffset { get; init; }
    [JsonIgnore]
    public bool HideShadow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterStageEffectStyle? ShadowStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterStageEffectStyle? ReflectionStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PausedDrawAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AfterImageFrame>? AfterImages { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? DebugClipboard { get; init; }
}

public sealed record CombatFrame(long Frame, int Tick, int RoundState, int Time, int RngState,
    TwoPlayerInputFrame Input, FighterFrame Player1, FighterFrame Player2)
{
    public RoundFrame Round { get; init; } = new();
    /// <summary>The battle reset its round clock after sampling this combat frame.</summary>
    [JsonIgnore]
    public bool RoundRestarted { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FighterFrame>? Partners { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PlayerSlotInput>? PartnerInputs { get; init; }
    internal (MatchTeam First, MatchTeam Second) Lineup { get; init; }
    internal (bool First, bool Second) SkippedAnalogInput { get; init; }
    [JsonIgnore]
    public int TotalFightTimeTicks { get; init; }
    /// <summary>GameTime read by character scripts when this logic tick began.</summary>
    [JsonIgnore]
    public int ScriptGameTime { get; init; }
    [JsonIgnore]
    internal int? PreMotifRngState { get; init; }
    [JsonIgnore]
    internal (int RngState, bool DialogueActive)? ArcadeMotifEnd { get; init; }
    [JsonIgnore]
    public MatchWinCounts WinCounts { get; init; }
    [JsonIgnore]
    public FightComboFrames Combos { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<HelperFrame>? Helpers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FighterFrame>? StageActors { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StageTick { get; init; }
    [JsonIgnore]
    public bool StageBackgroundPaused { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StagePaletteFrame? StagePalette { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpritePaletteMap? StagePaletteMap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterPaletteEffect? AllPalette { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentColorFrame? EnvironmentColor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, StageBackgroundLayerFrame>? StageBackgroundLayers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? SuperPauseBrightness { get; init; }
    public IReadOnlyList<HitContact> Contacts { get; init; } = Array.Empty<HitContact>();
    public float ViewLeft { get; init; }
    /// <summary>Vertical camera position at the end of the frame, in stage coordinates.</summary>
    [JsonIgnore]
    public float CameraY { get; init; }
    /// <summary>Simulation camera scale including the stage base scale.</summary>
    [JsonIgnore]
    public float CameraScale { get; init; } = 1;
    /// <summary>Stage base scale applied by the world sprite draw passes.</summary>
    [JsonIgnore]
    public float CameraBaseScale { get; init; } = 1;
    /// <summary>Scripted draw camera while the Zoom effect is active.</summary>
    [JsonIgnore]
    public CombatDrawCamera? ZoomDrawCamera { get; init; }
    // Keep the source centre: reconstructing it from two rounded edges loses precision.
    // Manual frames and old traces have only the edges and keep their existing fallback.
    [JsonIgnore]
    internal float? CapturedCameraX { get; init; }
    [JsonIgnore]
    public CombatDrawCamera DrawCamera => ZoomDrawCamera ??
        new(CapturedCameraX ?? (ViewLeft + ViewRight) / 2, CameraY, CameraScale / CameraBaseScale, CameraBaseScale);
    /// <summary>Vertical correction from anchoring zoom to the bottom, in stage coordinates.</summary>
    [JsonIgnore]
    public float CameraZoomAnchorY { get; init; }
    /// <summary>Stage-driven sprite translation after camera zoom, in stage units.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StageBackgroundPoint CameraOffset { get; init; }
    /// <summary>Unpaused updates since the last authored stage reset.</summary>
    [JsonIgnore]
    public int StageAnimationTicks { get; init; }
    [JsonIgnore]
    public StageModelFrame? StageModel { get; init; }
    [JsonIgnore]
    public FightStoryboardFrame? Storyboard { get; init; }
    public IReadOnlyList<CombatSoundEvent> SoundEvents { get; init; } = [];
    [JsonIgnore]
    public IReadOnlyList<CombatMusicCommand> MusicCommands { get; init; } = [];
    /// <summary>Whether character scripts asserted NoMusic on this battle frame.</summary>
    [JsonIgnore]
    public bool MusicPaused { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CombatStereoGain>? SoundStereoGains { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ForceFeedbackRequest>? ForceFeedback { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DialogueFrame? Dialogue { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ShutterRemaining { get; init; }
    [JsonIgnore]
    public int? FadeInTick { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideHud { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideBars { get; init; }
    /// <summary>Whether the round countdown is hidden for this frame.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideCountdown { get; init; }
    [JsonIgnore]
    public bool HideShadows { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideStageBackground { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideStageForeground { get; init; }
    public IReadOnlyList<ExplodFrame> Explods { get; init; } = [];
    public IReadOnlyList<ProjectileFrame> Projectiles { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FightTextFrame>? Texts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LifebarActionFrame>? LifebarActions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LifebarActionSound>? LifebarActionSounds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CombatVector Shake { get; init; }
    public float ViewRight { get; init; }

    public FighterFrame? FindPlayer(int slot) => slot switch
    {
        1 => Player1,
        2 => Player2,
        >= 9 => StageActors?.FirstOrDefault(actor => actor.Slot == slot),
        _ => Partners?.FirstOrDefault(partner => partner.Slot == slot),
    };
}

/// <summary>Normal-speed match with a separate input clock for the opening introduction.</summary>
public sealed partial class FightingMatch
{
    private readonly RoundTiming timing;
    private readonly MatchDefinition definition;
    private HorizontalMatchCamera camera;
    private readonly float stageScale;
    private Actor first;
    private Actor second;
    private MatchRoster roster = null!;
    private int intro;
    private RoundAnnouncementClock announcements;
    private int time, playedRoundTicks;
    private int tick;
    private int gameTime;
    private int turnsGameTimeOrigin;
    private int pausedStageTicks;
    private bool stageBackgroundPaused;
    private int stageTicksBeforeRound;
    private FightCombo? firstCombo, secondCombo;
    private MatchPause pause = new();
    private CombatRandom random;
    private CpuCommandInput? firstCpu, secondCpu;
    private bool useSecondOfflinePadForFirst;
    private MatchSoundChannels sounds;
    private MatchDialogue dialogue;
    private string? DisplayNameForDialogue(int slot) => FindRoot(slot)?.State.LiveDisplayName;
    private LifebarActionQueue? lifebarActions;
    private EnvironmentShake environmentShake = new();
    private CameraZoomEffect cameraZoomEffect = new();
    private StagePalette stagePalette;
    private EnvironmentColorFrame environmentColor;
    private StageBackgroundState stageBackgrounds;
    private MatchScore score;
    private List<ForceFeedbackRequest> feedback = new();
    private FightTextSlots fightTexts = new();
    private Queue<string> consoleHistory = new();

    /// <summary>Last PrintToConsole lines and script console diagnostics, oldest first.
    /// Observational only: a script checkpoint does not rewind this history.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ConsoleHistory => Array.AsReadOnly(consoleHistory.ToArray());

    public long NextFrame { get; private set; }
    /// <summary>The current synchronized session clock observed by the character script GameTime trigger.</summary>
    public int GameTime => gameTime;
    public int RngState => random.State;
    public bool IntroPending => NextFrame == 0 && (PendingScriptRestore?.intro ?? intro) > 0;
    public bool IntroAwaitingCancel => IntroPending && (PendingScriptRestore?.dialogue ?? dialogue).AwaitingCancel;
    public MatchStage Stage => camera.Stage;
    public BackgroundMusicTrack? StageMusic { get; private set; }
    public MatchScoreTotals RecordedScores => score.RecordedTotals;

    internal FightingMatch(MatchDefinition definition, int seed, float player1Ai, float player2Ai,
        int? player1WinsRequired = null, bool startAtIntro = false, int? trainingDifficulty = null, int preMatchTime = 0,
        int rollbackStartTime = 0, CombatMusicSetup music = default, bool synchronizedInput = false,
        Func<string, ScreenpackStoryboard?>? storyboardLoader = null)
    {
        this.definition = definition;
        loadFightStoryboard = storyboardLoader;
        externalInput = synchronizedInput;
        musicControllerExists = music.ControllerExists;
        canOpenMusicTrack = music.CanOpenTrack;
        probeMusicTrack = music.ProbeTrack;
        score = new(definition.Setup.ModeContext?.InitialScores ?? default);
        rollbackMatchTime = rollbackStartTime;
        turnsGameTimeOrigin = preMatchTime;
        gameTime = unchecked(preMatchTime + rollbackStartTime);
        WinStreaks = definition.Setup.InitialWinStreaks.GetValueOrDefault();
        WinCounts = definition.Setup.ModeContext?.InitialWinCounts ?? default;
        var quickWins = ModeContext?.QuickWinsRequired;
        firstWinsRequired = RequiredWins(definition.SecondSide, player1WinsRequired ?? quickWins?.Player1);
        secondWinsRequired = RequiredWins(definition.FirstSide, quickWins?.Player2);
        camera = new(definition.Stage, definition.FightWidth, definition.DisplayHeight);
        stageBackgrounds = new(Stage.BackgroundLayers, Stage.BackgroundActions, Stage.BackgroundControls,
            Stage.ModelManifest, Stage.GroundOffsetLink);
        stagePalette = new(Stage.BackgroundLayers.Select(layer => layer.Id).ToArray(), Stage.ResetBackground, Stage.BackgroundPalettes);
        timing = definition.Timing;
        stageScale = definition.FightWidth / (float)Stage.Width;
        intro = timing.StartWait + timing.ControlTime + 1;
        if (trainingDifficulty is { } difficulty)
        {
            initialTrainingDifficulty = Math.Clamp(difficulty, 1, 8);
            trainingDummy = new(initialTrainingDifficulty.Value);
        }
        time = trainingDifficulty.HasValue ? -1 : timing.TimeLimit;
        knockoutSlowRemaining = timing.KnockoutSlowTime;
        announcements = BeginRoundAnnouncements(skipFight: trainingDifficulty.HasValue);
        random = new(seed);
        dialogue = new(definition, random) { LiveDisplayName = DisplayNameForDialogue };
        lifebarActions = definition.FightActions is { } actions ? new(actions) : null;
        ResetCombos();
        firstCpu = CpuCommandInput.ForLevel(player1Ai);
        secondCpu = CpuCommandInput.ForLevel(player2Ai);
        int lastSlot = Math.Max(definition.FirstSide.HasPartnerSlots ? definition.FirstSide.Team.Size * 2 - 1 : 1,
            definition.SecondSide.HasPartnerSlots ? definition.SecondSide.Team.Size * 2 : 2);
        if (definition.ActiveStageSlots.Count != 0) lastSlot = definition.ActiveStageSlots[^1];
        sounds = new(definition.SoundCapacity, definition.FightEffects, lastSlot);
        first = CreateRoot(definition.FirstSide, definition.FirstSide.BattleStartIndex, player1Ai);
        second = CreateRoot(definition.SecondSide, definition.SecondSide.BattleStartIndex, player2Ai);
        first.State.CharacterId = definition.FirstPlayerId;
        second.State.CharacterId = definition.FirstPlayerId + (definition.FirstSide.HasPartnerSlots ? definition.FirstSide.Team.Size : 1);
        SetRoots(firstRound: true);
        // Apply each slot's own meter before linking shared team power. RestorePower clamps to the new fighter's limit.
        if (definition.Setup.ModeContext?.StartingPowerBySlot is { } startingPower)
            foreach (var actor in AllRootActors())
                if (startingPower.TryGetValue(actor.Slot, out int power)) actor.State.RestorePower(power);
        if (definition.Setup.ModeContext is { Player1TeamStartingLife: null, Player1StartingLife: { } startingLife })
            first.State.SetStartingLife(startingLife);
        foreach (var actor in roots) ApplyStartingStats(actor, freshMember: true, firstRound: true);
        if (ModeContext?.MaximumPower == true) SetDebugMaximumPower(true);
        ConnectActors();
        if (trainingDummy is not null)
            foreach (var actor in roots) actor.EnableTraining(actor == second ? trainingDummy : null);
        winPoseTime = timing.OverWinTime;
        forceWinTime = timing.ForceWinTime;

        // Before the first replay input, run both fighters through the actual introduction.
        // AdvanceRound precedes command sampling in System.action; leave the first playable
        // tick at that boundary so Step can supply its input even on frame zero.
        SaveRoundStart();
        AdvanceRound();
        nextActionPrepared = true;
        if (!startAtIntro)
        {
            while (IntroPending && !AssetRestartPending)
            {
                if (dialogue.AwaitingCancel)
                    throw new InvalidOperationException("The opening dialogue requires input. Use StartLive and StepIntro.");
                ApplyScriptCheckpoint();
                RunActors(new(-1, InputBits.None, InputBits.None));
                CompleteIntroTick();
            }
        }
    }

    private int RequiredWins(MatchDefinition.Side opponent, int? overrideWins = null)
    {
        if (opponent.IsTurns) return opponent.Team.Size;
        int normal = opponent.Team.Mode switch
        {
            TeamMode.Simul => definition.SimulMatchWins,
            TeamMode.Tag => definition.TagMatchWins,
            _ => definition.HasPartnerSlots ? definition.SingleMatchWins : 1,
        };
        return Math.Max(1, overrideWins ?? definition.Setup.MatchWins ?? normal);
    }

    /// <summary>Applies the original local sync-test's remapped port 2 to the human Arcade lead.</summary>
    public void UseSecondOfflinePadForFirst()
    {
        bool eligible = definition.ActivePlayerSlots.Count == 2 && !definition.HasTurnsReserves ||
            definition.HasOfflineCpuSimulPartner || definition.HasOfflineSharedTagPartner;
        if (externalInput || NextFrame != 0 || ModeContext?.Name != "arcade" ||
            !eligible || firstCpu is not null || secondCpu is null)
            throw new InvalidOperationException("This match has no remapped local team audit lead.");
        useSecondOfflinePadForFirst = true;
    }

    public CombatFrame StepIntro(InputBits player1 = InputBits.None, InputBits player2 = InputBits.None)
        => StepIntro(new TwoPlayerInputFrame(-1, player1, player2));

    public CombatFrame StepIntro(TwoPlayerInputFrame input) => StepIntroCore(input, null);

    /// <summary>Advances the opening with absolute samples for any active Simul partners.</summary>
    public CombatFrame StepIntro(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput> partners)
    {
        ArgumentNullException.ThrowIfNull(partners);
        ValidatePartnerInputs(partners);
        return StepIntroCore(input, partners);
    }

    /// <summary>Advances an opening actor tick with the desktop clock's collision order.</summary>
    public CombatFrame StepIntro(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order)
    {
        if (partners is not null) ValidatePartnerInputs(partners);
        return StepIntroCore(input, partners, order);
    }

    private CombatFrame StepIntroCore(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order = MatchRoundClockOrder.Direct)
    {
        RequireActiveAssetAttempt();
        if (!IntroPending) throw new InvalidOperationException("The opening introduction has finished.");
        ApplyScriptCheckpoint();
        if (order != MatchRoundClockOrder.Direct && !nextActionPrepared && AdvanceRoundBeforeActors(order))
            AdvanceRound(input.RoundSkipRequested);
        var frame = Capture(-1, RunActors(input with { Tick = -1 }, partners, order));
        return CompleteIntroTick(prepareNextAction: order == MatchRoundClockOrder.Direct)
            ? frame with { RoundRestarted = true, SoundEvents = sounds.Events() } : frame;
    }

    private bool CompleteIntroTick(bool prepareNextAction = true)
    {
        tick++;
        bool restarted = ApplyMatchRestart();
        if (prepareNextAction && !AssetRestartPending)
        {
            AdvanceRound();
            nextActionPrepared = true;
        }
        return restarted;
    }

    public CombatFrame Step(TwoPlayerInputFrame input) => StepCore(input, null);

    /// <summary>Advances a combat tick. Simul partners omitted from the samples receive neutral physical input.</summary>
    public CombatFrame Step(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput> partners)
    {
        ArgumentNullException.ThrowIfNull(partners);
        ValidatePartnerInputs(partners);
        return StepCore(input, partners);
    }

    /// <summary>Advances one combat tick with the desktop clock's collision order.</summary>
    public CombatFrame Step(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order)
    {
        if (partners is not null) ValidatePartnerInputs(partners);
        return StepCore(input, partners, order);
    }

    private CombatFrame StepCore(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order = MatchRoundClockOrder.Direct, Action<CombatCollisionObservation>? observe = null)
    {
        PrepareCombatAction(input, order);
        return CaptureCombatTick(RunActors(input, partners, order, observe), observe);
    }

    private void PrepareCombatAction(TwoPlayerInputFrame input, MatchRoundClockOrder order)
    {
        RequireActiveAssetAttempt();
        if (IntroPending) throw new InvalidOperationException("Advance the opening with StepIntro before frame zero.");
        if (input.Tick != NextFrame)
            throw new ArgumentException($"Expected match input {NextFrame}, received {input.Tick}.", nameof(input));
        if (Complete) throw new InvalidOperationException("The match is over.");
        ApplyScriptCheckpoint();
        if (!nextActionPrepared)
        {
            if (RoundReadyToAdvance) NextRound();
            if (AdvanceRoundBeforeActors(order)) AdvanceRound(input.RoundSkipRequested);
        }
    }

    private CombatFrame CaptureCombatTick(ActorTick action, Action<CombatCollisionObservation>? observe)
    {
        var frame = Capture(NextFrame++, action);
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.FrameCaptured, frame.Frame));
        tick++;
        return ApplyMatchRestart() ? frame with { RoundRestarted = true, SoundEvents = sounds.Events() } : frame;
    }

    // The reference keeps pre-intro and the negative/outro clock on the actor pass,
    // but the authored round announcement/control and live countdown follow tickNextFrame.
    private bool AdvanceRoundBeforeActors(MatchRoundClockOrder order) =>
        order != MatchRoundClockOrder.LaterCollision || intro < 0 || intro > timing.ControlTime;

    private void RequireActiveAssetAttempt()
    {
        if (pendingLocalAction.HasValue)
            throw new InvalidOperationException("Finish the pending local action before advancing the next tick.");
        if (AssetRestartPending)
            throw new InvalidOperationException("Replace the battle assets before advancing the next tick.");
    }

    private CombatFrame Capture(long frame, ActorTick input, bool sampleStereo = true) =>
        new(frame, tick, RoundState, time, random.State, input.Leads,
            first.Sample(definition.HasTurns || definition.HasPartnerSlots), second.Sample(definition.HasTurns || definition.HasPartnerSlots))
        {
            Partners = roots.Length == 2 ? null : Array.AsReadOnly(roots.Skip(2).Select(actor => actor.Sample(sampleTeam: true)).ToArray()),
            PartnerInputs = input.Partners is null ? null : Array.AsReadOnly(input.Partners),
            SkippedAnalogInput = input.SkippedAnalogInput,
            Lineup = (roster.Team(1), roster.Team(2)),
            Round = SampleRound(), StageTick = pausedStageTicks == 0 ? null : tick - pausedStageTicks,
            StageBackgroundPaused = stageBackgroundPaused,
            TotalFightTimeTicks = (definition.Setup.ModeContext?.InitialTimeTicks ?? 0) + ElapsedMatchTicks,
            ScriptGameTime = input.ScriptGameTime,
            PreMotifRngState = input.PreMotifRngState,
            WinCounts = WinCounts,
            Combos = new(firstCombo?.Capture(first.State.HideCombo), secondCombo?.Capture(second.State.HideCombo)),
            StagePalette = stagePalette.Capture(),
            StagePaletteMap = stagePalette.Mapping,
            AllPalette = stagePalette.All,
            EnvironmentColor = environmentColor.Time == 0 ? null : environmentColor,
            StageBackgroundLayers = stageBackgrounds.Capture(),
            StageModel = stageBackgrounds.Model?.Capture(),
            Storyboard = storyboardFrame,
            SuperPauseBrightness = pause.Super.IsActive && pause.SuperBrightness < 1 ? pause.SuperBrightness : null,
            SoundEvents = sounds.Events(),
            MusicCommands = musicCommands.Count == 0 ? [] : musicCommands.ToArray(),
            MusicPaused = !startedPostMatch && roundAssertions.Has(RoundAssertion.NoMusic),
            SoundStereoGains = sampleStereo && definition.StereoEffects && definition.PanningRange != 0
                ? sounds.CaptureStereo(camera.ViewLeft, camera.ViewWidth,
                    definition.PanningRange, id => roster.PlayerById(id)?.MatchPosition.X) : null,
            Contacts = contacts, ViewLeft = camera.ViewLeft / stageScale, ViewRight = camera.ViewRight / stageScale,
            CameraScale = camera.Scale, CameraBaseScale = camera.BaseScale, CameraY = camera.Vertical.Position / stageScale,
            CapturedCameraX = camera.Center / stageScale,
            ZoomDrawCamera = cameraZoomEffect.Capture(camera, stageScale),
            CameraZoomAnchorY = camera.Vertical.ZoomAnchorCorrection / stageScale,
            CameraOffset = new(camera.OffsetX / stageScale, camera.OffsetY / stageScale),
            StageAnimationTicks = stageTicksBeforeRound + tick + 1 - pausedStageTicks,
            ForceFeedback = feedback.Count == 0 ? null : Array.AsReadOnly(feedback.ToArray()),
            Projectiles = SampleProjectileDrawFrames(),
            Texts = fightTexts.Capture(stagePalette.All),
            Shake = environmentShake.Offset with { X = environmentShake.Offset.X / stageScale,
                Y = environmentShake.Offset.Y / stageScale },
            Dialogue = dialogue.Frame, ShutterRemaining = shutterRemaining, FadeInTick = fadeInTick,
            LifebarActions = lifebarActions?.Capture(first.State.HideLifebarActions, second.State.HideLifebarActions),
            LifebarActionSounds = lifebarActions?.CaptureSounds(),
            HideHud = dialogue.HideHud, HideBars = roundAssertions.Has(RoundAssertion.NoBarDisplay),
            HideCountdown = roundAssertions.Has(RoundAssertion.NoTimeDisplay),
            HideShadows = roundAssertions.Has(RoundAssertion.GlobalNoShadow),
            HideStageBackground = roundAssertions.Has(RoundAssertion.NoBackground),
            HideStageForeground = roundAssertions.Has(RoundAssertion.NoForeground),
            Helpers = CaptureHelpers(), Explods = CaptureExplods(),
            StageActors = stageActors.Length == 0 ? null : Array.AsReadOnly(stageActors.Select(actor => actor.Sample()).ToArray())
        };

    private IReadOnlyList<ExplodFrame> CaptureExplods()
    {
        if (helpers.Count == 0 && retiredHelperEffects.Count == 0 &&
            AllRootActors().All(actor => actor.State.Explods.Count == 0)) return [];
        return Array.AsReadOnly(AllRootActors().Where(actor => !actor.ExecutionDisabled).SelectMany(actor => actor.State.Explods)
            .Concat(HelperEffectOwners().SelectMany(state => state.Explods)).Select(SampleExplodDrawFrame).ToArray());
    }

    private int RoundState => advancedSettlement || intro > timing.ControlTime + 1 ? 0 : intro > 0 ? 1
        : intro == 0 || finish == RoundFinish.Pending ? 2 : intro < -timing.OverWaitTime ? 4 : 3;

    private Actor CreateRoot(MatchDefinition.Side side, int index, float aiLevel, Actor? previous = null)
    {
        bool replacesMember = previous is not null && previous.State.MemberIndex != index;
        var member = side[index];
        int slot = side.HasPartnerSlots ? side.Team.Leader + index * 2 : side.Team.Leader;
        var actor = new Actor(member.Fighter, Stage.Spawn(slot), Stage, slot, definition.FightWidth, random, camera, sounds,
            definition.OpposingDirections, definition.FightVisuals, definition.ExplodLimit, definition.ProjectileLimit,
            aiLevel, replacesMember ? null : previous);
        actor.State.MemberIndex = index;
        if (side.Team.Leader == 1 && (previous is null || replacesMember) &&
            definition.Setup.ModeContext?.Player1TeamStartingLife?[index] is { } startingLife)
            actor.State.SetStartingLife(startingLife);
        if (replacesMember) actor.State.RestorePower(previous!.State.Power);
        return actor;
    }

    private void ApplyStartingStats(Actor actor, bool freshMember, bool firstRound)
    {
        var state = actor.State;
        if (ModeContext?.StartingStatsFor(state.TeamSide, state.MemberIndex) is not { } stats) return;
        if (freshMember && stats.Life is { } life and not -1) state.SetStartingLife(life);
        if (firstRound && stats.Power is { } power and not -1) state.RestorePower(power);
        state.RestoreStunMeters(stats.DizzyPoints is > 0 ? stats.DizzyPoints : null,
            stats.GuardPoints is > 0 ? stats.GuardPoints : null);
    }

    private void ConnectActors(bool keepIdTracker = false)
    {
        fightTexts.Clear();
        ResetHelpers(keepPreserved: true);
        if (!keepIdTracker) lastCharacterId = AllRootActors().Max(actor => actor.State.ScriptId);
        var previousRoster = roster;
        roster = new MatchRoster(definition.FirstSide.Team, definition.SecondSide.Team,
            // Power sharing still selects a side leader in 1v1 when a script switches sides.
            definition.TeamPowerShare, definition.TeamLifeShare);
        foreach (var actor in AllRootActors()) roster.Register(actor.State);
        if (definition.HasTag && previousRoster is not null) roster.RestoreTagOrder(previousRoster);
        foreach (var actor in roots)
        {
            actor.TrackOpponent(OpposingLeader(actor));
            ConnectScriptServices(actor.State);
            var side = actor.State.TeamSide == 1 ? definition.FirstSide : definition.SecondSide;
            int defaultPalette = actor == second && first.Fighter.Program == second.Fighter.Program ? 2 : 1;
            actor.State.InitializeBattlePalette(side[actor.State.MemberIndex].Palette ?? defaultPalette);
        }
        foreach (var actor in stageActors)
        {
            actor.TrackOpponent(first);
            ConnectScriptServices(actor.State);
            actor.State.InitializeBattlePalette(1);
        }
        ConnectPreservedHelpers();
        environmentShake.Clear();
        cameraZoomEffect.Clear();
    }

    private void ConnectScriptServices(FighterStateMachine state)
    {
        var mode = definition.Setup.ModeContext ?? MatchModeContext.Standalone;
        state.ModeContext = trainingDummy is not null ? mode with { Name = "training" } : mode;
        state.RoundNumber = roundNumber;
        state.ConfigureFightText(definition.ScriptFightAspect, definition.TextLimit);
        RebindScriptServices(state);
    }

    private int ReadSynchronizedHostSlot()
    {
        if (!externalInput) return 0; // Local play has no host.
        // Fixed Go char.go: isHost scans all 12 AI slots, including unfilled slots (level 0).
        // Its all-CPU fallback is the first slot; this is not the local network peer's role.
        const int upstreamPlayerSlots = 12;
        for (int slot = 1; slot <= upstreamPlayerSlots; slot++)
            if ((roster.Player(slot)?.AiLevel ?? 0f) == 0f) return slot;
        return 1;
    }

    private void AppendConsoleLine(string line)
    {
        if (definition.ScriptConsoleRows == 0) return;
        consoleHistory.Enqueue(line);
        if (consoleHistory.Count > definition.ScriptConsoleRows) consoleHistory.Dequeue();
    }

    private void RebindScriptServices(FighterStateMachine state)
    {
        state.FightTexts = fightTexts;
        state.AppendConsoleLine = AppendConsoleLine;
        state.ReadMaximumPower = () => MaximumPower;
        state.ReadLastPlayerId = () => lastCharacterId;
        state.ReadSynchronizedHostSlot = ReadSynchronizedHostSlot;
        state.ReadFightTime = () => ReadMatchTime(collisionTickPending: false);
        state.ScriptedPause = pause;
        state.MatchAssertions = roundAssertions;
        state.ReadMatchOver = () => MatchOver;
        state.ReadWinStreaks = () => WinStreaks;
        state.ReadRoundDecision = ReadRoundDecision;
        // Rebind to this match after copying/rollback, not the previous round clock.
        state.ReadMusicScriptState = ReadMusicScriptState;
        state.ReadRoundAnnouncement = () => announcements.Capture();
        state.ScriptRoundTiming = timing;
        state.ScriptFightScreenInfo = definition.ScriptFightScreenInfo;
        state.MotifVariables = definition.MotifVariables;
        state.MatchGameOptions = definition.GameOptions;
        state.ReadSignedRoundClock = () => intro;
        state.ReadGameBarsHidden = () => debugLifebarHidden || dialogue.HideHud;
        state.ReadIntroState = ReadScriptIntroState;
        state.ReadOutroState = ReadScriptOutroState;
        state.GetScriptContinuePhase = () => scriptContinuePhase;
        state.GetScriptVictoryActive = () => scriptVictoryActive;
        state.GetScriptResultsActive = () => scriptResultsActive;
        state.GetScriptDemoActive = () => scriptDemoActive;
        state.MotifActivity = MotifActivity;
        state.PermitCharacterFileIo = () => !externalInput;
        state.VisitSharedScriptArgumentGroup = width => scriptArgumentScratch.Visit(width);
        state.ReadDecisiveRound = IsDecisiveRound;
        state.ReadRoundTimer = ReadRoundTimer;
        state.ReadTimeTotal = ReadScriptTimeTotal;
        state.SetRoundTimer = value => time = Math.Clamp(value, 0, timing.TimeLimit);
        state.ReadKnockoutSlowTime = () => ActiveKnockoutSlowTime;
        // System.resetFrameTime resets this tick at every round, independently of GameTime and the fight timer.
        state.ReadRoundTime = () => tick;
        state.ReadDebugMode = ReadScriptDebugMode;
        state.RequestMatchRestart = QueueMatchRestart;
        state.RequestScriptCheckpoint = QueueScriptCheckpoint;
        state.StartStoryboard = StartFightStoryboard;
        state.ReadCameraZoom = () => camera.Scale;
        state.ScriptCamera = camera;
        state.ScriptBackgrounds = stageBackgrounds;
        state.Dialogue = dialogue;
        state.LifebarActions = lifebarActions;
        state.Shake = environmentShake;
        state.Zoom = cameraZoomEffect;
        state.BackgroundPalette = stagePalette;
        state.SetEnvironmentColor = effect => environmentColor = effect;
        state.Scores = score;
        state.RequestFeedback = feedback.Add;
        state.RequestMusic = RequestMusic;
        state.ReadMusicController = () => musicControllerExists;
        state.ReadScriptMusic = ReadScriptMusic;
        state.BeginHelper = BeginHelper;
    }

    private float cameraInterpolation = 1;
    private float? firstExplodFraction;

    /// <summary>Samples the world once per desktop pass, before a possible actor step.
    /// A non-actor pass never publishes another combat frame or advances effect timers.</summary>
    public void AdvanceWorldPresentation(DesktopMatchClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        AdvanceCameraPresentation(clock.PositionInterpolation, clock.LogicPending);

        // A disabled interpolation setting still has non-terminal passes.
        // Only the clock decides whether this pass closes the movement.
        float? fraction = clock.CompletesLogicTick ? null : cameraInterpolation;
        if (clock.LogicPending)
        {
            firstExplodFraction = Complete ? null : fraction;
            return;
        }

        // Explod.update runs after the camera even between two actor passes.
        // Do not rerun controllers, movement, audio or the publication step.
        SamplePausingExplods(fraction);
    }

    private void SamplePausingExplods(float? fraction)
    {
        foreach (var actor in AllRootActors())
            if (!actor.ExecutionDisabled) actor.State.SamplePausingExplods(fraction);
        foreach (var owner in HelperEffectOwners()) owner.SamplePausingExplods(fraction);
    }

    /// <summary>Advances camera tracking on presentation passes between combat ticks.</summary>
    public void AdvanceCameraPresentation(float interpolation, bool logicPending)
    {
        if (!float.IsFinite(interpolation) || interpolation is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(interpolation));
        cameraInterpolation = definition.InterpolatesPositions ? interpolation : 1;
        if (logicPending || characterRunOrder.Count == 0 || roundAssertions.Has(RoundAssertion.CameraFreeze)) return;
        var (left, right, highest, lowest) = SampleCameraTracking();
        camera.Update(left, right, highest, lowest);
    }

    private (CameraTracking? Left, CameraTracking? Right, float? Highest, float? Lowest) SampleCameraTracking(
        bool resetsPush = true)
    {
        CameraTracking? left = null, right = null;
        float? highest = null, lowest = null;
        foreach (var actor in characterRunOrder)
        {
            bool trackable = camera.Tracks(actor.State);
            if (trackable && !actor.State.DestroyRequested && actor.State.TeamSide is 1 or 2 &&
                actor.TrackCamera(cameraInterpolation) is { } track)
            {
                if (left is null || track.Left < left.Value.Left) left = track;
                if (right is null || track.Right > right.Value.Right) right = track;
            }
            if (actor.TrackCameraY(cameraInterpolation, resetsPush) is not { } point || !trackable) continue;
            highest = Math.Min(highest ?? point, point);
            lowest = Math.Max(lowest ?? point, point);
        }
        return (left, right, highest, lowest);
    }

    private readonly record struct ActorTick(TwoPlayerInputFrame Leads, PlayerSlotInput[]? Partners,
        int ScriptGameTime, int PreMotifRngState, (bool First, bool Second) SkippedAnalogInput = default);

    private ActorTick RunActors(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null,
        MatchRoundClockOrder order = MatchRoundClockOrder.Direct, Action<CombatCollisionObservation>? observe = null)
    {
        var action = RunActorAction(input, partners);
        var tracking = SampleCameraTracking();
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.ActorsUpdated, NextFrame));
        AdvanceRoundAtCollision(order, input);
        MoveProjectiles();
        ResolveCollisions(NextFrame, observe);
        TickCollisionActors();
        UpdateCameraAndClamp(tracking);
        TickNeutralActors();
        AdvanceCollisionEffects(unchecked(gameTime + 1));
        CommitCombatTime();
        SkipCharacterIntro(input.RoundSkipRequested);
        fightTexts.Advance();
        AdvanceKnockoutSlowdown();
        ObservePhase(CombatPhase.Speed);
        int preMotifRngState = random.State;
        AdvanceBattleMotif(input, partners);
        RecordRollbackRoundState();
        return action with { PreMotifRngState = preMotifRngState };
    }

    private ActorTick RunActorAction(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        bool completesTick = true)
    {
        // Split Arcade actions may return several draw samples before entering collision.
        if (!completesTick)
            foreach (var actor in roots) actor.BeforePushBoxes = null;
        nextActionPrepared = false;
        int scriptGameTime = gameTime;
        camera.BeginDepthTick();
        // System.action decrements EnvColor before running character controllers, even during a pause.
        if (environmentColor.Time > 0) environmentColor = environmentColor with { Time = environmentColor.Time - 1 };
        AdvanceStageMusic();
        // The stage and timer consume the previous pause state. Characters use the updated timer.
        stageBackgroundPaused = pause.StopsBackground;
        if (stageBackgroundPaused) pausedStageTicks++;
        else stageBackgrounds.Step(stagePalette);
        pause.BeginCharacterTick();
        // The round logic has consumed the previous tick's global flags.
        roundAssertions.BeginTick(pause.IsActive);
        feedback.Clear();
        musicCommands.Clear();
        sounds.BeginTick(tick, gameTime);
        lifebarActions?.BeginTick();
        var physicalInput = input;
        if (roundNumber > 1 && tick == 0) sounds.StopAll();
        SortRoots();
        bool inputWait = time == 0 || intro <= -timing.OverWaitTime && winPoseTime >= 0;
        // GGPO snapshots the generated pad inputs before either player's new command update.
        var remappedLeadPad = useSecondOfflinePadForFirst ? secondCpu?.HeldButtons : null;
        // CharList.commandUpdate samples controllers by player slot, regardless of action priority.
        var playerCpu = !first.ExecutionDisabled ? first.State.SelectInputCpu(firstCpu) : null;
        if (playerCpu is not null)
            input = input with
            {
                Player1 = playerCpu.Sample(first.State, random, intro, RoundState, first.CanUpdateCommands(inputWait)),
                Analog1 = default,
            };
        if (!second.ExecutionDisabled && second.State.SelectInputCpu(trainingDummy?.ActiveCpu ?? secondCpu) is { } opponentCpu)
            input = input with
            {
                Player2 = opponentCpu.Sample(second.State, random, intro, RoundState, second.CanUpdateCommands(inputWait)),
                Analog2 = default,
            };
        var firstButtons = playerCpu is null ? remappedLeadPad ?? input.Player1 : input.Player1;
        bool firstReadAxes = first.UpdateCommands(new(1, firstButtons, input.Analog1), RoundState, inputWait);
        bool secondReadAxes = second.UpdateCommands(new(2, input.Player2, input.Analog2), RoundState, inputWait);
        // A human Tag partner follows the same effective lead command, not the
        // unremapped physical sample. CPU partners still generate their own commands.
        var sharedLeadInput = playerCpu is null && remappedLeadPad.HasValue
            ? physicalInput with { Player1 = firstButtons } : physicalInput;
        var sampledPartners = SamplePartners(sharedLeadInput, partners, inputWait);
        foreach (var actor in stageActors)
        {
            var cpu = actor.State.SelectInputCpu(null);
            var buttons = cpu?.Sample(actor.State, random, intro, RoundState, actor.CanUpdateCommands(inputWait)) ?? InputBits.None;
            actor.UpdateCommands(new(actor.Slot, buttons), RoundState, inputWait);
        }
        SampleHelperInputs(input with { Player1 = firstButtons }, sampledPartners, inputWait);
        ObservePhase(CombatPhase.Input, firstButtons, input.Player2);
        PrepareCharacterActions();
        bool protectRoundLife = RoundDamageProtected;
        RunCharacterActions(protectRoundLife);
        stagePalette.Step(pause.StopsBackground);
        if (completesTick) TickStageControllers();
        foreach (var actor in rootRunOrder) FinishActions(actor);
        foreach (var actor in stageActors) FinishActions(actor);
        // Helpers finish later in this implementation. Do not imply their actions have ended.
        ObservePhase(CombatPhase.RootsActionEnd);
        // Char.update can award one attacker per side in the same update pass before the global flag locks.
        roundAssertions.SetFirstAttack(FirstAttackerAgainst(2), FirstAttackerAgainst(1));
        environmentShake.Advance();
        cameraZoomEffect.Advance();
        // Char.update follows an ancestor after character actions, in run order. Target binds follow the attacker's action.
        foreach (var actor in characterRunOrder)
            if (!actor.ExecutionDisabled && !actor.State.DestroyRequested) actor.State.UpdateNonTargetBinding();
        foreach (var actor in rootRunOrder) UpdateActor(actor);
        foreach (var actor in stageActors) UpdateActor(actor);
        FinishHelperActions();
        var combos = roster.EndCharacterActions();
        firstCombo?.Step(roster.ComboCount(1), combos.First);
        secondCombo?.Step(roster.ComboCount(2), combos.Second);
        lifebarActions?.Step();
        foreach (var actor in roots) actor.SampleFightScreenState();
        return new(input, sampledPartners, scriptGameTime, random.State, (!firstReadAxes, !secondReadAxes));

        int FirstAttackerAgainst(int defender)
        {
            foreach (var target in characterRunOrder)
            {
                var fighter = target.State;
                if (!target.ExecutionDisabled && !fighter.DestroyRequested && fighter.TeamSide == defender &&
                    fighter.MoveType == 'H' && !fighter.GetHitGuarded && fighter.HitSourcePlayerNumber > 0)
                    return fighter.HitSourcePlayerNumber;
            }
            return 0;
        }
    }

    private void AdvanceRoundAtCollision(MatchRoundClockOrder order, TwoPlayerInputFrame physicalInput)
    {
        if (order == MatchRoundClockOrder.LaterCollision && intro >= 0 && intro <= timing.ControlTime)
            AdvanceRound(physicalInput.RoundSkipRequested);
    }

    private void ResolveCollisions(long frame, Action<CombatCollisionObservation>? observe)
    {
        ObservePhase(CombatPhase.CollisionBegin);
        ResolveProjectileClashes();
        ObservePhase(CombatPhase.Collision);
        // Go observes the roots on entry to collisionDetection. Push and rebind
        // can change both position and facing before the separate hit check.
        foreach (var actor in roots) actor.BeforePushBoxes = actor.ReadCollisionGeometry();
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.BeforePush, frame));
        PrepareCollisionOrderAndResolvePush();
        ResolveHits(observe is null && PhaseObserved is null ? null : () =>
        {
            ObservePhase(CombatPhase.HitCheck);
            observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.HitCheck, frame));
        });
        ResolveProjectileHits();
        ObservePhase(CombatPhase.CollisionEnd);
        observe?.Invoke(CaptureCollisionObservation(CombatCollisionBoundary.ContactsResolved, frame));
    }

    private void TickStageControllers()
    {
        if (!pause.StopsBackground) stageBackgrounds.TickControllers();
    }

    private void TickCollisionActors()
    {
        foreach (var actor in collisionActors) actor.TickAfterCollisions();
        foreach (var actor in collisionActors) actor.State.ClearStrikeMarker();
        FinishProjectiles();
    }

    private void UpdateCameraAndClamp((CameraTracking? Left, CameraTracking? Right, float? Highest, float? Lowest) tracking)
    {
        UpdateCamera(tracking);
        ClampToCamera();
    }

    private void UpdateCamera((CameraTracking? Left, CameraTracking? Right, float? Highest, float? Lowest) tracking)
    {
        if (!roundAssertions.Has(RoundAssertion.CameraFreeze))
            camera.Update(tracking.Left, tracking.Right, tracking.Highest, tracking.Lowest);
        else
            camera.RefreshFrozenProjection();
        // ScreenPos reads the previous camera during actor controllers. Commit
        // the new offset for the current draw and the following script pass.
        camera.StageMotion = stageBackgrounds.CameraOffset;
    }

    private void ClampToCamera()
    {
        foreach (var actor in rootRunOrder) actor.ApplyStageBounds();
        foreach (var helper in helpers) helper.ApplyStageBounds();
    }

    private void TickNeutralActors()
    {
        foreach (var actor in stageActors) actor.TickAfterCollisions();
        foreach (var helper in helpers)
            if (helper.State.TeamSide == 0) helper.TickAfterCollisions();
    }

    private void AdvanceCollisionEffects(int effectGameTime)
    {
        foreach (var actor in AllRootActors()) AdvanceActorEffects(actor, effectGameTime);
        AdvanceHelperEffects(effectGameTime);
        firstExplodFraction = null;
    }

    // System.globalTick advances matchTime before speed selection. GameTime includes a
    // pre-match offset, so preserve the offset even when a tick spans several draws.
    private void CommitCombatTime()
    {
        rollbackMatchTime = unchecked(rollbackMatchTime + 1);
        gameTime = unchecked(gameTime + 1);
        ObservePhase(CombatPhase.Commit);
    }

    private void AdvanceBattleMotif(TwoPlayerInputFrame physicalInput, IReadOnlyList<PlayerSlotInput>? partners)
    {
        // System.uiAction observes the new intro counter on the tick that the shutter closes.
        bool wasMatchEndDialogue = dialogue.AtMatchEnd;
        dialogue.Advance(physicalInput, partners, intro == timing.ControlTime && roundNumber == 1,
            ShouldStartMatchEndDialogue);
        if (dialogue.AtMatchEnd && !wasMatchEndDialogue) fadeOutTick = null;
        else if (wasMatchEndDialogue && !dialogue.Active && fadeOutTick is null && timing.FadeOutDuration > 0)
            fadeOutTick = 0;
        AdvanceFightStoryboard(physicalInput, partners);
    }

    private static void FinishActions(Actor actor)
    {
        if (actor.ExecutionDisabled) return;
        actor.ApplyKnockout();
        // Char.actionFinish samples depth after movement and clears contact flags.
        actor.CacheDepthScale();
        actor.State.ClearContactFrameFlags();
    }

    private static void UpdateActor(Actor actor)
    {
        if (actor.ExecutionDisabled) return;
        // Char.update clears the last collision's override selection after actors read it.
        actor.State.ClearAppliedHitOverride();
        actor.State.SampleHitReaction();
        if (!actor.State.PausedByController) actor.State.StepPaletteEffect();
        // The hit offset participates in collision before the final screen and stage clamp.
        actor.ApplyHitPositionOffset();
        actor.State.ClearRecoveredTargets();
        // Char.update commits defense after both actors run their state scripts and before collision.
        actor.State.UpdateDefense();
        actor.State.ClearExpiredPauseMoveTime();
    }

    private bool ExplodBarsHidden => dialogue.HideHud || roundAssertions.Has(RoundAssertion.NoBarDisplay);

    private void AdvanceActorEffects(Actor actor, int effectGameTime)
    {
        if (actor.ExecutionDisabled) return;
        actor.State.AdvanceExplods(effectGameTime, ExplodBarsHidden, firstExplodFraction,
            pendingLocalAction?.LastExplodFraction);
        actor.AdvanceAfterImages(definition.AfterImageLimit);
    }

    private void AdvanceRound(bool skipRequested = false)
    {
        if (roundAssertions.Has(RoundAssertion.RoundFreeze)) return;
        if (fadeOutTick is { } outgoing) fadeOutTick = outgoing < timing.FadeOutDuration ? outgoing + 1 : null;
        else if (fadeInTick is { } incoming) fadeInTick = incoming < timing.FadeIn.Time ? incoming + 1 : null;
        AdvanceIntroShutter();
        // FightScreenRound.act/handleRoundIntro schedules the calls before round control.
        if (intro > timing.ControlTime)
        {
            intro--;
            if (intro == timing.ControlTime && roundAssertions.Has(RoundAssertion.Intro))
                intro++;
            return;
        }
        if (dialogue.Active || shutterRemaining > 0) return;
        if (announcements.AdvanceIntro(roundAssertions) && intro > 1) intro = 1;
        RecordFinishedFightTimer();
        if (!presentationDrivesAnnouncements) AdvanceOutroPresentation(1, logicPending: true);

        if (intro > 0)
        {
            if (!announcements.FightStarted) return;
            if (intro == timing.ControlTime)
                foreach (var actor in roots)
                    if (!actor.State.KeepsIntroState) actor.ResetPosition();
            if (--intro == 0)
                foreach (var actor in roots) actor.State.EnableRoundControl();
        }
        if (intro == 0 && !pause.IsActive && !roundAssertions.Has(RoundAssertion.TimerFreeze))
        {
            if (time > 0) time--;
            playedRoundTicks++;
        }
        if (intro <= 0) AdvanceOutro(skipRequested);
    }

    private (int Remaining, int Elapsed) ReadRoundTimer() =>
        (time, timing.TimeLimit > 0 && time >= 0 ? timing.TimeLimit - time : playedRoundTicks);

    private sealed partial class Actor
    {
        private readonly MatchDefinition.Fighter definition;
        private readonly StageSpawn spawn;
        private MatchStage stage => camera.Stage;
        private HorizontalMatchCamera camera;
        private float oldX, oldXScale, oldY, trackedY;
        private bool pushed;
        private readonly int slot;
        private readonly float stageScale;
        private float charScale => State.LocalScale;
        private float bodyScale => State.HomeLocalScale;
        private readonly float originRatio;
        private CombatVector position { get => State.MatchPosition; set => State.MatchPosition = value; }
        private FighterScriptFrame? scriptStart;
        private bool receivingHitForHud;
        internal int Slot => slot;
        internal bool ExecutionDisabled => State.ExecutionDisabled;
        internal int Facing => State.Facing;
        internal MatchDefinition.Fighter Fighter => definition;
        internal FighterStateMachine State { get; private set; }
        internal static int CompareRunOrder(Actor left, Actor right)
        {
            int byPriority = right.State.RunPriority.CompareTo(left.State.RunPriority);
            return byPriority != 0 ? byPriority : left.State.ScriptId.CompareTo(right.State.ScriptId);
        }

        internal Actor(MatchDefinition.Fighter definition, StageSpawn spawn, MatchStage stage, int slot, float gameWidth,
            CombatRandom random, HorizontalMatchCamera camera, MatchSoundChannels sounds,
            OpposingDirectionResolution opposingDirections, FightEffectVisuals? fightVisuals, int explodLimit, int projectileLimit,
            float aiLevel, Actor? previousRound = null, bool skipPositionReset = false, int? teamSide = null,
            int initialState = 5900)
        {
            this.definition = definition;
            this.spawn = spawn;
            this.camera = camera;
            this.slot = slot;
            float localcoord = definition.Width / (gameWidth / 320f);
            float homeScale = 320f / localcoord;
            stageScale = gameWidth / (float)stage.Width;
            originRatio = 320f / gameWidth;
            State = new(definition.Program, initialState, random, sounds, slot, opposingDirections, aiLevel,
                previousRound?.State.CharacterMap, homeScale, definition.Life, gameWidth, teamSide);
            State.HomeArt = definition.Art;
            State.ConfigurePowerMax(definition.SharedPowerMax);
            State.ConfigureExplods(fightVisuals, explodLimit, charScale / stageScale, gameWidth / charScale,
                stage.GroundLine * stageScale / charScale, new(definition.Size.DrawX, definition.Size.DrawY, 0));
            State.ConfigureProjectiles(projectileLimit);
            State.ConfigureCollisionSize(definition.Size);
            BindScriptGeometry();
            SizeBox = definition.Size.At(State.StateType);
            if (previousRound is not null)
            {
                State.RoundsExisted = previousRound.State.RoundsExisted + 1;
                State.PaletteRemap = previousRound.State.PaletteRemap;
                // The new roster links shared meters after all fighters are reconstructed.
                State.RestorePower(previousRound.State.StoredPower);
                State.RestoreRoundPersistentState(previousRound.State);
            }
            if (!skipPositionReset) ResetPosition();
        }

        private void BindScriptGeometry()
        {
            State.TargetLifeChange = ApplyTargetLifeChange;
            State.BodyBoxForTriggers = FirstSizeBox;
            State.CollisionBoxesForTriggers = ReadCollisionBoxesForTriggers;
            State.ScreenLimitsForTriggers = () => (ScreenLeft, ScreenRight);
            State.StageLimitsForTriggers = ReadStageLimits;
        }

        internal void ResetPosition()
        {
            unboundSpriteEnd = null;
            var start = slot is 1 or 2 ? stage.Spawn(slot) : spawn;
            State.SetFacing(start.Facing);
            position = new(start.Position.X * stageScale / charScale, start.Position.Y * stageScale / charScale,
                           start.Position.Z * stageScale / charScale);
            trackedY = position.Y * charScale;
            State.ResetRoundMovement();
        }

        internal void CacheDepthScale() => State.DepthScale = stage.DepthPerspective.ScaleAt(position.Z, charScale);

        internal void TrackOpponent(Actor opponent)
        {
            State.Opponent = opponent.State;
            State.StageAutoTurn = true; // Eligibility only. The script can change the stage switch mid-round.
            BindOpponentFacing();
        }

        internal void BindOpponentFacing()
        {
            State.ShouldFaceOpponent = () =>
            {
                if (State.FacingOpponent is not { } opponent ||
                    opponent.ExecutionDisabled || opponent.NoTurnTarget) return false;
                float x = (opponent.MatchPosition.X * opponent.LocalScale - position.X * charScale) / charScale;
                if (Math.Abs(x) < .0001f) x = 0;
                x *= Facing;
                if (definition.Program.RoundsOpponentDistance) x = (int)x;
                if (x != 0 || !camera.DepthEnabled) return x < 0;
                float z = (opponent.MatchPosition.Z * opponent.LocalScale - position.Z * charScale) / charScale;
                return (z < 0) == (position.X * Facing > 0);
            };
        }

        internal bool CanUpdateCommands(bool inputWait) => !State.SuppressesInput &&
            (!inputWait || State.AllowsPostRoundInput);

        internal RootConsumption? Consumption { get; set; }

        // Return whether this actor read its axes. A command reset happens after that read.
        internal bool UpdateCommands(PlayerSlotInput input, int roundState, bool inputWait)
        {
            if (Consumption is { } updates) updates.CommandUpdates++;
            if (ExecutionDisabled) return false;
            State.AnalogInput = AnalogAxes.FromSample(input.Analog);
            bool paused = State.WaitsForPause;
            if (!paused) State.TurnBeforeCommands(roundState);
            if (!CanUpdateCommands(inputWait))
            {
                State.ResetCommandBanks();
                return true;
            }
            if (Consumption is { } samples) samples.CommandSamples++;
            State.SampleCommands(input.Buttons, Facing, State.BufferDuringHitPause,
                paused && State.ScriptedPause is { Active.BuffersCommands: true });
            return true;
        }

        internal void Prepare(int roundState, int order, int gameTime)
        {
            State.SetRunOrder(order);
            if (ExecutionDisabled) return;
            State.GameTime = gameTime;
            State.Prepare(roundState, Facing);
        }

        internal void Act(bool protectRoundLife, IReadOnlyList<Actor> actionOrder)
        {
            unboundSpriteEnd = null;
            State.CameraCenterX = camera.Center / charScale;
            State.CameraLeftX = camera.ViewLeft / charScale;
            var names = definition.Program.Commands.Names;
            scriptStart = new(State.StateNumber, State.StateTime, State.MoveHit, State.MoveGuarded, State.HitPauseTime,
                Facing, Array.AsReadOnly(names.Where(State.IsCommandActive).ToArray()),
                Array.AsReadOnly(names.Where(State.Commands.CompletedThisTick).ToArray()));
            var previousElement = State.Animation?.State.Element;
            // Complete legacy packs run their shared training controllers here with the other global states.
            if (trainingRules && !State.UsesSharedTrainingRules && !State.PausedByController) ApplyTrainingRecovery();
            bool autoGuard = !State.UsesSharedTrainingRules && trainingOpponent?.AssertCommands(State) == true;
            State.RunControllers();
            if (State.DestroyRequested) return;
            State.UpdateGuard(autoGuard);
            State.RunPostStateControllers();
            if (State.DestroyRequested) return;
            State.FinishControllerBounds();
            actedBeforeCollisions = !State.PausedByController && State.HitPauseTime == 0;
            if (actedBeforeCollisions)
            {
                // Char.actionRun caches size before posUpdate can enter the landing state.
                SizeBox = State.AuthoredSize.At(State.StateType);
                State.ApplyDownHitOffset();
                oldX = position.X;
                oldY = position.Y * charScale;
                oldXScale = charScale;
                State.GetUpFromGround();
                float cornerPush = ApplyCornerPush(actionOrder);
                var next = State.PositionFrozen ? position with { X = position.X + cornerPush }
                    : new(position.X + State.VelocityX * Facing + cornerPush,
                        position.Y + State.VelocityY, position.Z + State.VelocityZ);
                // Remember only the proposed ordinary endpoint. A subsequent bind, hit,
                // landing or clamp must not turn the corrected pose into a moving sprite.
                if (!State.IsHelper && slot <= 8 && !pushed && cornerPush == 0 &&
                    !State.PositionFrozen && !State.HasActiveTargetBinding && position.Z == 0 && next.Z == 0 &&
                    position.X == oldX && position.Y * charScale == oldY && oldXScale == charScale)
                    unboundSpriteEnd = next;
                State.ApplyPositionOnUnboundAxes(next);
                State.ApplyMovementPhysics(definition.StandFriction, definition.CrouchFriction,
                    definition.Gravity * (bodyScale / charScale), charScale * originRatio);
                // Char.posUpdate clears scripted bind displacement only on an active movement tick.
                State.ClearBindingPositionAdd();
                State.LandOnFlatGround();
                State.ApplyHitFacing();
                State.FinishStateTick();
                State.CommitGuardState();
                State.CommittedCollisionElement = State.Animation?.State.Element;
            }
            else if (!State.PausedByController && State.AnimatesInHitPause || previousElement != State.Animation?.State.Element)
                State.CommittedCollisionElement = State.Animation?.State.Element;
            ApplyPendingDamage(protectRoundLife);
            if (!State.PausedByController)
            {
                State.ResetGroundOffset();
                State.AdvanceHitRecovery();
                State.AdvanceProjectileContactTime();
                State.AdvanceDustSpacing();
            }
            // Char.actionRun clamps before other characters can read this position or apply a target bind.
            ApplyStageBounds();
            ApplyDepthBounds();
        }

        internal void ApplyKnockout()
        {
            if (trainingRules || State.Life > 0 || !actedBeforeCollisions || !State.Alive || State.PreventsKnockout(State.GetHitGuarded)) return;
            State.PlayKnockoutSound();
            State.FinishKnockout();
        }

        private void ApplyDepthBounds()
        {
            if (!State.StageBound) return;
            // Char.zDepthBound constrains position without changing the scripted velocity.
            var bounds = State.LocalStageDepthBounds;
            float top = State.EdgeDepth.Top + bounds.Top;
            float bottom = bounds.Bottom - State.EdgeDepth.Bottom;
            float z = position.Z;
            position = position with { Z = z < top ? top : z > bottom ? bottom : z };
        }

        internal void ApplyHitPositionOffset()
        {
            if (actedBeforeCollisions) State.ApplyHitPositionOffset();
        }

        internal float ScreenLeft => camera.PlayerMin / charScale;
        internal float ScreenRight => camera.PlayerMax / charScale;

        private (float Left, float Right) ReadStageLimits()
        {
            var (left, right) = camera.StageEdges(charScale);
            return (MathF.Max(left, stage.LeftBound * stageScale / charScale),
                MathF.Min(right, stage.RightBound * stageScale / charScale));
        }

        internal CameraTracking? TrackCamera(float interpolation)
        {
            // Char.update and Char.track run before globalCollision. A push in the previous tick
            // freezes interpolation at the corrected position, while this tick still supplies velocity.
            float prior = oldXScale == charScale ? oldX : oldX * oldXScale / charScale;
            float x = State.PositionFrozen ? prior : position.X - (position.X - prior) * (pushed ? 1f : 1 - interpolation);
            if (ExecutionDisabled || State.Standby || !State.TracksCameraX) return null;
            var edge = State.EdgeWidth;
            float left = Facing > 0 ? -edge.Back : -edge.Front;
            float right = Facing > 0 ? edge.Front : edge.Back;
            return new(x * charScale + left * charScale, x * charScale + right * charScale,
                State.CameraTrackingVelocityX(actedBeforeCollisions));
        }

        internal float? TrackCameraY(float interpolation, bool resetsPush)
        {
            if (actedBeforeCollisions && !State.PositionFrozen)
            {
                float y = position.Y * charScale;
                trackedY = pushed ? oldY : y - (y - oldY) * (1 - interpolation);
            }
            else if (State.ScriptedCameraY is { } scriptedY)
                trackedY = scriptedY;
            if (resetsPush) pushed = false;
            return ExecutionDisabled || State.DestroyRequested || State.Standby || !State.TracksCameraY ||
                !float.IsFinite(trackedY) ? null : trackedY;
        }

        internal void ApplyStageBounds()
        {
            float x = position.X;
            if (State.ScreenBound && !State.Standby && camera.Tracks(State))
            {
                var edge = State.EdgeWidth;
                float left = ScreenLeft + (Facing > 0 ? edge.Back : edge.Front);
                float right = ScreenRight - (Facing > 0 ? edge.Front : edge.Back);
                x = x < left ? left : Math.Min(x, right);
            }
            if (State.StageBound)
            {
                float min = stage.LeftBound * stageScale / charScale;
                float max = stage.RightBound * stageScale / charScale;
                x = x < min ? min : Math.Min(x, max);
            }
            if (x == position.X) return;
            position = position with { X = x };
            SnapHorizontalTracking();
            TransformBoxes();
        }

        private void SnapHorizontalTracking()
        {
            unboundSpriteEnd = null;
            oldX = position.X;
            oldXScale = charScale;
        }

        internal void SampleFightScreenState() =>
            receivingHitForHud = (State.ReceivedHits != 0 || State.MoveType == 'H') && !State.OverKo;

        internal FighterFrame Sample(bool sampleTeam = false) => new(slot, State.RunOrder, State.StateNumber, State.StateTime, State.ActionNumber,
            State.Animation?.State, State.PresentedAnimation, position,
            new(State.VelocityX, State.VelocityY, State.VelocityZ), Facing, charScale / stageScale,
            State.Life, State.HitPauseTime, State.Control,
            Array.AsReadOnly(definition.Program.Commands.Names.Where(State.IsCommandActive).ToArray()))
            {
                Recovery = new(State.Alive, State.DownRecoveryTime, State.HitFall, State.FallCount, State.OverAlive, State.OverKo),
                MaximumLife = State.LifeMax, Score = State.Score, ScoreTotal = State.ScoreTotal, AiLevel = State.AiLevel,
                ScriptControlsAi = State.ScriptControlsAi,
                ReceivingHitForHud = receivingHitForHud,
                VictoryQuoteIndex = State.VictoryQuoteIndex,
                PaletteNumber = State.PaletteNumber,
                ExecutionDisabled = ExecutionDisabled,
                Team = sampleTeam ? new(State.MemberIndex, State.ScriptId, State.RoundsExisted) : null,
                Tag = State.TeamMode == TeamMode.Tag ? new(State.TeamLeader, State.TagOrder, State.Standby) : null,
                HideLifeBar = State.HideLifeBar,
                PowerMeter = new(State.Power, State.PowerMax, State.HidePowerBar),
                GuardMeter = State.SampleGuardMeter(), StunMeter = State.SampleStunMeter(),
                HideFace = State.HideFace, HideName = State.HideName,
                LiveDisplayName = State.LiveDisplayName, LiveLifebarName = State.LiveLifebarName,
                TargetBinding = State.SampleTargetBinding(), TargetIds = State.SampleTargetIds(),
                ScriptStart = scriptStart, SoundChannels = State.SoundChannels, Hit = SampleHit(),
                BeforePushBoxes = BeforePushBoxes, CheckedBoxes = CheckedBoxes,
                CollisionTransform = CollisionTransform, LocalScale = charScale,
                SizeBox = ScaleSizeBox(), ScreenLeft = ScreenLeft, ScreenRight = ScreenRight,
                PaletteEffect = State.PaletteEffect, Transparency = State.Transparency, PausedDrawAction = State.PausedDrawAction,
                SpriteShader = State.SampleCharacterShader(),
                PaletteRemap = State.PresentedFightFx ? null : State.PresentedSpritePaletteRemap,
                FightFxArt = State.PresentedFightFx,
                IgnoreSuperPauseDarkening = State.IgnoreSuperPauseDarkening,
                Invisible = State.Invisible || ExecutionDisabled,
                DrawUnder = State.DrawUnder,
                AfterImages = ExecutionDisabled ? null : State.PresentedAfterImages,
                DebugClipboard = State.SampleDebugClipboard(),
                SpritePriority = State.SpritePriority, SpriteLayer = State.SpriteLayer,
                ShadowOffset = State.AuthoredSize.ShadowOffset * charScale / stageScale,
                ShadowGround = StageSpriteOffset.Y + (camera.DepthEnabled ? definition.Size.DrawY * charScale / stageScale : 0)
                    + ShadowDepthOffset,
                ShadowDepthOffset = ShadowDepthOffset,
                HideShadow = State.HideShadow,
                ShadowStyle = State.ShadowStyle?.InStageUnits(charScale / stageScale),
                ReflectionStyle = State.ReflectionStyle?.InStageUnits(charScale / stageScale),
                DrawScale = State.PresentedDrawScale,
                DrawAngles = State.PresentedDrawAngles,
                SpriteTransform = State.SampleSpriteTransform(stageScale, State.DepthScale),
                SpriteStageScale = State.PresentedFightFxScale is { } fxScale ? fxScale / stageScale :
                    State.PresentedSpriteOwner.HomeLocalScale == charScale
                        ? null : State.PresentedSpriteOwner.HomeLocalScale / stageScale,
                SpriteAirOffsetScale = State.PresentedAirOffsetScale,
                SpriteOffset = StageSpriteOffset,
                HitShakeDrawOffsetX = SampleHitShakeDrawOffset(),
                DepthProjection = SampleDepthProjection(),
                ForeignAnimationSlot = State.PresentedFightFx || State.PresentedAnimationOwner.PlayerNumber == slot ? null : State.PresentedAnimationOwner.PlayerNumber,
                ForeignSpriteSlot = State.PresentedFightFx || State.PresentedSpriteOwner.PlayerNumber == slot ? null : State.PresentedSpriteOwner.PlayerNumber
            };

        private AirBox ScaleSizeBox()
        {
            float scale = bodyScale / charScale;
            var width = State.PushWidth;
            var height = State.PushHeight;
            return new(width?.Left ?? SizeBox.Left * scale, height?.Top ?? SizeBox.Top * scale,
                width?.Right ?? SizeBox.Right * scale, height?.Bottom ?? SizeBox.Bottom * scale);
        }
    }
}
