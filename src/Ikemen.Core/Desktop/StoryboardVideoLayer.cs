// Ikemen GO v1.0.0 stage.go readBackGround and common.go SearchFile.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Content;

namespace Ikemen.Core;

public enum StoryboardVideoScale { Native, Stretch, Fit, FitWidth, FitHeight, ZoomFill }
public enum StoryboardVideoScaleFilter
{
    FastBilinear, Bilinear, Bicubic, Experimental, Neighbor, Area, Bicublin, Gauss, Sinc, Lanczos, Spline,
}

/// <summary>A video background declared by a storyboard scene and its named background section.</summary>
public sealed record StoryboardVideoLayer(
    string ContentRoot, string Path, Vector2 Start, int Layer, StoryboardVideoScale Scale, bool Loop)
{
    public int Id { get; init; }
    public int SourceLine { get; init; }
    public int Volume { get; init; } = 100;
    public StoryboardVideoScaleFilter ScaleFilter { get; init; }
    public byte[] ReadMedia() => DesktopMotifFile.Read(ContentRoot, Path);

    internal static IReadOnlyList<StoryboardVideoLayer> Read(string contentRoot, string definition, string? background,
        IEnumerable<CharacterSection> sections, int startLayer)
    {
        if (string.IsNullOrWhiteSpace(background)) return [];
        background = background.Trim().ToLowerInvariant();
        var layers = new List<StoryboardVideoLayer>();
        foreach (var section in sections)
            if (ScreenpackBackground.IsLayerSection(section, background) &&
                ReadSection(contentRoot, definition, section, startLayer) is { } video)
                layers.Add(video);
        return layers.AsReadOnly();
    }

    internal static StoryboardVideoLayer? ReadSection(string contentRoot, string definition, CharacterSection section, int startLayer)
    {
        if (section.Get("type") is not { Text.Length: > 0 } type || type.Text[0] is not ('v' or 'V')) return null;
        var fields = new ScreenpackMenuStyle.Settings(section.Values.Select(entry =>
            new KeyValuePair<string, string>(entry.Key, entry.Value.Text)));
        if (fields.Value("path") is not { Length: > 0 } reference ||
            ResolveVideo(contentRoot, definition, reference) is not { } path) return null;

        var scale = fields.Value("scalemode")?.Trim().ToLowerInvariant() switch
        {
            null or "none" => StoryboardVideoScale.Native,
            "stretch" => StoryboardVideoScale.Stretch,
            "fit" => StoryboardVideoScale.Fit,
            "fitwidth" => StoryboardVideoScale.FitWidth,
            "fitheight" => StoryboardVideoScale.FitHeight,
            "zoomfill" => StoryboardVideoScale.ZoomFill,
            _ => throw ScaleError("scalemode"),
        };
        var filter = fields.Value("scalefilter")?.Trim().ToLowerInvariant() switch
        {
            null or "fastbilinear" => StoryboardVideoScaleFilter.FastBilinear,
            "bilinear" => StoryboardVideoScaleFilter.Bilinear,
            "bicubic" => StoryboardVideoScaleFilter.Bicubic,
            "experimental" => StoryboardVideoScaleFilter.Experimental,
            "neighbor" => StoryboardVideoScaleFilter.Neighbor,
            "area" => StoryboardVideoScaleFilter.Area,
            "bicublin" => StoryboardVideoScaleFilter.Bicublin,
            "gauss" => StoryboardVideoScaleFilter.Gauss,
            "sinc" => StoryboardVideoScaleFilter.Sinc,
            "lanczos" => StoryboardVideoScaleFilter.Lanczos,
            "spline" => StoryboardVideoScaleFilter.Spline,
            _ => throw ScaleError("scalefilter"),
        };
        return new(contentRoot, path, fields.Vector("start", Vector2.Zero),
            unchecked(fields.Integer("layerno", 0) + startLayer), scale, fields.Flag("loop"))
        {
            Id = fields.Integer("id", 0),
            SourceLine = type.Line,
            Volume = fields.Integer("volume", 100),
            ScaleFilter = filter,
        };

        InvalidDataException ScaleError(string key) => new(
            $"{definition}:{section.Get(key)?.Line}: invalid background video {key} '{fields.Value(key)}'.");
    }

    private static string? ResolveVideo(string contentRoot, string definition, string reference)
    {
        string path = CharacterIni.Unquote(reference.Trim(), files: true).Replace('\\', '/');
        if (path.Length == 0) return null;
        if (System.IO.Path.IsPathFullyQualified(path) || DesktopMotifFile.ArchiveSeparator(path) >= 0)
            return DesktopMotifFile.Find(contentRoot, path);

        bool includesVideo = path.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
        foreach (string context in new[] { definition, "", "data/" })
        {
            string beside = ScreenpackAssets.BesideDefinition(context, path);
            if (DesktopMotifFile.Find(contentRoot, beside) is { } direct) return direct;
            if (!includesVideo && DesktopMotifFile.Find(contentRoot,
                    ScreenpackAssets.BesideDefinition(context, "video/" + path)) is { } nested)
                return nested;
        }
        return null;
    }
}
