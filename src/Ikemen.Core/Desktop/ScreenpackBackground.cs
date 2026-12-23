// Fixed Ikemen GO v1.0.0 src/bgdef.go loadBGDef and src/stage.go readBackGround.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core;

public enum ScreenpackBackgroundBlend { Default, Add, Subtract, SubtractAdd }

public readonly record struct ScreenpackBackgroundColor(byte Red, byte Green, byte Blue);

public readonly record struct ScreenpackBackgroundClip(int X, int Y, int Width, int Height);

/// <summary>A background oscillation in local coordinates, measured in UI ticks.</summary>
public readonly record struct ScreenpackBackgroundSine(float Radius, int Period, int InitialTick)
{
    public bool IsActive => Period > 0 && Radius != 0;

    public float OffsetAt(long tick)
    {
        if (!IsActive) return 0;
        long phaseTick = (InitialTick + tick) % Period;
        return Radius * (float)Math.Sin(Math.Tau * phaseTick / Period);
    }
}

public sealed record StageParallax(Vector2 RasterScale, Vector2 Width, float VerticalScale)
{
    // Stage-file input only. Do not add a positional constructor argument or
    // serialize transient projection parameters into a match/replay.
    internal float VerticalDelta { get; init; }
}

/// <summary>A stage video and its authored placement in the stage background.</summary>
public sealed record StageBackgroundVideo(ScreenpackBackgroundLayer Placement, StoryboardVideoLayer Media);

/// <summary>Fight camera and viewport displacement, in stage coordinates before output scaling.</summary>
public readonly record struct StageWindowView(int LocalWidth, Vector2 Position, float Zoom, float Ground,
    float Top = 0, float ZoomAnchor = 0, float ShakeY = 0, bool AutoZoom = false);

/// <summary>Raw DEF corners before normalization. Mask windows exclude the last row and column.</summary>
public readonly record struct ScreenpackBackgroundWindow(int X1, int Y1, int X2, int Y2)
{
    public bool IsMask { get; init; }

    // The fixed menu BG draw uses draw scale 1, camera at zero, and no stage viewport.
    public ScreenpackBackgroundClip Project(int surfaceWidth, int surfaceHeight, int localHeight)
    {
        if (surfaceWidth <= 0 || surfaceHeight <= 0 || localHeight <= 0)
            return default;

        float aspect = (float)surfaceWidth / surfaceHeight;
        bool wide = aspect > 320f / 240;
        float gameWidth = wide ? 240 * aspect : 320;
        float gameHeight = wide ? 240 : 320 / aspect;
        float widthScale = surfaceWidth / gameWidth;
        float heightScale = surfaceHeight / gameHeight;
        float localScale = 240f / localHeight;

        float halfLocalWidth = gameWidth / 2 / localScale;
        float rawX = Math.Min(X1, X2) + halfLocalWidth;
        if (!IsMask) rawX -= halfLocalWidth;
        rawX *= widthScale * localScale;
        if (localScale == 1)
            rawX += (gameWidth - 320) / 2 * widthScale;
        float rawY = Math.Min(Y1, Y2) * (heightScale * localScale);
        return Clip(rawX, rawY, widthScale, heightScale, new(localScale), surfaceWidth, surfaceHeight);
    }

    // stage.go backGround.draw: the layer zoom controls the origin; the window has its own
    // zoom weights when stage autozoom is enabled. Never scroll a scissor by the sprite delta.
    public ScreenpackBackgroundClip ProjectStage(int surfaceWidth, int surfaceHeight,
        StageWindowView view, ScreenpackBackgroundLayer layer, Vector2 scrollDelta)
    {
        if (surfaceWidth <= 0 || surfaceHeight <= 0 || view.LocalWidth <= 0 || !(view.Zoom > 0)) return default;
        float gameWidth = 240f * ((float)surfaceWidth / surfaceHeight);
        float stageScale = gameWidth / view.LocalWidth;
        var axisScale = layer.StageAxisScale;
        var local = stageScale * axisScale;
        float bg = layer.HighResolution ? .5f : 1;
        var position = view.Position;
        if (layer.RoundPosition) position = new(MathF.Floor(position.X), MathF.Floor(position.Y));
        var explicitZoom = layer.ZoomDelta ?? (view.AutoZoom ? (Vector2?)null : Vector2.One);
        var weight = explicitZoom ?? Vector2.Max(Vector2.Zero, scrollDelta * bg);
        var zoom = new Vector2(view.Zoom) + (1 - view.Zoom) * (Vector2.One - weight);
        if (!explicitZoom.HasValue) zoom = Vector2.Max(Vector2.Zero, zoom);
        var layerScale = zoom * local;
        if (layerScale.X == 0 || layerScale.Y == 0) return default;
        // stage.go: autozoom clears only the inherited X zoomdelta sentinel.
        // The scissor uses per-axis values; Y still has its inherited weight of 1.
        var clipWeight = Vector2.Max(Vector2.Zero, explicitZoom ?? new Vector2(layer.WindowDelta.X * bg, 1));
        var clipScale = Vector2.Max(Vector2.Zero, new Vector2(view.Zoom) +
            (1 - view.Zoom) * (Vector2.One - clipWeight)) * bg * local;
        float widthScale = surfaceWidth / gameWidth, heightScale = surfaceHeight / 240f;
        float left = Math.Min(X1, X2) - position.X / axisScale.X * layer.WindowDelta.X + gameWidth / 2 / layerScale.X;
        if (!IsMask) left -= gameWidth / 2 / local.X;
        float top = Math.Min(Y1, Y2) - position.Y / view.Zoom / axisScale.Y * layer.WindowDelta.Y;
        float ground = view.Ground * stageScale, shake = view.ShakeY * stageScale;
        top += (ground - shake) / layerScale.Y - ground / stageScale / axisScale.Y;
        top -= view.Top * stageScale / layerScale.Y;
        top -= view.ZoomAnchor * stageScale / layerScale.Y * weight.Y;
        return Clip(left * (widthScale * clipScale.X), top * (heightScale * clipScale.Y) - shake,
            widthScale, heightScale, clipScale, surfaceWidth, surfaceHeight);
    }

    private ScreenpackBackgroundClip Clip(float rawX, float rawY, float widthScale, float heightScale,
        Vector2 scale, int surfaceWidth, int surfaceHeight)
    {
        int edge = IsMask ? 0 : 1;
        int width = Math.Max(0, unchecked(Math.Max(X1, X2) - Math.Min(X1, X2) + edge));
        int height = Math.Max(0, unchecked(Math.Max(Y1, Y2) - Math.Min(Y1, Y2) + edge));
        var (x, spanX) = ClipAxis(rawX, width * widthScale * scale.X, surfaceWidth);
        var (y, spanY) = ClipAxis(rawY, height * heightScale * scale.Y, surfaceHeight);
        return new(x, y, spanX, spanY);
    }

    private static (int Start, int Width) ClipAxis(float start, float size, int surfaceSize)
    {
        float origin = MathF.Floor(start);
        float end = origin + MathF.Floor(start + size - origin);
        int visibleStart = (int)Math.Clamp((double)origin, 0, surfaceSize);
        int visibleEnd = (int)Math.Clamp((double)end, 0, surfaceSize);
        return (visibleStart, Math.Max(0, visibleEnd - visibleStart));
    }
}

