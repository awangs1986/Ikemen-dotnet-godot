using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Presents a storyboard's authored images, text, and timed scene colors on a menu surface.</summary>
public sealed class GodotScreenpackStoryboard
{
    // Match the UVs supplied to Ikemen GO's drawQuads. Nearest sampling can otherwise
    // choose the adjacent source texel where a fractional scale lands on a texel edge.
    // The original's bottom-left projection also gives the lower edge the pixel
    // when a horizontal sprite edge coincides with the center of a destination row.
    private const string SpriteSamplingShader = """
        shader_type canvas_item;
        render_mode unshaded;

        void vertex() {
            const float bias = 0.000002;
            const float subpixel = 1.0 / 256.0;
            mat4 local_to_canvas = CANVAS_MATRIX * MODEL_MATRIX;
            float canvas_y = (local_to_canvas * vec4(VERTEX, 0.0, 1.0)).y;
            float canvas_scale_y = local_to_canvas[1].y;
            if (abs(fract(canvas_y) - 0.5) < subpixel * 0.5 && canvas_scale_y != 0.0) {
                float local_offset = (2.0 * subpixel) / canvas_scale_y;
                VERTEX.y += local_offset;
                // Keep the source row at a fixed destination pixel unchanged, even on a V flip.
                UV.y += local_offset * TEXTURE_PIXEL_SIZE.y;
            }
            UV = vec2(mix(bias, 1.0, UV.x), UV.y * (1.0 - bias));
        }
        """;

    private readonly Control surface;
    private readonly ScreenpackStoryboard definition;
    private readonly GodotDesktopMusic? music;
    private readonly bool fightOverlay;
    private int sampledScene, sampledElapsed;
    private readonly DesktopStartupPlan? startup;
    private readonly Func<StoryboardScene, BackgroundMusicTrack?>? selectMusic;
    private StoryboardPlayback playback;
    private readonly GodotScreenpackSprite? sprites;
    private readonly GodotScreenpackText? text;
    private readonly GodotScreenpackBackdrop? backdrop;
    private readonly GodotScreenpackProjection projection = new();
    private readonly ColorRect fade;
    private readonly List<Control> layerCanvases = new();
    private readonly List<GodotStoryboardVideo> videos = new();
    private Control? sceneSurface;
    private ShaderMaterial? spriteSampling;
    private bool firstTick = true, disposed;

    public GodotScreenpackStoryboard(Control surface, ScreenpackStoryboard definition, GodotDesktopMusic music,
        DesktopStartupPlan? startup = null, Func<StoryboardScene, BackgroundMusicTrack?>? selectMusic = null)
        : this(surface, definition, music, startup, selectMusic, null) { }

    public GodotScreenpackStoryboard(Control surface, ScreenpackStoryboard definition, DesktopStartupPlan startup,
        StoryboardPlayback battleSample) : this(surface, definition, null, startup, null, battleSample) { }

