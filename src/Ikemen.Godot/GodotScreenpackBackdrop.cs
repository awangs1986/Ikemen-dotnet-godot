using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Godot;

public sealed record StageLayerProjection(
    int StageLayerIndex,
    int Id,
    int Group,
    int Number,
    Vector2 Start,
    Vector2 Zoom,
    Vector2 SpriteScale,
    float DeltaX,
    float DeltaY,
    Vector2 Motion,
    float ParallaxVerticalScale,
    bool Drawable,
    bool HasStageEdit)
{
    public Vector2? ParallaxRasterScale { get; init; }
    public float LocalScale { get; init; } = 1f;
}

/// <summary>Draws authored layers from a Screenpack or stage DEF.</summary>
public sealed class GodotScreenpackBackdrop(ScreenpackAssets assets)
{
    private readonly DesktopStartupPlan startup = assets.Startup;
    internal ScreenpackAssets Assets => assets;
    private readonly Dictionary<string, ScreenpackBackground> definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> invalidArchives = new(StringComparer.Ordinal);
    private readonly Dictionary<(ReadOnlyMemory<byte>, int, int, int, bool), ImageTexture> textures = new();
    private readonly List<Control> moving = new();
    private readonly List<StageVideoPlayback> stageVideos = new();
    private readonly Dictionary<int, LayerPlayback[]> storyboardPlayback = new();
    private Control? frame;
    private ScreenpackBackground? active;
    private LayerPlayback[] playback = [];
    private GodotStageModel? stageModel;
    private ColorRect? stageClear;
    private Color stageClearColor;
    private Control[] stagePlanes = [];
    private readonly record struct StageCamera(Vector2 Position, Vector2 Shake, float Zoom, float AnchorY);
    private StageCamera? stageCamera;
    private MatchStage? activeStage;
    private float? stageTop;
    private float? nativeStageWidth;
    private float stageGround;
    private bool stageAutoZoom;
    private bool stageMotifSoundsMuted;
    private int stageTick, stageRound;
    private float stageBrightness = 1;

    private sealed record StageVideoPlayback(LayerPlayback Placement, GodotBackgroundVideo Media);

    public GodotScreenpackBackdrop(DesktopStartupPlan startup) : this(new ScreenpackAssets(startup)) { }

    /// <summary>Loads a page's background assets before it is first shown.</summary>
    public void Preload(string name)
    {
        var definition = Definition(name);
        if (definition.Layers.Count != 0) LoadArchive(definition);
    }

    public void Attach(Control screen, string name, bool reset = true) =>
        Attach(screen, name, reset, layerOrder: null);

