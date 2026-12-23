// Ikemen GO v1.0.0 char.go spawnText/getMultipleTexts/removeText and bytecode.go ModifyText.Run.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Numerics;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal FightTextSlots? FightTexts { private get; set; }
    private int fightTextLimit;
    private float fightScreenAspect = 4f / 3;

    internal float ScreenWidth => stateOwner.program.LocalCoordinateWidth;
    internal float ScreenHeight => (int)(ScreenWidth / fightScreenAspect + .5f);
    internal void ConfigureFightText(float aspect, int limit) => (fightScreenAspect, fightTextLimit) = (aspect, limit);

    internal CnsValue CountFightText(CnsValue id) => double.IsNaN(id.Value)
        ? id : new(FightTexts?.CountOwned(PlayerNumber, ScriptId, id.Integer) ?? 0);

    private void SpawnFightText(StateController controller)
    {
        var fields = controller.Parameters;
        if (controller.FightText is not { } text) return;
        // getRedirectedChar scans the complete packet when no redirect is present, even if spawnText rejects it.
        if (fields.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        else VisitTextGroups();
        if (ResolveControllerTarget(fields) is not { FightTexts: { } texts } owner ||
            texts.Count(owner.PlayerNumber) >= owner.fightTextLimit) return;
        VisitTextGroups();
        var id = fields.TryGetValue("id", out var identity) ? identity(this).Integer : -1;
        var frame = new FightTextFrame("", 0, 1, 0, 0, 1, 1, program.LocalCoordinateWidth);
        var state = new FightTextState(frame) { ScreenWidth = 240 * fightScreenAspect };
        texts.Add(owner.PlayerNumber, owner.ScriptId, id, PrepareFightTextEdit(fields, text, owner, spawning: true)(state));

        void VisitTextGroups()
        {
            // Visiting a packet does not evaluate expressions; the normal runtime still does that once.
            foreach (int width in text.ArgumentGroupWidths) VisitScriptArgumentGroup(width);
        }
    }

    private void ModifyFightText(StateController controller)
    {
        var fields = controller.Parameters;
        if (controller.FightText is not { } text) return;
        var widths = text.ArgumentGroupWidths;
        bool redirected = fields.ContainsKey("redirectid");
        if (redirected) VisitScriptArgumentGroup(1);
        else foreach (int width in widths) VisitScriptArgumentGroup(width);

        if (ResolveControllerTarget(fields) is not { FightTexts: { } texts } owner) return;
        int next = redirected ? 1 : 0; // The second pass skips evaluating the redirect again.
        int index = ReadSelector("index");
        int id = ReadSelector("id");

        // Native installs the first payload group before it knows whether any text matches.
        // Later groups are reached only on a match. No payload expression is evaluated on a miss.
        if (next == widths.Length) return;
        VisitScriptArgumentGroup(widths[next++]);
        texts.Modify(owner.PlayerNumber, owner.ScriptId, id, index, () =>
        {
            for (; next < widths.Length; next++) VisitScriptArgumentGroup(widths[next]);
            return PrepareFightTextEdit(fields, text, owner, spawning: false);
        });

        int ReadSelector(string key)
        {
            if (!fields.TryGetValue(key, out var field)) return -1;
            VisitScriptArgumentGroup(widths[next++]);
            return field(this).Integer;
        }
    }

    private Func<FightTextState, FightTextState> PrepareFightTextEdit(Dictionary<string, CnsExpression> fields,
        FightTextDefinition text, FighterStateMachine owner, bool spawning)
    {
        // This is the stock textSub order, independent of the author's field ordering.
        int? remaining = Scalar("removetime")?.Integer;
        int? layer = Scalar("layerno") is { } order ? unchecked((short)order.Integer) : null;
        CnsValue[]? arguments = text.Arguments is { } expressions ? ScriptConsoleMessage.Evaluate(expressions, this) : null;
        string? template = text.Template;
        SharedFightFont? font = null;
        if (text.Font is { } selectFont)
        {
            int slot = selectFont(this).Integer;
            if (slot >= 0)
            {
                if (text.FontScope == FightFontScope.Character)
                {
                    if (owner.program.CharacterFonts.TryGetValue(slot, out var declared))
                        font = new SharedFightFont(declared.Path, declared.Height, program.LocalCoordinateWidth);
                }
                else if (owner.program.SharedFightFonts is { } sharedFonts &&
                    sharedFonts.TryGetValue((text.FontScope, slot), out var shared))
                    font = shared;
            }
        }
        int? width = null;
        if (text.Coordinate is { } coordinate)
        {
            width = coordinate.First(this).Integer;
            _ = coordinate.Second?.Invoke(this);
        }
        int? bank = Scalar("bank")?.Integer;
        int? align = Scalar("align")?.Integer;
        var spacing = Pair(text.Spacing);
        float? delay = Scalar("textdelay")?.Single;
        var position = Pair(text.Position);
        var velocity = Pair(text.Velocity);
        var maxDistance = Pair(text.MaxDistance);
        var friction = Pair(text.Friction);
        var acceleration = Pair(text.Acceleration);
        var scale = Pair(text.Scale);
        float? angle = Scalar("angle")?.Single;
        float? xAngle = Scalar("xangle")?.Single;
        float? yAngle = Scalar("yangle")?.Single;
        var paletteEdit = text.PaletteEdit?.Invoke(this);
        int? color = null;
        if (text.Color is { } channels)
        {
            int packed = 0;
            for (int i = 0; i < 4; i++)
                packed = (packed << 8) | (i < channels.Length ? Math.Clamp(channels[i](this).Integer, 0, 255) : 255);
            color = packed;
        }
        float? shear = Scalar("xshear")?.Single;
        float? focalLength = Scalar("focallength")?.Single;
        bool? hide = Scalar("hidewithbars")?.Boolean;

        return state =>
        {
            var frame = state.Frame;
            int editWidth = width is > 0 ? width.Value : state.EditWidth;
            float factor = (float)frame.LocalCoordinateWidth / editWidth;
            string? nextTemplate = template ?? state.Template;
            var nextArguments = arguments ?? state.Arguments;
            string message = frame.Text;
            if (template is not null || arguments is not null && !string.IsNullOrEmpty(nextTemplate))
                message = ScriptConsoleMessage.Format(nextTemplate!, nextArguments);
            if (spawning && message.Length == 0) message = ScriptConsoleMessage.Format("%v", nextArguments);
            var positioned = Set(new(frame.X, frame.Y), position, factor);
            var scaled = Set(new(frame.ScaleX, frame.ScaleY), scale, factor);
            if (spawning && scale is { } authoredScale && authoredScale.Second is null) scaled.Y = factor;
            if (spawning && scale is null) scaled = new(factor, factor);
            float? fontScale = font is { } selected ? (float)program.LocalCoordinateWidth / selected.LocalWidth : state.FontScale;
            return state with
            {
                Frame = frame with
                {
                    Text = message, Layer = layer ?? frame.Layer, Alignment = align ?? frame.Alignment,
                    X = positioned.X, Y = positioned.Y, ScaleX = scaled.X, ScaleY = scaled.Y,
                    AbsoluteScaleX = frame.AbsoluteScaleX || !spawning && scale is not null,
                    AbsoluteScaleY = frame.AbsoluteScaleY || !spawning && scale?.Second is not null,
                    AlignmentWidth = editWidth == frame.LocalCoordinateWidth ? 0 : editWidth,
                    FontFile = font?.Path ?? frame.FontFile, FontHeight = font?.Height ?? frame.FontHeight,
                    FontScaleX = spawning || scale is not null ? fontScale : frame.FontScaleX,
                    FontScaleY = spawning || scale?.Second is not null ? fontScale : frame.FontScaleY,
                    Bank = bank ?? frame.Bank, ColorRgba = color ?? frame.ColorRgba,
                    SpacingX = spacing?.First ?? frame.SpacingX, SpacingY = spacing?.Second ?? frame.SpacingY,
                    Angle = angle ?? frame.Angle, XAngle = xAngle ?? frame.XAngle, YAngle = yAngle ?? frame.YAngle,
                    Projection = text.Projection ?? frame.Projection, FocalLength = focalLength ?? frame.FocalLength,
                    XShear = shear ?? frame.XShear, HideWithBars = hide ?? frame.HideWithBars,
                },
                Palette = paletteEdit?.Invoke(state.Palette) ?? state.Palette,
                EditWidth = editWidth, FontScale = fontScale, Remaining = remaining ?? state.Remaining, Template = nextTemplate, Arguments = nextArguments,
                TextDelay = delay ?? state.TextDelay, Velocity = Set(state.Velocity, velocity, factor),
                MaxDistance = Set(state.MaxDistance, maxDistance, factor), Acceleration = Set(state.Acceleration, acceleration, factor),
                Friction = friction is { } coeff ? new(coeff.First, coeff.Second ?? (spawning ? 1 : 0)) : state.Friction,
            };
        };

        CnsValue? Scalar(string name) => fields.TryGetValue(name, out var expression) ? expression(this) : null;
        (float First, float? Second)? Pair((CnsExpression First, CnsExpression? Second)? pair) =>
            pair is { } value ? (value.First(this).Single, value.Second?.Invoke(this).Single) : null;

        static Vector2 Set(Vector2 current, (float First, float? Second)? value, float scale) => value is { } pair
            ? new(pair.First * scale, pair.Second is { } second ? second * scale : current.Y) : current;
    }

    private void ApplyRemoveFightText(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } owner) return;
        int id = parameters.TryGetValue("id", out var identity) ? identity(this).Integer : -1;
        int index = parameters.TryGetValue("index", out var position) ? position(this).Integer : -1;
        owner.FightTexts?.Remove(owner.PlayerNumber, owner.ScriptId, id, index);
    }
}
