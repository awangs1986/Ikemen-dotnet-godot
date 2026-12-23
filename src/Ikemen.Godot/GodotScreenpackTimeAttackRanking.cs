// Ikemen GO v1.0.0 motif.go: MotifHiscore.draw and hiscorePortraitAnim.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Draws the theme's ranking and samples its visual phase on the caller's UI clock.</summary>
public sealed class GodotScreenpackTimeAttackRanking
{
    public readonly record struct Row(string Name, double Seconds, IReadOnlyList<string> Characters, int Score = 0, int Wins = 0);

    private readonly Control surface;
    private readonly ScreenpackTimeAttackRanking layout;
    private readonly GodotScreenpackText fonts;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly GodotScreenpackProjection projection = new();
    private readonly ColorRect fadeCover;
    private readonly Action<ScreenpackSoundCue> playCue;
    private readonly List<Control> updating = new();
    private readonly Dictionary<string, CharacterArt?> portraits = new(StringComparer.OrdinalIgnoreCase);
    private ScreenpackColorFade fade;
    private int tick, remaining;
    private string? editedName;
    private bool editing, disposed;

    private readonly record struct DisplayRow(string Name, double Seconds, IReadOnlyList<string> Characters, long Score, long Wins);

    public GodotScreenpackTimeAttackRanking(Control surface, ScreenpackAssets assets, ScreenpackTimeAttackRanking layout,
        IReadOnlyList<Row> rows, int place, SelectRoster roster, Action<ScreenpackSoundCue> playCue)
        : this(surface, assets, layout, rows.Select(row =>
            new DisplayRow(row.Name, row.Seconds, row.Characters, row.Score, row.Wins)).ToArray(), place, roster, playCue) { }

    public static GodotScreenpackTimeAttackRanking FromPublished(Control surface, ScreenpackAssets assets,
        ScreenpackTimeAttackRanking layout, IReadOnlyList<PublishedRankingRecord> rows, int place,
        SelectRoster roster, Action<ScreenpackSoundCue> playCue) =>
        new(surface, assets, layout, rows.Select(row =>
            new DisplayRow(row.Name ?? "", row.Time, row.Characters ?? [], row.Score, row.Win)).ToArray(), place, roster, playCue);

