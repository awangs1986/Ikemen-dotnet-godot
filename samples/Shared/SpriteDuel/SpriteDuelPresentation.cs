using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;
using Ikemen.Godot;

namespace Ikemen.Samples;

internal interface IFightObjectOwnershipObserver
{
    int BeginMatch(out Action<ulong, int> onFightTextureAllocated);
    void OnDisposeRequested(int matchSeq, int fightTextureHeldCount, int stageTextureHeldCount, int explodTextureHeldCount);
    void OnFightSubtreeSnapshot(int matchSeq, IReadOnlyList<(ulong Id, string ClassName, string Role)> objects);
    void OnTreeExited(int matchSeq);
}

/// <summary>Shows and sounds one match in a Godot 2D viewport, one logic tick per Step.</summary>
internal sealed partial class SpriteDuelPresentation : IDisposable
{
    // Live headless acceptance observes the completed sound dispatch and scene update.
    // A queued redraw is not proof that a graphics device displayed the frame.
    internal event Action<CombatFrame, int>? CombatSoundsConsumed;
    internal event Action<CombatFrame, int>? WorldSubmitted;

    private readonly Node2D canvas = new();
    private readonly Control fightSurface = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private ColorRect? motifBackdrop;
    private readonly Node2D layer = new(), hud = new();
    private readonly Node2D introShutter = new() { ZIndex = GodotFightDrawOrder.RoundFade + 1 };
    private readonly ColorRect environmentFill = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Node2D? stageBackground;
    private readonly Dictionary<int, (Sprite2D Sprite, GodotFighterSpriteBlend Blend)> fighterSprites = new();
    private readonly List<(FighterFrame Fighter, Sprite2D Body)> presentedFighters = new();
    private readonly List<(Sprite2D Body, Transform2D End, Vector2 Movement)> rootSpriteMotions = new();
    private float rootSpriteFraction = 1;
    private readonly List<(FighterFrame Fighter, Sprite2D Body)> presentedHelpers = new();
    private readonly Dictionary<int, (Sprite2D Sprite, GodotFighterSpriteBlend Blend)> helperSprites = new();
    private readonly SpriteActionImporter actionImporter = new();
    private readonly GodotFightSpriteWarnings spriteWarnings = new();
    private readonly Viewport viewport;
    private readonly Window? fightWindow;
    private readonly Vector2I motifWindowSize, fightWindowSize;
    private readonly FightAspect? fightAspect;
    private readonly GodotExplodPresentation explods;
    private readonly GodotAfterImagePresentation afterImages;
    private readonly GodotFightReflection? reflection;
    private readonly GodotFightShadows shadows;
    private readonly MatchSoundPlayer sound;
    private readonly GodotFightLifeBars? authoredLifeBars;
    private readonly GodotFightPowerBars? authoredPowerBars;
    private readonly GodotFightIdentity? authoredIdentity;
    private readonly GodotFightTime? authoredTime;
    private readonly GodotFightRound? authoredRound;
    private readonly GodotFightWinIcons? authoredWinIcons;
    private readonly GodotFightReadouts? authoredReadouts, authoredMode;
    private readonly GodotFightCombos? authoredCombos;
    private readonly GodotFightActions? authoredActions;
    private readonly GodotFightDialogue? dialogue;
    private readonly GodotFightClipboard? debugClipboard;
    private GodotFightCollisionOverlay? debugCollisions;
    private readonly DesktopStartupPlan? startup;
    private GodotFightText? fightText;
    private GodotScreenpackStoryboard? storyView;
    private Control? storySurface;
    private long storySerial;
    private readonly Control? authoredStageSurface;
    private readonly GodotScreenpackBackdrop? authoredStage;
    private readonly GodotAudioStartBatch? audioStarts;
    private readonly IFightObjectOwnershipObserver? ownershipObserver;
    private readonly int ownershipMatchSeq;
    private readonly MatchDefinition definition;
    private FightingMatch match;
    private CombatFrame? shown, confirmed;
    private bool hideHudForPause, hideHudForDebug;
    private bool postMatchOverlay, fullMotifCanvas;
    private readonly int palette1, palette2;
    private readonly bool showHud, showTimer;
    private readonly string controls, finished;
    private Vector2 PresentationSize => fullMotifCanvas ? fightSurface.Size : canvas.GetViewportRect().Size;
    private Vector2 CanvasSize => PresentationSize / canvas.Scale.X;

