using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Presents one side of the authored 2D selection screen. The first side also draws the shared roster.</summary>
public sealed class GodotScreenpackSelectView
{
    private readonly Control surface;
    private readonly ScreenpackSelectLayout layout;
    private readonly ScreenpackSelectPlayerLayout player;
    private readonly int side, cooperativeController;
    private readonly int cooperativeMember;
    private readonly RosterGrid grid;
    private readonly RosterCursor cursor;
    private readonly IReadOnlyList<SelectRosterCharacter?> cells;
    private readonly IReadOnlySet<int> groupedSlots;
    private readonly Func<string, SelectPortraits> loadPortraits;
    private readonly ScreenpackSelectionAssets? selectionAssets;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackProjection projection = new();
    private readonly Dictionary<string, PortraitDrawing> portraits = new(StringComparer.Ordinal);
    private readonly List<Control> canvases = new();
    private readonly Dictionary<RosterPosition, Button> buttons = new();
    private RosterPosition? active;
    private SelectRosterCharacter? activeMember;
    private Vector2 cursorPosition, cursorTarget, cursorStart;
    private int selectionTick, faceTick, cursorTick, primaryVariantTick, secondaryVariantTick, paletteMenuTick = -1, previewCursorTick;
    private int randomCharacterTick;
    private SelectRosterCharacter? randomCharacter;
    private bool focusChanged, selectionLocked;
    private bool playerVisible = true, singlePortraitPriority = true;
    private bool nameVisible = true, doneCursorVisible = true;
    private PaletteFrame? palette, facePalette;
    private readonly List<TeamPick> teamPicks = new();
    private bool teamComplete;
    private int portraitTeamSize = 1;
    private readonly ScreenpackPortraitSlotPlayback portraitSlot = new();

    private int motionMember;
    private FaceMotion? primaryMotion, secondaryMotion;

    private sealed record TeamPick(RosterPosition Cell, PaletteFrame Frame, int Tick,
        FaceMotion? Primary, FaceMotion? Secondary);

    // start.f_animGet sets velocity in virtual units and performs an initial update. Drawing is a read only:
    // a second canvas pass must never advance physics. Different players and layers never share a velocity.
    private sealed class FaceMotion
    {
        private readonly MotifVector limit, acceleration, friction;
        private readonly float scale;
        private MotifVector velocity, displacement;
        private bool lateLoad, keepInitial;
        public MotifVector Offset => displacement * scale;

        private FaceMotion(MotifVector speed, MotifVector max, MotifVector accel, MotifVector drag, float scale)
        {
            this.scale = scale;
            velocity = speed / scale;
            limit = max / scale;
            acceleration = accel / scale;
            friction = drag;
        }

        public static FaceMotion? Create(ScreenpackSelectLayout layout, int side, int member, bool secondary)
        {
            var (speed, max, accel, drag) = layout.GetPortraitMotion(side, member, secondary);
            if (speed == MotifVector.Zero && accel == MotifVector.Zero) return null;
            float scale = Math.Min(layout.LocalSize.X, layout.LocalSize.Y * 4 / 3) / 320;
            return new(speed, max, accel, drag, scale);
        }

        public void Advance(bool pending)
        {
            // A late preload calls f_animGet before this frame's draw, so its animUpdate cannot run twice.
            // A regular select-menu change creates the face after drawing the previous frame instead.
            if (pending) { lateLoad = true; return; }
            if (keepInitial) { keepInitial = false; return; }
            keepInitial = lateLoad;
            lateLoad = false;
            Step(ref displacement.X, ref velocity.X, limit.X, acceleration.X, friction.X);
            Step(ref displacement.Y, ref velocity.Y, limit.Y, acceleration.Y, friction.Y);
        }

        private static void Step(ref float distance, ref float speed, float max, float accel, float drag)
        {
            distance += speed;
            if (max > 0 && distance >= max || max < 0 && distance <= max) distance = max;
            // Even a displacement in the opposite direction stops accelerating at the absolute limit.
            if (max != 0 && Math.Abs(distance) >= Math.Abs(max)) { speed = 0; return; }
            speed = speed * drag + accel;
            if (Math.Abs((double)speed) < .1 && Math.Abs(drag) < 1) speed = 0;
        }
    }

    public GodotScreenpackSelectView(Control surface, DesktopStartupPlan startup, ScreenpackSelectLayout layout,
        RosterGrid grid, RosterCursor cursor, IReadOnlyList<SelectRosterCharacter?> cells, IReadOnlySet<int> groupedSlots,
        Func<string, SelectPortraits> loadPortraits, Action<RosterPosition> confirm, string title)
        : this(surface, startup, layout, grid, cursor, cells, groupedSlots, loadPortraits, confirm, title, new(startup)) { }

    public GodotScreenpackSelectView(Control surface, DesktopStartupPlan startup, ScreenpackSelectLayout layout,
        RosterGrid grid, RosterCursor cursor, IReadOnlyList<SelectRosterCharacter?> cells, IReadOnlySet<int> groupedSlots,
        Func<string, SelectPortraits> loadPortraits, Action<RosterPosition> confirm, string title,
        GodotScreenpackSprite motifSprites)
        : this(surface, startup, layout, grid, cursor, cells, groupedSlots, loadPortraits, confirm, title, motifSprites, 1) { }

