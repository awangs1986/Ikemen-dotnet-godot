using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Paints the current match dialogue in the active Screenpack's authored 2D layout.</summary>
public sealed class GodotFightDialogue : IDisposable
{
    private readonly GodotScreenpackSprite motifSprites;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackProjection projection = new();
    private readonly ScreenpackDialogueStyle layout;
    private readonly Dictionary<int, Lazy<Portrait?>> portraits = new();
    private readonly Side[] sides;
    private CombatFrame? shown;
    private int backgroundTick, activeTick;
    private bool disposed;

    public GodotFightDialogue(Node host, DesktopStartupPlan startup, ScreenpackDialogueStyle layout, MatchDefinition definition,
        int player1Palette, int player2Palette)
        : this(host, new ScreenpackAssets(startup), layout, definition, player1Palette, player2Palette) { }

    public GodotFightDialogue(Node host, ScreenpackAssets assets, ScreenpackDialogueStyle layout, MatchDefinition definition,
        int player1Palette, int player2Palette)
        : this(host, assets, layout, definition.Setup, player1Palette, player2Palette)
    {
        foreach (int slot in definition.ActivePlayerSlots)
        {
            if (slot <= 2) continue;
            var source = definition.GetFighterSource(slot);
            RegisterPortrait(slot, assets.Startup, source.DefinitionPath, source.Palette ?? 1);
        }
    }

    public GodotFightDialogue(Node host, DesktopStartupPlan startup, ScreenpackDialogueStyle layout, MatchSetup setup,
        int player1Palette, int player2Palette)
        : this(host, new ScreenpackAssets(startup), layout, setup, player1Palette, player2Palette) { }

    private GodotFightDialogue(Node host, ScreenpackAssets assets, ScreenpackDialogueStyle layout, MatchSetup setup,
        int player1Palette, int player2Palette)
    {
        this.layout = layout;
        motifSprites = new(assets);
        var startup = assets.Startup;
        text = new(startup);
        var left = layout.Player1;
        var right = layout.Player2;
        // Decode the shared motif bank before the battle starts sampling input.
        if (left.Background.HasArt || right.Background.HasArt || left.Active.HasArt || right.Active.HasArt)
            motifSprites.Preload();
        RegisterPortrait(1, startup, setup.Player1, player1Palette);
        RegisterPortrait(2, startup, setup.Player2, player2Palette);
        var leftBackground = new Paint(host, "DialogueP1Background", left.Background.Layer);
        var rightBackground = new Paint(host, "DialogueP2Background", right.Background.Layer);
        var leftFace = new Paint(host, "DialogueP1Face", left.Face.Layer);
        var rightFace = new Paint(host, "DialogueP2Face", right.Face.Layer);
        var leftName = new Paint(host, "DialogueP1Name", left.Name.Layer);
        var rightName = new Paint(host, "DialogueP2Name", right.Name.Layer);
        var leftText = new Paint(host, "DialogueP1Text", left.Text.Layer);
        var rightText = new Paint(host, "DialogueP2Text", right.Text.Layer);
        var leftActive = new Paint(host, "DialogueP1Active", left.Active.Layer);
        var rightActive = new Paint(host, "DialogueP2Active", right.Active.Layer);
        sides = [new(leftBackground, leftFace, leftName, leftText, leftActive),
            new(rightBackground, rightFace, rightName, rightText, rightActive)];

    }

    private void RegisterPortrait(int slot, DesktopStartupPlan startup, string path, int palette)
    {
        portraits.Add(slot, new(() =>
        {
            var portrait = SelectPortraits.Load(startup, path);
            if (portrait.GetPreviewArchive(applyPalette: true) is not { } sprites) return null;
            return new(new(sprites, portrait.Actions), new(sprites, portrait.Actions), palette,
                portrait.PortraitScale * layout.LocalSize.X / portrait.LocalWidth);
        }));
    }

    private Portrait? PortraitFor(int slot) => portraits.GetValueOrDefault(slot)?.Value;