    public SpriteDuelPresentation(Node host, string contentRoot, MatchDefinition assets, FightingMatch session,
        int firstPalette = 1, int secondPalette = 2, bool displayHud = true,
        string controlsHint = "", string finishedHint = "", FightScreenLifeBars? lifeBars = null,
        DesktopStartupPlan? dialogueStartup = null, float wavGain = 1, DesktopStartupPlan? stageStartup = null,
        bool showTimer = true, ScreenpackAssets? screenpackAssets = null, GodotAudioStartBatch? audioStarts = null,
        DesktopDebugClipboardSelection? debugSelection = null, bool allowDebugClipboard = true,
        IFightObjectOwnershipObserver? ownershipObserver = null, Func<string>? debugEngineInfo = null)
    {
        definition = assets;
        foreach (var attachment in assets.StageAttachments)
            if (attachment.CompileDiagnostic is { } diagnostic)
                GD.PushWarning($"Stage attachment {attachment.Source.DefinitionPath} ({diagnostic.Source}:{diagnostic.SourceLine}): {diagnostic.Message} {diagnostic.Controller}.{diagnostic.Field}");
        startup = stageStartup;
        if (stageStartup is not null)
            session.SetFightStoryboardLoader(path => ScreenpackStoryboard.LoadFightScript(stageStartup, path));
        this.audioStarts = audioStarts;
        match = session;
        (palette1, palette2) = (firstPalette, secondPalette);
        showHud = displayHud;
        this.showTimer = showTimer;
        controls = controlsHint;
        finished = finishedHint;
        var stage = stageStartup is null ? null : ScreenpackBackground.LoadStage(contentRoot, assets.Setup.Stage, stageStartup.Language);
        float? nativeStageRatio = null;
        if (stageStartup is not null)
        {
            var window = host.GetWindow();
            var motif = window.ContentScaleSize;
            if (motif.X > 0 && motif.Y > 0)
            {
                var configured = new DesktopGameplayOptions(stageStartup).FightAspect;
                fightAspect = FightAspect.Resolve(configured, motif.X / (float)motif.Y, assets.Stage);
                if (configured is { Width: < 0, Height: < 0 }) nativeStageRatio = fightAspect.Value.Ratio;
                var fit = Fit(motif, fightAspect.Value.Ratio);
                if (fit != motif)
                {
                    fightWindow = window;
                    motifWindowSize = motif;
                    fightWindowSize = fit;
                    window.ContentScaleSize = fit;
                }
            }
        }
        host.AddChild(fightSurface);
        this.ownershipObserver = ownershipObserver;
        if (ownershipObserver is not null)
        {
            ownershipMatchSeq = ownershipObserver.BeginMatch(out var onFightTextureAllocated);
            actionImporter.FightTextureAllocated = onFightTextureAllocated;
            int seq = ownershipMatchSeq;
            var observer = ownershipObserver;
            fightSurface.TreeExited += () => observer.OnTreeExited(seq);
        }
        fightSurface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        fightSurface.AddChild(canvas);
        if (stageStartup is not null && (stage is not null || assets.Stage.Model is not null))
        {
            authoredStageSurface = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            canvas.AddChild(authoredStageSurface);
            authoredStage = new(stageStartup);
            authoredStage.AttachStage(authoredStageSurface, stage, fightAspect?.StageTop, assets.Stage, nativeStageRatio);
        }
        else if (stageStartup is null)
        {
            stageBackground = new Node2D { ZIndex = GodotFightDrawOrder.StageBackground };
            canvas.AddChild(stageBackground);
            stageBackground.Draw += DrawStage;
        }
        // DrawUnder shares BG0's Z, just below HUD -1. Keep both relative-Z parents at
        // zero and attach actors AFTER the stage subtree, including any late stage art.
        canvas.AddChild(layer);
        reflection = new(layer, assets.Stage.Reflection, actionImporter);
        bool filterShadowSprites = stageStartup?.Configuration.FilterTrueColorSprites == true;
        shadows = new(layer, assets.Stage.Shadow, filterShadowSprites, actionImporter);
        foreach (int slot in definition.ActivePlayerSlots.Concat(definition.ActiveStageSlots))
        {
            var sprite = new Sprite2D { Name = $"Fighter{slot}" };
            layer.AddChild(sprite);
            fighterSprites.Add(slot, (sprite, new(sprite)));
        }
        hud.ZIndex = GodotFightDrawOrder.Hud;
        explods = new(layer, assets, palette1, palette2, spriteWarnings);
        afterImages = new(layer, DrawAfterImage);
        canvas.AddChild(hud);
        canvas.AddChild(environmentFill);
        canvas.AddChild(introShutter);
        introShutter.Draw += DrawIntroShutter;
        FightScreenRound? round = null;
        FightScreenContent? fightScreen = null;
        if (displayHud && lifeBars is not null) authoredLifeBars = new(hud, lifeBars);
        if (stageStartup is not null)
        {
            fightScreen = new FightScreenContent(stageStartup, assets);
            round = FightScreenRound.Load(fightScreen);
            if (round is not null) authoredRound = new(canvas, stageStartup, round);
            if (FightScreenCombos.Load(fightScreen) is { } combos)
                authoredCombos = new(hud, stageStartup, combos);
            if (displayHud)
            {
                if (lifeBars is null && FightScreenLifeBars.Load(fightScreen) is { } bars)
                    authoredLifeBars = new(hud, bars);
                authoredPowerBars = GodotFightPowerBars.Load(hud, stageStartup, fightScreen);
                authoredIdentity = GodotFightIdentity.Load(hud, stageStartup, assets, fightScreen, palette1, palette2);
                if (showTimer && FightScreenTime.Load(fightScreen) is { } time)
                    authoredTime = new(hud, stageStartup, time);
                authoredWinIcons = GodotFightWinIcons.Load(hud, stageStartup, fightScreen);
                authoredReadouts = GodotFightReadouts.Load(hud, stageStartup, fightScreen);
            }
        }
        if (assets.FightActions is { } actions)
            authoredActions = new(hud, actions, stageStartup, fightScreen);
        if (stageStartup is not null && fightScreen is not null)
            authoredMode = GodotFightReadouts.LoadMode(hud, stageStartup, fightScreen);
        if (dialogueStartup is not null && ScreenpackDialogueStyle.Load(dialogueStartup) is { } dialogueStyle)
            dialogue = new(host, screenpackAssets ?? new ScreenpackAssets(dialogueStartup), dialogueStyle, definition, palette1, palette2);
        if (stageStartup is not null)
        {
            if (allowDebugClipboard) debugClipboard = new(canvas, stageStartup, debugSelection) { EngineInfo = debugEngineInfo };
            match.SetDebugDisplayVisible(debugClipboard?.Visible == true);
        }
        sound = new MatchSoundPlayer(canvas, assets, wavGain, round);
        canvas.Draw += DrawStageFill;
        hud.Draw += DrawHud;
        viewport = canvas.GetViewport();
        viewport.SizeChanged += OnResize;
    }