    public GodotScreenpackSelectView(Control surface, DesktopStartupPlan startup, ScreenpackSelectLayout layout,
        RosterGrid grid, RosterCursor cursor, IReadOnlyList<SelectRosterCharacter?> cells, IReadOnlySet<int> groupedSlots,
        Func<string, SelectPortraits> loadPortraits, Action<RosterPosition> confirm, string title,
        GodotScreenpackSprite motifSprites, int side, int cooperativeController = 0, int cooperativeMember = 0,
        ScreenpackSelectionAssets? selectionAssets = null)
    {
        this.surface = surface;
        this.layout = layout;
        this.side = side;
        this.cooperativeController = cooperativeController;
        this.cooperativeMember = cooperativeMember == 0 ? cooperativeController : cooperativeMember;
        bool drawsRoster = side == 1 && cooperativeController <= 1;
        player = cooperativeController == 0 ? layout.GetPlayer(side)
            : layout.GetCooperativePlayer(cooperativeController, side, cooperativeMember);
        this.grid = grid;
        this.cursor = cursor;
        this.cells = cells;
        this.groupedSlots = groupedSlots;
        this.loadPortraits = loadPortraits;
        this.selectionAssets = selectionAssets;
        this.motifSprites = motifSprites;
        text = new(startup);
        bool disposed = false;
        surface.TreeExiting += () =>
        {
            if (disposed) return;
            disposed = true;
            foreach (var canvas in canvases)
                if (GodotObject.IsInstanceValid(canvas)) projection.ClearMaterial(canvas);
            projection.Dispose();
            text.Dispose();
            foreach (var drawing in portraits.Values)
            {
                drawing.Sprite?.Dispose();
                if (drawing.PaletteSprite.IsValueCreated) drawing.PaletteSprite.Value?.Dispose();
            }
            portraits.Clear();
        };

        // Place the selection's canvases before the backdrop foreground at equal Z.
        var display = AddControl(surface);
        int drawOrder = cooperativeController > 0 ? cooperativeController - 1 : side - 1;
        surface.MoveChild(display, Math.Min(drawOrder, surface.GetChildCount() - 1));
        display.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (drawsRoster)
            AddCanvas(display, layout.Title.Window, layout.Title.LocalSize, layout.Title.Layer,
                (canvas, origin) => DrawText(canvas, layout.Title, title, origin));
        // start.f_drawPortraits draws random art, then independent slot indicators,
        // and only then the ordinary secondary/primary faces at the same layer.
        AddPortraitCanvases(player.SecondaryPortrait, primary: false, randomOnly: true);
        AddPortraitCanvases(player.PrimaryPortrait, primary: true, randomOnly: true);
        AddSlotCanvases(secondary: true);
        AddSlotCanvases(secondary: false);
        AddPortraitCanvases(player.SecondaryPortrait, primary: false);
        AddPortraitCanvases(player.PrimaryPortrait, primary: true);
        if (drawsRoster) AddGridCanvases(display);
        var paletteMenu = player.PaletteMenu;
        if (paletteMenu.Mode > 0)
        {
            AddCanvas(display, paletteMenu.Background.Window, paletteMenu.Background.LocalSize,
                paletteMenu.Background.Layer, DrawPaletteBackground);
            AddCanvas(display, paletteMenu.Number.Window, paletteMenu.Number.LocalSize, paletteMenu.Number.Layer,
                (canvas, origin) => DrawPaletteText(canvas, origin, paletteMenu.Number,
                    palette?.Number?.ToString(CultureInfo.InvariantCulture) ?? paletteMenu.RandomText));
            AddCanvas(display, paletteMenu.Caption.Window, paletteMenu.Caption.LocalSize, paletteMenu.Caption.Layer,
                (canvas, origin) => DrawPaletteText(canvas, origin, paletteMenu.Caption, paletteMenu.CaptionText));
            if (paletteMenu.PreviewCursor.HasArt)
                AddCanvas(display, paletteMenu.PreviewCursor.Window, paletteMenu.PreviewCursor.LocalSize,
                    paletteMenu.PreviewCursor.Layer, (canvas, origin) => DrawCursor(canvas, origin, customPreview: true));
        }
        AddCanvas(display, null, layout.LocalSize, 0, (canvas, origin) => DrawCursor(canvas, origin, customPreview: false));
        // All cooperative names are drawn after the members' portrait canvases at the same authored layer.
        AddCanvas(cooperativeController > 0 ? surface : display,
            player.Name.Window, player.Name.LocalSize, player.Name.Layer, DrawName);

        if (!drawsRoster)
        {
            // The other local player's input drives its cursor independently of the window's single GUI focus.
            FocusCursor();
            return;
        }

        for (int row = 0; row < grid.Settings.Rows; row++)
        for (int column = 0; column < grid.Settings.Columns; column++)
        {
            var position = new RosterPosition(row, column);
            if (!cursor.CanFocus(position)) continue;
            var button = new Button
            {
                Text = grid[position].IsRandom ? player.RandomName : Character(position)?.DisplayName ?? "",
                SelfModulate = Colors.Transparent,
                ClipText = true,
            };
            button.AddThemeFontSizeOverride("font_size", 1);
            button.Pressed += () => confirm(position);
            display.AddChild(button);
            buttons.Add(position, button);
        }
        surface.Resized += UpdateHitRegions;
        UpdateHitRegions();
        FocusCursor();

        void AddSlotCanvases(bool secondary)
        {
            if (groupedSlots.Count == 0) return;
            var styles = new HashSet<ScreenpackSelectSpriteStyle>();
            for (int i = 1; i <= 4; i++)
            {
                var art = layout.GetPortraitSlot(side, i, secondary);
                if (!art.HasArt || !styles.Add(art)) continue;
                AddCanvas(display, art.Window, art.LocalSize, art.Layer, (canvas, origin) =>
                {
                    if (!playerVisible || portraitSlot.Current is not { } frame ||
                        layout.GetPortraitSlot(side, frame.Member, secondary) != art) return;
                    var viewport = new GodotScreenpackViewport(surface.Size, art.LocalSize);
                    var point = layout.GetPortraitPosition(side, frame.Member, portraitTeamSize, secondary,
                        ScreenpackPortraitKind.Slot);
                    motifSprites.DrawLayer(projection, canvas, art.Sprite with { Offset = MotifVector.Zero },
                        viewport.At(Vector(point)) - origin, viewport.Scale, frame.Tick);
                });
            }
        }

        void AddPortraitCanvases(ScreenpackSelectPortrait layer, bool primary, bool randomOnly = false)
        {
            if (layer.Count <= 0) return;
            if (randomOnly)
            {
                AddFaceCanvas(layer.Random);
                return;
            }
            if (selectionAssets is not null && layer.Loading is { } loading) AddFaceCanvas(loading);
            AddFaceCanvas(layer.Idle);
            AddFaceCanvas(layer.Done);
            if (primary) AddFaceCanvas(player.PaletteMenu.PreviewFace);

            void AddFaceCanvas(ScreenpackSelectSpriteStyle art)
            {
                if (!art.HasArt) return;
                var parent = !randomOnly && cooperativeController > 0 && layer.Count > 1
                    ? OrderedPortraitParent(display, primary, art.Layer, layer.DrawOrder) : display;
                AddCanvas(parent, art.Window, art.LocalSize, art.Layer,
                    (canvas, origin) => DrawFace(canvas, origin, layer, art, primary));
            }
        }
    }

