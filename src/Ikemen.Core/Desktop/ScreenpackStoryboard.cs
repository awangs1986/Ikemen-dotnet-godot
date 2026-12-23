// Ikemen GO v1.0.0 storyboard.go: loadStoryboard, reset, step and draw.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public readonly record struct StoryboardColor(byte Red, byte Green, byte Blue);

/// <summary>Storyboard actor artwork, visibility, and movement in the authored local coordinates.</summary>
public sealed record StoryboardLayer(int Start, int End, ScreenpackSelectSpriteStyle Art)
{
    public StoryboardTextLayer? Text { get; init; }
    public Vector2 Velocity { get; init; }
    public Vector2 Acceleration { get; init; }
    public Vector2 Friction { get; init; } = Vector2.One;
    public bool IsVisibleAt(int tick) => tick >= Start && (End <= 0 || tick < End);
}

public sealed record StoryboardTextLayer(string Content, ScreenpackTextStyle Style, int Delay,
    Vector2 Velocity, Vector2 Acceleration, Vector2 Friction);
public sealed record StoryboardScene(int Duration, int? Jump, StoryboardColor Clear, ScreenpackTitleFades Fades,
    IReadOnlyList<StoryboardLayer> Layers, BackgroundMusicTrack? Music)
{
    public bool ClearEnabled { get; init; } = true;
    public byte ClearSourceAlpha { get; init; } = 255;
    public byte ClearDestinationAlpha { get; init; }
    public int ClearLayer { get; init; }
    public ScreenpackBackground? Background { get; init; }
    public string? BackgroundError { get; init; }
    public IReadOnlyList<StoryboardVideoLayer> Videos { get; init; } = [];
    internal BackgroundMusic? MusicCandidates { get; init; }
    internal IReadOnlyDictionary<int, StoryboardSound[]> SoundCues { get; init; } =
        System.Collections.ObjectModel.ReadOnlyDictionary<int, StoryboardSound[]>.Empty;
}

/// <summary>A one-shot SND cue due on the current storyboard tick.</summary>
public readonly record struct StoryboardSound(SoundEntry Sample, float Gain, int StartSample);