    public CombatFrame Step(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null,
        MatchRoundClockOrder order = MatchRoundClockOrder.Direct) => Step(input, partners, order, null);

    public CombatFrame Step(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order, Action<CombatCollisionObservation>? observe)
    {
        var activePartners = partners is { Count: > 0 } ? partners : null;
        var frame = observe is null ? match.Step(input, activePartners, order) :
            match.StepWithCollisionObservation(input, activePartners, order, observe);
        if (match.AssetRestartPending) return frame;
        Present(frame);
        // System.runNextRound clears battle channels before resetting the round or starting a motif sequence.
        if (frame.Round.Over) sound.StopAll();
        return frame;
    }

    internal void StopAudio() => sound.StopAll();

    public void PresentArcadeAction(CombatFrame frame, float fraction)
    {
        rootSpriteFraction = fraction;
        sound.PresentArcadeAction(frame);
        CombatSoundsConsumed?.Invoke(frame, frame.SoundEvents.Count);
        PresentVisuals(frame, interpolateArcadeAction: true);
    }

    public void PresentArcadeInterpolation(CombatFrame frame, float fraction)
    {
        rootSpriteFraction = fraction;
        shown = frame;
        DisplayWorld(frame, interpolateArcadeAction: true, submittingPass: true);
    }

    public void PresentArcadeCompletion(CombatFrame frame, int actorSoundCount)
    {
        if (match.AssetRestartPending) return;
        rootSpriteFraction = 1;
        var remaining = frame with
        {
            SoundEvents = frame.SoundEvents.Skip(actorSoundCount).ToArray(),
            LifebarActionSounds = null,
        };
        int consumed = sound.Present(remaining);
        CombatSoundsConsumed?.Invoke(remaining, consumed);
        PresentVisuals(frame, advanceStage: false);
        if (frame.Frame >= 0 && frame.Round.Over) sound.StopAll();
    }

    public void PauseStageVideos() => authoredStage?.PauseStageVideos();

    // Keep only the last confirmed view. Restoring a frozen frame must not run an
    // actor to obtain its pose, trigger its sounds again or display a later tick.
    private CombatFrame? savedPlaybackPose;
    public void SavePlaybackPose() => savedPlaybackPose = confirmed;