    // Keep ordering local to a side, portrait kind, and authored Z layer. Moving a whole
    // controller display would also reorder its cursor, name, and unrelated artwork.
    private Control OrderedPortraitParent(Control display, bool primary, int layer, int order)
    {
        string prefix = $"SelectPortraitOrder{side}";
        string groupName = $"{prefix}{(primary ? 'P' : 'S')}{Math.Clamp(layer, -4095, 4095) + 4095}";
        var group = surface.GetNodeOrNull<Control>(groupName);
        if (group is null)
        {
            group = AddControl(surface);
            group.Name = groupName;
            int after = display.GetIndex();
            foreach (var child in surface.GetChildren())
                if (child != group && child.Name.ToString().StartsWith(prefix, StringComparison.Ordinal))
                    after = Math.Max(after, child.GetIndex());
            surface.MoveChild(group, after + 1);
            group.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }

        string slotName = $"Member{cooperativeMember}";
        if (group.GetNodeOrNull<Control>(slotName) is { } existing) return existing;
        int index = 0;
        foreach (var sibling in group.GetChildren())
        {
            int siblingOrder = sibling.GetMeta("portrait_order").AsInt32();
            int siblingMember = sibling.GetMeta("portrait_member").AsInt32();
            if (order < siblingOrder || order == siblingOrder && cooperativeMember > siblingMember) break;
            index++;
        }
        var slot = AddControl(group);
        slot.Name = slotName;
        slot.SetMeta("portrait_order", order);
        slot.SetMeta("portrait_member", cooperativeMember);
        group.MoveChild(slot, index);
        slot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return slot;
    }

    /// <summary>Returns the wait requested by portraits which start a new action on this selection step.</summary>
    public int PortraitTransitionDelay(SelectRosterCharacter candidate, RosterPalettePhase phase)
    {
        if (candidate.DefinitionPath is not { } path) return 0;
        var next = new PaletteFrame(phase, candidate, null, 0, null, false);
        var asset = Portrait(path).Asset;
        return Math.Clamp(Math.Max(Delay(player.PrimaryPortrait, true), Delay(player.SecondaryPortrait, false)), 0, 120);

        int Delay(ScreenpackSelectPortrait layer, bool primary)
        {
            if (layer.Count == 0) return 0;
            var before = FaceArt(layer, palette, primary);
            var after = FaceArt(layer, next, primary);
            int action = after.Sprite.Animation;
            return action >= 0 && action != before.Sprite.Animation && !ReferenceEquals(after, layer.Idle)
                ? asset.AnimationLength(action) : 0;
        }
    }

    /// <summary>Supplies the palette state after the selection logic has stepped this UI tick.</summary>
    public void SetPaletteState(RosterPaletteSelection? selection, SelectRosterCharacter? candidate,
        RosterPaletteEffects effects = RosterPaletteEffects.None)
        => SetPaletteState(selection, candidate, effects, confirmedPalette: null);