/// <summary>One sprite background layer. Start and velocity use the motif's local coordinate units.</summary>
public sealed record ScreenpackBackgroundLayer(int Group, int Number, int Layer, int SourceLine,
    Vector2 Start, Vector2 Velocity, Vector2 Delta, Vector2 Scale,
    int TileX, int TileY, int TileSpacingX, int TileSpacingY, bool Mask,
    ScreenpackBackgroundBlend Blend, int SourceAlpha, int DestinationAlpha)
{
    public int Id { get; init; }
    public ScreenpackBackgroundWindow? Window { get; init; }
    public ScreenpackBackgroundWindow? MaskWindow { get; init; }
    public ScreenpackBackgroundWindow? ClipWindow => MaskWindow ?? Window;
    public Vector2 WindowDelta { get; init; }
    public bool RoundPosition { get; init; }
    public bool HighResolution { get; init; }
    public Vector2 StageAxisScale { get; init; } = Vector2.One;
    public int? ActionNumber { get; init; }
    public ScreenpackBackgroundSine HorizontalSine { get; init; }
    public ScreenpackBackgroundSine VerticalSine { get; init; }
    public StageParallax? Parallax { get; init; }

    /// <summary>Vertical percentage denominator for the current stage view, before output scaling.</summary>
    public float ParallaxVerticalScale(MatchStage? stage, float cameraY, float zoom, float deltaY)
    {
        if (Parallax is not { } plane) return 100;
        if (plane.VerticalDelta == 0) return plane.VerticalScale;
        // stage.go: legacy roundpos floors the camera before yscaledelta.
        float y = RoundPosition ? MathF.Floor(cameraY) : cameraY;
        float reference = stage is not null && stage.VerticalCamera.BoundHigh > 0
            ? stage.VerticalCamera.BoundHigh * deltaY * (HighResolution ? .5f : 1f) / zoom / stage.YScale
            : 0;
        float scale = plane.VerticalScale + plane.VerticalDelta * (y - reference);
        return plane.VerticalScale * scale < 0 ? -scale : scale;
    }

    // Stage-file metadata, not a match/replay property. Unlike zoomdelta, an
    // omitted second zoomscaledelta does not inherit the first component.
    internal (Vector2 Scroll, Vector2 Zoom)? SpriteScaleDeltas { get; init; }

    /// <summary>Scale of a normal stage sprite before the layer and canvas zoom.</summary>
    public Vector2 StageSpriteScale(Vector2 position, float drawZoom, Vector2 scrollDelta, bool autoZoom)
    {
        if (SpriteScaleDeltas is not { } d || !(drawZoom > 0) || !float.IsFinite(drawZoom)) return Scale;
        // stage.go:579-595,610,622-623. Round the unscaled position here; the
        // separate scroll projection rounds after dividing by the view zoom.
        if (RoundPosition) position = new(MathF.Floor(position.X), MathF.Floor(position.Y));
        float x = Scale.X + d.Scroll.X * position.X * scrollDelta.X;
        float y = Scale.Y + d.Scroll.Y * position.Y * scrollDelta.Y / drawZoom;
        var weights = ZoomDelta ?? (autoZoom ? Vector2.Max(Vector2.Zero, scrollDelta) : Vector2.One);
        x *= Ratio(d.Zoom.X, weights.X);
        y *= Ratio(d.Zoom.Y, weights.Y);
        return float.IsFinite(x) && float.IsFinite(y) ? new(x, y) : Scale;

        float Ratio(float weight, float inherited)
        {
            if (weight == float.MaxValue) return 1;
            float projected = drawZoom + (1 - drawZoom) * (1 - inherited);
            if (autoZoom && ZoomDelta is null) projected = Math.Max(0, projected);
            return projected == 0 ? 1 : (drawZoom + (1 - drawZoom) * (1 - weight)) / projected;
        }
    }

    public Vector2? ZoomDelta { get; init; }
    public int StageLayerIndex { get; init; } = -1;
}

/// <summary>Presentation of a background layer for one UI tick.</summary>
public readonly record struct ScreenpackBackgroundFrame(int Group, int Number, Vector2 Offset, Vector2 Scale,
    ScreenpackBackgroundBlend Blend, int SourceAlpha, int DestinationAlpha);