    private GodotScreenpackTimeAttackRanking(Control surface, ScreenpackAssets assets, ScreenpackTimeAttackRanking layout,
        IReadOnlyList<DisplayRow> rows, int place, SelectRoster roster, Action<ScreenpackSoundCue> playCue)
    {
        this.surface = surface;
        this.layout = layout;
        this.playCue = playCue;
        var startup = assets.Startup;
        fonts = new(startup);
        motifSprites = new(assets);
        surface.TreeExiting += () =>
        {
            if (disposed) return;
            disposed = true;
            foreach (var canvas in updating)
                if (GodotObject.IsInstanceValid(canvas)) projection.ClearMaterial(canvas);
            projection.Dispose();
            foreach (var art in portraits.Values) art?.Painter.Dispose();
            portraits.Clear();
            motifSprites.Dispose();
            fonts.Dispose();
        };

        GodotScreenpackMenuFooter.AttachOverlay(surface, layout.Overlay, "HiscoreOverlay");
        foreach (var heading in layout.Headings)
            GodotScreenpackMenuFooter.AttachText(surface, heading, fonts, "HiscoreHeading");

        var available = roster.Characters.Where(character => character.DefinitionPath is not null).ToArray();
        for (int index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            bool active = index + 1 == place;
            for (int slot = 0; slot < row.Characters.Count && (layout.Faces.Count <= 0 || slot < layout.Faces.Count); slot++)
            {
                string savedCharacter = row.Characters[slot];
                var character = available.FirstOrDefault(candidate => MatchesDefinition(candidate.DefinitionPath!, savedCharacter));
                var art = character is null ? null : FindPortrait(startup, character.DefinitionPath!);
                AddPortrait(art, index, slot);
            }
            string rank = layout.FormatRank(index + 1);
            string result = layout.FormatPublishedResult(row.Seconds, row.Score, row.Wins);
            AddColumn(layout.Rank, index, active, () => rank);
            AddColumn(layout.Result, index, active, () => result);
            AddColumn(layout.Name, index, active, () => layout.FormatName(active && editedName is not null ? editedName : row.Name));
        }

        var timer = layout.Timer.Caption;
        if (layout.Timer.Count != -1)
        {
            var canvas = GodotScreenpackCanvas.Add(surface, surface, timer.Style.Window, timer.Style.LocalSize,
                timer.Style.Layer, (draw, origin) =>
                {
                    if (editing) DrawText(draw, origin, timer.Style, layout.FormatTimer(remaining));
                });
            updating.Add(canvas);
        }

        fadeCover = new() { Name = "HiscoreFade", ZIndex = 4096, ZAsRelative = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        fadeCover.Draw += DrawFade;
        surface.AddChild(fadeCover);
        fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        fade = StartFade(entering: true, out _);
    }

    public int BeginClosing()
    {
        fade = StartFade(entering: false, out int duration);
        return duration;
    }

    public void StepFade() => fade.Advance();

    public void Present(int frame, bool nameEntry, string? initials, int timer)
    {
        (tick, editing, editedName, remaining) = (frame, nameEntry, initials, timer);
        foreach (var canvas in updating) canvas.QueueRedraw();
        var style = FadeStyle;
        fadeCover.Color = Color.Color8(style.Red, style.Green, style.Blue, fade.Alpha);
        fadeCover.QueueRedraw();
    }

    private void AddColumn(ScreenpackTimeAttackRanking.Column column, int index, bool active, Func<string> content)
    {
        var spacing = layout.ItemSpacing + column.Spacing;
        float step = MathF.Round(fonts.LineHeight(column.Normal) * column.Normal.Scale.Y + spacing.Y,
            MidpointRounding.AwayFromZero);
        var anchor = layout.ItemPosition + new MotifVector(index * spacing.X, index * step);
        if (!active)
        {
            var normal = column.Normal with { Offset = column.Normal.Offset + anchor };
            GodotScreenpackMenuFooter.AttachText(surface, new(content(), normal), fonts, "HiscoreEntry");
            return;
        }
        AddActive(column.Active, alternate: false);
        AddActive(column.Alternate, alternate: true);

        void AddActive(ScreenpackTextStyle style, bool alternate)
        {
            var text = style with { Offset = style.Offset + anchor };
            var canvas = GodotScreenpackCanvas.Add(surface, surface, style.Window, style.LocalSize, style.Layer, (draw, origin) =>
            {
                bool second = (tick / (Math.Max(0, (long)column.SwitchTime) + 1) & 1) == 1;
                if (second == alternate) DrawText(draw, origin, text, content());
            });
            updating.Add(canvas);
        }
    }

    private void AddPortrait(CharacterArt? character, int row, int slot)
    {
        var face = layout.Faces.Face;
        var position = layout.ItemPosition + face.Sprite.Offset + new MotifVector(
            row * layout.ItemSpacing.X + slot * layout.Faces.Spacing.X,
            row * (layout.ItemSpacing.Y + layout.Faces.Spacing.Y));
        AddFace(layout.Faces.Background, motifSprites);
        if (character is not null)
        {
            var style = face.Sprite with { Offset = MotifVector.Zero, Scale = face.Sprite.Scale * character.Scale };
            AddFace(face with { Sprite = style }, character.Painter);
        }
        else AddFace(layout.Faces.Unknown, motifSprites);

        void AddFace(ScreenpackMenuArrow art, GodotScreenpackSprite sprites)
        {
            if (art.Sprite.Animation < 0 && art.Sprite.Group < 0) return;
            var canvas = GodotScreenpackCanvas.Add(surface, surface, art.Window, art.LocalSize, art.Layer, (draw, origin) =>
            {
                var pixels = GodotScreenpackViewport.ForAnimation(surface.Size, art.LocalSize);
                var anchor = pixels.At(new(position.X, position.Y)) - origin;
                sprites.DrawLayer(projection, draw, art.Sprite, anchor, pixels.Scale, tick, airTransform: true);
            });
            if (art.Sprite.Animation >= 0) updating.Add(canvas);
        }
    }

    private CharacterArt? FindPortrait(DesktopStartupPlan startup, string path)
    {
        if (portraits.TryGetValue(path, out var cached)) return cached;
        var face = layout.Faces.Face.Sprite;
        CharacterArt? art = null;
        try
        {
            var source = SelectPortraits.Load(startup, path);
            if (source.Sprites is { } archive)
            {
                bool animated = face.Animation >= 0;
                bool available = animated ? source.HasAction(face.Animation) : archive.Find(face.Group, face.Number) is not null;
                if (available)
                    art = new(new(archive, animated ? source.Actions : null), source.PortraitScale * layout.LocalSize.X / source.LocalWidth);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.PushWarning(error.Message);
        }
        return portraits[path] = art;
    }

    private static bool MatchesDefinition(string path, string saved)
    {
        if (string.IsNullOrEmpty(saved)) return false;
        string normalized = path.Replace('\\', '/');
        string key = Path.GetFileNameWithoutExtension(saved.Replace('\\', '/'));
        return string.Equals(Path.GetFileNameWithoutExtension(normalized), key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(Path.GetDirectoryName(normalized)), key, StringComparison.OrdinalIgnoreCase);
    }

    private void DrawText(Control canvas, Vector2 origin, ScreenpackTextStyle style, string content)
    {
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        fonts.Draw(canvas, style, content, viewport.At(Vector2.Zero) - origin, viewport.Scale);
    }

    private ScreenpackFadeStyle FadeStyle => fade.IsEntering ? layout.Fades.Enter : layout.Fades.Leave;

    private ScreenpackColorFade StartFade(bool entering, out int duration)
    {
        var style = entering ? layout.Fades.Enter : layout.Fades.Leave;
        int animation = style.Animation < 0 ? 0 : motifSprites.AnimationLength(style.Animation);
        duration = animation > 0 ? animation : Math.Max(0, style.Time);
        var result = new ScreenpackColorFade(style, entering, animation);
        if (result.IsActive && style.Sound.IsEnabled) playCue(style.Sound);
        return result;
    }

    private void DrawFade()
    {
        if (fade.AnimationTick is not { } frame || fadeCover.Size.X <= 0 || fadeCover.Size.Y <= 0) return;
        var style = FadeStyle;
        var size = style.AnimationLocalSize;
        if (size.X <= 0 || size.Y <= 0) size = layout.LocalSize;
        var viewport = GodotScreenpackViewport.ForAnimation(fadeCover.Size, size);
        motifSprites.DrawAnimation(fadeCover, style.Animation, viewport.At(Vector2.Zero), viewport.Scale, frame);
    }

    private sealed record CharacterArt(GodotScreenpackSprite Painter, float Scale);
}