    public void SetPaletteState(RosterPaletteSelection? selection, SelectRosterCharacter? candidate,
        RosterPaletteEffects effects, int? confirmedPalette)
    {
        var previous = palette;
        var previousFace = facePalette;
        // The select loop draws the face before updating the palette menu and draws its text afterward.
        facePalette = previous is { Phase: RosterPalettePhase.Cancelled } ? null : previous;
        primaryVariantTick = VariantTick(player.PrimaryPortrait, true, previousFace, primaryVariantTick);
        secondaryVariantTick = VariantTick(player.SecondaryPortrait, false, previousFace, secondaryVariantTick);

        palette = null;
        if (selection is not null && candidate is not null)
        {
            bool apply = previous is { ChangedPalette: true }
                || effects.HasFlag(RosterPaletteEffects.RandomCue)
                || (effects.HasFlag(RosterPaletteEffects.MoveCue) && !selection.IsRandom)
                || selection.Phase == RosterPalettePhase.Committed;
            palette = new(selection.Phase, candidate, selection.DisplayedPalette, confirmedPalette ?? selection.PreviewPalette,
                confirmedPalette ?? selection.ConfirmedPalette, apply);
        }
        if (PaletteMenuVisible) paletteMenuTick++;
        if (UsesPreviewCursor)
            previewCursorTick = previous is null or { Phase: RosterPalettePhase.Cancelled } ? 0 : previewCursorTick + 1;
        bool locked = palette is not null and not { Phase: RosterPalettePhase.Cancelled };
        if (locked) portraitSlot.Confirm();
        if (selectionLocked != locked)
        {
            selectionLocked = locked;
            foreach (var (position, button) in buttons)
                button.Disabled = locked || !playerVisible || teamComplete || !cursor.CanFocus(position);
            if (!locked && buttons.TryGetValue(cursor.Position, out var focused)) focused.GrabFocus();
        }
        QueueDraw();
    }

    public void SetPlayerVisible(bool visible)
    {
        if (playerVisible == visible) return;
        playerVisible = visible;
        foreach (var (position, button) in buttons)
            button.Disabled = !visible || selectionLocked || teamComplete || !cursor.CanFocus(position);
        if (visible) FocusCursor();
        QueueDraw();
    }

    /// <summary>Padding uses the whole team even if its members own separate cooperative views.</summary>
    public void SetPortraitTeamSize(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        if (portraitTeamSize == size) return;
        portraitTeamSize = size;
        QueueDraw();
    }

    public void SetSinglePortraitPriority(bool priority)
    {
        if (singlePortraitPriority == priority) return;
        singlePortraitPriority = priority;
        QueueDraw();
    }

    public void SetNameVisible(bool visible)
    {
        if (nameVisible == visible) return;
        nameVisible = visible;
        QueueDraw();
    }

    public void SetDoneCursorVisible(bool visible)
    {
        if (doneCursorVisible == visible) return;
        doneCursorVisible = visible;
        QueueDraw();
    }

    public void PresentTeamPick(RosterPosition cell, SelectRosterCharacter character, int color, bool complete)
    {
        teamPicks.Add(new(cell, new(RosterPalettePhase.Committed, character, color, color, color, true),
            selectionTick, primaryMotion, secondaryMotion));
        motionMember = 0;
        primaryMotion = secondaryMotion = null;
        teamComplete = complete;
        portraitSlot.Confirm();
        SetPaletteState(null, null);
        // The completed member now owns its color in TeamPick. The next cursor must not
        // inherit the palette frame (and character) cached for the preceding selection.
        if (!complete) facePalette = null;
        foreach (var (position, button) in buttons)
            button.Disabled = !playerVisible || complete || !cursor.CanFocus(position);
    }

    public void FocusCursor()
    {
        if (active != cursor.Position)
        {
            cursorTarget = Vector(layout.GetCellPosition(cursor.Position));
            cursorStart = cursorPosition;
            if (active is null) cursorStart = cursorPosition = cursorTarget;
            active = cursor.Position;
            activeMember = Character(cursor.Position);
            faceTick = 0;
            if (player.CursorReset) cursorTick = 0;
            focusChanged = true;
        }
        if (buttons.TryGetValue(cursor.Position, out var button)) button.GrabFocus();
        QueueDraw();
    }

    /// <summary>Sets the active fighter behind the theme's random portrait.</summary>
    public void SetRandomCharacterPreview(SelectRosterCharacter? character)
    {
        if (ReferenceEquals(randomCharacter, character)) return;
        randomCharacter = character;
        randomCharacterTick = 0;
        QueueDraw();
    }

    public void Advance()
    {
        // Both players see the same slot. A second controller may have changed
        // the reference without moving this cursor or its tween target.
        if (groupedSlots.Count > 0 && !ReferenceEquals(activeMember, Character(cursor.Position)))
        {
            activeMember = Character(cursor.Position);
            faceTick = 0;
            if (player.CursorReset) cursorTick = 0;
            focusChanged = true;
            if (buttons.TryGetValue(cursor.Position, out var button))
                button.Text = cursor.Cell.IsRandom ? player.RandomName : activeMember?.DisplayName ?? "";
        }
        selectionAssets?.HighlightCharacter(cooperativeController > 0 ? cooperativeController : side,
            playerVisible && !selectionLocked && !teamComplete ? FocusedCharacter()?.DefinitionPath : null);
        if (playerVisible && groupedSlots.Count != 0)
        {
            // The reference is the cell itself, not a random preview of a grouped fighter.
            int member = cooperativeMember > 0 ? cooperativeMember : teamPicks.Count + 1;
            portraitSlot.Advance(member, !selectionLocked && !teamComplete && !cursor.Cell.IsRandom &&
                Character(cursor.Position) is { } focused && groupedSlots.Contains(focused.Slot));
        }
        AdvanceFaceMotion();
        selectionTick++;
        if (cursor.Cell.IsRandom && randomCharacter is not null) randomCharacterTick++;
        if (!focusChanged) faceTick++;
        if (!focusChanged || !player.CursorReset) cursorTick++;
        focusChanged = false;
        var factor = player.CursorTweenFactor;
        var displacement = cursorTarget - cursorStart;
        bool snapWrap = player.CursorSnapOnWrap &&
            (Math.Abs(displacement.X) > layout.CellSize.X * (grid.Settings.Columns - 1)
             || Math.Abs(displacement.Y) > layout.CellSize.Y * (grid.Settings.Rows - 1));
        if (factor.X <= 0 || factor.Y <= 0 || snapWrap)
            cursorPosition = cursorTarget;
        else
            cursorPosition = new(Tween(cursorPosition.X, cursorTarget.X, factor.X),
                Tween(cursorPosition.Y, cursorTarget.Y, factor.Y));
        QueueDraw();
    }