    public void Present(CombatFrame frame, Vector2 size)
    {
        var current = frame.Dialogue;
        if (!ReferenceEquals(shown, frame))
        {
            if (current is { }) Advance(shown?.Dialogue, current);
            shown = frame;
        }

        if (current is null)
        {
            foreach (var side in sides) side.Hide();
            return;
        }

        ShowSide(0, layout.Player1, current.OwnerSlot, current.FirstName, current.FirstText);
        ShowSide(1, layout.Player2, current.OpponentSlot, current.SecondName, current.SecondText);

        void ShowSide(int index, ScreenpackDialogueSideStyle style, int defaultSlot, string name, string line)
        {
            var side = sides[index];
            DrawArt(side.Background, style.Background, motifSprites, backgroundTick);
            if (!current.TextVisible)
            {
                side.Face.Hide();
                side.Name.Hide();
                side.Text.Hide();
                side.Active.Hide();
                return;
            }

            bool talking = current.TalkingSide == index + 1;
            var idle = PortraitStyle(style.Face, side.Idle);
            var active = PortraitStyle(style.ActiveFace, side.Talking);
            var face = talking && Available(active, defaultSlot) ? active : idle;
            int slot = face.Selection?.Slot ?? defaultSlot;
            var portrait = face.Art.HasArt ? PortraitFor(slot) : null;
            if (portrait is not null)
            {
                var art = face.Art with { Sprite = face.Art.Sprite with { Scale = face.Art.Sprite.Scale * portrait.Scale } };
                DrawArt(side.Face, art, portrait.Painter, side.FaceTick, portrait.Palette);
            }
            else side.Face.Hide();
            DrawText(side.Name, style.Name, name);
            DrawText(side.Text, style.Text, line, style.TextSpacing);
            if (current.ActiveSide == index + 1) DrawArt(side.Active, style.Active, motifSprites, activeTick);
            else side.Active.Hide();
        }

        void DrawArt(Paint paint, ScreenpackDialogueArt art, GodotScreenpackSprite sprites, int tick, int palette = 0)
        {
            if (!art.HasArt) { paint.Hide(); return; }
            var display = sprites.DisplayAt(art.Sprite, tick);
            bool additive = display.Blend == AirBlend.Add;
            paint.SetBlend(additive ? display : null, art.Sprite.Rotation.IsRotated);
            paint.Show(size, art.LocalSize, art.Window, art.Layer,
                (canvas, origin, scale) => sprites.DrawLayer(projection, canvas, art.Sprite, origin, scale, tick, palette,
                    airTransform: true, premultiplied: additive));
        }

        void DrawText(Paint paint, ScreenpackTextStyle style, string content, MotifVector? spacing = null)
        {
            if (style.Font.IsDisabled || content.Length == 0) { paint.Hide(); return; }
            paint.Show(size, style.LocalSize, style.Window, style.Layer,
                (canvas, origin, scale) =>
                {
                    if (spacing is { } gap)
                    {
                        // The original rounds only the horizontal pen increment, before scaling.
                        text.DrawSpaced(canvas, style, content, origin, scale,
                            new Vector2(MathF.Round(gap.X, MidpointRounding.AwayFromZero), gap.Y));
                    }
                    else text.Draw(canvas, style, content, origin, scale);
                });
        }

        bool Available((ScreenpackDialogueArt Art, PortraitSelection? Selection) face, int defaultSlot) =>
            face.Art.HasArt && PortraitFor(face.Selection?.Slot ?? defaultSlot) is { } graphics
            && graphics.Lookup.Sample(face.Art.Sprite, 0) is not null;
    }

    private void Advance(DialogueFrame? previous, DialogueFrame current)
    {
        if (previous is null)
        {
            backgroundTick = activeTick = 0;
            foreach (var side in sides)
            {
                side.Idle = side.Talking = null;
                side.FaceTick = 0;
            }
        }
        else
        {
            backgroundTick++;
            activeTick = previous.ActiveSide == current.ActiveSide ? activeTick + 1 : 0;
            for (int index = 0; index < sides.Length; index++)
            {
                bool changed = (previous.TalkingSide == index + 1) != (current.TalkingSide == index + 1);
                var side = sides[index];
                side.FaceTick = previous.TextVisible && !changed ? side.FaceTick + 1 : 0;
            }
        }

        foreach (var cue in current.Cues)
        {
            if (cue.Kind is not ("face" or "faceactive") || cue.Side is < 1 or > 2
                || cue.Arguments.Count == 0 || !Integer(cue.Arguments[0], out int group)) continue;
            int number = cue.Arguments.Count > 1 && Integer(cue.Arguments[1], out int sprite) ? sprite : -1;
            var side = sides[cue.Side - 1];
            var style = cue.Side == 1 ? layout.Player1 : layout.Player2;
            var reference = new PortraitSelection(cue.PlayerSlot, group, number);
            bool talking = cue.Kind == "faceactive";
            var face = PortraitStyle(talking ? style.ActiveFace : style.Face, reference).Art;
            if (PortraitFor(cue.PlayerSlot)?.Lookup.Sample(face.Sprite, 0) is null) continue;
            if (talking) side.Talking = reference;
            else side.Idle = reference;
            side.FaceTick = 0;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var side in sides) side.Dispose();
        foreach (var lazy in portraits.Values)
            if (lazy.IsValueCreated) lazy.Value?.Painter.Dispose();
        portraits.Clear();
        motifSprites.Dispose();
        text.Dispose();
        projection.Dispose();
    }

