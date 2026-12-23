using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core.Content;

namespace Ikemen.Core;

/// <summary>Retains selection assets prepared during registration or by the boot loading worker.</summary>
public sealed class ScreenpackSelectionAssets
{
    private enum AssetKind { Character, Stage }
    private sealed class Request(AssetKind kind, string path, CharacterSection[]? sections = null)
    {
        public AssetKind Kind { get; } = kind;
        public string Path { get; } = path;
        public CharacterSection[]? Sections { get; } = sections;
        public long PriorityOrder { get; set; }
    }

    private readonly object gate = new();
    private readonly DesktopStartupPlan startup;
    private readonly Lazy<(ScreenpackPreviewArtwork Artwork, ScreenpackVersusLayout Versus)> characterLayout;
    private readonly Lazy<ScreenpackPreviewArtwork> stageArtwork;
    private readonly List<Request> queued = [];
    private readonly HashSet<string> characterPaths = new(StringComparer.Ordinal);
    private readonly HashSet<string> stagePaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SelectPortraits> portraits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScreenpackStagePortrait> stages = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> highlightedCharacters = new();
    private long priorityOrder;

    public ScreenpackSelectionAssets(DesktopStartupPlan startup)
    {
        this.startup = startup;
        characterLayout = new(ReadCharacterLayout);
        stageArtwork = new(() => new ScreenpackPreviewArtwork([
            ScreenpackStagePreviewLayout.Load(startup, "Select Info").Portrait.Sprite,
            characterLayout.Value.Versus.Stage.Portrait.Sprite,
        ]));
    }

    public ScreenpackSelectionAssets(DesktopStartupPlan startup, SelectRoster roster, CancellationToken cancellation)
        : this(startup)
    {
        foreach (string path in roster.Characters.Select(entry => entry.DefinitionPath).OfType<string>())
            if (characterPaths.Add(path))
                queued.Add(new(AssetKind.Character, path,
                    startup.BootLoadingMode == 1 ? SelectPortraits.PreparePreview(startup, path) : null));
        foreach (var stage in roster.Stages)
            if (stagePaths.Add(stage.DefinitionPath)) queued.Add(new(AssetKind.Stage, stage.DefinitionPath));
        Completion = Task.Run(() => Decode(cancellation), cancellation);
    }

    public Task Completion { get; } = Task.CompletedTask;

    internal void RegisterCharacter(string path)
    {
        lock (gate)
            if (!portraits.ContainsKey(path)) portraits.Add(path, LoadCharacter(path));
    }

    internal void RegisterStage(string path)
    {
        lock (gate)
            if (!stages.ContainsKey(path)) stages.Add(path, LoadStage(path));
    }

    public SelectPortraits? Character(string path)
    {
        lock (gate) return portraits.GetValueOrDefault(path);
    }

    public ScreenpackStagePortrait? Stage(string path)
    {
        lock (gate) return stages.GetValueOrDefault(path);
    }

    public bool CharacterPending(string path) => characterPaths.Contains(path) && Character(path) is null;
    public bool StagePending(string path) => stagePaths.Contains(path) && Stage(path) is null;

    public void HighlightCharacter(int player, string? path)
    {
        lock (gate)
        {
            if (highlightedCharacters.GetValueOrDefault(player) == path) return;
            highlightedCharacters.Remove(player, out var previous);
            if (path is not null) highlightedCharacters[player] = path;
            if (previous is not null && !highlightedCharacters.ContainsValue(previous))
                SetPriority(AssetKind.Character, previous, high: false);
            if (path is not null) SetPriority(AssetKind.Character, path, high: true);
        }
    }

    public void PrioritizeCharacter(string path)
    {
        lock (gate) SetPriority(AssetKind.Character, path, high: true);
    }

    public void PrioritizeStage(string path)
    {
        lock (gate) SetPriority(AssetKind.Stage, path, high: true);
    }

    private void SetPriority(AssetKind kind, string path, bool high)
    {
        var request = queued.Find(item => item.Kind == kind && item.Path == path);
        if (request is not null && (request.PriorityOrder > 0) != high)
            request.PriorityOrder = high ? ++priorityOrder : 0;
    }

    private (ScreenpackPreviewArtwork Artwork, ScreenpackVersusLayout Versus) ReadCharacterLayout()
    {
        var select = ScreenpackSelectLayout.Load(startup);
        var versus = ScreenpackVersusLayout.Load(startup);
        var secondary = new[] { versus.Player1, versus.Player2 }
            .Select(player => player.SecondaryPortrait).OfType<ScreenpackVersusSecondaryPortrait>()
            .Select(face => face.Art.Sprite);
        var artwork = new ScreenpackPreviewArtwork(select.CharacterArtwork().Concat(secondary).Concat([
            new(-1, 9000, 0, Vector2.Zero, Vector2.One), new(-1, 9000, 1, Vector2.Zero, Vector2.One),
            versus.Player1.Portrait.Sprite, versus.Player1.Portrait.Sprite with { Animation = versus.Player1.ConfirmedAnimation },
            versus.Player2.Portrait.Sprite, versus.Player2.Portrait.Sprite with { Animation = versus.Player2.ConfirmedAnimation },
        ]));
        return (artwork, versus);
    }

    private SelectPortraits LoadCharacter(string path, CharacterSection[]? sections = null)
    {
        var portrait = SelectPortraits.LoadPreview(startup, path, characterLayout.Value.Artwork, sections);
        _ = portrait.Actions;
        return portrait;
    }

    private ScreenpackStagePortrait LoadStage(string path)
    {
        var stage = ScreenpackStagePortrait.LoadPreview(startup, path, stageArtwork.Value);
        _ = stage.Actions;
        _ = stage.Sprites;
        return stage;
    }

    private void Decode(CancellationToken cancellation)
    {
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            Request request;
            lock (gate)
            {
                if (queued.MaxBy(item => item.PriorityOrder) is not { } next) return;
                request = next;
                queued.Remove(request);
            }

            if (request.Kind == AssetKind.Character)
            {
                var portrait = LoadCharacter(request.Path, request.Sections);
                _ = portrait.GetPreviewArchive(applyPalette: true);
                lock (gate) portraits.Add(request.Path, portrait);
            }
            else
            {
                var stage = LoadStage(request.Path);
                lock (gate) stages.Add(request.Path, stage);
            }
        }
    }
}