    private void AdvanceFaceMotion()
    {
        for (int i = 0; playerVisible && i < teamPicks.Count; i++)
        {
            var pick = teamPicks[i];
            if (Visible(player.PrimaryPortrait.Count)) pick.Primary?.Advance(false);
            if (Visible(player.SecondaryPortrait.Count)) pick.Secondary?.Advance(false);
            bool Visible(int count) => count == 1 ? teamComplete && i == teamPicks.Count - 1 : i < count;
        }
        if (teamComplete) return;

        int member = cooperativeMember > 0 ? cooperativeMember : teamPicks.Count + 1;
        if (focusChanged || motionMember != member)
        {
            motionMember = member;
            primaryMotion = FaceMotion.Create(layout, side, member, secondary: false);
            secondaryMotion = FaceMotion.Create(layout, side, member, secondary: true);
        }
        if (!playerVisible || primaryMotion is null && secondaryMotion is null) return;
        if ((facePalette?.Candidate ?? FocusedCharacter()) is not { } fighter) return;
        bool pending = Pending(fighter);
        if (!cursor.Cell.IsRandom || !player.PrimaryPortrait.Random.HasArt) primaryMotion?.Advance(pending);
        if (!cursor.Cell.IsRandom || !player.SecondaryPortrait.Random.HasArt) secondaryMotion?.Advance(pending);
    }

    private void AddGridCanvases(Control display)
    {
        for (int row = 0; row < grid.Settings.Rows; row++)
        for (int column = 0; column < grid.Settings.Columns; column++)
        {
            var position = new RosterPosition(row, column);
            var cell = grid[position];
            if (cell.Skip) continue;
            bool grouped = cell.CharacterId is int id && groupedSlots.Contains(id);
            if (grouped || grid.ShowsCellBackground(position))
                AddGridSprite(display, position, layout.GridBackground);
            if (grouped || cell.IsRandom)
                AddGridSprite(display, position, layout.GridRandom, offset: layout.Portrait.Offset);
            if ((grouped || !cell.IsRandom && cell.Hidden == 0) && Character(position) is { } character)
            {
                AddGridSprite(display, position, layout.GridPortrait, character);
                if (selectionAssets is not null)
                    AddGridSprite(display, position, layout.GridLoadingPortrait, character, loading: true);
                if (groupedSlots.Contains(character.Slot))
                    AddGridSprite(display, position, layout.GridSlot);
            }
        }
    }

    private void AddGridSprite(Control display, RosterPosition position, ScreenpackSelectSpriteStyle layer,
        SelectRosterCharacter? character = null, MotifVector offset = default, bool loading = false)
    {
        if (!layer.HasArt) return;
        var point = Vector(layout.GetCellPosition(position) + offset);
        var style = loading ? layer.Sprite : layout.GetCellSprite(position, layer.Sprite);
        bool grouped = grid[position].CharacterId is int id && groupedSlots.Contains(id);
        AddCanvas(display, layer.Window, layer.LocalSize, layer.Layer, Draw,
            redrawEachTick: grouped || style.Animation >= 0 || character is not null && selectionAssets is not null);

        void Draw(Control canvas, Vector2 origin)
        {
            if (grouped)
            {
                var cell = grid[position];
                if (ReferenceEquals(layer, layout.GridBackground) ? !grid.ShowsCellBackground(position)
                    : ReferenceEquals(layer, layout.GridRandom) ? !cell.IsRandom : cell.Hidden != 0) return;
            }
            var current = grouped && character is not null ? Character(position) : character;
            var viewport = new GodotScreenpackViewport(surface.Size, layer.LocalSize);
            var anchor = viewport.At(point) - origin;
            if (loading)
            {
                if (Pending(current)) motifSprites.DrawLayer(projection, canvas, style, anchor, viewport.Scale, selectionTick);
            }
            else if (current is null)
                motifSprites.DrawLayer(projection, canvas, style, anchor, viewport.Scale, selectionTick);
            else
                DrawPortrait(canvas, current, style, anchor, viewport.Scale, selectionTick);
        }
    }

    private bool PaletteMenuVisible => player.PaletteMenu.Mode > 0
        && palette?.Phase is RosterPalettePhase.Preview or RosterPalettePhase.Confirmed or RosterPalettePhase.Cancelled;

    private bool UsesPreviewCursor => player.PaletteMenu.Mode > 0
        && palette is { Phase: RosterPalettePhase.CharacterSelected or RosterPalettePhase.Preview or RosterPalettePhase.Confirmed };

