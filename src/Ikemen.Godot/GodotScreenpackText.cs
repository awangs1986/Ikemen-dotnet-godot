// Screenpack text placement from Ikemen GO v1.0.0 src/font.go.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Sprites;

namespace Ikemen.Godot;

/// <summary>Draws text in its authored Screenpack font, using bitmap glyphs or a TrueType font file.</summary>
public sealed class GodotScreenpackText(DesktopStartupPlan startup) : IDisposable
{
    private const string FilteredBitmapShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_premul_alpha;

        varying vec4 glyph_tint;

        void vertex() {
            glyph_tint = COLOR;
            mat4 local_to_canvas = CANVAS_MATRIX * MODEL_MATRIX;
            float y = (local_to_canvas * vec4(VERTEX, 0.0, 1.0)).y;
            const float subpixel = 1.0 / 256.0;
            if (local_to_canvas[0].x != 0.0 && local_to_canvas[1].y != 0.0) {
                // Match coverage on pixel-center edges. A sheared side can meet a
                // pixel center between its vertices, so bias the entire side left.
                float dx = local_to_canvas[1].x != 0.0 ? -subpixel : 0.0;
                float dy = abs(fract(y) - 0.5) < subpixel * 0.5 ? subpixel / local_to_canvas[1].y : 0.0;
                vec2 offset = vec2((dx - local_to_canvas[1].x * dy) / local_to_canvas[0].x, dy);
                VERTEX += offset;
                // Move coverage only. Preserve the source samples at each destination pixel.
                UV += offset * TEXTURE_PIXEL_SIZE;
            }
        }

        vec4 interpolate_bytes(vec4 first, vec4 second, float weight) {
            return first + roundEven((second - first) * weight);
        }