    public void RestorePlaybackPose()
    {
        if (savedPlaybackPose is not { } frame) return;
        rootSpriteMotions.Clear();
        rootSpriteFraction = 1;
        authoredStage?.ResetPlaybackPosition();
        PresentVisuals(frame);
    }

    public void StopCharacterSounds() => sound.StopCharacterSounds();

    public void SetMatchPauseVolume(int percent) => sound.SetMatchPauseVolume(percent);

    public bool BeginPausedExit(Node overlay, int depth, Vector2 size) => authoredRound?.BeginPausedExit(overlay, depth, size) == true;

    public bool AdvancePausedExit(Vector2 size) => authoredRound?.AdvancePausedExit(size, sound.PlayAnnouncement) == true;

    public void SetPauseHudHidden(bool hidden)
    {
        if (hideHudForPause == hidden) return;
        hideHudForPause = hidden;
        RefreshOverlayVisibility();
    }

    public void SetDebugCollisions(bool enabled)
    {
        if (match.DebugCollisionDisplay == enabled && (!enabled || debugCollisions is not null)) return;
        match.DebugCollisionDisplay = enabled;
        if (!enabled) debugCollisions?.Hide();
        if (shown is { } frame && TryLayoutCanvas(out var size))
        {
            DisplayWorld(frame);
            authoredRound?.Present(frame, size, enabled);
        }
    }

    public void SetDebugWireframe(bool enabled)
    {
        match.DebugWireframeDisplay = enabled;
        authoredStage?.SetDebugWireframe(enabled);
    }

    public void SetDebugHudHidden(bool hidden)
    {
        // Publish the debug switch before the next script evaluation, not the final HUD visibility.
        match.SetDebugLifebarHidden(hidden);
        if (hideHudForDebug == hidden) return;
        hideHudForDebug = hidden;
        RefreshOverlayVisibility();
    }

    // A paused game can show or hide bars without publishing a new tick.
    // Repaint the current sample, including its shadows, without advancing it.
    private void RefreshOverlayVisibility()
    {
        RefreshHudVisibility();
        if (shown is { } frame && frame.Explods.Any(effect => effect.HideWithBars))
            DisplayWorld(frame);
    }

    private void RefreshHudVisibility()
    {
        hud.Visible = !hideHudForPause && !hideHudForDebug && confirmed?.HideHud != true;
        fightText?.SetBarsHidden(!hud.Visible || confirmed?.HideBars == true);
    }

    public void OpenPostMatchOverlay(bool characterSounds)
    {
        postMatchOverlay = true;
        authoredStage?.SetStageVideosMuted(!characterSounds);
        SetMotifCanvas(true);
    }