    private void DrawCursor(Control canvas, Vector2 origin, bool customPreview)
    {
        if (!playerVisible) return;
        bool usesCustomPreview = UsesPreviewCursor && player.PaletteMenu.PreviewCursor.HasArt;
        if (doneCursorVisible && !customPreview && teamPicks.Count > 0)
        {
            var gridViewport = new GodotScreenpackViewport(surface.Size, layout.LocalSize);
            var drawn = new HashSet<RosterPosition>();
            foreach (var pick in teamPicks)
            {
                if (!drawn.Add(pick.Cell) || pick.Frame.Candidate.Hidden == 1) continue;
                var doneSprite = layout.GetCursor(side, pick.Cell, done: true, cooperativeController);
                var anchor = gridViewport.At(Vector(layout.GetCellPosition(pick.Cell))) - origin;
                motifSprites.DrawLayer(projection, canvas, doneSprite, anchor, gridViewport.Scale, selectionTick - pick.Tick);
            }
        }
        if (teamComplete || cursor.Cell.Hidden == 1 || customPreview != usesCustomPreview) return;
        var localSize = customPreview ? player.PaletteMenu.PreviewCursor.LocalSize : layout.LocalSize;
        var viewport = new GodotScreenpackViewport(surface.Size, localSize);
        bool done = palette?.Phase == RosterPalettePhase.Committed;
        var style = UsesPreviewCursor ? layout.GetPaletteCursor(side, cursor.Position, cooperativeController)
            : layout.GetCursor(side, cursor.Position, done, cooperativeController);
        motifSprites.DrawLayer(projection, canvas, style, viewport.At(done ? cursorTarget : cursorPosition) - origin,
            viewport.Scale, UsesPreviewCursor ? previewCursorTick : cursorTick);
    }

    private int VariantTick(ScreenpackSelectPortrait layer, bool primary, PaletteFrame? previous, int tick)
    {
        var art = FaceArt(layer, facePalette, primary, drawLayer: true);
        var motion = primary ? primaryMotion : secondaryMotion;
        if (motion is not null && facePalette is not null && CanShowSelectionArt(layer))
        {
            // A newly constructed face copies displacement/velocity, then animUpdate runs on
            // the new object. In the palette menu this can be a preview or a secondary Done.
            var menu = player.PaletteMenu;
            if (previous is null && (primary && menu.Mode > 0
                    ? ReferenceEquals(art, menu.PreviewFace)
                    : ReferenceEquals(art, layer.Done) && (primary
                        ? layer.Done.Sprite.Group >= 0 || layer.Idle.Sprite.Animation != layer.Done.Sprite.Animation
                        : layer.Idle.Sprite.Animation != player.PrimaryPortrait.Done.Sprite.Animation)))
                motion.Advance(false);

            // f_palMenu: a freshly created Done is updated by f_animGet and again after
            // loadPalettes creates a distinct animPrepare wrapper (its update guard resets).
            if (menu.Mode > 0 && Accepted(facePalette) && !Accepted(previous) && ReferenceEquals(art, layer.Done)
                && (primary || layer.Idle.Sprite.Animation != layer.Done.Sprite.Animation))
            {
                motion.Advance(false);
                motion.Advance(false);
            }
        }
        return !ReferenceEquals(art, layer.Idle) && Equals(facePalette?.Candidate, previous?.Candidate) &&
            ReferenceEquals(art, FaceArt(layer, previous, primary, drawLayer: true)) ? tick + 1 : 0;
    }

    private static bool Accepted(PaletteFrame? frame) =>
        frame?.Phase is RosterPalettePhase.Confirmed or RosterPalettePhase.Committed;

    private ScreenpackSelectSpriteStyle FaceArt(ScreenpackSelectPortrait layer, PaletteFrame? frame, bool primary,
        bool drawLayer = false)
    {
        if (frame?.Candidate.DefinitionPath is not { } path) return layer.Idle;
        var menu = player.PaletteMenu;
        if (!primary)
        {
            // f_selectMenu compares face2's idle id to the *primary* done id before confirmation.
            // Keep this drawing rule separate from the host's transition-delay policy.
            if (drawLayer && menu.Mode > 0 && !Accepted(frame) &&
                layer.Idle.Sprite.Animation == player.PrimaryPortrait.Done.Sprite.Animation) return layer.Idle;
            return layer.Done.Sprite.Animation >= 0 && CanDraw(layer.Done) ? layer.Done : layer.Idle;
        }
        bool playDone = menu.Mode <= 0 || (Accepted(frame)
            && (layer.Done.Sprite.Animation != menu.PreviewFace.Sprite.Animation || layer.Done.Sprite.Group >= 0)
            && (!drawLayer || layer.Done.Sprite.Animation != layer.Idle.Sprite.Animation || layer.Done.Sprite.Group >= 0));
        if (playDone && CanDraw(layer.Done)) return layer.Done;
        return menu.Mode > 0 && CanDraw(menu.PreviewFace) ? menu.PreviewFace : layer.Idle;

        bool CanDraw(ScreenpackSelectSpriteStyle art)
        {
            if (!art.HasArt) return false;
            var asset = Portrait(path).Asset;
            var style = art.Sprite;
            return (style.Animation >= 0 && asset.HasAction(style.Animation)) ||
                (style.Group >= 0 && asset.Sprites?.Find(style.Group, style.Number) is not null);
        }
    }