/// <summary>The authored image layers, timings and inputs for a character's two-dimensional storyboard.</summary>
public sealed record ScreenpackStoryboard(Vector2 LocalSize, IndexedSpriteArchive? Sprites, AirActionTable Actions,
    IReadOnlyList<StoryboardScene> Scenes, int StartScene, string SkipKeys, string CancelKeys, bool CanCancel,
    bool CanSkip, bool StopMusic)
{
    public IReadOnlyList<string> SoundWarnings { get; init; } = [];
    public string? SpriteWarning { get; init; }
    public bool WaitForLoading { get; init; }

    public static IEnumerable<string> OpeningPaths(DesktopStartupPlan startup)
    {
        if (OpeningPath(startup, "logo.storyboard") is { } logo) yield return logo;
        if (TitleIntroPath(startup) is { } intro) yield return intro;
    }

    /// <summary>Resolves the title intro for startup and the idle demo cycle.</summary>
    public static string? TitleIntroPath(DesktopStartupPlan startup) => OpeningPath(startup, "intro.storyboard");

    public static IEnumerable<string> ClosingPaths(DesktopStartupPlan startup, bool cleared, bool showGameOver)
    {
        if (cleared && MotifStoryboard(startup, "End Credits") is { } credits) yield return credits;
        if ((cleared || showGameOver) && MotifStoryboard(startup, "Game Over Screen") is { } gameOver) yield return gameOver;
        var attract = new Fields(null, startup.Motif, "Attract Mode", startup.Language);
        if (!attract.Flag("enabled") && TitleIntroPath(startup) is { } intro)
            yield return intro;
    }

    private static string? OpeningPath(DesktopStartupPlan startup, string field)
    {
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        return files.Value(field) is { Length: > 0 } reference
            ? ScreenpackAssets.ResolveBeside(startup.ContentRoot, startup.MotifPath, reference) : null;
    }

    private static string? MotifStoryboard(DesktopStartupPlan startup, string section)
    {
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        return fields.Flag("enabled") && fields.Value("storyboard") is { Length: > 0 } reference
            ? ScreenpackAssets.ResolveBeside(startup.ContentRoot, startup.MotifPath, reference) : null;
    }

    public static ScreenpackStoryboard? LoadArcadeIntro(DesktopStartupPlan startup, string fighter) =>
        LoadArcadeIntro(startup, fighter, deferMusicSelection: false);

    public static ScreenpackStoryboard? LoadArcadeIntro(DesktopStartupPlan startup, string fighter, bool deferMusicSelection) =>
        CharacterStoryboard(startup, fighter, "intro.storyboard") is { } path ? Load(startup, path, deferMusicSelection) : null;

    public static string? ArcadeEndingPath(DesktopStartupPlan startup, string fighter) =>
        CharacterStoryboard(startup, fighter, "ending.storyboard") ?? MotifStoryboard(startup, "Default Ending");

    private static string? CharacterStoryboard(DesktopStartupPlan startup, string fighter, string key)
    {
        string root = startup.ContentRoot;
        var character = DesktopConfiguration.Parse(CharacterIni.DecodeValue(DesktopMotifFile.Read(root, fighter)), firstWins: true);
        return ScreenpackAssets.ResolveBeside(root, fighter, character.GetValue("Arcade", key));
    }

    public static ScreenpackStoryboard? LoadFightScript(DesktopStartupPlan startup, string path)
    {
        path = path.Replace('\\', '/');
        if (path.Length == 0 || Path.IsPathRooted(path) || path.Contains(':') || path.Split('/').Contains(".."))
            throw new InvalidDataException("Fight storyboard paths must be inside the game directory.");
        string found = DesktopMotifFile.Find(startup.ContentRoot, path)
            ?? throw new FileNotFoundException($"{path}: fight storyboard not found.", path);
        return Load(startup, found);
    }

    private readonly record struct SceneBackground(ScreenpackBackground? Definition,
        IReadOnlyList<StoryboardVideoLayer>? Videos, string? Error);

    public static ScreenpackStoryboard? Load(DesktopStartupPlan startup, string path) =>
        Load(startup, path, deferMusicSelection: false);

    public static ScreenpackStoryboard? Load(DesktopStartupPlan startup, string path, bool deferMusicSelection)
    {
        string root = startup.ContentRoot;
        path = DesktopMotifFile.Find(root, path) ?? path;
        byte[] bytes = DesktopMotifFile.Read(root, path);
        var document = DesktopConfiguration.Parse(CharacterIni.DecodeValue(bytes), firstWins: true);
        var info = new Fields(null, document, "Info", startup.Language);
        var header = new Fields(null, document, "SceneDef", startup.Language);
        var localSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        string spriteReference = ScreenpackAssets.NormalizeReference(header.Value("spr") ?? "");
        string? sprites = spriteReference.Length == 0 ? null
            : ScreenpackAssets.Search(root, spriteReference, "", path, "", "data/");
        IndexedSpriteArchive? archive = null;
        string? spriteWarning = null;
        if (sprites is not null)
        {
            try { archive = ScreenpackAssets.ReadStoryboardSprites(startup, sprites); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // The selected archive is optional, but an existing broken archive does not trigger another lookup.
                spriteWarning = $"{path}: [SceneDef] spr '{sprites}' could not be loaded: {error.Message}";
            }
        }
        else if (spriteReference.Length != 0)
            spriteWarning = $"{path}: [SceneDef] spr '{spriteReference}' was not found.";
        var soundWarnings = new List<string>();
        var soundBank = ReadSoundBank(root, path, header.Value("snd"), soundWarnings);
        var scenes = new List<StoryboardScene>();
        var backgrounds = new Dictionary<string, SceneBackground>(StringComparer.OrdinalIgnoreCase);
        var localizedScenes = ReadLocalizedSceneCarry(document, startup.Language);
        SceneCarry baseFields = default;
        var sections = CharacterIni.Read(path, bytes);
        foreach (var section in sections)
        {
            if (section.Name is not ("scene" or "scene ")) continue;
            string name = section.Name + section.Subname;
            var scene = new Fields(null, document, name, startup.Language);
            var baseScene = new Fields(null, document, name, "");
            baseFields = baseFields.CarryInto(document, name);
            var carried = baseFields.WithOverrides(localizedScenes.GetValueOrDefault(name));
            var color = Parts(carried.Color);
            var alpha = Parts(carried.Alpha);
            int red = Number(color, 0, -1);
            var clearColor = color.Length == 0 ? default : new StoryboardColor(unchecked((byte)red),
                unchecked((byte)Number(color, 1, 0)), unchecked((byte)Number(color, 2, 0)));
            var origin = Fields.ParseVector(carried.Origin, Vector2.Zero);
            var layers = scene.Keys.Select(LayerIndex).Where(index => index.HasValue).Select(index => index!.Value)
                .Distinct().Order().Select(index => ReadLayer(scene, baseScene, header, index, origin, localSize, root, path)).ToArray();
            var fadeIn = ReadFade(scene, "fadein");
            var fadeOut = ReadFade(scene, "fadeout");
            int? jump = scene.Contains("jump") ? scene.Integer("jump", 0) : null;
            var music = BackgroundMusic.ForStoryboardScene(root, path, document, name, startup.Language);
            string? backgroundName = scene.Value("bg.name");
            SceneBackground background = default;
            if (!string.IsNullOrWhiteSpace(backgroundName) && !backgrounds.TryGetValue(backgroundName, out background))
            {
                try
                {
                    // loadBGDef reads every layer before installing this named background.
                    var definition = ScreenpackBackground.ReadStoryboard(bytes, backgroundName, path);
                    var videos = StoryboardVideoLayer.Read(root, path, backgroundName, sections, definition.StartLayer);
                    background = new(definition, videos, null);
                }
                catch (InvalidDataException error)
                {
                    // A broken named BG leaves the scene itself playable.
                    background = new(null, null, error.Message);
                }
                backgrounds.Add(backgroundName, background);
            }
            scenes.Add(new(Math.Max(0, scene.Integer("end.time", 0)), jump, clearColor, new(fadeIn, fadeOut),
                layers, deferMusicSelection ? null : music.Select(""))
            {
                MusicCandidates = deferMusicSelection ? music : null,
                ClearEnabled = red >= 0,
                ClearSourceAlpha = (byte)Math.Clamp(Number(alpha, 0, 255), 0, 255),
                ClearDestinationAlpha = (byte)Math.Clamp(Number(alpha, 1, 0), 0, 255),
                ClearLayer = unchecked((short)Number(Parts(carried.Layer), 0, 0)),
                Background = background.Definition,
                BackgroundError = background.Error,
                SoundCues = ReadSounds(scene, soundBank),
                Videos = background.Videos ?? [],
            });
        }

        int start = header.Integer("startscene", 0);
        return start < 0 || start >= scenes.Count ? null : new(localSize, archive, AirActionTable.Read(path, bytes),
            scenes.AsReadOnly(), start, header.Value("key.skip") ?? "s", header.Value("key.cancel") ?? "a, b, c, x, y, z, m",
            !header.Flag("disablecancel"), !header.Flag("waitforloading"),
            !header.Contains("stopmusic") || header.Flag("stopmusic"))
            {
                SoundWarnings = soundWarnings.AsReadOnly(),
                SpriteWarning = spriteWarning,
                WaitForLoading = header.Flag("waitforloading"),
            };
    }

    private static SoundBank? ReadSoundBank(string root, string definition, string? reference, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        try
        {
            string path = ScreenpackAssets.ResolveBeside(root, definition, reference)
                ?? throw new FileNotFoundException($"[SceneDef] snd '{reference}' was not found.");
            var bank = SoundBank.Read(path, DesktopMotifFile.Read(root, path));
            warnings.AddRange(bank.Warnings);
            return bank;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            warnings.Add($"{definition}: {error.Message}");
            return null;
        }
    }

    private static IReadOnlyDictionary<int, StoryboardSound[]> ReadSounds(Fields scene, SoundBank? bank)
    {
        if (bank is null) return System.Collections.ObjectModel.ReadOnlyDictionary<int, StoryboardSound[]>.Empty;
        var sounds = new Dictionary<int, List<StoryboardSound>>();
        var keys = scene.Keys.Where(key => key.EndsWith(".value", StringComparison.OrdinalIgnoreCase))
            .Select(key => key[..^6]).Where(key => key.StartsWith("sound", StringComparison.OrdinalIgnoreCase))
            .Select(key => (Name: key, Underscore: key.StartsWith("sound_", StringComparison.OrdinalIgnoreCase)))
            .Select(key => (key.Name, key.Underscore, Index: Number(key.Name[(key.Underscore ? 6 : 5)..], -1)))
            .Where(key => key.Index >= 0).OrderBy(key => key.Underscore).ThenBy(key => key.Index);
        foreach (var (key, _, _) in keys)
        {
            var value = Parts(scene.Value(key + ".value"));
            if (bank.Get(Number(value, 0, -1), Number(value, 1, 0)) is not { } sample) continue;

            int position = scene.Integer(key + ".startposition", 0);
            if (position < 0 || position > sample.Samples) position = 0;
            int volume = scene.Integer(key + ".volumescale", 100);
            float gain = Math.Clamp((long)volume * 64 / 25, 0, 512) / 256f;
            int tick = scene.Integer(key + ".starttime", 0);
            if (!sounds.TryGetValue(tick, out var atTick)) sounds.Add(tick, atTick = new());
            atTick.Add(new(sample, gain, position));
        }
        return sounds.ToDictionary(group => group.Key, group => group.Value.ToArray());
    }

    private static Dictionary<string, SceneCarry> ReadLocalizedSceneCarry(DesktopConfiguration document, string language)
    {
        var result = new Dictionary<string, SceneCarry>(StringComparer.OrdinalIgnoreCase);
        if (language.Length == 0) return result;
        string prefix = language + ".";
        SceneCarry carry = default;
        // The selected-language sections carry separately and apply only to their own scenes.
        foreach (string section in document.SectionNames)
        {
            if (!section.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            string name = section[prefix.Length..];
            if (!name.Equals("scene", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("scene ", StringComparison.OrdinalIgnoreCase)) continue;
            carry = carry.CarryInto(document, section);
            result[name] = carry;
        }
        return result;
    }

    private readonly record struct SceneCarry(string? Color, string? Alpha, string? Layer, string? Origin)
    {
        public SceneCarry CarryInto(DesktopConfiguration document, string section)
        {
            return new(Read("clearcolor", Color), Read("clearalpha", Alpha), Read("clearlayerno", Layer),
                Read("layerall.pos", Origin));

            string? Read(string key, string? carried) =>
                document.TryGetValue(section, key, out string value) ? value : Inherited(carried);
        }

        private static string? Inherited(string? value) => string.IsNullOrEmpty(value) ? null : value;

        public SceneCarry WithOverrides(SceneCarry localized) =>
            new(localized.Color ?? Color, localized.Alpha ?? Alpha,
                Inherited(localized.Layer) ?? Layer, localized.Origin ?? Origin);
    }

    private static string[] Parts(string? value) => value?.Split(',', StringSplitOptions.TrimEntries) ?? [];

    private static int Number(string[] values, int index, int fallback) =>
        index < values.Length ? Number(values[index], fallback) : fallback;

    private static int Number(string value, int fallback) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? unchecked((int)parsed) : fallback;

    private static int? LayerIndex(string field)
    {
        if (!field.StartsWith("layer", StringComparison.OrdinalIgnoreCase)) return null;
        int dot = field.IndexOf('.');
        return dot > 5 && int.TryParse(field.AsSpan(5, dot - 5).TrimStart('_'), NumberStyles.None,
            CultureInfo.InvariantCulture, out int index) ? index : null;
    }

    private static StoryboardLayer ReadLayer(Fields scene, Fields baseScene, Fields header, int index, Vector2 origin, Vector2 localSize,
        string root, string path)
    {
        string name = "layer" + index.ToString(CultureInfo.InvariantCulture);
        if (!scene.Keys.Any(key => key.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)))
            name = "layer_" + index.ToString(CultureInfo.InvariantCulture);
        var sprite = ScreenpackSelectLayout.ReadSprite(scene, name, new(-1, -1, 0, Vector2.Zero, Vector2.One));
        var coordinates = ScreenpackMenuStyle.PositiveSize(scene.IntegerVector(name + ".localcoord", localSize), localSize);
        var art = new ScreenpackSelectSpriteStyle(sprite with { Offset = sprite.Offset + origin }, coordinates,
            scene.Integer(name + ".layerno", 2), scene.Window(name + ".window"));
        var layer = new StoryboardLayer(scene.Integer(name + ".starttime", 0), scene.Integer(name + ".endtime", 0), art)
        {
            Velocity = scene.Vector(name + ".velocity", Vector2.Zero),
            Acceleration = scene.Vector(name + ".accel", Vector2.Zero),
            Friction = scene.Vector(name + ".friction", Vector2.One),
        };
        if (scene.Value(name + ".text") is not { Length: > 0 } text) return layer;

        var style = ScreenpackMenuStyle.ReadText(scene, header, name, localSize) with
        {
            Offset = art.Sprite.Offset,
            Layer = art.Layer,
        };
        // Go registers inline font definitions after assigning localized scene fields. The base
        // rewrite targets this layer; a language-qualified rewrite registers a slot without selecting it.
        string fontKey = name + ".font";
        if (IsInlineFont(baseScene, fontKey))
            style = style with { Font = ScreenpackMenuStyle.ReadFont(baseScene, header, fontKey) };
        else if (IsInlineFont(scene, fontKey))
            style = style with { Font = new(true, -1, null, 0, 0, 255, 255, 255, 255, -1) };

        if (style.Font.File is { } reference)
        {
            // Go resolves font/ in each storyboard search context before advancing to the next one.
            string? fontPath = ScreenpackAssets.ResolveBeside(root, path, reference, "font/");
            style = style with { Font = style.Font with { File = fontPath, Index = -1, FileIsResolved = fontPath is not null } };
        }
        else style = style with { Font = style.Font with { Index = -1 } };

        return layer with
        {
            Text = new(text, style, Math.Max(0, (int)scene.Vector(name + ".textdelay", new(2, 0)).X),
                layer.Velocity, layer.Acceleration, layer.Friction),
        };
    }

    private static bool IsInlineFont(Fields scene, string key) =>
        scene.Parts(key) is [string selector, ..] && selector.Length > 0
        && !int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    private static ScreenpackFadeStyle ReadFade(Fields scene, string key)
    {
        var color = Color(scene, key + ".col", default);
        return new(Math.Max(0, scene.Integer(key + ".time", 0)), color.Red, color.Green, color.Blue,
            scene.Integer(key + ".anim", -1), new(-1, 0));
    }

    private static StoryboardColor Color(Fields scene, string key, StoryboardColor fallback)
    {
        var values = scene.Parts(key);
        return values.Length == 0 ? fallback : new(Part(0), Part(1), Part(2));
        byte Part(int index) => index < values.Length ? unchecked((byte)CharacterIni.ReadInteger(values[index])) : (byte)0;
    }
}

public enum StoryboardCommand { None, SkipScene, Cancel }

/// <summary>Advances a storyboard on the menu clock, independently of the attached renderer.</summary>
public sealed class StoryboardPlayback
{
    private readonly ScreenpackStoryboard storyboard;
    private Dictionary<StoryboardLayer, TextPlayback> text = new(ReferenceEqualityComparer.Instance);
    private Dictionary<StoryboardLayer, LayerMotion> actorMotion = new(ReferenceEqualityComparer.Instance);
    private Dictionary<int, (int SampleTick, long UpdatedOn)> actorActions = new();
    private StoryboardLayer[] dialogue = [];
    private int dialoguePosition, fadeOutStarted = -1;
    private bool endingForLoading;
    private bool cancelAtFadeEnd;
    private long uiTick;

    public StoryboardPlayback(ScreenpackStoryboard storyboard)
    {
        this.storyboard = storyboard;
        SceneIndex = storyboard.StartScene;
        foreach (var layer in storyboard.Scenes.SelectMany(scene => scene.Layers))
        {
            if (!layer.Art.HasArt || (layer.Velocity == Vector2.Zero && layer.Acceleration == Vector2.Zero)) continue;
            var localSize = layer.Art.LocalSize;
            // Anim.SetVelocity and SetAccel normalize to the virtual viewport before applying the stop threshold.
            float scale = localSize.X > 0 && localSize.Y > 0 ? Math.Min(localSize.X, localSize.Y * 4 / 3) / 320 : 1;
            var motion = new LayerMotion(layer.Velocity / scale, layer.Acceleration / scale, layer.Friction);
            motion.Step();
            actorMotion.TryAdd(layer, motion);
        }
        ResetText();
    }

    public int SceneIndex { get; private set; }
    public int Time { get; private set; }
    public int SceneElapsed { get; private set; }

    internal StoryboardPlayback Copy()
    {
        var copy = (StoryboardPlayback)MemberwiseClone();
        copy.text = new(ReferenceEqualityComparer.Instance);
        foreach (var (layer, state) in text) copy.text.Add(layer, state.Copy());
        copy.actorMotion = new(ReferenceEqualityComparer.Instance);
        foreach (var (layer, state) in actorMotion) copy.actorMotion.Add(layer, state.Copy());
        copy.actorActions = new(actorActions);
        return copy;
    }
    public bool Active => SceneIndex >= 0 && SceneIndex < storyboard.Scenes.Count;
    public StoryboardScene Scene => storyboard.Scenes[SceneIndex];

    /// <summary>Whether the next step ends this storyboard on its own, without using the current input.</summary>
    public bool FinishesOnNextAdvance => Active && !storyboard.WaitForLoading &&
        (cancelAtFadeEnd || NextScene() >= storyboard.Scenes.Count) && AtSceneEnd(beginFade: false);
    public IReadOnlyList<StoryboardSound> StartedSounds { get; private set; } = [];

    // main.f_storyboard steps before refresh polls the current command. In local Arcade
    // the host has already received that command, so establish any natural fade due
    // on this step before processing it. Advance still owns dialogue and cancellation.
    internal void BeginDueIntroFade()
    {
        if (Active && !storyboard.WaitForLoading && fadeOutStarted < 0)
            _ = AtSceneEnd();
    }

    public void Advance(StoryboardCommand command, bool loadingReady = true) =>
        Advance(command, loadingReady, out _);

    /// <summary>Report the actual scene decision after text handling and any pending fade.</summary>
    public void Advance(StoryboardCommand command, bool loadingReady, out (bool Cancel, bool SkipScene) decision)
    {
        decision = default;
        StartedSounds = [];
        if (!Active) return;
        bool cancel = command == StoryboardCommand.Cancel && storyboard.CanCancel;
        bool skipScene = command == StoryboardCommand.SkipScene && storyboard.CanSkip && SkipText();
        // Go evaluates sound starts after a dialogue skip adjusts the current scene clock,
        // and before it switches scenes or increments the scene tick.
        if (Scene.SoundCues.TryGetValue(Time, out var sounds)) StartedSounds = sounds;
        AdvanceActors();
        // SkipText may fast-forward to a future cue before this check; keep the
        // existing counter deadline. A cancel latches the final destination.
        if (!storyboard.WaitForLoading && fadeOutStarted >= 0)
        {
            cancelAtFadeEnd |= cancel;
            cancel = cancelAtFadeEnd && AtSceneEnd(beginFade: false);
            skipScene = false;
        }
        decision = (cancel, skipScene);
        if (cancel && (!storyboard.WaitForLoading || fadeOutStarted < 0))
        {
            SceneIndex = storyboard.Scenes.Count;
            return;
        }
        if (cancel) endingForLoading = true;
        if (storyboard.WaitForLoading && loadingReady && fadeOutStarted < 0)
        {
            endingForLoading = true;
            if (Scene.Fades.Leave.Time == 0 || (uiTick > 1 && Time < Scene.Fades.Enter.Time))
            {
                SceneIndex = storyboard.Scenes.Count;
                return;
            }
            fadeOutStarted = Time;
        }
        if (skipScene || AtSceneEnd())
        {
            SceneIndex = endingForLoading ? storyboard.Scenes.Count : NextScene();
            Time = 0;
            SceneElapsed = 0;
            fadeOutStarted = -1;
            ResetText();
            return;
        }
        Time++;
        SceneElapsed++;
        foreach (var (layer, playback) in text)
            if (layer.IsVisibleAt(Time)) playback.Step();
    }

    public (string Content, Vector2 Displacement) TextAt(StoryboardLayer layer) =>
        text.TryGetValue(layer, out var playback) ? (playback.Content, playback.Displacement) : ("", Vector2.Zero);

    /// <summary>Gets the sprite sampling tick for a visible storyboard actor.</summary>
    public int? ArtTick(StoryboardLayer layer) =>
        Active && layer.IsVisibleAt(Time) ? actorActions.GetValueOrDefault(layer.Art.Sprite.Animation).SampleTick : null;

    /// <summary>Gets the AIR sample and displacement, in virtual 320×240 units, of a visible storyboard actor.</summary>
    public (int SampleTick, Vector2 Displacement)? ArtAt(StoryboardLayer layer) =>
        ArtTick(layer) is { } tick ? (tick, actorMotion.GetValueOrDefault(layer)?.Displacement ?? Vector2.Zero) : null;

    private void AdvanceActors()
    {
        // Storyboard.reset updates every actor. The following step shares that
        // UI tick, so Anim.Update keeps its initial sample and displacement.
        if (uiTick++ == 0) return;
        foreach (var layer in Scene.Layers)
        {
            if (!layer.IsVisibleAt(Time)) continue;
            // Actor displacement belongs to the layer, even when its AIR timeline is shared.
            if (actorMotion.TryGetValue(layer, out var motion)) motion.Step();
            int action = layer.Art.Sprite.Animation;
            if (action < 0 || storyboard.Actions.Find(action) is null) continue;
            var clock = actorActions.GetValueOrDefault(action);
            // Actors using the same AIR ID share Animation.lastActionFrame in the reference.
            if (clock.UpdatedOn != uiTick) actorActions[action] = (clock.SampleTick + 1, uiTick);
        }
    }

    private void ResetText()
    {
        text.Clear();
        dialoguePosition = 0;
        dialogue = Active ? Scene.Layers.Where(layer => layer.Text is not null).OrderBy(layer => layer.Start).ToArray() : [];
        foreach (var layer in dialogue) text.Add(layer, new(layer.Text!));
    }

    private bool SkipText()
    {
        IgnoreFinishedWindows();
        if (dialoguePosition == dialogue.Length) return true;
        var layer = dialogue[dialoguePosition];
        if (Time < layer.Start)
            Time = layer.Start - 1;
        else if (!text[layer].FullyRevealed)
            text[layer].Reveal();
        else
        {
            dialoguePosition++;
            IgnoreFinishedWindows();
            if (dialoguePosition == dialogue.Length) return true;
            int next = dialogue[dialoguePosition].Start;
            if (Time < next) Time = next - 1;
        }
        return false;
    }

    private void IgnoreFinishedWindows()
    {
        while (dialoguePosition < dialogue.Length && dialogue[dialoguePosition].End is > 0 and var end && Time >= end)
            dialoguePosition++;
    }

    public (ScreenpackFadeStyle Style, byte Alpha) Fade()
    {
        var scene = Scene;
        var outgoing = scene.Fades.Leave;
        if (fadeOutStarted >= 0)
        {
            long elapsed = Time - fadeOutStarted;
            return (outgoing, (byte)Math.Min(255, 255 * elapsed / outgoing.Time));
        }
        var incoming = scene.Fades.Enter;
        if (incoming.Time > 0 && Time <= incoming.Time)
            return (incoming, (byte)Math.Min(255, 255 * (incoming.Time + 1L - Time) / incoming.Time));
        return default;
    }

    private bool AtSceneEnd(bool beginFade = true)
    {
        var scene = Scene;
        if (fadeOutStarted >= 0) return Time - fadeOutStarted >= scene.Fades.Leave.Time;
        // The last loading scene keeps advancing its art and audio until the host reports readiness.
        if (storyboard.WaitForLoading && NextScene() >= storyboard.Scenes.Count) return false;
        int start = FadeOutStart(scene);
        if (Time < start) return false;
        if (scene.Fades.Leave.Time <= 0 || start < scene.Fades.Enter.Time) return true;
        if (beginFade) fadeOutStarted = Time;
        return false;
    }

    private int NextScene() => Scene.Jump is { } jump && jump != SceneIndex ? jump : SceneIndex + 1;

    private static int FadeOutStart(StoryboardScene scene) =>
        Math.Max(0, scene.Duration - Math.Max(1, scene.Fades.Leave.Time));

    private sealed class TextPlayback(StoryboardTextLayer layer)
    {
        private LayerMotion motion = new(layer.Velocity, layer.Acceleration, layer.Friction);
        private int visibleLength, remainingDelay;

        internal TextPlayback Copy()
        {
            var copy = (TextPlayback)MemberwiseClone();
            copy.motion = motion.Copy();
            return copy;
        }

        public bool FullyRevealed => visibleLength >= layer.Content.Length;
        public string Content => layer.Delay <= 0 || FullyRevealed ? layer.Content : layer.Content[..visibleLength];
        public Vector2 Displacement => motion.Displacement;

        public void Reveal() => visibleLength = layer.Content.Length;

        public void Step()
        {
            motion.Step();
            if (FullyRevealed) return;
            if (layer.Delay <= 0) Reveal();
            else if (remainingDelay > 0) remainingDelay--;
            else
            {
                Rune.DecodeFromUtf16(layer.Content.AsSpan(visibleLength), out _, out int length);
                visibleLength += Math.Max(1, length);
                remainingDelay = layer.Delay - 1;
            }
        }
    }

    private sealed class LayerMotion(Vector2 initialVelocity, Vector2 acceleration, Vector2 friction)
    {
        private Vector2 velocity = initialVelocity;

        public Vector2 Displacement { get; private set; }
        internal LayerMotion Copy() => (LayerMotion)MemberwiseClone();

        public void Step()
        {
            Displacement += velocity;
            velocity = velocity * friction + acceleration;
            velocity = new(Threshold(velocity.X, friction.X), Threshold(velocity.Y, friction.Y));
        }

        private static float Threshold(float speed, float friction) =>
            MathF.Abs(speed) < .1f && MathF.Abs(friction) < 1 ? 0 : speed;
    }
}