        void fragment() {
            // Match the Windows reference sampler's eight fractional bits and
            // the byte rounding after each axis of bilinear interpolation.
            ivec2 size = textureSize(TEXTURE, 0);
            vec2 texel_position = roundEven(UV * vec2(size) * 256.0) / 256.0 - 0.5;
            ivec2 origin = ivec2(floor(texel_position));
            vec2 weight = fract(texel_position);
            ivec2 first = clamp(origin, ivec2(0), size - 1);
            ivec2 last = clamp(origin + 1, ivec2(0), size - 1);
            vec4 top = interpolate_bytes(roundEven(texelFetch(TEXTURE, first, 0) * 255.0),
                roundEven(texelFetch(TEXTURE, ivec2(last.x, first.y), 0) * 255.0), weight.x);
            vec4 bottom = interpolate_bytes(roundEven(texelFetch(TEXTURE, ivec2(first.x, last.y), 0) * 255.0),
                roundEven(texelFetch(TEXTURE, last, 0) * 255.0), weight.x);
            vec4 tinted = glyph_tint * interpolate_bytes(top, bottom, weight.y);
            // Resolve half-byte ties before the framebuffer sees a normalized color.
            COLOR = roundEven(tinted) / 255.0;
        }
        """;

    private readonly Dictionary<FontReference, FontAsset?> fonts = new();

    public void Dispose()
    {
        foreach (var font in fonts.Values) font?.Dispose();
        fonts.Clear();
    }

    internal static ShaderMaterial CreateFilteredBitmapMaterial() =>
        new() { Shader = new Shader { Code = FilteredBitmapShader } };

    public bool CanDraw(ScreenpackTextStyle style) => style.Font.IsDisabled || Resolve(style.Font) is not null;

    internal bool IsBitmap(ScreenpackTextStyle style) => Resolve(style.Font)?.Definition.Kind == ScreenpackFontKind.Bitmap;

    internal int FontHeight(ScreenpackTextStyle style) => Resolve(style.Font)?.Definition.Size.Y ?? 0;

    internal int LineHeight(ScreenpackTextStyle style) => Resolve(style.Font)?.Definition is { } font
        ? font.Size.Y + font.Spacing.Y : 0;

    /// <summary>Measures the widest line in canvas coordinates. Returns null if the font is unavailable.</summary>
    public float? Measure(ScreenpackTextStyle style, string text, float coordScale) => Measure(style, text, coordScale, 0);

    internal float? Measure(ScreenpackTextStyle style, string text, float coordScale, float extraSpacing)
    {
        if (style.Font.IsDisabled) return 0;
        var font = Resolve(style.Font);
        if (font is null) return null;
        float width = 0;
        foreach (var line in Lines(text))
        {
            string display = font.Normalize(line, style.Font.Bank);
            width = Math.Max(width, font.MeasureWithSpacing(display, style.Font.Bank, extraSpacing));
        }
        return width * Math.Abs(style.Scale.X * coordScale);
    }

    /// <summary>Draws during a canvas draw callback. The anchor excludes the style's authored offset.</summary>
    public bool Draw(Control canvas, ScreenpackTextStyle style, string text, Vector2 anchor, float coordScale) =>
        Draw(canvas, style, text, anchor, coordScale, isFightText: false, filterTrueColor: false);

    internal bool DrawSpaced(Control canvas, ScreenpackTextStyle style, string text, Vector2 anchor, float coordScale,
        Vector2 spacing, ScreenpackSpriteRotation rotation = default) =>
        Draw(canvas, style, text, anchor, coordScale, isFightText: false, filterTrueColor: false, spacing, rotation);

    internal bool DrawFightName(Control canvas, ScreenpackTextStyle style, string text, Vector2 anchor, float coordScale,
        bool filterTrueColor) => Draw(canvas, style, text, anchor, coordScale, isFightText: true, filterTrueColor);

    private bool Draw(Control canvas, ScreenpackTextStyle style, string text, Vector2 anchor, float coordScale,
        bool isFightText, bool filterTrueColor, Vector2 spacing = default, ScreenpackSpriteRotation rotation = default)
    {
        if (style.Font.IsDisabled) return true;
        var font = Resolve(style.Font);
        if (font is null) return false;
        Vector2 scale = new(style.Scale.X * coordScale, style.Scale.Y * coordScale);
        if (text.Length == 0 || scale.X == 0 || scale.Y == 0) return true;
        anchor += new Vector2(style.Offset.X, style.Offset.Y) * coordScale;
        if (!isFightText && style.Font.Alignment == -1) anchor.X += coordScale;

        var paint = style.Font;
        Color color = font.Definition.Kind == ScreenpackFontKind.Bitmap
            ? new Color(BitmapMultiplier(paint.Red), BitmapMultiplier(paint.Green), BitmapMultiplier(paint.Blue),
                Channel(paint.Alpha) / 255f)
            : Color.Color8(Channel(paint.Red), Channel(paint.Green), Channel(paint.Blue), Channel(paint.Alpha));
        float lineStep = (font.Definition.Size.Y + font.Definition.Spacing.Y + spacing.Y) * scale.Y;
        foreach (var line in Lines(text))
        {
            string display = font.Normalize(line, style.Font.Bank);
            if (display.Length != 0)
                font.Draw(canvas, display, anchor, scale, style.Font.Bank, style.Font.Alignment, color,
                    filterTrueColor || style.BitmapLinearSampling, spacing.X, style.BitmapXShear, rotation);
            anchor.Y += lineStep;
        }
        return true;
    }

    /// <summary>Projects an authored bitmap caption as one plane about its unaligned text origin.</summary>
    internal bool DrawProjectedBitmapLine(Control canvas, ScreenpackTextStyle style, string text, Vector2 anchor,
        float coordScale, ScreenpackSpriteRotation rotation, GodotScreenpackProjection projection)
    {
        if (style.Font.IsDisabled) return true;
        var font = Resolve(style.Font);
        var scale = new Vector2(style.Scale.X, style.Scale.Y) * coordScale;
        string[] lines = Lines(text);
        if (font?.Definition.Kind != ScreenpackFontKind.Bitmap || lines.Length != 1 || scale.X <= 0 || scale.Y <= 0)
            return false;

        var paint = style.Font;
        string line = font.Normalize(lines[0], paint.Bank);
        if (font.ComposeBitmapLine(line, paint.Bank) is not { } bitmap) return true;
        anchor += new Vector2(style.Offset.X, style.Offset.Y) * coordScale;
        if (paint.Alignment == -1) anchor.X += coordScale;
        var offset = font.Definition.Offset;
        var pivot = anchor + new Vector2(offset.X, offset.Y - font.Definition.Size.Y + 1) * scale;
        var origin = pivot + new Vector2(offset.X + bitmap.Offset.X - font.AlignmentShift(line, paint.Alignment),
            offset.Y + bitmap.Offset.Y) * scale;
        var tint = new Color(BitmapMultiplier(paint.Red), BitmapMultiplier(paint.Green), BitmapMultiplier(paint.Blue),
            Channel(paint.Alpha) / 255f);
        projection.Draw(canvas, bitmap.Texture, rotation, origin, bitmap.Texture.GetSize() * scale, pivot, Vector2.Zero, tint);
        return true;
    }

    private FontAsset? Resolve(ScreenpackMenuFont style)
    {
        if (style.File is null && style.Index < 0) return null;
        var key = new FontReference(style.File, style.File is null ? style.Index : -1, style.Height, style.FileIsResolved);
        if (fonts.TryGetValue(key, out var cached)) return cached;
        try
        {
            var definition = key.File is { } file
                ? key.Resolved ? ScreenpackFont.LoadResolved(startup, file, key.Height) : ScreenpackFont.Load(startup, file, key.Height)
                : ScreenpackFont.Load(startup, key.Slot);
            if (definition is null)
                GD.PushWarning($"{startup.MotifPath}: Screenpack font slot {key.Slot} is undefined.");
            else
                cached = new(definition);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException)
        {
            GD.PushWarning($"{startup.MotifPath}: could not load Screenpack font '{key.File ?? $"slot {key.Slot}"}': {error.Message}");
        }
        fonts.Add(key, cached);
        return cached;
    }

    private static string[] Lines(string text) =>
        text.Replace("\t", "    ", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal).Split('\n');

    private static byte Channel(int value) => (byte)Math.Clamp(value, 0, 255);

    // Go's bitmap font colors use the integer PalFX multiplier with 256 as unity.
    private static float BitmapMultiplier(int value) => (256 * Channel(value) / 255) / 256f;

    private readonly record struct FontReference(string? File, int Slot, int Height, bool Resolved);
    private sealed record BitmapLine(Texture2D Texture, Vector2I Offset);

    private sealed class FontAsset : IDisposable
    {
        // Palette bank changes pixel colors. Sprite bank changes which glyph is found.
        private readonly Dictionary<(int Group, int Number, int Palette, bool FilterTrueColor), Texture2D> textures = new();
        private readonly Dictionary<(string Text, int Bank), BitmapLine?> bitmaps = new();
        private readonly FontFile? trueType;
        private readonly float missingTrueTypeAdvance;
        private readonly Dictionary<int, float> trueTypeAdvances = new();

        public void Dispose()
        {
            foreach (var texture in textures.Values)
            {
                if (texture is CanvasTexture canvasTexture) canvasTexture.DiffuseTexture?.Dispose();
                texture.Dispose();
            }
            textures.Clear();
            foreach (var line in bitmaps.Values) line?.Texture.Dispose();
            bitmaps.Clear();
            trueType?.Dispose();
        }

        public ScreenpackFont Definition { get; }

        public FontAsset(ScreenpackFont definition)
        {
            Definition = definition;
            if (definition.Kind != ScreenpackFontKind.TrueType || !definition.HasGlyphPayload) return;
            if (definition.Size.Y == 0)
                throw new InvalidDataException($"{definition.DefinitionPath}: TrueType font height must be positive.");
            var font = new FontFile
            {
                Data = definition.TrueTypeData.ToArray(),
                AllowSystemFallback = false,
                Oversampling = 1,
                Hinting = TextServer.Hinting.Normal,
                SubpixelPositioning = TextServer.SubpixelPositioning.Disabled,
                KeepRoundingRemainders = false,
            };
            if (font.GetSupportedChars().Length == 0)
            {
                font.Dispose();
                throw new InvalidDataException($"{definition.FilePath}: the TrueType font contains no supported characters.");
            }
            trueType = font;
            missingTrueTypeAdvance = SfntGlyphMetrics.MissingGlyphAdvance(definition.TrueTypeData.Span, definition.Size.Y);
        }

        public string Normalize(string line, int bank)
        {
            if (trueType is not null || !Definition.HasGlyphPayload) return line;
            var display = new StringBuilder(line.Length);
            foreach (var character in line.EnumerateRunes())
                display.Append(character.Value == ' ' || Definition.FindGlyph(character, bank) is not null
                    ? character.ToString() : " ");
            return display.ToString();
        }

        public float Measure(string line, int bank)
        {
            if (trueType is not { } font)
                return Definition.Kind == ScreenpackFontKind.TrueType ? 0
                    : Definition.MeasureBitmap(line, Definition.BankType == ScreenpackFontBank.Sprite ? bank : 0);

            float width = 0;
            foreach (var glyph in line.EnumerateRunes()) width += TrueTypeAdvance(font, glyph);
            return width;
        }

        public float MeasureWithSpacing(string line, int bank, float extraSpacing)
        {
            if (!Definition.HasGlyphPayload)
                return Definition.Kind == ScreenpackFontKind.TrueType ? 0
                    : Definition.MeasureBitmap(line, bank, (int)MathF.Round(extraSpacing, MidpointRounding.AwayFromZero));
            float width = Measure(line, bank);
            if (extraSpacing == 0) return width;
            int characters = 0;
            foreach (var _ in line.EnumerateRunes()) characters++;
            return width + Math.Max(0, characters - 1) * extraSpacing;
        }

        private float TrueTypeAdvance(FontFile font, Rune glyph)
        {
            if (trueTypeAdvances.TryGetValue(glyph.Value, out float advance)) return advance;
            // Ikemen rounds each fully hinted glyph's advance to a whole pixel before moving the pen.
            // Go keeps the face's missing-glyph advance even when it cannot draw that rune.
            // Do not use the fallback on a supported zero-width character.
            float width = font.HasChar(glyph.Value)
                ? font.GetCharSize(glyph.Value, Definition.Size.Y).X
                : missingTrueTypeAdvance;
            advance = MathF.Floor(width + .5f);
            trueTypeAdvances.Add(glyph.Value, advance);
            return advance;
        }

        public void Draw(Control canvas, string line, Vector2 position, Vector2 scale, int bank, int alignment, Color color,
            bool filterTrueColor, float extraSpacing, float bitmapXShear, ScreenpackSpriteRotation rotation)
        {
            if (!Definition.HasGlyphPayload) return;
            position.X += Definition.Offset.X * scale.X;
            if (trueType is { } font)
            {
                float pen = -AlignmentShift(line, alignment, extraSpacing);
                if (rotation.IsRotated)
                    canvas.DrawSetTransformMatrix(RotateTextPlane(position, rotation) *
                        new Transform2D(new(scale.X, 0), new(0, scale.Y), position));
                else canvas.DrawSetTransform(position, scale: scale);
                try
                {
                    // The original renderer draws this run in rune order. Shaping would apply
                    // pair kerning and ligatures that also change its alignment width.
                    Rid item = canvas.GetCanvasItem();
                    foreach (var glyph in line.EnumerateRunes())
                    {
                        // Go's padded TrueType glyph quads move the effective baseline up two texels.
                        font.DrawChar(item, new Vector2(pen, -2), glyph.Value, Definition.Size.Y, color);
                        pen += TrueTypeAdvance(font, glyph) + extraSpacing;
                    }
                }
                finally
                {
                    canvas.DrawSetTransformMatrix(Transform2D.Identity);
                }
                return;
            }

            // The original text sprite negates the authored shear and compensates for
            // the font's vertical offset before shearing each glyph about its top edge.
            float shear = -bitmapXShear;
            position.X -= shear * Definition.Offset.Y * scale.Y;
            position.Y += (Definition.Offset.Y - Definition.Size.Y + 1) * scale.Y;
            // Keep the unaligned baseline as the line's pivot; the pen, spacing and
            // glyph axes remain in their own coordinates before applying rotation.
            var rotationTransform = RotateTextPlane(position, rotation);
            var horizontal = new Vector2(scale.X, 0);
            var vertical = new Vector2(shear * scale.Y, scale.Y);
            // Flipping mirrors the glyph quad. Alignment, axes and pen advances use the scale magnitude.
            Vector2 axisScale = scale.Abs();
            position.X -= AlignmentShift(line, alignment, extraSpacing) * axisScale.X;
            int palette = Definition.BankType == ScreenpackFontBank.Sprite ? 0 : Math.Max(0, bank);
            foreach (var character in line.EnumerateRunes())
            {
                var sprite = Definition.FindGlyph(character, bank);
                if (sprite is { Width: > 0, Height: > 0 } && !sprite.PixelData.IsEmpty)
                {
                    Vector2 origin = position - new Vector2(sprite.AxisX, sprite.AxisY) * axisScale;
                    var texture = GetTexture(sprite, palette, filterTrueColor);
                    var glyphTransform = new Transform2D(horizontal, vertical, origin);
                    canvas.DrawSetTransformMatrix(rotation.IsRotated ? rotationTransform * glyphTransform : glyphTransform);
                    try
                    {
                        var tint = filterTrueColor ? new Color(color.R * color.A, color.G * color.A, color.B * color.A, color.A) : color;
                        canvas.DrawTexture(texture, Vector2.Zero, tint);
                    }
                    finally
                    {
                        canvas.DrawSetTransformMatrix(Transform2D.Identity);
                    }
                }
                int advance = character.Value == ' ' ? Definition.Size.X : sprite?.Width ?? 0;
                position.X += (advance + Definition.Spacing.X + extraSpacing) * axisScale.X;
            }
        }

        private static Transform2D RotateTextPlane(Vector2 pivot, ScreenpackSpriteRotation rotation)
        {
            if (!rotation.IsRotated) return Transform2D.Identity;
            var matrix = System.Numerics.Matrix4x4.CreateRotationZ(Mathf.DegToRad(rotation.Angle)) *
                System.Numerics.Matrix4x4.CreateRotationY(Mathf.DegToRad(rotation.YAngle)) *
                System.Numerics.Matrix4x4.CreateRotationX(-Mathf.DegToRad(rotation.XAngle));
            var x = new Vector2(matrix.M11, -matrix.M12);
            var y = new Vector2(-matrix.M21, matrix.M22);
            return new(x, y, pivot - x * pivot.X - y * pivot.Y);
        }

        public BitmapLine? ComposeBitmapLine(string line, int bank)
        {
            if (bitmaps.TryGetValue((line, bank), out var bitmap)) return bitmap;
            Rect2I? bounds = null;
            int pen = 0;
            var glyphs = new List<(IndexedSprite Sprite, Rect2I Area)>();
            foreach (var character in line.EnumerateRunes())
            {
                var sprite = Definition.FindGlyph(character, bank);
                if (sprite is { Width: > 0, Height: > 0 } && !sprite.PixelData.IsEmpty)
                {
                    var area = new Rect2I(pen - sprite.AxisX, -sprite.AxisY, sprite.Width, sprite.Height);
                    bounds = bounds is { } total ? total.Merge(area) : area;
                    glyphs.Add((sprite, area));
                }
                int advance = character.Value == ' ' ? Definition.Size.X : sprite?.Width ?? 0;
                pen += advance + Definition.Spacing.X;
            }
            if (bounds is { } size)
            {
                int palette = Definition.BankType == ScreenpackFontBank.Sprite ? 0 : Math.Max(0, bank);
                using var image = Image.CreateEmpty(size.Size.X, size.Size.Y, false, Image.Format.Rgba8);
                foreach (var (sprite, area) in glyphs)
                {
                    using var pixels = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8,
                        Definition.DecodeGlyph(sprite, palette));
                    image.BlendRect(pixels, new Rect2I(Vector2I.Zero, area.Size), area.Position - size.Position);
                }
                bitmap = new(ImageTexture.CreateFromImage(image), size.Position);
            }
            return bitmaps[(line, bank)] = bitmap;
        }

        // Ikemen uses sprite group 0 to align bitmap draws even when drawing a different bank.
        public float AlignmentShift(string line, int alignment, float extraSpacing = 0) =>
            alignment > 0 ? 0 : MeasureWithSpacing(line, bank: 0, extraSpacing) * (alignment == 0 ? 0.5f : 1);

        private Texture2D GetTexture(IndexedSprite sprite, int palette, bool filterTrueColor)
        {
            var key = (sprite.Group, sprite.Number, palette, filterTrueColor);
            if (textures.TryGetValue(key, out var texture)) return texture;
            byte[] rgba = Definition.DecodeGlyph(sprite, palette);
            if (filterTrueColor) GodotScreenpackSprite.PremultiplyAlpha(rgba);
            using var image = Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, rgba);
            var pixels = ImageTexture.CreateFromImage(image);
            texture = filterTrueColor && sprite.IsTrueColor
                ? new CanvasTexture { DiffuseTexture = pixels, TextureFilter = CanvasItem.TextureFilterEnum.Linear }
                : pixels;
            textures.Add(key, texture);
            return texture;
        }
    }
}