    private void SetMotifCanvas(bool enabled)
    {
        if (fightWindow is null || fullMotifCanvas == enabled) return;
        fullMotifCanvas = enabled;
        // Dialogue and continue artwork can extend past the fight's active area.
        if (enabled && motifBackdrop is null)
        {
            motifBackdrop = new ColorRect
            {
                Color = Colors.Black, ZIndex = -4096, MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            fightSurface.GetParent().AddChild(motifBackdrop);
            motifBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if (motifBackdrop is not null) motifBackdrop.Visible = enabled;
        fightSurface.SetAnchorsAndOffsetsPreset(enabled ? Control.LayoutPreset.TopLeft : Control.LayoutPreset.FullRect);
        fightSurface.ClipContents = enabled;
        fightWindow.ContentScaleSize = enabled ? motifWindowSize : fightWindowSize;
        OnResize();
    }

    public CombatFrame StepSettlement(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null) =>
        PresentPostMatch(match.StepSettlement(input, partners));

    public CombatFrame StepPostMatch(TwoPlayerInputFrame input, bool characterSounds, IReadOnlyList<PlayerSlotInput>? partners = null) =>
        PresentPostMatch(match.StepPostMatch(input, characterSounds, partners));

    public CombatFrame PresentPostMatch(CombatFrame frame)
    {
        int consumed = sound.PresentPostMatch(frame);
        CombatSoundsConsumed?.Invoke(frame, consumed);
        PresentVisuals(frame);
        return frame;
    }

    public CombatFrame StepIntro(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null,
        MatchRoundClockOrder order = MatchRoundClockOrder.Direct)
    {
        var frame = match.StepIntro(input, partners is { Count: > 0 } ? partners : null, order);
        return match.AssetRestartPending ? frame : Present(frame);
    }

    public void AdvanceRoundPresentation(float step, bool logicPending) =>
        match.AdvanceRoundPresentation(step, logicPending, PresentRoundAnnouncement);

    public void AdvanceRootSpritePresentation(float fraction, bool logicPending)
    {
        rootSpriteFraction = fraction;
        // A logic pass must first publish its own full pose. A skipped publication
        // leaves the displayed body alone and cannot reuse motion from another tick.
        if (logicPending) rootSpriteMotions.Clear();
        else ApplyRootSpriteFraction();
    }

    private void ApplyRootSpriteFraction()
    {
        foreach (var (body, end, movement) in rootSpriteMotions)
        {
            var pose = end;
            if (rootSpriteFraction < 1) pose.Origin -= movement * (1 - rootSpriteFraction);
            body.Transform = pose;
        }
        if (rootSpriteFraction == 1) rootSpriteMotions.Clear();
    }

    private void PresentRoundAnnouncement(RoundAnnouncementFrame announcement)
    {
        if (confirmed is not { } frame) return;
        var updated = frame with { Round = frame.Round with { Announcements = announcement } };
        confirmed = updated;
        sound.PresentAnnouncements(updated);
        authoredRound?.Present(updated, CanvasSize);
    }

    public void FollowRollbackMatch(FightingMatch current) => match = current;

    public void CommitRollback(CombatFrame? combat, IReadOnlyList<RoundAnnouncementFrame> announcements,
        bool opening, bool settling)
    {
        foreach (var announcement in announcements) PresentRoundAnnouncement(announcement);
        if (combat is null) return;
        if (settling) sound.PresentPostMatch(combat);
        else
        {
            sound.Present(combat);
            if (!opening && combat.Round.Over) sound.StopAll();
        }
        SetConfirmedFrame(combat);
        DisplayHud(combat);
    }

    public void PresentRollbackWorld(CombatFrame frame)
    {
        shown = frame;
        DisplayWorld(frame);
    }

    public bool HandleDebugInput(InputEvent input)
    {
        if (debugClipboard is null || !debugClipboard.HandleInput(input)) return false;
        match.SetDebugDisplayVisible(debugClipboard.Visible);
        return true;
    }

    private CombatFrame Present(CombatFrame frame)
    {
        int consumed = sound.Present(frame);
        CombatSoundsConsumed?.Invoke(frame, consumed);
        PresentVisuals(frame);
        return frame;
    }

    private void PresentVisuals(CombatFrame frame, bool interpolateArcadeAction = false, bool advanceStage = true)
    {
        shown = frame;
        SetConfirmedFrame(frame, advanceStage);
        DisplayWorld(frame, interpolateArcadeAction, submittingPass: true);
        DisplayHud(frame);
    }

    private void SetConfirmedFrame(CombatFrame frame, bool advanceStage = true)
    {
        confirmed = frame;
        bool expandDialogue = dialogue is not null && frame.Dialogue is not null
            && fightWindow is { ContentScaleAspect: Window.ContentScaleAspectEnum.Keep }
            && fightWindowSize.X < motifWindowSize.X;
        SetMotifCanvas(postMatchOverlay || expandDialogue);
        if (advanceStage) authoredStage?.AdvanceStage(frame, audioStarts);
        PresentStoryboard(frame.Storyboard);
    }

    private void PresentStoryboard(FightStoryboardFrame? frame)
    {
        if (startup is null || frame?.Playback is not { } sample)
        {
            CloseStoryboard();
            return;
        }

        if (storyView is not null && storySerial == frame.Serial)
        {
            storyView.PresentBattleSample(sample);
            return;
        }

        CloseStoryboard();
        storySerial = frame.Serial;
        storySurface = new() { Name = "FightStoryboard", Size = CanvasSize, MouseFilter = Control.MouseFilterEnum.Ignore };
        canvas.AddChild(storySurface);
        storyView = new(storySurface, frame.Definition, startup, sample);
    }

    private void CloseStoryboard()
    {
        if (storySurface is not null)
        {
            storySurface.Hide();
            storySurface.QueueFree();
        }
        storySurface = null;
        storyView = null;
    }

    private bool TryLayoutCanvas(out Vector2 size)
    {
        var pixels = PresentationSize;
        size = Vector2.Zero;
        if (pixels.X <= 0 || pixels.Y <= 0) return false;
        canvas.Scale = Vector2.One * Math.Min(1, Math.Min(pixels.X / 780f, pixels.Y / 420f));
        size = CanvasSize;
        return true;
    }

    private void DisplayWorld(CombatFrame frame, bool interpolateArcadeAction = false, bool submittingPass = false)
    {
        if (!TryLayoutCanvas(out var size)) return;
        float scale = startup is null
            ? Math.Min((size.X - 32) / (frame.ViewRight - frame.ViewLeft), (size.Y - 150) / 110f)
            : fightAspect.HasValue ? size.X / definition.Stage.Width : size.Y / definition.Stage.Height;
        // The sample view already fits the frame's measured span. The authored viewport
        // keeps its own scale and applies the match zoom to world coordinates.
        var drawCamera = frame.DrawCamera;
        float worldScale = startup is null ? scale * (drawCamera.WorldScale / frame.CameraScale) : scale * drawCamera.WorldScale;
        float ground = startup is null ? size.Y * .76f
            : (definition.Stage.GroundLine - (fightAspect?.StageTop ?? 0)) * scale;
        if (match.DebugCollisionDisplay)
        {
            debugCollisions ??= new(canvas);
            debugCollisions.Present(match.CaptureDebugCollisions(), frame, size.X / 2, ground, scale);
        }
        layer.Scale = Vector2.One * worldScale;
        layer.Position = new(size.X / 2 - drawCamera.X * worldScale, ground);
        // Stage motion belongs to the world sprite pass, not the unshifted
        // backdrop camera or screen-space overlays (anim.go DrawList.draw).
        layer.Position -= new Vector2(frame.Shake.X - frame.CameraOffset.X,
            drawCamera.Y + frame.CameraZoomAnchorY + frame.Shake.Y - frame.CameraOffset.Y) * scale;
        if (storySurface is not null) storySurface.Size = size;
        float brightness = frame.SuperPauseBrightness ?? 1;
        var tint = GodotFightBrightness.OpaqueTint(brightness);
        if (stageBackground is not null) stageBackground.SelfModulate = tint;
        if (authoredStageSurface is not null)
        {
            authoredStageSurface.Size = size;
            authoredStage!.DrawStage(frame);
            authoredStageSurface.Visible = frame.EnvironmentColor is null;
        }
        environmentFill.Visible = frame.EnvironmentColor.HasValue;
        if (frame.EnvironmentColor is { } environment)
        {
            // Match System.draw: replace the stage and lower draw passes, with layer 0 sprites optional.
            environmentFill.Size = size;
            environmentFill.ZIndex = GodotFightDrawOrder.EnvironmentColor(environment.Under);
            var color = environment.Color;
            environmentFill.Color = Color.Color8((byte)(color.Red & 255), (byte)(color.Green & 255), (byte)(color.Blue & 255));
        }
        float shaderAspect = fightAspect?.Ratio ?? size.X / size.Y;
        presentedFighters.Clear();
        foreach (var (slot, art) in fighterSprites)
        {
            if (frame.FindPlayer(slot) is { } fighter)
            {
                PresentFighter(fighter, art.Sprite, art.Blend, brightness, frame.AllPalette, drawCamera.WorldScale, shaderAspect);
                presentedFighters.Add((fighter, art.Sprite));
            }
            else art.Sprite.Hide();
        }
        PresentHelpers(frame.Helpers, brightness, frame.AllPalette, drawCamera.WorldScale, shaderAspect);
        var shadowSources = presentedFighters.Concat(presentedHelpers);
        afterImages.Present(presentedFighters, presentedHelpers, brightness, frame.AllPalette, drawCamera.WorldScale);
        if (!frame.HideShadows)
            foreach (var (fighter, body) in shadowSources.OrderBy(art => art.Fighter.RunOrder))
                shadows.Queue(fighter, body, drawCamera.WorldScale);
        explods.Present(frame, size, shadows, reflection, hideHudForPause || hideHudForDebug);
        reflection?.Present(shadowSources, brightness, frame.HideShadows, frame.AllPalette, drawCamera.WorldScale);
        shadows.Present();
        if (frame.Texts is { Count: > 0 } && startup is not null) fightText ??= new(canvas, startup);
        fightText?.SetBarsHidden(hideHudForPause || hideHudForDebug || frame.HideHud || frame.HideBars);
        fightText?.Present(frame.Texts, size);

        // The importer just rebuilt these transforms (also on resize). Keep AIR
        // pivots intact and let the parent layer apply camera and viewport scale.
        // Shadows, reflections and afterimages still consume the original pose.
        rootSpriteMotions.Clear();
        if (rootSpriteFraction < 1 && (interpolateArcadeAction ||
            frame.Frame >= 0 && frame.RoundState == 2 && !frame.RoundRestarted && !frame.Round.Over))
        {
            foreach (var (fighter, body) in presentedFighters)
            {
                if (!body.Visible || body.Texture is null) continue;
                var movement = match.ReadRootSpriteMovement(fighter);
                if (movement != default)
                    rootSpriteMotions.Add((body, body.Transform, new Vector2(movement.X, movement.Y)));
            }
            ApplyRootSpriteFraction();
        }
        canvas.QueueRedraw();
        stageBackground?.QueueRedraw();
        introShutter.QueueRedraw();
        // Exclude incidental resize/debug redraws that are not simulation passes.
        if (submittingPass) WorldSubmitted?.Invoke(frame, presentedFighters.Count);
    }

    private void DisplayHud(CombatFrame frame)
    {
        if (!TryLayoutCanvas(out var size)) return;
        RefreshHudVisibility();
        authoredLifeBars?.Present(frame, size);
        authoredPowerBars?.Present(frame, size);
        authoredIdentity?.Present(frame, size);
        authoredTime?.Present(frame, size);
        authoredWinIcons?.Present(frame, size);
        authoredReadouts?.Present(frame, size);
        authoredCombos?.Present(frame, size, postMatchOverlay);
        authoredActions?.Present(frame, size);
        authoredMode?.Present(frame, size);
        authoredRound?.Present(frame, size, match.DebugCollisionDisplay);
        dialogue?.Present(frame, viewport.GetVisibleRect().Size);
        debugClipboard?.Present(frame, size, canvas.Scale.X);
        hud.QueueRedraw();
    }

    private void PresentFighter(FighterFrame fighter, Sprite2D sprite, GodotFighterSpriteBlend blend, float brightness, FighterPaletteEffect? all, float drawCameraScale, float shaderAspect)
    {
        var projection = fighter.DepthProjection;
        sprite.ZIndex = GodotFightDrawOrder.FighterSprite(fighter.SpriteLayer,
            projection?.Priority ?? fighter.SpritePriority, fighter.DrawUnder);
        sprite.Visible = !fighter.Invisible && GodotFightDrawOrder.IsSpriteLayer(fighter.SpriteLayer) &&
            fighter.Presented?.Element is not null && projection?.Scale != 0;
        if (!sprite.Visible) return;
        actionImporter.PresentForFight(sprite, fighter, FighterArt, FighterPalette, spriteWarnings, drawCameraScale, definition.FightVisuals);
        blend.Show(fighter, brightness, all, shaderAspect);
    }

    private void DrawAfterImage(Sprite2D sprite, int slot, AfterImageFrame pose, float drawCameraScale) =>
        actionImporter.PresentAfterImage(sprite, slot, pose, FighterArt, FighterPalette, drawCameraScale, definition.FightVisuals);

    private void PresentHelpers(IReadOnlyList<HelperFrame>? helpers, float brightness, FighterPaletteEffect? all, float drawCameraScale, float shaderAspect)
    {
        presentedHelpers.Clear();
        if (helpers is null && helperSprites.Count == 0) return;
        foreach (var id in helperSprites.Keys.Where(id => helpers?.Any(helper => helper.Id == id) != true).ToArray())
        {
            var old = helperSprites[id];
            old.Blend.Dispose();
            old.Sprite.QueueFree();
            helperSprites.Remove(id);
        }
        if (helpers is null) return;
        foreach (var helper in helpers)
        {
            if (!helperSprites.TryGetValue(helper.Id, out var art))
            {
                var sprite = new Sprite2D();
                layer.AddChild(sprite);
                helperSprites.Add(helper.Id, art = (sprite, new(sprite)));
            }
            PresentFighter(helper.Fighter, art.Sprite, art.Blend, brightness, all, drawCameraScale, shaderAspect);
            presentedHelpers.Add((helper.Fighter, art.Sprite));
        }
    }

    private MatchFighterArt FighterArt(int slot) => slot <= 2
        ? definition.GetFighterArt(slot, ActiveMember(slot)) : definition.GetFighterArt(slot);

    private int FighterPalette(int slot)
    {
        if (slot > 2) return definition.GetFighterSource(slot).Palette ?? 1;
        int member = ActiveMember(slot);
        return member == 0 ? (slot == 1 ? palette1 : palette2) : definition.GetFighterSource(slot, member).Palette ?? 1;
    }

    private int ActiveMember(int slot) => shown?.FindPlayer(slot)?.Team?.MemberIndex ?? 0;

    private static Vector2I Fit(Vector2I size, float aspect) => size.X / (float)size.Y > aspect
        ? new(Math.Max(1, (int)(size.Y * aspect)), size.Y)
        : new(size.X, Math.Max(1, (int)(size.X / aspect)));

    private void OnResize()
    {
        if (fullMotifCanvas && fightAspect is { } aspect)
        {
            var size = viewport.GetVisibleRect().Size;
            var fit = Fit(new Vector2I((int)size.X, (int)size.Y), aspect.Ratio);
            fightSurface.Size = fit;
            fightSurface.Position = (size - (Vector2)fit) / 2;
        }
        if (shown is { } world) DisplayWorld(world);
        if (confirmed is { } hudFrame) DisplayHud(hudFrame);
    }

    public void Dispose()
    {
        if (ownershipObserver is not null)
        {
            var snapshot = new List<(ulong Id, string ClassName, string Role)>();
            var seen = new HashSet<ulong>();
            if (GodotObject.IsInstanceValid(fightSurface)) CollectOwnershipObjects(fightSurface, seen, snapshot);
            if (motifBackdrop is not null && GodotObject.IsInstanceValid(motifBackdrop)) CollectOwnershipObjects(motifBackdrop, seen, snapshot);
            ownershipObserver.OnFightSubtreeSnapshot(ownershipMatchSeq, snapshot);
            ownershipObserver.OnDisposeRequested(ownershipMatchSeq, actionImporter.FightTextureCount,
                authoredStage?.TextureCount ?? 0, explods.TextureCount);
            actionImporter.FightTextureAllocated = null;
        }
        CloseStoryboard();
        authoredStage?.DisposeStage();
        sound.Dispose();
        dialogue?.Dispose();
        reflection?.Dispose();
        afterImages.Dispose();
        foreach (var art in fighterSprites.Values)
        {
            art.Sprite.Texture = null;
            art.Blend.Dispose();
        }
        foreach (var art in helperSprites.Values)
        {
            art.Sprite.Texture = null;
            art.Blend.Dispose();
        }
        helperSprites.Clear();
        authoredLifeBars?.Dispose();
        authoredPowerBars?.Dispose();
        authoredIdentity?.Dispose();
        authoredTime?.Dispose();
        authoredRound?.Dispose();
        authoredWinIcons?.Dispose();
        authoredReadouts?.Dispose();
        authoredMode?.Dispose();
        authoredCombos?.Dispose();
        authoredActions?.Dispose();
        shadows.Dispose();
        explods.Dispose();
        fightText?.Dispose();
        fightText = null;
        actionImporter.DisposeFightTextures();
        if (GodotObject.IsInstanceValid(viewport)) viewport.SizeChanged -= OnResize;
        if (fightWindow is not null && GodotObject.IsInstanceValid(fightWindow)) fightWindow.ContentScaleSize = motifWindowSize;
        if (motifBackdrop is not null && GodotObject.IsInstanceValid(motifBackdrop) && !motifBackdrop.IsQueuedForDeletion())
        {
            motifBackdrop.Hide();
            motifBackdrop.QueueFree();
        }
        if (!GodotObject.IsInstanceValid(canvas) || canvas.IsQueuedForDeletion()) return;
        canvas.Draw -= DrawStageFill;
        if (stageBackground is not null && GodotObject.IsInstanceValid(stageBackground)) stageBackground.Draw -= DrawStage;
        if (GodotObject.IsInstanceValid(hud)) hud.Draw -= DrawHud;
        if (GodotObject.IsInstanceValid(fightSurface) && !fightSurface.IsQueuedForDeletion())
        {
            fightSurface.Hide();
            fightSurface.QueueFree();
        }
    }

    private static void CollectOwnershipObjects(Node root, HashSet<ulong> seen, List<(ulong Id, string ClassName, string Role)> target)
    {
        void Add(GodotObject? obj, string role)
        {
            if (obj is null || !GodotObject.IsInstanceValid(obj)) return;
            ulong id = obj.GetInstanceId();
            if (!seen.Add(id)) return;
            target.Add((id, obj.GetClass(), role));
        }

        Add(root, "node");
        if (root is CanvasItem item && item.Material is { } material)
        {
            Add(material, "material");
            if (material is ShaderMaterial sm && sm.Shader is { } shader)
                Add(shader, "shader");
        }
        if (root is Sprite2D sprite && sprite.Texture is { } spriteTex)
            Add(spriteTex, "texture");
        if (root is TextureRect rect && rect.Texture is { } rectTex)
            Add(rectTex, "texture");
        if (root is AudioStreamPlayer player && player.Stream is { } stream)
            Add(stream, "audio");
        if (root is AudioStreamPlayer2D player2d && player2d.Stream is { } stream2d)
            Add(stream2d, "audio");
        foreach (var child in root.GetChildren())
            CollectOwnershipObjects(child, seen, target);
    }
}