/// <summary>Plays an authored background action using a cursor owned by the layer.</summary>
public sealed class ScreenpackBackgroundAnimation
{
    private readonly AirAction action;
    private readonly AirCursor cursor;
    private readonly ScreenpackBackgroundLayer layer;

    public ScreenpackBackgroundFrame? Current { get; private set; }

    internal ScreenpackBackgroundAnimation(AirAction action, ScreenpackBackgroundLayer layer)
    {
        this.action = action;
        this.layer = layer;
        cursor = action.CreateCursor();
        Advance();
    }

    public void Advance()
    {
        cursor.Advance();
        var sample = cursor.Presented;
        if (sample.Element is not { } element || element.Duration == 0 || element.Group == -1 || element.Number == -1)
        {
            Current = null;
            return;
        }

        var offset = new Vector2(element.OffsetX, element.OffsetY);
        var scale = element.Display.Scale;
        float source = element.Display.SourceAlpha, destination = element.Display.DestinationAlpha;
        int nextIndex = sample.ElementIndex + 1;
        var next = action.Elements[nextIndex < action.Elements.Count ? nextIndex : action.LoopStart];
        if (element.Duration > 0 && sample.ElementTime > 0)
        {
            float ratio = (float)sample.ElementTime / element.Duration;
            if (next.InterpolateInto.HasFlag(AirInterpolation.Offset))
                offset += (new Vector2(next.OffsetX, next.OffsetY) - offset) * ratio;
            if (next.InterpolateInto.HasFlag(AirInterpolation.Scale))
                scale += (next.Display.Scale - scale) * ratio;
            if (next.InterpolateInto.HasFlag(AirInterpolation.Blend) && element.Display.Blend != AirBlend.Opaque)
            {
                source += (next.Display.SourceAlpha - source) * ratio;
                destination += (next.Display.DestinationAlpha - destination) * ratio;
            }
        }
        var flip = new Vector2(element.FlipX ? -1 : 1, element.FlipY ? -1 : 1);
        var blend = layer.Blend == ScreenpackBackgroundBlend.Default ? element.Display.Blend switch
        {
            AirBlend.Add => ScreenpackBackgroundBlend.Add,
            AirBlend.Subtract => ScreenpackBackgroundBlend.Subtract,
            AirBlend.SubtractAdd => ScreenpackBackgroundBlend.SubtractAdd,
            _ => ScreenpackBackgroundBlend.Default,
        } : layer.Blend;
        int src = layer.Blend == ScreenpackBackgroundBlend.Default ? (int)source : layer.SourceAlpha;
        int dst = layer.Blend == ScreenpackBackgroundBlend.Default ? (int)destination : layer.DestinationAlpha;
        if (src + dst == 256) dst = 255 - src;
        Current = new(unchecked((ushort)element.Group), unchecked((ushort)element.Number), offset * flip, scale * flip,
            blend, Math.Clamp(src, 0, 255), Math.Clamp(dst, 0, 255));
    }
}