    // start.f_selectMenu: in a single replacement slot, only the final non-cooperative
    // pick displays the done/preview art. This does not change the host's selection clock.
    private bool CanShowSelectionArt(ScreenpackSelectPortrait layer) =>
        cooperativeController > 0 || layer.Count > 1 || teamPicks.Count + 1 == portraitTeamSize;

    private void DrawFace(Control canvas, Vector2 origin, ScreenpackSelectPortrait layer, ScreenpackSelectSpriteStyle art,
        bool primary)
    {
        if (!playerVisible) return;
        if (cooperativeMember > 0 && (layer.Count == 1 ? !singlePortraitPriority : cooperativeMember > layer.Count))
            return;
        var viewport = new GodotScreenpackViewport(surface.Size, art.LocalSize);
        for (int index = Math.Min(layer.Count, teamPicks.Count) - 1; index >= 0; index--)
        {
            if (layer.Count == 1 && !teamComplete) break;
            var pick = layer.Count == 1 ? teamPicks[^1] : teamPicks[index];
            if (!ReferenceEquals(art, FaceArt(layer, pick.Frame, primary, drawLayer: true))) continue;
            var memberAnchor = Anchor(layer.Count == 1 ? teamPicks.Count : index + 1,
                motion: primary ? pick.Primary : pick.Secondary);
            DrawPortrait(canvas, pick.Frame.Candidate, art.Sprite with { Offset = MotifVector.Zero },
                memberAnchor, viewport.Scale, selectionTick - pick.Tick, pick.Frame.ConfirmedPalette,
                loadExternalPalette: layer.ApplyPalette || player.PaletteMenu.Mode > 0);
        }
        if (teamComplete || layer.Count > 1 && teamPicks.Count >= layer.Count) return;
        int activeMember = teamPicks.Count + 1;
        // The layout has already applied the selected member's offset, including inherited-key
        // spacing. Keep AIR element offsets in the sprite sampler, without applying the DEF twice.
        var style = art.Sprite with { Offset = MotifVector.Zero };
        var anchor = Anchor(activeMember, motion: primary ? primaryMotion : secondaryMotion);
        if (ReferenceEquals(art, layer.Loading))
        {
            if (facePalette is null && Pending(FocusedCharacter()) && (!cursor.Cell.IsRandom || !layer.Random.HasArt))
                motifSprites.DrawLayer(projection, canvas, style, Anchor(activeMember, ScreenpackPortraitKind.Loading),
                    viewport.Scale, selectionTick);
            return;
        }
        if (facePalette is null && cursor.Cell.IsRandom)
        {
            if (ReferenceEquals(art, layer.Random))
            {
                var randomAnchor = Anchor(activeMember, ScreenpackPortraitKind.Random);
                motifSprites.DrawLayer(projection, canvas, style, randomAnchor, viewport.Scale, faceTick);
            }
            else if (!layer.Random.HasArt && ReferenceEquals(art, layer.Idle) && randomCharacter is { } current)
                DrawPortrait(canvas, current, style, anchor, viewport.Scale, randomCharacterTick);
            return;
        }
        var activeArt = CanShowSelectionArt(layer) ? FaceArt(layer, facePalette, primary, drawLayer: true) : layer.Idle;
        if (!ReferenceEquals(art, activeArt)) return;
        if (facePalette is { } preview)
        {
            int? slot = player.PaletteMenu.Mode > 0 && ReferenceEquals(art, layer.Done)
                ? preview.ConfirmedPalette : null;
            if (slot is null && (layer.ApplyPalette || preview.ChangedPalette)) slot = preview.PreviewPalette;
            int tick = ReferenceEquals(art, layer.Idle) ? faceTick : primary ? primaryVariantTick : secondaryVariantTick;
            DrawPortrait(canvas, preview.Candidate, style, anchor, viewport.Scale, tick, slot,
                loadExternalPalette: layer.ApplyPalette || player.PaletteMenu.Mode > 0);
        }
        else if (cursor.Cell.CharacterId is not null && Character(cursor.Position) is { } character)
            DrawPortrait(canvas, character, style, anchor, viewport.Scale, faceTick);

        Vector2 Anchor(int member, ScreenpackPortraitKind kind = ScreenpackPortraitKind.Character, FaceMotion? motion = null)
        {
            var point = layout.GetPortraitPosition(side, cooperativeMember > 0 ? cooperativeMember : member,
                Math.Max(portraitTeamSize, teamPicks.Count), secondary: !primary, kind: kind);
            if (motion is not null) point += motion.Offset;
            return viewport.At(Vector(point)) - origin;
        }
    }

    private void DrawPaletteBackground(Control canvas, Vector2 origin)
    {
        if (!PaletteMenuVisible) return;
        var menu = player.PaletteMenu;
        var viewport = new GodotScreenpackViewport(surface.Size, menu.Background.LocalSize);
        motifSprites.DrawLayer(projection, canvas, menu.Background.Sprite, viewport.At(Vector(menu.Position)) - origin,
            viewport.Scale, paletteMenuTick);
    }

    private void DrawPaletteText(Control canvas, Vector2 origin, ScreenpackTextStyle style, string content)
    {
        if (!PaletteMenuVisible) return;
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        text.Draw(canvas, style, content, viewport.At(Vector(player.PaletteMenu.Position)) - origin, viewport.Scale);
    }

