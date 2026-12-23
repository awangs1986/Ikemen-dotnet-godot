// Ikemen GO v1.0.0 font.go TextSprite.SetLocalcoordChar, ApplyScaleRatio and Draw.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Numerics = System.Numerics;

namespace Ikemen.Godot;

/// <summary>Draws authored combat text in fixed screen space, independent of the camera and debug overlay.</summary>
public sealed class GodotFightText : IDisposable
{
    private readonly Node host;
    private readonly GodotScreenpackText fonts;
    private readonly DesktopDebugDisplaySettings debug;
    private readonly Control[] passes = new Control[4];
    private readonly List<TextPlane>[] planes = [[], [], [], []];
    private readonly GodotScreenpackProjection projection = new();
    private IReadOnlyList<FightTextFrame> texts = [];
    private Vector2 size;
    private bool hideWithBars;
    private bool disposed;

    public GodotFightText(Node host, DesktopStartupPlan startup)
    {
        this.host = host;
        fonts = new(startup);
        debug = DesktopDebugDisplaySettings.Load(startup);
        host.TreeExiting += OnHostTreeExiting;
        for (int layer = -1; layer <= 2; layer++)
        {
            var surface = new Control
            {
                Name = $"CombatText{layer + 1}",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                ZIndex = GodotFightDrawOrder.ScriptText(layer),
            };
            passes[layer + 1] = surface;
            host.AddChild(surface);
        }
    }

    private void OnHostTreeExiting() => Dispose();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (GodotObject.IsInstanceValid(host)) host.TreeExiting -= OnHostTreeExiting;
        for (int layer = 0; layer < planes.Length; layer++)
        {
            foreach (var plane in planes[layer]) plane.Dispose();
            planes[layer].Clear();
        }
        projection.Dispose();
        fonts.Dispose();
    }

    public void Present(IReadOnlyList<FightTextFrame>? frame, Vector2 canvasSize)
    {
        if (frame is null && texts.Count == 0) return;
        texts = frame ?? [];
        size = canvasSize;
        RefreshPlanes();
    }

    public void SetBarsHidden(bool hidden)
    {
        if (hideWithBars == hidden) return;
        hideWithBars = hidden;
        RefreshPlanes();
    }

    private sealed class TextPlane(Control surface)
    {
        public Control Surface { get; } = surface;
        public GodotFighterPaletteEffect BitmapPalette { get; } = new(surface);
        public GodotTrueTypePaletteEffect TrueTypePalette { get; } = new(surface);
        public FightTextFrame? Frame { get; set; }
        private bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (GodotObject.IsInstanceValid(Surface))
            {
                Surface.TreeExiting -= Dispose;
                Surface.Material = null;
            }
            BitmapPalette.Dispose();
            TrueTypePalette.Dispose();
        }
    }

    private void RefreshPlanes()
    {
        Span<int> count = stackalloc int[4];
        count.Clear();
        foreach (var item in texts)
        {
            int layer = item.Layer + 1;
            if ((uint)layer >= (uint)planes.Length || item.HideWithBars && hideWithBars) continue;
            var list = planes[layer];
            int index = count[layer]++;
            if (index == list.Count)
            {
                var plane = new TextPlane(new Control
                {
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                });
                plane.Surface.Draw += () => Draw(plane);
                plane.Surface.TreeExiting += plane.Dispose;
                passes[layer].AddChild(plane.Surface);
                list.Add(plane);
            }
            var active = list[index];
            active.Frame = item;
            active.Surface.Visible = true;
            active.Surface.QueueRedraw();
        }
        for (int layer = 0; layer < planes.Length; layer++)
            for (int i = count[layer]; i < planes[layer].Count; i++)
            {
                planes[layer][i].Frame = null;
                planes[layer][i].Surface.Visible = false;
            }
    }

    private void Draw(TextPlane plane)
    {
        if (size.Y <= 0 || plane.Frame is not { } item) return;
        Control surface = plane.Surface;
        float viewportScale = size.Y / 240;
        float gameWidth = size.X / viewportScale;
        float offset = (gameWidth - 320) / 2 - MathF.Floor(Math.Max(0, gameWidth - 320) / 2);
        float coordinateScale = size.X / item.LocalCoordinateWidth;
        var anchor = new Vector2(item.X * coordinateScale + offset * viewportScale, item.Y * coordinateScale);
        if (item.Alignment == -1 && item.AlignmentWidth > 0)
            anchor.X += size.X / item.AlignmentWidth - coordinateScale;
        int rgba = item.ColorRgba ?? -1;
        bool useCharacterFont = item.FontFile is not null;
        string? file = item.FontFile ?? debug.Font;
        if (string.IsNullOrWhiteSpace(file)) return;
        float scaleX = item.FontScaleX ?? (item.AbsoluteScaleX ? 1 : debug.FontScale);
        float scaleY = item.FontScaleY ?? (item.AbsoluteScaleY ? 1 : debug.FontScale);
        var style = new ScreenpackTextStyle(new(true, -1, file, item.Bank, item.Alignment,
            (rgba >> 24) & 255, (rgba >> 16) & 255, (rgba >> 8) & 255, rgba & 255, item.FontHeight ?? -1)
            { FileIsResolved = useCharacterFont }, Numerics.Vector2.Zero,
            new(item.ScaleX * scaleX, item.ScaleY * scaleY), new(320, 240), 0, null)
        {
            BitmapXShear = -item.XShear
        };

        string text = VisibleText(item);
        var rotation = new ScreenpackSpriteRotation(item.Angle, item.XAngle, item.YAngle, item.Projection, item.FocalLength);
        // A draw item owns its projection material; other texts on the same layer
        // cannot overwrite its inverse-plane uniforms. Complex layout uses the glyph path.
        if (item.PaletteEffect is null)
        {
            plane.BitmapPalette.Show(null);
            plane.TrueTypePalette.Show(null);
            if (item.Projection != ScreenpackProjection.Orthographic && item.SpacingX == 0 && item.XShear == 0 &&
                fonts.DrawProjectedBitmapLine(surface, style, text, anchor, coordinateScale, rotation, projection))
                return;
            projection.ClearMaterial(surface);
        }
        else
        {
            projection.ClearMaterial(surface);
            if (fonts.IsBitmap(style))
            {
                plane.TrueTypePalette.Show(null);
                plane.BitmapPalette.Show(item.PaletteEffect);
            }
            else
            {
                plane.BitmapPalette.Show(null);
                plane.TrueTypePalette.Show(item.PaletteEffect);
            }
        }
        fonts.DrawSpaced(surface, style, text, anchor, coordinateScale,
            new(MathF.Round(item.SpacingX, MidpointRounding.AwayFromZero), item.SpacingY), rotation);
    }

    private static string VisibleText(FightTextFrame item)
    {
        string text = item.Text.Replace("\t", "    ").Replace("\\n", "\n");
        if (item.VisibleCharacters is not { } remaining) return text;
        var visible = new StringBuilder();
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) visible.Append('\n');
            string line = lines[i];
            var bytes = Encoding.UTF8.GetBytes(line);
            int count = Math.Min(bytes.Length, remaining);
            visible.Append(Encoding.UTF8.GetString(bytes, 0, count));
            remaining -= count;
            if (remaining == 0) break;
        }
        return visible.ToString();
    }
}