    // Animated motif overlays may draw background layers before and after their own artwork.
    internal void Attach(Control screen, string name, bool reset, Func<int, int>? layerOrder)
    {
        frame = screen;
        stageCamera = null;
        activeStage = null;
        SetStageProjection(null, null);
        stageModel = null;
        stageBrightness = 1;
        moving.Clear();
        var definition = Definition(name);
        if (reset || !ReferenceEquals(active, definition))
        {
            CreatePlayback(definition);
        }
        active = definition;
        if (definition.Layers.Count == 0 && definition.ClearColor is null) return;
        Control[] planes = layerOrder is null
            ? [AddPlane(screen, "ScreenpackBackground", -1), AddPlane(screen, "ScreenpackForeground", 1)]
            : [AddPlane(screen, "ScreenpackBackground", layerOrder(0)), AddPlane(screen, "ScreenpackMidground", layerOrder(1)),
                AddPlane(screen, "ScreenpackForeground", layerOrder(2))];
        if (definition.ClearColor is { } color)
        {
            var clear = new ColorRect
            {
                Color = Color.Color8(color.Red, color.Green, color.Blue),
                ZIndex = -2, MouseFilter = Control.MouseFilterEnum.Ignore
            };
            int layer = layerOrder is null ? 0 : Math.Clamp(definition.ClearLayer, 0, planes.Length - 1);
            planes[layer].AddChild(clear);
            clear.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if (definition.Layers.Count == 0) return;
        var archive = LoadArchive(definition);
        if (archive is null) return;
        foreach (var layer in playback)
        {
            int depth = layer.Definition.Layer;
            if (depth < 0 || depth >= planes.Length) continue;
            AttachLayer(definition, layer, archive, planes[depth], maxLayer: planes.Length - 1);
        }
    }

    private ScreenpackBackground Definition(string name)
    {
        if (definitions.TryGetValue(name, out var definition)) return definition;
        definition = ScreenpackBackground.Load(startup, name);
        definitions.Add(name, definition);
        foreach (var issue in definition.Unsupported) GD.PushWarning(issue);
        return definition;
    }

    internal void AttachStoryboard(Control screen, int scene, ScreenpackBackground definition, IndexedSpriteArchive archive,
        IReadOnlyDictionary<int, Control> planes)
    {
        frame = screen;
        nativeStageWidth = null;
        bool returning = storyboardPlayback.TryGetValue(scene, out var saved);
        if (saved is not null) playback = saved;
        else
        {
            CreatePlayback(definition, storyboard: true);
            storyboardPlayback.Add(scene, playback);
        }
        foreach (var layer in playback)
            if (planes.TryGetValue(layer.Definition.SourceLine, out var plane))
                AttachLayer(definition, layer, archive, plane, maxLayer: 3, storyboard: true);
        // A scene owns its BG clock. Drawing after a jump back steps it once from its previous state.
        if (returning) Advance();
    }

    internal void DetachStoryboard()
    {
        frame = null;
        nativeStageWidth = null;
        moving.Clear();
        playback = [];
    }

    internal void DisposeStoryboard()
    {
        DetachStoryboard();
        storyboardPlayback.Clear();
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
    }

    public void AttachStage(Control screen, ScreenpackBackground definition, float? stageTop = null) =>
        AttachStage(screen, definition, stageTop, stage: null);

    public void AttachStage(Control screen, ScreenpackBackground? definition, float? stageTop, MatchStage? stage) =>
        AttachStage(screen, definition, stageTop, stage, nativeStageRatio: null);

    private void SetStageProjection(float? top, float? nativeStageRatio)
    {
        stageTop = top;
        // system.go:applyFightAspect fixes logical height at 240, not the output height.
        nativeStageWidth = nativeStageRatio * 240f;
    }

    /// <summary>Attaches the stage with its resolved native fight ratio, or null for overrides or unknown views.</summary>
    public void AttachStage(Control screen, ScreenpackBackground? definition, float? stageTop, MatchStage? stage,
        float? nativeStageRatio)
    {
        CloseStageVideos();
        frame = screen;
        active = definition;
        stageCamera = new(Vector2.Zero, Vector2.Zero, 1, 0);
        SetStageProjection(stageTop, nativeStageRatio);
        activeStage = stage;
        stageGround = stage?.GroundLine ?? 0;
        stageAutoZoom = stage?.CameraAutoZoom == true;
        stageMotifSoundsMuted = false;
        stageTick = 0;
        stageRound = 0;
        stageBrightness = 1;
        moving.Clear();
        stageModel = null;
        stageClear = null;
        stagePlanes = [];
        playback = [];
        if (definition is not null)
        {
            foreach (var notice in definition.Unsupported) GD.PushWarning(notice);
            CreatePlayback(definition);
        }
        if (definition?.ClearColor is { } color)
        {
            stageClearColor = Color.Color8(color.Red, color.Green, color.Blue);
            stageClear = new ColorRect
            {
                Name = "StageClear",
                Color = stageClearColor,
                ZIndex = GodotFightDrawOrder.StageBehindBackSprites - 1,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            screen.AddChild(stageClear);
            stageClear.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if (definition is not ({ SpriteReference.Length: > 0 } or { StageVideos.Count: > 0 }) && stage?.Model is null) return;
        var planes = stagePlanes = new[]
        {
            AddPlane(screen, "StageBehindBackSprites", GodotFightDrawOrder.StageBehindBackSprites),
            AddPlane(screen, "StageBackground", GodotFightDrawOrder.StageBackground),
            AddPlane(screen, "StageForeground", GodotFightDrawOrder.StageForeground)
        };
        if (stage?.Model is { } model)
            stageModel = GodotStageModel.Load(assets, planes, stage, model, startup.Video.StageModelsEnabled,
                startup.Video.ModelShadowsEnabled, startup.Video.Msaa);
        if (definition is null) return;
        var archive = definition.SpriteReference.Length > 0 ? assets.ReadResolvedSpriteArchive(definition.SpriteReference) : null;
        var layers = playback.Select(layer => (Placement: layer, Video: (StoryboardVideoLayer?)null))
            .Concat(definition.StageVideos.Select(video => (Placement: new LayerPlayback(video.Placement, null, null),
                Video: (StoryboardVideoLayer?)video.Media)));
        foreach (var entry in layers.OrderBy(layer => layer.Placement.Definition.SourceLine))
        {
            int depth = entry.Placement.Definition.Layer;
            if (depth is < -1 or > 1) continue;
            var plane = planes[depth + 1];
            if (entry.Video is not { } media)
            {
                if (archive is not null) AttachLayer(definition, entry.Placement, archive, plane);
                continue;
            }
            try
            {
                var video = new GodotBackgroundVideo(plane, media, startup);
                stageVideos.Add(new(entry.Placement, video));
                AttachLayer(definition, entry.Placement, null, plane, video: video);
            }
            catch (Exception error) when (GodotBackgroundVideo.IsMediaError(error))
            {
                GD.PushWarning($"{media.Path}: {error.Message}");
            }
        }
        if (stageVideos.Count > 0) screen.TreeExiting += CloseStageVideos;
    }

    public int TextureCount => textures.Count;

    public bool StageModelShadowsEnabled => stageModel?.ModelShadowsEnabled ?? false;

    /// <summary>Returns the current computed layer transforms without advancing playback or mutating state.</summary>
    public StageLayerProjection[] SampleStageLayers()
    {
        var result = new StageLayerProjection[playback.Length];
        for (int i = 0; i < playback.Length; i++)
        {
            var layer = playback[i];
            var (start, zoom) = ProjectLayer(layer);
            var spriteScale = stageCamera is { } view && !layer.IsAnimated
                ? layer.Definition.StageSpriteScale(
                    new(view.Position.X + view.Shake.X / view.Zoom, view.Position.Y),
                    view.Zoom, new(layer.DeltaX, layer.DeltaY), stageAutoZoom)
                : layer.Definition.Scale;
            var parallaxScale = layer.Definition.Parallax is { } parallax
                ? ParallaxDenominator(layer, parallax)
                : 100f;
            var motion = layer.Position;
            float localScale = active is { } bg && frame is not null
                ? (stageTop.HasValue ? frame.Size.X / bg.LocalWidth : frame.Size.Y / bg.LocalHeight)
                : 1f;
            result[i] = new StageLayerProjection(
                layer.Definition.StageLayerIndex,
                layer.Definition.Id,
                layer.Definition.Group,
                layer.Definition.Number,
                start,
                zoom,
                new Vector2(spriteScale.X, spriteScale.Y),
                layer.DeltaX,
                layer.DeltaY,
                motion,
                parallaxScale,
                layer.Drawable,
                layer.HasStageEdit)
            {
                ParallaxRasterScale = layer.Definition.Parallax is { } p
                    ? new Vector2(p.RasterScale.X, p.RasterScale.Y)
                    : null,
                LocalScale = localScale,
            };
        }
        return result;
    }

    /// <summary>Stops stage videos and releases textures owned by this fight stage instance.</summary>
    public void DisposeStage()
    {
        CloseStageVideos();
        DisposeStoryboard();
    }

    /// <summary>Stops and releases the decoder tasks when an active stage leaves the fight.</summary>
    public void ReleaseStageMedia() => CloseStageVideos();

    private void CloseStageVideos()
    {
        foreach (var video in stageVideos) video.Media.Dispose();
        stageVideos.Clear();
    }

    /// <summary>Holds the stage video and soundtrack until the next stage frame is presented.</summary>
    public void PauseStageVideos()
    {
        // The match menu suspends stage frames, but the audio device keeps mixing.
        foreach (var video in stageVideos) video.Media.Pause();
    }

    /// <summary>Applies the current results screen's sound setting without changing the stage video clock.</summary>
    public void SetStageVideosMuted(bool muted)
    {
        stageMotifSoundsMuted = muted;
        foreach (var video in stageVideos) video.Media.SetMuted(muted);
    }

    /// <summary>Change only the stage model's primitive mode, without advancing animation time.</summary>
    public void SetDebugWireframe(bool enabled) => stageModel?.SetWireframe(enabled);

    public void PresentStage(CombatFrame battleFrame)
    {
        AdvanceStage(battleFrame);
        DrawStage(battleFrame);
    }

    /// <summary>Advances the background's authored animations and controllers in frame order.</summary>
    public void AdvanceStage(CombatFrame battleFrame) => AdvanceStage(battleFrame, null);

    /// <summary>Reset local animation cursors before presenting a restored battle frame.</summary>
    public void ResetPlaybackPosition()
    {
        if (active is not { } stage) return;
        foreach (var layer in playback) layer.Reset(stage.CreateAnimation(layer.Definition));
        foreach (var video in stageVideos)
        {
            video.Placement.Reset(null);
            video.Media.Rewind();
        }
        stageRound = stageTick = 0;
    }

    /// <summary>Prepares newly due stage soundtracks for a shared mixer submission.</summary>
    public void AdvanceStage(CombatFrame battleFrame, GodotAudioStartBatch? audioStarts)
    {
        // Round ticks restart even when resetBG is off. Use the stage's continuous clock
        // for authored movement, with the round clock as a fallback for synthetic frames.
        int backgroundTick = battleFrame.StageAnimationTicks > 0
            ? battleFrame.StageAnimationTicks - 1
            : battleFrame.StageTick ?? battleFrame.Tick;
        if (stageRound != 0 && stageRound != battleFrame.Round.Number && active is { ResetBetweenRounds: true })
        {
            ResetPlaybackPosition();
            stageTick = backgroundTick;
        }
        stageRound = battleFrame.Round.Number;
        while (stageTick < backgroundTick)
        {
            foreach (var layer in playback) layer.Advance();
            foreach (var video in stageVideos) video.Placement.Advance();
            stageTick++;
        }
        // Advance media only from confirmed frames. A predicted camera may draw the current texture.
        foreach (var video in stageVideos)
        {
            var edit = StageEdit(battleFrame, video.Placement);
            video.Placement.ApplyStageEdit(active, edit);
            if (edit?.PlaybackTicks is >= 0 and var tick)
                video.Media.Present(tick, video.Placement.Drawable,
                    edit?.Enabled != false && !battleFrame.StageBackgroundPaused,
                    stageMotifSoundsMuted || battleFrame.MusicPaused, audioStarts);
        }
    }

    /// <summary>Reprojects the stage for the active camera without advancing background controllers.</summary>
    public void DrawStage(CombatFrame battleFrame)
    {
        // Global draw assertions hide only their planes; simulation and video clocks keep running.
        if (stageClear is not null)
            stageClear.Color = battleFrame.HideStageBackground ? Colors.Black : stageClearColor;
        if (stagePlanes.Length == 3)
        {
            stagePlanes[0].Visible = stagePlanes[1].Visible = !battleFrame.HideStageBackground;
            stagePlanes[2].Visible = !battleFrame.HideStageForeground;
        }
        stageBrightness = battleFrame.SuperPauseBrightness ?? 1;
        var camera = battleFrame.DrawCamera;
        stageCamera = new(new(camera.X, camera.Y), new(battleFrame.Shake.X, battleFrame.Shake.Y),
            camera.Scale, battleFrame.CameraZoomAnchorY);
        foreach (var layer in playback)
        {
            var edit = StageEdit(battleFrame, layer);
            layer.ApplyStageEdit(active, edit);
            layer.StagePaletteMap = battleFrame.StagePaletteMap;
            layer.PresentPalette(battleFrame.StagePalette, battleFrame.AllPalette);
        }
        foreach (var video in stageVideos) video.Placement.PresentPalette(battleFrame.StagePalette, battleFrame.AllPalette, premultiplied: true);
        foreach (var layer in moving) layer.QueueRedraw();
        if (stageModel is not null && frame is not null)
            stageModel.Present(battleFrame, stageTop ?? 0, frame.Size);
    }

    private static StageBackgroundLayerFrame? StageEdit(CombatFrame frame, LayerPlayback layer) =>
        frame.StageBackgroundLayers is { } changes &&
        changes.TryGetValue(layer.Definition.StageLayerIndex, out var sample) ? sample : null;

    private void CreatePlayback(ScreenpackBackground definition, bool storyboard = false)
    {
        playback = new LayerPlayback[definition.Layers.Count];
        for (int i = 0; i < playback.Length; i++)
        {
            var layer = definition.Layers[i];
            playback[i] = new(layer, definition.CreateAnimation(layer),
                storyboard ? definition.StartStoryboardLayer(layer.Id) : null);
        }
    }

    public void Advance()
    {
        if (moving.Count == 0 || frame is null || !GodotObject.IsInstanceValid(frame) || !frame.IsVisibleInTree()) return;
        foreach (var layer in playback) layer.Advance();
        foreach (var layer in moving) layer.QueueRedraw();
    }

    private IndexedSpriteArchive? LoadArchive(ScreenpackBackground definition) =>
        TryLoadArchive(definition.SpriteReference) ??
        (definition.FallbackSpriteReference == definition.SpriteReference ? null : TryLoadArchive(definition.FallbackSpriteReference));

    private IndexedSpriteArchive? TryLoadArchive(string reference)
    {
        if (reference.Length == 0) return null;
        string? path = assets.Resolve(reference);
        if (path is null)
        {
            GD.PushWarning($"{startup.MotifPath}: Screenpack sprite asset '{reference}' was not found.");
            return null;
        }
        if (invalidArchives.Contains(path)) return null;
        try
        {
            return assets.ReadSpriteArchive(reference);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{startup.MotifPath}: could not load Screenpack sprite asset '{path}': {error.Message}");
            invalidArchives.Add(path);
            return null;
        }
    }

    private ImageTexture Texture(IndexedSpriteArchive archive, IndexedSprite sprite, bool mask, SpritePaletteMap? remap)
    {
        // A combat stage can switch palettes without changing the sampled sprite.
        var key = (sprite.PixelData, sprite.Width, sprite.Height, archive.PaletteFor(sprite, 0, remap), mask);
        if (textures.TryGetValue(key, out var texture)) return texture;
        var rgba = archive.Rgba(sprite, 0, mask, remap);
        if (sprite.IsTrueColor && !mask)
        {
            // Ikemen raises texture alpha to 1 after sampling premultiplied PNG colors.
            for (int i = 0; i < rgba.Length; i += 4)
            {
                int alpha = rgba[i + 3] * 257;
                rgba[i] = (byte)(rgba[i] * alpha / 255 >> 8);
                rgba[i + 1] = (byte)(rgba[i + 1] * alpha / 255 >> 8);
                rgba[i + 2] = (byte)(rgba[i + 2] * alpha / 255 >> 8);
                rgba[i + 3] = 255;
            }
        }
        using var image = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, rgba);
        texture = ImageTexture.CreateFromImage(image);
        textures.Add(key, texture);
        return texture;
    }

    private static Control AddPlane(Control screen, string name, int z)
    {
        var plane = new Control { Name = name, ZIndex = z, MouseFilter = Control.MouseFilterEnum.Ignore };
        screen.AddChild(plane);
        plane.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return plane;
    }

    private void AttachLayer(ScreenpackBackground definition, LayerPlayback playback, IndexedSpriteArchive? archive, Control plane,
        int maxLayer = 1, bool storyboard = false, GodotBackgroundVideo? video = null)
    {
        var layer = playback.Definition;
        if (layer.Layer < -1 || layer.Layer > maxLayer || (layer.Layer == -1 && !stageCamera.HasValue && !storyboard)) return;
        if (layer.Blend == ScreenpackBackgroundBlend.SubtractAdd)
        {
            if (!storyboard) GD.PushWarning($"{startup.MotifPath}:{layer.SourceLine}: Screenpack subtract-add blending is unavailable.");
            return;
        }
        if (video is null && playback.Animation is null &&
            archive?.Find(layer.Group, layer.Number) is not { PixelData.IsEmpty: false }) return;
        AddPass(CanvasItemMaterial.BlendModeEnum.Mix);
        AddPass(CanvasItemMaterial.BlendModeEnum.Add);
        AddPass(CanvasItemMaterial.BlendModeEnum.Sub);

        void AddPass(CanvasItemMaterial.BlendModeEnum passMode)
        {
            bool forStage = stageCamera.HasValue;
            if (!forStage && playback.Animation is null && Tint(playback.StaticFrame, passMode) is null) return;
            var pass = new Control
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                TextureFilter = video is null ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear,
            };
            var blend = video is not null && passMode == CanvasItemMaterial.BlendModeEnum.Mix
                ? CanvasItemMaterial.BlendModeEnum.PremultAlpha : passMode;
            if (blend != CanvasItemMaterial.BlendModeEnum.Mix)
            {
                CanvasItemMaterial? material = new CanvasItemMaterial { BlendMode = blend };
                pass.Material = material;
                pass.TreeExiting += () =>
                {
                    if (GodotObject.IsInstanceValid(pass)) pass.Material = null;
                    var owned = material;
                    material = null;
                    owned?.Dispose();
                };
            }
            plane.AddChild(pass);
            pass.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            pass.Resized += pass.QueueRedraw;
            if (layer.ClipWindow.HasValue)
            {
                var viewport = pass.GetViewport();
                viewport.SizeChanged += pass.QueueRedraw;
                pass.TreeExiting += () => viewport.SizeChanged -= pass.QueueRedraw;
            }
            pass.Draw += () => DrawPass(pass, passMode, playback, archive, definition.LocalWidth, definition.LocalHeight,
                storyboard, video);
            if (forStage) playback.AttachPalette(pass, passMode);
            if (playback.IsMoving || forStage) moving.Add(pass);
        }
    }

    private void DrawPass(Control canvas, CanvasItemMaterial.BlendModeEnum mode, LayerPlayback playback,
        IndexedSpriteArchive? archive, int localWidth, int localHeight, bool storyboard,
        GodotBackgroundVideo? video)
    {
        if (!playback.Drawable || playback.Presented is not { } sample ||
            Tint(sample, mode, stageBrightness, playback.InvertBlend) is not { } tint) return;
        float localScale = stageTop.HasValue ? canvas.Size.X / localWidth : canvas.Size.Y / localHeight;
        float verticalShift = 0;
        if (storyboard)
        {
            float gameHeight = MathF.Min(canvas.Size.X * 240 / 320, canvas.Size.Y);
            localScale = gameHeight / localHeight;
            verticalShift = canvas.Size.Y - gameHeight;
        }
        if (video is not null)
        {
            if (video.Texture is not { } image) return;
            DrawSprites(canvas, image, image.GetSize(), Vector2.Zero, playback, sample, localHeight, localScale, verticalShift, tint);
        }
        else if (archive?.Find(sample.Group, sample.Number) is { PixelData.IsEmpty: false } sprite)
        {
            var texture = Texture(archive, sprite, playback.Mask, playback.StagePaletteMap);
            DrawSprites(canvas, texture, new(sprite.Width, sprite.Height), new(sprite.AxisX, sprite.AxisY),
                playback, sample, localHeight, localScale, verticalShift, tint);
        }
    }

    private static Color? Tint(ScreenpackBackgroundFrame sample, CanvasItemMaterial.BlendModeEnum mode,
        float brightness = 1, bool invertBlend = false)
    {
        if (sample.Blend == ScreenpackBackgroundBlend.SubtractAdd) return null;
        if (sample.Blend == ScreenpackBackgroundBlend.Default ||
            (sample.Blend == ScreenpackBackgroundBlend.Add && sample.SourceAlpha == 255 && sample.DestinationAlpha == 0))
            return mode == CanvasItemMaterial.BlendModeEnum.Mix ? GodotFightBrightness.OpaqueTint(brightness) : null;

        // AddAlpha and Sub attenuate the destination before drawing their source pass.
        if (mode == CanvasItemMaterial.BlendModeEnum.Mix)
            return sample.DestinationAlpha < 255 ? new Color(0, 0, 0, (255 - sample.DestinationAlpha) / 255f) : null;
        var sourceMode = (sample.Blend == ScreenpackBackgroundBlend.Subtract) != invertBlend
            ? CanvasItemMaterial.BlendModeEnum.Sub : CanvasItemMaterial.BlendModeEnum.Add;
        return mode == sourceMode && sample.SourceAlpha > 0
            ? new Color(1, 1, 1, GodotFightBrightness.SourceOpacity(sample.SourceAlpha, brightness)) : null;
    }

    private void DrawSprites(Control canvas, Texture2D texture, Vector2 dimensions, Vector2 axis, LayerPlayback playback,
        ScreenpackBackgroundFrame sample, int localHeight, float localScale, float verticalShift, Color tint)
    {
        var layer = playback.Definition;
        Rect2? clip = null;
        if (layer.ClipWindow is { } window)
        {
            // The reference scissor is rounded in output pixels. Convert that result
            // back to CanvasItem units only after the physical edges are known.
            Vector2 stretch = canvas.GetViewport().GetStretchTransform().Scale.Abs();
            Vector2 surface = canvas.Size * stretch;
            int width = Mathf.RoundToInt(surface.X), height = Mathf.RoundToInt(surface.Y);
            var bounds = stageCamera is { } camera && active is { } stage
                ? window.ProjectStage(width, height,
                    new(stage.LocalWidth, new(camera.Position.X + camera.Shake.X / camera.Zoom, camera.Position.Y),
                        camera.Zoom, stageGround, stageTop ?? 0, camera.AnchorY, camera.Shake.Y, stageAutoZoom),
                    layer, new(playback.DeltaX, playback.DeltaY))
                : window.Project(width, height, localHeight);
            if (bounds.Width == 0 || bounds.Height == 0) return;
            clip = new Rect2(new Vector2(bounds.X, bounds.Y) / stretch,
                new Vector2(bounds.Width, bounds.Height) / stretch);
        }

        // Both stage and motif sprites have a top-center origin.
        var (start, zoom) = ProjectLayer(playback);
        var spriteScale = stageCamera is { } view && !playback.IsAnimated
            ? layer.StageSpriteScale(new(view.Position.X + view.Shake.X / view.Zoom, view.Position.Y),
                view.Zoom, new(playback.DeltaX, playback.DeltaY), stageAutoZoom)
            : layer.Scale;
        var layerScale = new Vector2(spriteScale.X, spriteScale.Y) * zoom * localScale;
        if (layer.Parallax is { } parallax)
        {
            // Keep the full trapezoid and its UVs intact: clipping its bounds as an ordinary
            // sprite distorts the two triangles. Reuse the existing material on every blend pass.
            if (clip is { } scissor)
                playback.SetParallaxWindow(canvas.GetGlobalTransformWithCanvas() * scissor);
            DrawParallax(canvas, texture, dimensions, axis, start, layer, layerScale, localScale, tint, parallax,
                ParallaxDenominator(playback, parallax));
            return;
        }
        var scale = layerScale * new Vector2(sample.Scale.X, sample.Scale.Y);
        if (scale.X == 0 || scale.Y == 0) return;
        var anchor = new Vector2(canvas.Size.X / 2, verticalShift) +
            start * localScale +
            new Vector2(sample.Offset.X, sample.Offset.Y) * layerScale - axis * scale;
        Vector2 positiveScale = scale.Abs();
        var size = dimensions * positiveScale;
        var stride = !playback.IsAnimated
            ? new Vector2(TileStride(dimensions.X, layer.TileSpacingX), TileStride(dimensions.Y, layer.TileSpacingY)) * scale
            : new Vector2(layer.TileSpacingX * layerScale.X, layer.TileSpacingY * scale.Y);
        var mirror = new Vector2(MathF.Sign(scale.X), MathF.Sign(scale.Y));
        var offset = new Vector2(scale.X < 0 ? -size.X : 0, scale.Y < 0 ? -size.Y : 0);
        var (firstX, lastX) = TileRange(anchor.X + offset.X, size.X, stride.X, canvas.Size.X, layer.TileX);
        var (firstY, lastY) = TileRange(anchor.Y + offset.Y, size.Y, stride.Y, canvas.Size.Y, layer.TileY);
        var rect = new Rect2(Vector2.Zero, size);
        for (long y = firstY; y < lastY; y++)
        for (long x = firstX; x < lastX; x++)
        {
            Vector2 tilePosition = anchor + stride * new Vector2(x, y);
            if (clip is { } windowRect)
            {
                var tile = new Rect2(tilePosition + offset, size);
                var visible = tile.Intersection(windowRect);
                if (!visible.HasArea()) continue;
                Vector2 local = visible.Position - tile.Position;
                if (scale.X < 0) local.X = size.X - local.X - visible.Size.X;
                if (scale.Y < 0) local.Y = size.Y - local.Y - visible.Size.Y;
                canvas.DrawSetTransform(tilePosition, scale: mirror);
                Vector2 texels = texture.GetSize() / dimensions;
                canvas.DrawTextureRectRegion(texture, new Rect2(local, visible.Size),
                    new Rect2(local / positiveScale * texels, visible.Size / positiveScale * texels),
                    tint, transpose: false, clipUV: false);
            }
            else
            {
                canvas.DrawSetTransform(tilePosition, scale: mirror);
                canvas.DrawTextureRect(texture, rect, tile: false, tint);
            }
        }
    }

    private (Vector2 Start, Vector2 Zoom) ProjectLayer(LayerPlayback playback)
    {
        var layer = playback.Definition;
        var origin = playback.Start;
        var motion = playback.Position;
        var start = origin + motion;
        if (stageCamera is not { } camera) return (start, Vector2.One);

        // stage.go uses the authored zoomdelta even on layers whose position delta is
        // zero. Autozoom derives missing zoom weights from the current scroll deltas.
        var zoomDelta = layer.ZoomDelta is { } authored
            ? new Vector2(authored.X, authored.Y)
            : stageAutoZoom ? new(Math.Max(0, playback.DeltaX), Math.Max(0, playback.DeltaY)) : Vector2.One;
        var zoom = Vector2.One - (1 - camera.Zoom) * zoomDelta;
        if (stageAutoZoom && layer.ZoomDelta is null) zoom = zoom.Max(Vector2.Zero);

        float scrollX = camera.Position.X + camera.Shake.X / camera.Zoom;
        float scrollY = camera.Position.Y / camera.Zoom;
        // stage.go:589–602 floors the camera before multiplying the layer's current delta.
        bool unitAxes = !layer.HighResolution && layer.StageAxisScale == System.Numerics.Vector2.One;
        // For hires, an inherited weight may affect both placement and sprite dimensions.
        // Only enter the scaled path when the layer supplied its own zoomdelta.
        if ((!layer.HighResolution || layer.ZoomDelta.HasValue) && layer.Parallax is null &&
            ProjectScaledOrigin(playback, camera, origin, motion, zoom, zoomDelta) is { } scaled)
            return (scaled, zoom);
        if (layer.RoundPosition && unitAxes)
        {
            static float FloorLegacy(float p) =>
                p >= int.MinValue && p < 2147483648f ? (int)MathF.Floor(p) : p;
            scrollX = FloorLegacy(scrollX);
            scrollY = FloorLegacy(scrollY);
        }
        start.X -= scrollX * playback.DeltaX;
        // With unit local/stage scales, preserve stage.go's float order: scroll before motion,
        // then correct the ground, aspect and anchor in layer space before the final zoom.
        // The legacy projection remains the fallback for other scales, shake and singular views.
        if (unitAxes && nativeStageWidth == 320 && active is { LocalWidth: 320, LocalHeight: 240 } &&
            stageTop.HasValue && camera.Shake == Vector2.Zero &&
            camera.Zoom > 0 && float.IsFinite(camera.Zoom) &&
            zoom.X > 0 && float.IsFinite(zoom.X) && zoom.Y > 0 && float.IsFinite(zoom.Y) &&
            zoom.Y == camera.Zoom + (1 - camera.Zoom) * (1 - zoomDelta.Y))
        {
            float y = origin.Y - scrollY * playback.DeltaY + motion.Y;
            y += stageGround / zoom.Y - stageGround;
            y -= (stageTop ?? 0) / zoom.Y;
            y -= camera.AnchorY / zoom.Y * zoomDelta.Y;
            y *= zoom.Y;
            if (float.IsFinite(y)) return (new Vector2(start.X * zoom.X, y), zoom);
        }

        start.Y -= scrollY * playback.DeltaY;
        start *= zoom;
        start.Y += stageGround * (1 - zoom.Y) - (stageTop ?? 0) - camera.Shake.Y - camera.AnchorY * zoomDelta.Y;
        return (start, zoom);
    }

    // The match already delivered stage-space camera positions. The authored stage
    // axes are an additional transform, independent of the canvas or fight aspect.
    private Vector2? ProjectScaledOrigin(LayerPlayback playback, StageCamera camera,
        Vector2 origin, Vector2 motion, Vector2 zoom, Vector2 zoomDelta)
    {
        static bool Positive(float value) => value > 0 && float.IsFinite(value);
        var layer = playback.Definition;
        var axis = layer.StageAxisScale;
        if (nativeStageWidth is not float width || active is not { LocalWidth: > 0 } stage ||
            stageTop is not float top || camera.Shake != Vector2.Zero ||
            !Positive(axis.X) || !Positive(axis.Y) || !Positive(camera.Zoom) ||
            !Positive(zoom.X) || !Positive(zoom.Y) ||
            zoom.X != camera.Zoom + (1 - camera.Zoom) * (1 - zoomDelta.X) ||
            zoom.Y != camera.Zoom + (1 - camera.Zoom) * (1 - zoomDelta.Y)) return null;

        float local = width / stage.LocalWidth;
        float vx = camera.Position.X / axis.X, vy = camera.Position.Y / camera.Zoom / axis.Y;
        // Stay within the original int32 camera scroll domain even for tiny axis scales.
        if (!Positive(local) || !(vx >= int.MinValue && vx < 2147483648f) ||
            !(vy >= int.MinValue && vy < 2147483648f)) return null;
        if (layer.RoundPosition)
        {
            vx = (int)MathF.Floor(vx);
            vy = (int)MathF.Floor(vy);
        }

        // stage.go:589-602,624-638. Subtract scroll before motion; apply ground
        // and aspect corrections in layer space, then restore the full scale.
        float x = origin.X - vx * playback.DeltaX + motion.X;
        float y = origin.Y - vy * playback.DeltaY + motion.Y;
        // stage.go:624,629 halves the complete hires displacement before ground correction.
        // StageAxisScale already contains the authored axis conversion.
        if (layer.HighResolution)
        {
            x *= .5f;
            y *= .5f;
        }
        float ground = stageGround * local, sy = zoom.Y * local * axis.Y;
        y += (ground / zoom.Y - ground) / local / axis.Y;
        y -= top * local / sy;
        y -= camera.AnchorY * local / sy * zoomDelta.Y;
        // stage.go:638 multiplies the two scene scales before zoom (unlike the denominators above).
        var logical = new Vector2(x * (zoom.X * (local * axis.X)), y * (zoom.Y * (local * axis.Y)));
        // DrawPass converts stage units to canvas units. Avoid losing precision
        // when returning to stage space under a non-integral logical scale.
        var point = logical / local;
        return point.IsFinite() && point * local == logical ? point : null;
    }

    private float ParallaxDenominator(LayerPlayback playback, StageParallax parallax) =>
        stageCamera is { } camera
            ? playback.Definition.ParallaxVerticalScale(activeStage, camera.Position.Y, camera.Zoom, playback.DeltaY)
            : parallax.VerticalScale;

    private static void DrawParallax(Control canvas, Texture2D texture, Vector2 dimensions, Vector2 axis, Vector2 start,
        ScreenpackBackgroundLayer layer, Vector2 layerScale, float localScale, Color tint, StageParallax parallax,
        float verticalScale)
    {
        bool hasWidth = parallax.Width.X != 0 || parallax.Width.Y != 0;
        var widths = hasWidth ? parallax.Width : new System.Numerics.Vector2(dimensions.X);
        float scaleX = layerScale.X;
        float scaleY = layerScale.Y * 100 / verticalScale;
        if (!float.IsFinite(scaleY) || scaleY <= 0 || scaleX <= 0 || widths.X <= 0 || widths.Y <= 0) return;

        float center = canvas.Size.X / 2;
        float left = center + start.X * localScale;
        left -= hasWidth ? widths.X * scaleX / 2 : axis.X * widths.X / dimensions.X * scaleX;
        float top = start.Y * localScale - axis.Y * scaleY;
        float bottom = top + dimensions.Y * scaleY;
        float topWidth = widths.X * scaleX, bottomWidth = widths.Y * scaleX;
        // The original `xscale` shears the sprite based on the layer's X position.
        // `width` instead defines top and bottom widths measured from the viewport center.
        float rasterDelta = (parallax.RasterScale.Y - parallax.RasterScale.X) / parallax.RasterScale.X;
        float bottomLeft = left + (hasWidth ? (left - center) * (bottomWidth / topWidth - 1)
            : start.X * localScale * rasterDelta);
        if (!float.IsFinite(bottomLeft)) return;
        var (topFirst, topEnd) = TileRange(left, topWidth, topWidth, canvas.Size.X, layer.TileX);
        var (bottomFirst, bottomEnd) = TileRange(bottomLeft, bottomWidth, bottomWidth, canvas.Size.X, layer.TileX);
        Vector2[] uv = [Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down];
        Color[] colors = [tint];
        for (long i = Math.Min(topFirst, bottomFirst); i < Math.Max(topEnd, bottomEnd); i++)
        {
            float topLeft = left + i * topWidth;
            float lowerLeft = bottomLeft + i * bottomWidth;
            Vector2[] vertices = [new(topLeft, top), new(topLeft + topWidth, top),
                new(lowerLeft + bottomWidth, bottom), new(lowerLeft, bottom)];
            canvas.DrawPolygon(vertices, colors, uv, texture);
        }
    }

    private sealed class LayerPlayback(ScreenpackBackgroundLayer definition, ScreenpackBackgroundAnimation? animation,
        StoryboardBackgroundPlayback? storyboard)
    {
        private static readonly FighterPaletteEffect NeutralPalette = new(default, new(256, 256, 256), 1, 0, false);
        private readonly Vector2 velocity = new(definition.Velocity.X, definition.Velocity.Y);
        // BGDef steps before drawing the first frame.
        private Vector2 linearPosition = storyboard?.Enabled == false ? Vector2.Zero : new(definition.Velocity.X, definition.Velocity.Y);
        private long tick;
        private StageBackgroundLayerFrame? stageEdit;
        private ScreenpackBackgroundAnimation? editedAnimation;
        private int editedAnimationTicks;
        private int? editedActionNumber;
        private readonly List<(GodotFighterPaletteEffect Palette, CanvasItemMaterial.BlendModeEnum Mode)> palettePasses = new();
        public bool InvertBlend { get; private set; }
        public SpritePaletteMap? StagePaletteMap { get; set; }

        public Vector2 Start => stageEdit?.Start is { } origin
            ? new(origin.X, origin.Y) : new(Definition.Start.X, Definition.Start.Y);
        public Vector2 Position
        {
            get
            {
                long sineTick = stageEdit?.PlaybackTicks ?? tick;
                // The live sample also preserves the original positionlink addition order.
                if (stageEdit is { SineOffset: not null } edit)
                {
                    var motion = edit.ResolveMotion(new(linearPosition.X, linearPosition.Y));
                    return new(motion.X, motion.Y);
                }
                var linear = stageEdit?.LinearOffset is { } offset ? new Vector2(offset.X, offset.Y) : linearPosition;
                return linear + new Vector2(Definition.HorizontalSine.OffsetAt(sineTick),
                    Definition.VerticalSine.OffsetAt(sineTick));
            }
        }
        public ScreenpackBackgroundLayer Definition { get; } = definition;
        public ScreenpackBackgroundAnimation? Animation { get; private set; } = animation;
        public bool Drawable => stageEdit is not ({ Enabled: false } or { Hidden: true }) &&
            storyboard is not ({ Enabled: false } or { Visible: false });
        public bool HasStageEdit => stageEdit.HasValue;
        public bool IsAnimated => stageEdit?.ActionNumber is not null || Animation is not null;
        public bool Mask => stageEdit?.Transparency is not null || Definition.Mask;
        public float DeltaX => stageEdit?.DeltaX ?? Definition.Delta.X;
        public float DeltaY => stageEdit?.DeltaY ?? Definition.Delta.Y;
        public bool IsMoving => storyboard?.HasControls == true || Animation is not null || velocity != Vector2.Zero
            || Definition.HorizontalSine.IsActive || Definition.VerticalSine.IsActive;
        public ScreenpackBackgroundFrame StaticFrame { get; } = new(definition.Group, definition.Number,
            System.Numerics.Vector2.Zero, System.Numerics.Vector2.One, definition.Blend, definition.SourceAlpha, definition.DestinationAlpha);
        public ScreenpackBackgroundFrame? Presented
        {
            get
            {
                var sample = editedActionNumber.HasValue ? editedAnimation?.Current :
                    Animation is null ? StaticFrame : Animation.Current;
                return sample is { } frame && stageEdit?.Transparency is { } transparency
                    ? frame with { Blend = transparency.Blend, SourceAlpha = transparency.SourceAlpha,
                        DestinationAlpha = transparency.DestinationAlpha } : sample;
            }
        }

        public void ApplyStageEdit(ScreenpackBackground? stage, StageBackgroundLayerFrame? edit)
        {
            int? action = edit?.ActionNumber ?? (edit?.PlaybackTicks.HasValue == true ? Definition.ActionNumber : null);
            int targetTick = edit?.ActionNumber is not null ? edit.Value.AnimationTicks : Math.Max(0, edit?.PlaybackTicks ?? 0);
            if (action.HasValue && (action != editedActionNumber || targetTick < editedAnimationTicks))
            {
                editedAnimation = stage?.CreateAnimation(Definition with { ActionNumber = action });
                editedAnimationTicks = 0;
            }
            while (action.HasValue && editedAnimation is not null && editedAnimationTicks < targetTick)
            {
                editedAnimation.Advance();
                editedAnimationTicks++;
            }
            if (!action.HasValue) editedAnimation = null;
            editedActionNumber = action;
            stageEdit = edit;
        }

        public void AttachPalette(CanvasItem pass, CanvasItemMaterial.BlendModeEnum mode)
        {
            var palette = new GodotFighterPaletteEffect(pass);
            palettePasses.Add((palette, mode));
            pass.TreeExiting += palette.Dispose;
        }

        public void SetParallaxWindow(Rect2 bounds)
        {
            foreach (var (palette, mode) in palettePasses)
                palette.SetScreenClip(bounds, mode);
        }

        public void PresentPalette(StagePaletteFrame? frame, FighterPaletteEffect? all, bool premultiplied = false)
        {
            if (palettePasses.Count == 0) return;
            var sample = Presented;
            bool subtract = sample?.Blend == ScreenpackBackgroundBlend.Subtract;
            // Ikemen stacks using the layer's declared transparency, before AIR resolves its current frame.
            bool declaredSubtract = (stageEdit?.Transparency?.Blend ?? Definition.Blend) == ScreenpackBackgroundBlend.Subtract;
            bool hasBlendAlpha = sample is { Blend: not ScreenpackBackgroundBlend.Default };
            var effect = frame is null
                ? FighterPaletteEffect.WithAll(null, all, subtract, hasBlendAlpha)
                : frame.ForLayer(Definition.StageLayerIndex, declaredSubtract, all, subtract, hasBlendAlpha);
            bool fullDestination = sample is { Blend: ScreenpackBackgroundBlend.Add, DestinationAlpha: 255 };
            InvertBlend = all is null
                ? effect?.Invert == true && (subtract || fullDestination)
                : effect is { InvertBlend: >= 1 } && (subtract || fullDestination);
            if (InvertBlend && effect is { } inverted)
            {
                var add = inverted.Add;
                effect = inverted with { Invert = all.HasValue && inverted.InvertBlend != 3 && inverted.Invert,
                    Add = new(-add.Red, -add.Green, -add.Blue) };
            }
            foreach (var (palette, mode) in palettePasses)
            {
                if (!premultiplied) palette.Show(effect, mode);
                else if (mode == CanvasItemMaterial.BlendModeEnum.Mix)
                    palette.Show(effect, CanvasItemMaterial.BlendModeEnum.PremultAlpha);
                else
                    palette.ShowArtPass(effect ?? NeutralPalette, mode, premultiplied: true);
            }
        }

        public void Advance()
        {
            storyboard?.Advance();
            if (storyboard?.Enabled == false) return;
            linearPosition += velocity;
            tick++;
            Animation?.Advance();
        }

        public void Reset(ScreenpackBackgroundAnimation? animation)
        {
            linearPosition = velocity;
            tick = 0;
            Animation = animation;
        }
    }

    private static float TileStride(float spriteSize, int spacing)
    {
        float distance = (float)spriteSize + spacing;
        return distance > 0 ? distance : distance + spriteSize;
    }

    private static (long First, long End) TileRange(float start, float extent, float stride, float viewport, int count)
    {
        if (count == 0 || MathF.Abs(stride) < 0.01f) return (0, 1);
        float a = (-extent - start) / stride, b = (viewport - start) / stride;
        long first = (long)MathF.Floor(MathF.Min(a, b)) + 1;
        long end = (long)MathF.Ceiling(MathF.Max(a, b));
        return count == 1 ? (first, end) : (Math.Max(0, first), Math.Min(count < 0 ? int.MaxValue : count, end));
    }
}