/// <summary>A named 2D background in a Screenpack DEF, with layers in rendering order.</summary>
public sealed record ScreenpackBackground(string Name, int LocalWidth, int LocalHeight, string SpriteReference,
    ScreenpackBackgroundColor? ClearColor, byte ClearAlphaSource, byte ClearAlphaDestination, int ClearLayer,
    IReadOnlyList<ScreenpackBackgroundLayer> Layers, IReadOnlyList<string> Unsupported)
{
    /// <summary>The [Files] sprite archive used if a page has no working override.</summary>
    public string FallbackSpriteReference { get; init; } = "";
    public bool ResetBetweenRounds { get; init; }
    public IReadOnlyList<StageBackgroundVideo> StageVideos { get; init; } = [];
    internal int StartLayer { get; init; }
    private AirActionTable? Actions { get; init; }
    private IReadOnlyList<StoryboardBackgroundControl> StoryboardControls { get; init; } = [];

    public ScreenpackBackgroundAnimation? CreateAnimation(ScreenpackBackgroundLayer layer) =>
        layer.ActionNumber is { } action && Actions?.Find(action) is { } frames ? new(frames, layer) : null;

    public StoryboardBackgroundPlayback StartStoryboardLayer(int id) =>
        new(StoryboardControls.Where(control => control.Affects(id)).ToArray());

    public static ScreenpackBackground Load(DesktopStartupPlan startup, string name)
    {
        ArgumentNullException.ThrowIfNull(startup);
        return Read(DesktopMotifFile.Read(startup.ContentRoot, startup.MotifPath), name,
            startup.Language, startup.MotifPath);
    }

    public static ScreenpackBackground Parse(string definition, string name, string language = "en",
        string source = "<screenpack>") => Read(Encoding.UTF8.GetBytes(definition), name, language, source);

    /// <summary>Loads the match's [BGdef], resolving its archive next to the stage DEF.</summary>
    public static ScreenpackBackground? LoadStage(string root, string stagePath) => LoadStage(root, stagePath, "");

    public static ScreenpackBackground LoadStage(string root, string stagePath, string language)
    {
        var background = Read(DesktopMotifFile.Read(root, stagePath), "bg", language, stagePath, stage: true, stageContentRoot: root);
        if (background.SpriteReference.Length == 0) return background;
        string path = ScreenpackAssets.ResolveBeside(root, stagePath, background.SpriteReference)
            ?? throw new FileNotFoundException($"{stagePath}: stage sprite archive '{background.SpriteReference}' was not found.");
        return background with { SpriteReference = path };
    }

    internal static ScreenpackBackground ReadStoryboard(byte[] bytes, string name, string source) =>
        Read(bytes, name, "", source, storyboard: true);

    private static ScreenpackBackground Read(byte[] bytes, string name, string language, string source,
        bool stage = false, bool storyboard = false, string? stageContentRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim().ToLowerInvariant();
        if (!storyboard && name.EndsWith("def", StringComparison.Ordinal)) name = name[..^3];
        string def = name + "def";
        language = language.Trim().ToLowerInvariant();
        if (language.Length > 2) language = language[..2];

        // The BG sections are an ordered list. Keeping each occurrence distinct also
        // preserves repeated headings and first-wins fields within an occurrence.
        var sections = CharacterIni.Read(source, bytes);
        var info = Section(sections, stage ? "stageinfo" : "info");
        var metadata = Section(sections, def);
        var localized = storyboard ? null : Section(sections, language + "." + def);
        if (stage)
        {
            // The original chooses the whole localized StageInfo/BGDef group.
            info = Section(sections, language + ".stageinfo") ?? info;
            metadata = localized ?? metadata;
            localized = null;
        }
        var files = Section(sections, "files");
        var localizedFiles = Section(sections, language + ".files");
        var localcoord = Integers(info?.Get("localcoord"), [320, 240]);
        if (storyboard)
        {
            if (localcoord[0] <= 0) localcoord[0] = 320;
            if (localcoord[1] <= 0) localcoord[1] = 240;
        }
        else if (localcoord[0] <= 0 || localcoord[1] <= 0)
            throw new InvalidDataException($"{source}:{info?.Get("localcoord")?.Line}: invalid [Info] localcoord for {name}.");

        var fallbackSprite = FileReference(localizedFiles?.Get("spr") ?? files?.Get("spr"));
        var sprite = FileReference(Field("spr"));
        if (sprite.Length == 0)
            sprite = fallbackSprite;
        bool debugStage = stage && Integers(Field("debugbg"), [0])[0] != 0;
        // Stage fills use RGB low bytes and are opaque; Screenpack effects use
        // clamped colors, a transparency sentinel, and authored blending.
        var clear = stage
            ? debugStage ? new[] { 255, 0, 255 } : Integers(Field("bgclearcolor"), [0, 0, 0])
            : Integers(Field("bgclearcolor"), [-1, 0, 0], stopAtSpace: false);
        var alpha = stage ? new[] { 255, 0 } : Integers(Field("bgclearalpha"), [255, 0], stopAtSpace: false);
        int clearLayer = stage ? 0 : Integers(Field("bgclearlayerno"), [0])[0];
        var startLayerField = metadata?.Get("startlayer");
        if (startLayerField is null || startLayerField.Text.Length == 0)
            startLayerField = localized?.Get("startlayer");
        int startLayer = Integers(startLayerField, [!storyboard && name == "victorybg" && metadata is not null ? 1 : 0])[0];
        ScreenpackBackgroundColor? color = stage
            ? new((byte)(clear[0] & 255), (byte)(clear[1] & 255), (byte)(clear[2] & 255))
            : clear[0] < 0 ? null : new(Color(clear[0]), Color(clear[1]), Color(clear[2]));
        var unsupported = new List<string>();
        var layers = new List<ScreenpackBackgroundLayer>();
        var stageVideos = new List<StageBackgroundVideo>();
        var storyboardControls = new List<StoryboardBackgroundControl>();
        int[] storyboardTargets = [];
        int storyboardLoop = -1;
        AirActionTable? actions = null;
        var stageLayers = stage ? ReadStageLayers(sections) : null;
        bool hires = stage && Integers(info?.Get("hires"), [0])[0] != 0;
        float AxisScale(string key) => info?.Get(key) is { Text.Length: > 0 } field
            ? FighterStateProgram.ReadFloat(field.Text) * (hires ? 2 : 1) : 1;
        var stageAxes = stage ? new Vector2(AxisScale("xscale"), AxisScale("yscale")) : Vector2.One;
        bool unitStage = stage && !hires && stageAxes == Vector2.One;
        bool roundPosition = false;
        if (stage)
        {
            var version = Section(sections, language + ".info") ?? Section(sections, "info");
            var mugen = CharacterIni.ReadMugenVersion(version?.Get("mugenversion")?.Text);
            var ikemen = CharacterIni.ReadIkemenVersion(version?.Get("ikemenversion")?.Text);
            bool old = version is not null && ikemen.Major == 0 && ikemen.Minor == 0 && mugen.Major != 1;
            roundPosition = Integers(metadata?.Get("roundpos"), [old ? 1 : 0])[0] != 0;
        }
        int stageLayerIndex = 0;
        foreach (var section in sections)
        {
            string sectionName = section.Name.TrimEnd();
            if (IsLayerSection(section, name))
            {
                // Storyboard videos have their own decoder but share this named background's draw order.
                bool video = section.Get("type")?.Text is { Length: > 0 } type && type[0] is 'v' or 'V';
                if (storyboard && video) continue;
                int index = stage ? stageLayerIndex++ : -1;
                var layer = ReadLayer(section, startLayer, unsupported, FindAction, stage, unitStage, strictAction: storyboard);
                if (storyboard && layer?.Blend == ScreenpackBackgroundBlend.SubtractAdd)
                    AddNotice(section.Get("trans"), "subtract-add blending", unsupported, source);
                if (layer is null) continue;
                layer = layer with { StageLayerIndex = index };
                if (stageLayers is not null)
                {
                    var authored = stageLayers[index];
                    layer = layer with { Layer = authored.LayerNumber, Start = authored.Start, Velocity = authored.InitialVelocity,
                        Delta = authored.Delta, TileX = authored.TileX, TileY = authored.TileY,
                        HighResolution = hires, StageAxisScale = stageAxes,
                        RoundPosition = Integers(section.Get("roundpos"), [roundPosition ? 1 : 0])[0] != 0 };
                }
                if (video && stageContentRoot is { } root)
                {
                    if (StoryboardVideoLayer.ReadSection(root, source, section, startLayer) is { } media)
                        stageVideos.Add(new(layer, media));
                    else
                        unsupported.Add($"{source}:{layer.SourceLine}: stage video could not be resolved.");
                }
                else layers.Add(layer);
            }
            else if (storyboard && IsLayerSection(section, name + "ctrldef"))
            {
                storyboardTargets = ReadControllerIds(section.Get("ctrlid")?.Text ?? "");
                if (storyboardTargets.Length == 0) storyboardTargets = [-1];
                storyboardLoop = Integers(section.Get("looptime"), [-1])[0];
            }
            else if (storyboard && IsLayerSection(section, name + "ctrl"))
            {
                var action = ReadVisibilityAction(section);
                if (action is not { } gate)
                {
                    AddNotice(section.Get("type"), $"[{sectionName}] background controller", unsupported, source);
                    continue;
                }
                int[] targets = ReadControllerIds(section.Get("ctrlid")?.Text ?? "");
                var field = section.Get("time");
                int start = Integers(field, [0])[0];
                int[] time = Integers(field, [start, start, storyboardLoop]);
                storyboardControls.Add(new(gate, time[0], time[1], time[2],
                    Integers(section.Get("value"), [0])[0] != 0, targets.Length == 0 ? storyboardTargets : targets));
            }
            else if (sectionName == name + "ctrldef" || sectionName == name + "ctrl")
            {
                if (stage && (sectionName == "bgctrldef" || ReadStageAction(section).HasValue))
                {
                    // A stage made entirely of normal sprites can still select an
                    // AIR action at runtime. The presenter needs that same table.
                    if (sectionName == "bgctrl" && ReadStageAction(section) == StageBackgroundAction.Animation)
                        actions ??= AirActionTable.Read(source, bytes);
                    continue;
                }
                AddNotice(section.Values.Values.FirstOrDefault(), $"[{sectionName}] background controllers", unsupported, source);
            }
        }

        return new(name, localcoord[0], localcoord[1], sprite, color, Color(alpha[0]), Color(alpha[1]), clearLayer,
            Array.AsReadOnly(layers.OrderBy(layer => layer.Layer).ToArray()), unsupported.AsReadOnly())
            {
                FallbackSpriteReference = fallbackSprite, Actions = actions, StartLayer = startLayer,
                ResetBetweenRounds = stage && Integers(info?.Get("resetbg"), [1])[0] != 0,
                StageVideos = stageVideos.AsReadOnly(),
                StoryboardControls = storyboardControls.AsReadOnly(),
            };

        IniValue? Field(string key) => localized?.Get(key) ?? metadata?.Get(key);
        AirAction? FindAction(int number) => (actions ??= AirActionTable.Read(source, bytes)).Find(number);
    }

    internal static bool IsLayerSection(CharacterSection section, string name)
    {
        int suffix = section.Name.IndexOfAny([' ', '\t']);
        return (suffix < 0 ? section.Name : section.Name[..suffix]) == name;
    }

    internal static StageBackgroundLayer[] ReadStageLayers(IEnumerable<CharacterSection> sections, bool hires = false)
    {
        var layers = new List<StageBackgroundLayer>();
        Vector2 linkedDelta = Vector2.One;
        Vector2 linkedVelocity = Vector2.Zero;
        Vector2 linkedStart = Vector2.Zero;
        int link = 0;
        foreach (var section in sections)
        {
            if (!IsLayerSection(section, "bg")) continue;
            string type = section.Get("type")?.Text ?? "";
            char kind = type.Length == 0 ? '\0' : char.ToLowerInvariant(type[0]);
            if (kind is not ('n' or 'a' or 'p' or 'd' or 'v'))
            {
                linkedDelta = Vector2.One;
                linkedVelocity = Vector2.Zero;
                linkedStart = Vector2.Zero;
                link = layers.Count;
                layers.Add(new(0, false, -1, linkedDelta));
                continue;
            }
            int id = Integers(section.Get("id"), [0])[0];
            bool linked = Integers(section.Get("positionlink"), [0])[0] != 0;
            var delta = linked ? linkedDelta : Vector(section.Get("delta"), Vector2.One);
            var velocity = Vector(section.Get("velocity"), linked ? linkedVelocity : Vector2.Zero);
            var start = Vector(section.Get("start"), Vector2.Zero);
            // Stage.load accumulates each linked start against the last independent layer once.
            // Later script edits to that layer do not move the linked start with it.
            if (linked && layers.Count > 0) start += linkedStart;
            else (link, linkedStart) = (layers.Count, start);
            if (!linked) (linkedDelta, linkedVelocity) = (delta, velocity);
            var action = section.Get("actionno");
            bool usesAction = kind is not ('d' or 'v') && action is { Text.Length: > 0 } &&
                (kind != 'n' || section.Get("spriteno") is not { Text.Length: > 0 });
            int number = usesAction ? CharacterIni.ReadInteger(action!.Text) : -1;
            int[] tile = Integers(section.Get("tile"), [0, 0]);
            if (tile[0] < 0) tile[0] = int.MaxValue;
            if (kind == 'p') tile[1] = 0;
            else if (usesAction || kind is 'd' or 'v' || section.Get("spriteno") is not { Text.Length: > 0 })
            {
                int[] spacing = Integers(section.Get("tilespacing"), [0, 0], stopAtSpace: false);
                if (spacing[0] == 0) tile[0] = 0;
                if (spacing[1] == 0) tile[1] = 0;
            }
            layers.Add(new(id, kind == 'a' || kind == 'n' && usesAction, number, delta, IsVideo: kind == 'v')
            {
                LayerNumber = Integers(section.Get("layerno"), [0])[0],
                TileX = tile[0], TileY = tile[1],
                Start = start,
                InitialVelocity = velocity, Velocity = velocity,
                HorizontalSine = ReadSine(section.Get("sin.x")), VerticalSine = ReadSine(section.Get("sin.y")),
                SineParent = linked && layers.Count > 0 ? link : -1,
                LinkScale = hires ? .5f : 1f,
            });
        }
        return layers.ToArray();
    }

    private static BackgroundVisibilityAction? ReadVisibilityAction(CharacterSection section) =>
        section.Get("type")?.Text.ToLowerInvariant() switch
        {
            "visible" => BackgroundVisibilityAction.Visible,
            "enable" => BackgroundVisibilityAction.Enable,
            _ => null,
        };

    private static StageBackgroundAction? ReadStageAction(CharacterSection section) =>
        section.Get("type")?.Text.ToLowerInvariant() switch
        {
            "null" => StageBackgroundAction.Null,
            "anim" => StageBackgroundAction.Animation,
            "palfx" => StageBackgroundAction.Palette,
            "remappal" => StageBackgroundAction.Remap,
            "visible" => StageBackgroundAction.Visible,
            "enable" => StageBackgroundAction.Enable,
            "sinx" => StageBackgroundAction.SinX,
            "siny" => StageBackgroundAction.SinY,
            "posset" => StageBackgroundAction.PositionSet,
            "posadd" => StageBackgroundAction.PositionAdd,
            "velset" => StageBackgroundAction.VelocitySet,
            "veladd" => StageBackgroundAction.VelocityAdd,
            _ => null,
        };

    internal static StageBackgroundControl[] ReadStageControls(IEnumerable<CharacterSection> sections,
        IReadOnlyList<StageBackgroundLayer> layers)
    {
        var controls = new List<StageBackgroundControl>();
        int[] inheritedLayers = [];
        int inheritedLoop = -1;
        foreach (var section in sections)
        {
            string name = section.Name.TrimEnd();
            if (name == "bgctrldef")
            {
                inheritedLayers = ResolveTargets(ReadControllerIds(section.Get("ctrlid")?.Text ?? ""), layers);
                inheritedLoop = Integers(section.Get("looptime"), [-1])[0];
            }
            else if (name == "bgctrl" && ReadStageAction(section) is { } action)
            {
                int[] ids = ReadControllerIds(section.Get("ctrlid")?.Text ?? "");
                int[] targets = ids.Length > 0 ? ResolveTargets(ids, layers) : inheritedLayers;
                var field = section.Get("time");
                int start = Integers(field, [0])[0];
                int[] time = Integers(field, [start, start, inheritedLoop]);
                var value = section.Get("value");
                int[] v = Integers(value, [0, 0, 0]);
                // SinX/Y read the first component twice. The float is the radius;
                // the truncated integer independently gates the loop period.
                bool sine = action is StageBackgroundAction.SinX or StageBackgroundAction.SinY;
                controls.Add(new(action, Integers(section.Get("sctrlid"), [0])[0], time[0], time[1], time[2],
                    v[0], targets, Vector(sine ? value : section.Get("x"), new(float.NaN)).X,
                    Vector(section.Get("y"), new(float.NaN)).X)
                {
                    Period = v[1], Offset = v[2], PositionLink = Integers(section.Get("positionlink"), [0])[0] != 0,
                    Palette = action == StageBackgroundAction.Palette ? ReadStagePalette(section) : default,
                    Source = action == StageBackgroundAction.Remap ? PaletteKey(section.Get("source")) : default,
                    Destination = action == StageBackgroundAction.Remap ? PaletteKey(section.Get("dest")) : default,
                });
            }
        }
        return controls.ToArray();

        static (int Group, int Number) PaletteKey(IniValue? field)
        {
            int[] pair = Integers(field, [-1, 0]);
            return (pair[0], pair[1]);
        }

        static int[] ResolveTargets(int[] ids, IReadOnlyList<StageBackgroundLayer> layers)
        {
            if (ids.Length == 0 || ids is [-1])
                return Enumerable.Range(0, layers.Count).ToArray();
            var targets = ids.Where(id => id >= 0).ToHashSet();
            return Enumerable.Range(0, layers.Count).Where(index => targets.Contains(layers[index].Id)).ToArray();
        }

    }

    private static CharacterPalFxDefinition ReadStagePalette(CharacterSection section)
    {
        int[] add = Integers(section.Get("add"), [0, 0, 0]);
        int[] mul = Integers(section.Get("mul"), [256, 256, 256]);
        return new(-1, Vector(section.Get("color"), new(256, 0)).X / 256,
            Vector(section.Get("hue"), Vector2.Zero).X / 512, new(add[0], add[1], add[2]), new(mul[0], mul[1], mul[2]),
            Rgb("sinadd"), Rgb("sinmul"), Scalar("sincolor"), Scalar("sinhue"),
            Integers(section.Get("invertall"), [0])[0] != 0)
        { InvertBlend = Integers(section.Get("invertblend"), [0])[0] };

        PaletteEffectRgbWave Rgb(string key)
        {
            int[] v = Integers(section.Get(key), [0, 0, 0, 0]);
            if (v[3] < 0)
                for (int i = 0; i < 4; i++) v[i] = unchecked(-v[i]);
            return new(new(v[0], v[1], v[2]), Math.Max(0, v[3]));
        }

        PaletteEffectScalarWave Scalar(string key)
        {
            // stage.go negates the scalar amplitude only. Its negative cycle
            // is inactive in image.go, unlike a negative authored RGB period.
            int[] v = Integers(section.Get(key), [0, 0]);
            return new(v[1] < 0 ? unchecked(-v[0]) : v[0], Math.Max(0, v[1]));
        }
    }

    internal static StageModelControl[] ReadStageModelControls(IEnumerable<CharacterSection> sections)
    {
        var controls = new List<StageModelControl>();
        int inheritedLoop = -1;
        foreach (var section in sections)
        {
            switch (section.Name.TrimEnd())
            {
                case "bgctrldef":
                    inheritedLoop = Integers(section.Get("looptime"), [-1])[0];
                    break;
                case "bgctrl3d":
                    // A 3D controller does not inherit the 2D BGCtrlDef sprite targets.
                    int[] modelIds = ReadControllerIds(section.Get("ctrlid")?.Text ?? "");
                    if (modelIds.Length == 0 || modelIds is [-1]) break;
                    var field = section.Get("time");
                    int start = Integers(field, [0])[0];
                    int[] time = Integers(field, [start, start, inheritedLoop]);
                    var action = section.Get("type")?.Text.ToLowerInvariant() switch
                    {
                        "visible" => StageModelControlAction.Visible,
                        "anim" => StageModelControlAction.Animation,
                        _ => StageModelControlAction.None,
                    };
                    controls.Add(new(action, time[0], time[1], time[2],
                        Integers(section.Get("value"), [0])[0], modelIds.Distinct().ToArray(),
                        Integers(section.Get("sctrlid"), [0])[0]));
                    break;
            }
        }
        return controls.ToArray();
    }

    private static int[] ReadControllerIds(string text)
    {
        var ids = new List<int>();
        foreach (string part in text.Split(','))
        {
            string value = part.TrimStart();
            if (value.Length > 0) ids.Add(CharacterIni.ReadInteger(value));
            if (value.Any(char.IsWhiteSpace)) break;
        }
        return ids.ToArray();
    }

    private static ScreenpackBackgroundLayer? ReadLayer(CharacterSection section, int startLayer, List<string> unsupported,
        Func<int, AirAction?> findAction, bool stage, bool unitStage, bool strictAction)
    {
        var type = section.Get("type");
        if (type is null || type.Text.Length == 0) return null;
        char kind = char.ToLowerInvariant(type.Text[0]);
        if (kind == 'd') return null; // Dummy layers have no sprite.
        bool parallax = stage && kind == 'p';
        bool video = stage && kind == 'v';
        if (!parallax && !video && kind is not ('n' or 'a'))
        {
            AddNotice(type, $"background type '{type.Text}'", unsupported);
            return null;
        }
        var sprite = section.Get("spriteno");
        var actionField = section.Get("actionno");
        int? actionNumber = null;
        AirAction? action = null;
        if (!video && (kind == 'a' || sprite is not { Text.Length: > 0 }) && actionField is { Text.Length: > 0 })
        {
            actionNumber = CharacterIni.ReadInteger(actionField.Text);
            action = findAction(actionNumber.Value);
            if (action is null)
            {
                string message = $"{actionField.Source}:{actionField.Line}: background action {actionNumber} was not found.";
                if (strictAction) throw new InvalidDataException(message);
                unsupported.Add(message);
                return null;
            }
            var angle = action.Elements.FirstOrDefault(element => element.Display.Angle != 0);
            if (angle is not null)
                AddNotice(null, $"AIR background rotation in action {actionNumber}", unsupported, angle.Source, angle.SourceLine);
        }
        else if (!video && sprite is not { Text.Length: > 0 }) return null;

        var id = actionNumber.HasValue ? new[] { -1, -1 } : Integers(sprite, [0, 0]);
        if (!actionNumber.HasValue && (id[0] < 0 || id[1] < 0)) return null;
        var tile = Integers(section.Get("tile"), [0, 0]);
        var spacing = Integers(section.Get("tilespacing"), [0, 0], stopAtSpace: false);
        int layer = unchecked(Integers(section.Get("layerno"), [0])[0] + startLayer);
        var (blend, sourceAlpha, destinationAlpha) = ReadBlend(section.Get("trans"));
        if (blend == ScreenpackBackgroundBlend.Default && action?.Elements.FirstOrDefault(
            element => element.Display.Blend == AirBlend.SubtractAdd) is { } subtractAdd)
            AddNotice(null, $"AIR subtract-add blending in background action {actionNumber}", unsupported,
                subtractAdd.Source, subtractAdd.SourceLine);
        if (blend is ScreenpackBackgroundBlend.Add or ScreenpackBackgroundBlend.Subtract)
        {
            int[] alpha = Integers(section.Get("alpha"), [sourceAlpha, destinationAlpha]);
            sourceAlpha = Color(alpha[0]);
            destinationAlpha = Color(alpha[1]);
        }
        bool mask = actionNumber.HasValue || blend != ScreenpackBackgroundBlend.Default
            || Integers(section.Get("mask"), [0])[0] != 0;
        bool linked = Integers(section.Get("positionlink"), [0])[0] != 0;
        if (linked && !stage) AddNotice(section.Get("positionlink"), "linked background positions", unsupported);
        (Vector2 Scroll, Vector2 Zoom)? spriteScale = null;
        if (unitStage && kind == 'n' && actionNumber is null &&
            (section.Get("scaledelta") is { Text.Length: > 0 } || section.Get("zoomscaledelta") is { Text.Length: > 0 }))
        {
            var scroll = Vector(section.Get("scaledelta"), Vector2.Zero);
            var zoom = Vector(section.Get("zoomscaledelta"), new(float.MaxValue));
            if (float.IsFinite(scroll.X) && float.IsFinite(scroll.Y) && float.IsFinite(zoom.X) && float.IsFinite(zoom.Y))
                spriteScale = (scroll, zoom);
        }
        foreach (string key in new[] { "scaledelta", "xshear",
                     "angle", "xangle", "yangle", "zoomscaledelta", "xbottomzoomdelta" })
        {
            if (spriteScale.HasValue && key is "scaledelta" or "zoomscaledelta") continue;
            if (section.Get(key) is { Text.Length: > 0 } property)
                AddNotice(property, $"background property '{key}'", unsupported);
        }
        if (section.Get("projection") is { Text.Length: > 0 } projection
            && !projection.Text.Equals("orthographic", StringComparison.OrdinalIgnoreCase))
            AddNotice(projection, $"background projection '{projection.Text}'", unsupported);

        if (actionNumber.HasValue)
        {
            if (spacing[0] == 0) tile[0] = 0;
            if (spacing[1] == 0) tile[1] = 0;
        }
        var window = ReadWindow(section.Get("window"));
        var maskWindow = ReadWindow(section.Get("maskwindow"), window, mask: true);
        return new(id[0], id[1], layer, video ? type.Line : actionNumber.HasValue ? actionField!.Line : sprite!.Line,
            Vector(section.Get("start"), Vector2.Zero),
            Vector(section.Get("velocity"), Vector2.Zero),
            linked ? Vector2.One : Vector(section.Get("delta"), Vector2.One),
            Vector(section.Get("scalestart"), Vector2.One),
            tile[0] < 0 ? int.MaxValue : tile[0], tile[1], spacing[0], spacing[1],
            mask, blend, sourceAlpha, destinationAlpha)
        {
            Id = Integers(section.Get("id"), [0])[0],
            Window = maskWindow.HasValue ? null : window,
            MaskWindow = maskWindow,
            WindowDelta = Vector(section.Get("windowdelta"), Vector2.Zero),
            ActionNumber = actionNumber,
            SpriteScaleDeltas = spriteScale,
            ZoomDelta = stage ? ReadZoomDelta(section.Get("zoomdelta")) : null,
            Parallax = parallax ? ReadStageParallax(section) : null,
            HorizontalSine = ReadSine(section.Get("sin.x")),
            VerticalSine = ReadSine(section.Get("sin.y")),
        };
    }

    private static StageParallax ReadStageParallax(CharacterSection section)
    {
        // stage.go reads integer widths. A present, nonempty width shadows
        // xscale even when both components evaluate to zero.
        var field = section.Get("width");
        int[] width = Integers(field, [0, 0]);
        var raster = field is { Text.Length: > 0 } ? Vector2.One : Vector(section.Get("xscale"), Vector2.One);
        return new(raster, new(width[0], width[1]), Vector(section.Get("yscalestart"), new(100, 0)).X)
        {
            VerticalDelta = StageNumber.Float(section, "yscaledelta", 0),
        };
    }

    private static ScreenpackBackgroundSine ReadSine(IniValue? value)
    {
        int period = Integers(value, [0, 0])[1];
        if (period <= 0) return default;
        float[] fields = ApplyCsv(value, new float[3], FighterStateProgram.ReadFloat, stopAtSpace: true);
        int phaseTick = (int)(fields[2] * period / 360) % period;
        if (phaseTick < 0) phaseTick += period;
        return new(fields[0], period, phaseTick);
    }

    private static ScreenpackBackgroundWindow? ReadWindow(IniValue? value,
        ScreenpackBackgroundWindow? previous = null, bool mask = false)
    {
        if (!HasCorners(value)) return null;
        // readI32ForStageMinLength checks all components first, then uses the normal
        // whitespace-stop parser and preserves any remaining default coordinates.
        int[] corners = Integers(value, previous is { } window
            ? [window.X1, window.Y1, window.X2, window.Y2] : [-32768, -32768, 65535, 65535]);
        return new ScreenpackBackgroundWindow(corners[0], corners[1], corners[2], corners[3]) { IsMask = mask };
    }

    private static bool HasCorners(IniValue? value) =>
        value is not null && value.Text.Split(',').Count(part => !string.IsNullOrWhiteSpace(part)) >= 4;

    private static (ScreenpackBackgroundBlend Blend, int Source, int Destination) ReadBlend(IniValue? value) =>
        value?.Text.ToLowerInvariant() switch
        {
            null or "none" or "default" => (ScreenpackBackgroundBlend.Default, 255, 0),
            "add" => (ScreenpackBackgroundBlend.Add, 255, 255),
            "add1" => (ScreenpackBackgroundBlend.Add, 255, 128),
            "addalpha" => (ScreenpackBackgroundBlend.Add, 255, 0),
            "sub" => (ScreenpackBackgroundBlend.Subtract, 255, 255),
            "subadd" => (ScreenpackBackgroundBlend.SubtractAdd, 255, 255),
            _ => throw new InvalidDataException($"{value.Source}:{value.Line}: invalid background trans '{value.Text}'."),
        };

    private static CharacterSection? Section(List<CharacterSection> sections, string name) =>
        sections.FirstOrDefault(section => section.Name == name);

    private static string FileReference(IniValue? value) =>
        CharacterIni.Unquote(value?.Text ?? "", files: true).Replace('\\', '/');

    private static void AddNotice(IniValue? value, string description, List<string> notices, string? source = null, int line = 0) =>
        notices.Add($"{value?.Source ?? source ?? "<screenpack>"}:{value?.Line ?? line}: {description} is not implemented.");

    private static byte Color(int value) => (byte)Math.Clamp(value, 0, 255);

    private static int[] Integers(IniValue? field, int[] defaults, bool stopAtSpace = true) =>
        ApplyCsv(field, defaults, CharacterIni.ReadInteger, stopAtSpace);

    private static Vector2? ReadZoomDelta(IniValue? field)
    {
        if (field is not { Text.Length: > 0 }) return null;
        var delta = Vector(field, new(1, float.NaN));
        return float.IsNaN(delta.Y) ? new(delta.X) : delta;
    }

    private static Vector2 Vector(IniValue? field, Vector2 defaults)
    {
        float[] parsed = ApplyCsv(field, new[] { defaults.X, defaults.Y }, FighterStateProgram.ReadFloat, stopAtSpace: true);
        return new(parsed[0], parsed[1]);
    }

    private static T[] ApplyCsv<T>(IniValue? field, T[] defaults, Func<string, T> parse, bool stopAtSpace)
    {
        if (field is null) return defaults;
        var parts = field.Text.Split(',');
        for (int index = 0; index < Math.Min(parts.Length, defaults.Length); index++)
        {
            var value = parts[index].TrimStart();
            if (value.Length > 0) defaults[index] = parse(value);
            if (stopAtSpace && value.Any(char.IsWhiteSpace)) break;
        }
        return defaults;
    }
}