    private static bool Integer(string value, out int number) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

    private static (ScreenpackDialogueArt Art, PortraitSelection? Selection) PortraitStyle(ScreenpackDialogueArt source,
        PortraitSelection? selection) => selection is { } face
        ? (source with { Sprite = source.Sprite with { Animation = face.Number < 0 ? face.Group : -1,
            Group = face.Number < 0 ? -1 : face.Group, Number = face.Number } }, face)
        : (source, null);

    private sealed record Portrait(GodotScreenpackSprite Painter, ScreenpackSprites Lookup, int Palette, float Scale);
    private sealed record PortraitSelection(int Slot, int Group, int Number);

    private sealed record Side(Paint Background, Paint Face, Paint Name, Paint Text, Paint Active)
    {
        internal PortraitSelection? Idle { get; set; }
        internal PortraitSelection? Talking { get; set; }
        internal int FaceTick { get; set; }

        internal void Hide()
        {
            Background.Hide();
            Face.Hide();
            Name.Hide();
            Text.Hide();
            Active.Hide();
        }

        internal void Dispose()
        {
            Background.Dispose();
            Face.Dispose();
            Name.Dispose();
            Text.Dispose();
            Active.Dispose();
        }
    }

    private sealed class Paint
    {
        private readonly Control clip;
        private readonly Control canvas = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        private Action<Control, Vector2, float>? draw;
        private CanvasItemMaterial? additiveMaterial;
        private Vector2 origin;
        private float scale;
        private bool disposed;

        internal Paint(Node host, string name, int layer)
        {
            clip = new() { Name = name, Visible = false, ClipContents = true,
                MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = Depth(layer) };
            host.AddChild(clip);
            clip.AddChild(canvas);
            canvas.Draw += Draw;
        }

        internal void Show(Vector2 size, MotifVector localSize, ScreenpackMenuWindow? window, int layer,
            Action<Control, Vector2, float> painter)
        {
            var coordinates = new GodotScreenpackViewport(size, localSize);
            var area = new Rect2(Vector2.Zero, size);
            if (window is { } bounds) area = area.Intersection(coordinates.Clip(bounds));
            clip.Visible = area.HasArea();
            if (!clip.Visible) return;
            clip.Position = area.Position;
            clip.Size = canvas.Size = area.Size;
            clip.ZIndex = Depth(layer);
            origin = coordinates.At(Vector2.Zero) - area.Position;
            scale = coordinates.Scale;
            draw = painter;
            canvas.QueueRedraw();
        }

        internal void SetBlend(AirDisplay? blend, bool projected)
        {
            var tint = Colors.White;
            if (blend is { } alpha)
            {
                // Premultiplied blending retains independently authored source and destination weights.
                float source = alpha.SourceAlpha / 255f;
                tint = new(source, source, source, 1 - alpha.DestinationAlpha / 255f);
            }
            canvas.SelfModulate = tint;
            if (!projected)
                canvas.Material = blend.HasValue
                    ? additiveMaterial ??= new() { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }
                    : null;
        }

        internal void Hide() => clip.Hide();

        internal void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (GodotObject.IsInstanceValid(canvas))
            {
                canvas.Draw -= Draw;
                canvas.Material = null;
            }
            var owned = additiveMaterial;
            additiveMaterial = null;
            owned?.Dispose();
            if (!GodotObject.IsInstanceValid(clip) || clip.IsQueuedForDeletion()) return;
            clip.Hide();
            clip.QueueFree();
        }

        private void Draw() => draw?.Invoke(canvas, origin, scale);

        private static int Depth(int layer) => layer switch { < 0 => 480, 0 => 730, 1 => 1279, 2 => 2304, _ => 2560 };
    }
}