    private GodotScreenpackStoryboard(Control surface, ScreenpackStoryboard definition, GodotDesktopMusic? music,
        DesktopStartupPlan? startup, Func<StoryboardScene, BackgroundMusicTrack?>? selectMusic, StoryboardPlayback? battleSample)
    {
        this.surface = surface;
        this.definition = definition;
        this.music = music;
        this.startup = startup;
        this.selectMusic = selectMusic;
        playback = battleSample ?? new(definition);
        fightOverlay = battleSample is not null;
        if (startup is not null)
        {
            text = new(startup);
            backdrop = new(startup);
        }
        if (definition.StopMusic) music?.Stop();
        if (definition.Sprites is { } archive) sprites = new(archive, definition.Actions);
        var notices = definition.Scenes.SelectMany(scene => scene.Background?.Unsupported ?? [])
            .Concat(definition.Scenes.Select(scene => scene.BackgroundError).OfType<string>())
            .Concat(definition.SoundWarnings);
        if (definition.SpriteWarning is { } spriteWarning) GD.PushWarning(spriteWarning);
        foreach (string notice in notices.Distinct(StringComparer.Ordinal)) GD.PushWarning(notice);
        surface.TreeExiting += DisposeScene;
        fade = new() { Name = "StoryboardFade", ZIndex = fightOverlay ? GodotFightDrawOrder.RoundFade : 4096, MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(fade);
        fade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        OpenScene();
        sampledScene = playback.SceneIndex;
        if (fightOverlay) PresentBattleSample(playback);
        else PaintFade();
    }

    /// <summary>Draw a confirmed combat sample without advancing storyboard logic again.</summary>
    public void PresentBattleSample(StoryboardPlayback sample)
    {
        playback = sample;
        if (sample.SceneIndex != sampledScene || sample.SceneElapsed < sampledElapsed)
        {
            sampledScene = sample.SceneIndex;
            sampledElapsed = 0;
            OpenScene();
        }
        while (sampledElapsed < sample.SceneElapsed)
        {
            if (sampledElapsed > 0) backdrop?.Advance();
            foreach (var video in videos) video.Advance();
            sampledElapsed++;
        }
        foreach (var canvas in layerCanvases) canvas.QueueRedraw();
        PaintFade();
    }

    public bool FinishesOnNextAdvance => playback.FinishesOnNextAdvance;

    public ArcadeIntroRefresh TakeArcadeIntroRefresh(ref StoryboardCommand pending, bool localSingle) =>
        ArcadeIntroRefresh.Take(ref pending, localSingle, playback);

    public bool Advance(StoryboardCommand command, bool loadingReady = true) =>
        Advance(command, loadingReady, out _);

    public int SceneIndex => playback.SceneIndex;
    public int SceneTime => playback.Time;

    public bool Advance(StoryboardCommand command, bool loadingReady, out (bool Cancel, bool SkipScene) decision)
    {
        int previous = playback.SceneIndex;
        // Opening the initial scene presents the first BG sample before the first UI tick.
        // Subsequent ticks step the outgoing scene before processing a jump or skip.
        if (!firstTick) backdrop?.Advance();
        firstTick = false;
        // Scene music starts on the new scene's first logic step, before that step's sound cues.
        if (playback.Active && playback.Time == 0)
        {
            var scene = playback.Scene;
            var track = selectMusic is null ? scene.Music : selectMusic(scene);
            if (track is { FileName.Length: > 0 } && music is not null)
            {
                // A named but missing replacement stops the previous scene's BGM; a blank selection leaves it alone.
                if (track.Path is null)
                    GD.PushWarning($"Storyboard scene {playback.SceneIndex}: bgmusic '{track.FileName}' was not found.");
                music.PlayStoryboard(track);
            }
        }
        playback.Advance(command, loadingReady, out decision);
        music?.PlayStoryboardSounds(playback.StartedSounds);
        if (!playback.Active)
        {
            DisposeVideos();
            if (definition.StopMusic) music?.Stop();
            return false;
        }
        if (playback.SceneIndex != previous || playback.Time == 0) OpenScene();
        else foreach (var video in videos) video.Advance();
        foreach (var canvas in layerCanvases) canvas.QueueRedraw();
        PaintFade();
        return true;
    }

    private void OpenScene()
    {
        DisposeVideos();
        backdrop?.DetachStoryboard();
        if (sceneSurface is not null)
        {
            surface.RemoveChild(sceneSurface);
            sceneSurface.QueueFree();
        }

        layerCanvases.Clear();
        var scene = playback.Scene;
        var clear = scene.Clear;
        bool opaqueBase = !fightOverlay && scene is { ClearEnabled: true, ClearLayer: 0, ClearSourceAlpha: 255, ClearDestinationAlpha: 0 };
        sceneSurface = new ColorRect
        {
            Name = "StoryboardScene",
            Color = opaqueBase ? Color.Color8(clear.Red, clear.Green, clear.Blue) : fightOverlay ? Colors.Transparent : Colors.Black,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ClipContents = true,
        };
        surface.AddChild(sceneSurface);
        sceneSurface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (!opaqueBase && scene.ClearEnabled && AcceptsLayer(scene.ClearLayer))
        {
            var clearPlane = sceneSurface;
            if (fightOverlay)
            {
                clearPlane = new Control { ZIndex = DrawLayer(scene.ClearLayer), MouseFilter = Control.MouseFilterEnum.Ignore };
                sceneSurface.AddChild(clearPlane);
                clearPlane.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            }
            GodotScreenpackMenuFooter.AttachOverlay(clearPlane,
                new(definition.LocalSize, null, clear.Red, clear.Green, clear.Blue,
                    scene.ClearSourceAlpha, scene.ClearDestinationAlpha, fightOverlay ? 0 : scene.ClearLayer),
                "StoryboardClear");
        }
        OpenBackground(sceneSurface, scene);
        foreach (var layer in scene.Layers)
        {
            var art = layer.Art;
            if (!AcceptsLayer(art.Layer)) continue;
            if (sprites is not null && art.HasArt)
            {
                var canvas = GodotScreenpackCanvas.Add(sceneSurface, sceneSurface, art.Window, art.LocalSize, DrawLayer(art.Layer),
                    (canvas, origin) => DrawLayer(layer, canvas, origin));
                layerCanvases.Add(canvas);
            }
            if (text is not null && layer.Text is { Style: var style } && !style.Font.IsDisabled)
                layerCanvases.Add(GodotScreenpackCanvas.Add(sceneSurface, sceneSurface, style.Window, style.LocalSize,
                    DrawLayer(style.Layer), (canvas, origin) => DrawText(layer, style, canvas, origin)));
        }
    }

    private void OpenBackground(Control screen, StoryboardScene scene)
    {
        // On each of the three storyboard planes, background layers are drawn in DEF order
        // before the scene's own sprites and text. Video and sprite layers share that order.
        var spriteLayers = scene.Background is { } background && definition.Sprites is not null && backdrop is not null
            ? background.Layers.Select(layer => (layer.SourceLine, layer.Layer, Video: (StoryboardVideoLayer?)null))
            : [];
        var layers = spriteLayers.Concat(scene.Videos.Select(video =>
            (video.SourceLine, video.Layer, Video: (StoryboardVideoLayer?)video)));
        var planes = new Dictionary<int, Control>();
        foreach (var layer in layers.Where(layer => AcceptsLayer(layer.Layer)).OrderBy(layer => layer.SourceLine))
        {
            var plane = new Control { ZIndex = DrawLayer(layer.Layer), MouseFilter = Control.MouseFilterEnum.Ignore };
            screen.AddChild(plane);
            plane.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            if (layer.Video is not { } videoLayer)
            {
                planes.Add(layer.SourceLine, plane);
                continue;
            }
            try
            {
                var control = scene.Background?.StartStoryboardLayer(videoLayer.Id) ?? new();
                var video = new GodotStoryboardVideo(plane, videoLayer, control, definition.LocalSize, startup);
                videos.Add(video);
                video.Show();
            }
            catch (Exception error) when (GodotBackgroundVideo.IsMediaError(error))
            {
                GD.PushWarning($"{videoLayer.Path}: {error.Message}");
            }
        }
        if (definition.Sprites is { } archive && planes.Count > 0 && scene.Background is { } spriteBackground)
            backdrop?.AttachStoryboard(screen, playback.SceneIndex, spriteBackground, archive, planes);
    }

    private bool AcceptsLayer(int layer) => fightOverlay ? layer is >= -1 and <= 3 : layer is >= 0 and <= 2;

    private int DrawLayer(int layer) => fightOverlay ? GodotFightDrawOrder.Storyboard(layer) : layer;

    private void DisposeScene()
    {
        if (disposed) return;
        disposed = true;
        DisposeVideos();
        backdrop?.DisposeStoryboard();
        foreach (var canvas in layerCanvases)
        {
            if (!GodotObject.IsInstanceValid(canvas)) continue;
            if (spriteSampling is not null && canvas.Material == spriteSampling) canvas.Material = null;
            projection.ClearMaterial(canvas);
        }
        layerCanvases.Clear();
        projection.Dispose();
        if (spriteSampling is not null)
        {
            spriteSampling.Shader = null;
            spriteSampling.Dispose();
            spriteSampling = null;
        }
        sprites?.Dispose();
        text?.Dispose();
    }

    private static ShaderMaterial CreateSpriteSampling()
    {
        using var shader = new Shader { Code = SpriteSamplingShader };
        return new ShaderMaterial { Shader = shader };
    }

    private void DisposeVideos()
    {
        foreach (var video in videos) video.Dispose();
        videos.Clear();
    }

    private void DrawLayer(StoryboardLayer layer, Control canvas, Vector2 origin)
    {
        if (playback.ArtAt(layer) is not { } actor) return;
        var art = layer.Art;
        var viewport = GodotScreenpackViewport.ForAnimation(surface.Size, art.LocalSize);
        var displacement = new Vector2(actor.Displacement.X, actor.Displacement.Y) * viewport.PixelsPerVirtualUnit;
        sprites!.DrawStoryboardLayer(projection, canvas, art.Sprite, viewport.At(Vector2.Zero) + displacement - origin,
            viewport.Scale, actor.SampleTick, spriteSampling ??= CreateSpriteSampling());
    }

    private void DrawText(StoryboardLayer layer, ScreenpackTextStyle style, Control canvas, Vector2 origin)
    {
        if (!layer.IsVisibleAt(playback.Time)) return;
        var (content, displacement) = playback.TextAt(layer);
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        text!.Draw(canvas, style with { Offset = style.Offset + displacement }, content,
            viewport.At(Vector2.Zero) - origin, viewport.Scale);
    }

    private void PaintFade()
    {
        var (style, alpha) = playback.Fade();
        fade.Color = Color.Color8(style.Red, style.Green, style.Blue, alpha);
    }
}