    private void DrawName(Control canvas, Vector2 origin)
    {
        if (!playerVisible || !nameVisible || player.NameCount <= 0) return;
        if (player.NameCount > 1)
            for (int index = 0; index < Math.Min(player.NameCount, teamPicks.Count); index++)
                DrawText(canvas, TeamNameStyle(index), teamPicks[index].Frame.Candidate.DisplayName, origin);
        if (teamComplete)
        {
            if (player.NameCount == 1) DrawText(canvas, player.Name, teamPicks[^1].Frame.Candidate.DisplayName, origin);
            return;
        }
        if (player.NameCount > 1 && teamPicks.Count >= player.NameCount) return;
        var name = palette is { Phase: not RosterPalettePhase.Cancelled }
            ? palette.Candidate.DisplayName : cursor.Cell.IsRandom ? player.RandomName : Character(cursor.Position)?.DisplayName;
        if (name is not null) DrawText(canvas, TeamNameStyle(player.NameCount == 1 ? 0 : teamPicks.Count), name, origin);

        ScreenpackTextStyle TeamNameStyle(int index) => player.Name with { Offset = player.Name.Offset + player.NameSpacing * index };
    }

    private void DrawText(Control canvas, ScreenpackTextStyle style, string content, Vector2 origin)
    {
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        text.Draw(canvas, style, content, viewport.At(Vector2.Zero) - origin, viewport.Scale);
    }

    private void DrawPortrait(Control canvas, SelectRosterCharacter character, ScreenpackSpriteStyle style,
        Vector2 anchor, float scale, int tick, int? paletteSlot = null, bool loadExternalPalette = true)
    {
        if (character.DefinitionPath is not { } path || (style.Animation < 0 && style.Group < 0) || Pending(character)) return;
        var drawing = Portrait(path);
        float resolution = drawing.Asset.PortraitScale * layout.LocalSize.X / drawing.Asset.LocalWidth;
        var portraitScale = style.Scale * resolution;
        if (style.Animation >= 0 && drawing.Asset.HasAction(style.Animation)) portraitScale *= drawing.Asset.AnimationScale;
        // Without a palette menu or face.applypal, Go's ordinary confirmation changes the color
        // index on the preloaded animation but does not open external ACT files for the portrait.
        var sprite = paletteSlot.HasValue && loadExternalPalette ? drawing.PaletteSprite.Value : drawing.Sprite;
        sprite?.DrawLayer(projection, canvas, style with { Scale = portraitScale }, anchor, scale, tick, paletteSlot ?? 0);
    }

    private PortraitDrawing Portrait(string path)
    {
        if (!portraits.TryGetValue(path, out var drawing))
        {
            var asset = loadPortraits(path);
            var menu = player.PaletteMenu;
            bool usesActions = player.PrimaryPortrait.Idle.Sprite.Animation >= 0 || layout.Portrait.Animation >= 0
                || menu.PreviewFace.Sprite.Animation >= 0 || menu.DoneFace.Sprite.Animation >= 0
                || player.SecondaryPortrait.Idle.Sprite.Animation >= 0 || player.SecondaryPortrait.Done.Sprite.Animation >= 0;
            var actions = usesActions ? asset.Actions : null;
            drawing = new(asset, asset.Sprites is { } archive ? new GodotScreenpackSprite(archive, actions) : null,
                new(() => asset.GetPreviewArchive(applyPalette: true) is { } previewArchive
                    ? new GodotScreenpackSprite(previewArchive, actions) : null));
            portraits.Add(path, drawing);
        }
        return drawing;
    }

    private SelectRosterCharacter? Character(RosterPosition position) =>
        cells[position.Row * grid.Settings.Columns + position.Column];

    private SelectRosterCharacter? FocusedCharacter() => cursor.Cell.IsRandom ? randomCharacter : Character(cursor.Position);

    private bool Pending(SelectRosterCharacter? character) =>
        character?.DefinitionPath is { } path && selectionAssets?.CharacterPending(path) == true;

    private void AddCanvas(Control parent, ScreenpackMenuWindow? window, MotifVector localSize, int layer,
        Action<Control, Vector2> draw, bool redrawEachTick = true)
    {
        var canvas = GodotScreenpackCanvas.Add(surface, parent, window, localSize, layer, draw);
        if (redrawEachTick) canvases.Add(canvas);
    }

    private void UpdateHitRegions()
    {
        var viewport = new GodotScreenpackViewport(surface.Size, layout.LocalSize);
        foreach (var (position, button) in buttons)
        {
            button.Position = viewport.At(Vector(layout.GetCellPosition(position)));
            button.Size = Vector(layout.CellSize) * viewport.Scale;
        }
    }

    private void QueueDraw()
    {
        foreach (var canvas in canvases) canvas.QueueRedraw();
    }

    private static Control AddControl(Control parent)
    {
        var child = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(child);
        return child;
    }

    private static float Tween(float current, float target, float factor)
    {
        float next = current + (target - current) * Math.Min(factor, 1);
        return Math.Abs(target - next) < 1 ? target : next;
    }

    private static Vector2 Vector(MotifVector point) => new(point.X, point.Y);

    private sealed record PortraitDrawing(SelectPortraits Asset, GodotScreenpackSprite? Sprite,
        Lazy<GodotScreenpackSprite?> PaletteSprite);

    private sealed record PaletteFrame(RosterPalettePhase Phase, SelectRosterCharacter Candidate, int? Number,
        int PreviewPalette, int? ConfirmedPalette, bool ChangedPalette);
}
