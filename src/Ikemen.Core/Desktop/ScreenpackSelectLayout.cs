// Ikemen GO v1.0.0 motif.go: SelectInfoProperties and applyCustomDefaults.
// start.lua: getCellOverride, getCellSpacing, f_drawCursor and updateDrawList.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>Sprite placement on an independently positioned Screenpack drawing plane.</summary>
public sealed record ScreenpackSelectSpriteStyle(ScreenpackSpriteStyle Sprite, Vector2 LocalSize, int Layer,
    ScreenpackMenuWindow? Window)
{
    public bool HasArt => Sprite.Animation >= 0 || (Sprite.Group >= 0 && Sprite.Number >= 0);
}

public enum ScreenpackPortraitKind { Character, Random, Loading, Slot }

/// <summary>Selection draws last tick's unconfirmed member before taking new input.
/// The two slot indicators share a draw count, independent for each pN, not a wall clock.</summary>
public sealed class ScreenpackPortraitSlotPlayback
{
    private readonly Dictionary<int, int> ticks = new();
    private int pending;

    public (int Member, int Tick)? Current { get; private set; }

    public void Advance(int member, bool grouped)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(member, 1);
        Current = null;
        if (pending != 0)
        {
            int tick = ticks.GetValueOrDefault(pending);
            Current = (pending, tick);
            ticks[pending] = tick + 1;
        }
        pending = grouped ? member : 0;
    }

    // The success tick was already drawn. A cancelled palette can queue the same member again.
    public void Confirm() => pending = 0;
}

/// <summary>One portrait layer and its variants for the active roster slot.</summary>
public sealed record ScreenpackSelectPortrait(ScreenpackSelectSpriteStyle Idle, ScreenpackSelectSpriteStyle Random,
    ScreenpackSelectSpriteStyle Done, Vector2 Position, int Count, bool ApplyPalette)
{
    public Vector2 Spacing { get; init; }
    public bool Padding { get; init; }
    public int DrawOrder { get; init; }
    public ScreenpackSelectSpriteStyle? Loading { get; init; }
}

/// <summary>A player's palette panel and its presentation settings.</summary>
public sealed record ScreenpackPaletteMenuLayout(int Mode, Vector2 Position, ScreenpackSelectSpriteStyle Background,
    ScreenpackTextStyle Number, ScreenpackTextStyle Caption, string CaptionText, string RandomText,
    int RandomSwitchTime, bool RandomApplyPalette, ScreenpackSelectSpriteStyle PreviewFace,
    ScreenpackSelectSpriteStyle DoneFace, ScreenpackSelectSpriteStyle PreviewCursor);

/// <summary>The cursor, two portraits, name and palette controls authored for one side of the roster.</summary>
public sealed record ScreenpackSelectPlayerLayout(ScreenpackSpriteStyle CursorActive, ScreenpackSpriteStyle CursorDone,
    Vector2 CursorTweenFactor, bool CursorSnapOnWrap, bool CursorReset, ScreenpackSelectPortrait PrimaryPortrait,
    ScreenpackSelectPortrait SecondaryPortrait, ScreenpackTextStyle Name, int NameCount, string RandomName,
    ScreenpackPaletteMenuLayout PaletteMenu)
{
    public Vector2 NameSpacing { get; init; }

    internal IReadOnlyDictionary<RosterPosition, ScreenpackSpriteStyle> ActiveCursors { get; init; } =
        new Dictionary<RosterPosition, ScreenpackSpriteStyle>();
    internal IReadOnlyDictionary<RosterPosition, ScreenpackSpriteStyle> DoneCursors { get; init; } =
        new Dictionary<RosterPosition, ScreenpackSpriteStyle>();
    internal IReadOnlyDictionary<RosterPosition, ScreenpackSpriteStyle> PreviewCursors { get; init; } =
        new Dictionary<RosterPosition, ScreenpackSpriteStyle>();
}

/// <summary>The authored positions and artwork references for a 2D character-selection screen.</summary>
public sealed class ScreenpackSelectLayout
{
    private const string Section = "Select Info";
    private static readonly Vector2 DefaultLocalSize = new(320, 240);
    private static readonly ScreenpackSpriteStyle EmptySprite = new(-1, -1, 0, Vector2.Zero, Vector2.One);
    private readonly Dictionary<(int? Column, int? Row), CellOverride> cells = new();
    private readonly record struct PortraitOffset(Vector2 Value, bool Inherited);
    private readonly record struct PortraitOffsets(PortraitOffset Idle, PortraitOffset Random,
        PortraitOffset Loading, PortraitOffset Slot);
    private readonly (ScreenpackSelectSpriteStyle Primary, ScreenpackSelectSpriteStyle Secondary)[] portraitSlots =
        new (ScreenpackSelectSpriteStyle, ScreenpackSelectSpriteStyle)[8];
    private readonly (PortraitOffsets Primary, PortraitOffsets Secondary)[] portraitOffsets = new (PortraitOffsets, PortraitOffsets)[8];
    private readonly (Vector2 Velocity, Vector2 MaxDistance, Vector2 Acceleration, Vector2 Friction)[,] portraitMotion =
        new (Vector2, Vector2, Vector2, Vector2)[8, 2];
    private readonly (int Primary, int Secondary)[] cooperativePortraitOrder = new (int, int)[8];
    private readonly ScreenpackSelectPlayerLayout[] cooperativePlayers = new ScreenpackSelectPlayerLayout[8];
    private readonly RosterPosition[] cooperativeStarts = new RosterPosition[8];
    public RosterGridSettings Grid { get; }
    public bool IsDeclared { get; }
    public Vector2 LocalSize { get; }
    public Vector2 Position { get; }
    public Vector2 CellSize { get; }
    public Vector2 CellSpacing { get; }
    public ScreenpackSelectSpriteStyle GridBackground { get; }
    public ScreenpackSelectSpriteStyle GridRandom { get; }
    public int RandomCharacterSwitchTime { get; }
    public bool RestartRandomMoveSound { get; }
    public ScreenpackSelectSpriteStyle GridSlot { get; }
    public ScreenpackSelectSpriteStyle GridPortrait { get; }
    public ScreenpackSelectSpriteStyle GridLoadingPortrait { get; }
    public ScreenpackSpriteStyle CellBackground => GridBackground.Sprite;
    public ScreenpackSpriteStyle CellRandom => GridRandom.Sprite;
    public ScreenpackSpriteStyle CellSlot => GridSlot.Sprite;
    public ScreenpackSpriteStyle Portrait => GridPortrait.Sprite;
    public ScreenpackSelectPlayerLayout Player1 { get; }
    public ScreenpackSelectPlayerLayout Player2 { get; }
    public ScreenpackSpriteStyle Player1CursorActive => Player1.CursorActive;
    public ScreenpackSpriteStyle Player1CursorDone => Player1.CursorDone;
    public Vector2 Player1CursorTweenFactor => Player1.CursorTweenFactor;
    public bool Player1CursorSnapOnWrap => Player1.CursorSnapOnWrap;
    public bool Player1CursorReset => Player1.CursorReset;
    public ScreenpackSelectPortrait PrimaryPortrait => Player1.PrimaryPortrait;
    public ScreenpackSelectPortrait SecondaryPortrait => Player1.SecondaryPortrait;
    public ScreenpackSpriteStyle Player1Face => PrimaryPortrait.Idle.Sprite;
    public ScreenpackSpriteStyle Player1RandomFace => PrimaryPortrait.Random.Sprite;
    public Vector2 Player1FacePosition => PrimaryPortrait.Position;
    public ScreenpackMenuWindow? Player1FaceWindow => PrimaryPortrait.Idle.Window;
    public int Player1FaceCount => PrimaryPortrait.Count;
    public bool Player1FaceApplyPalette => PrimaryPortrait.ApplyPalette;
    public ScreenpackTextStyle Player1Name => Player1.Name;
    public int Player1NameCount => Player1.NameCount;
    public string Player1RandomName => Player1.RandomName;
    public ScreenpackTextStyle Title { get; }
    public string ArcadeTitleText { get; }
    public string TeamArcadeTitleText { get; }
    public string TeamCoopTitleText { get; }
    public bool CooperativeQueue { get; }
    public string VersusTitleText { get; }
    public string TeamVersusTitleText { get; }
    public string VersusCoopTitleText { get; }
    public string TrainingTitleText { get; }
    public string WatchTitleText { get; }
    public string NetplayVersusTitleText { get; }
    public string NetplayTeamCoopTitleText { get; }
    public string NetplaySurvivalCoopTitleText { get; }
    public string FreeBattleTitleText { get; }
    public string BonusTitleText { get; }
    public string SurvivalTitleText { get; }
    public string SurvivalCoopTitleText { get; }
    public string TimeAttackTitleText { get; }
    public ScreenpackPaletteMenuLayout PaletteMenu => Player1.PaletteMenu;

    public static ScreenpackSelectLayout Load(DesktopStartupPlan startup) => Load(startup.Motif, startup.Language);

    public static ScreenpackSelectLayout Parse(string definition, string language = "en", string? defaultDefinition = null) =>
        Load(DesktopConfiguration.Parse(definition, firstWins: true), language,
            defaultDefinition is null ? null : DesktopConfiguration.Parse(defaultDefinition, firstWins: true));

    public static ScreenpackSelectLayout Load(DesktopConfiguration motif, string language = "en",
        DesktopConfiguration? defaults = null)
    {
        ArgumentNullException.ThrowIfNull(motif);
        var locale = language.Trim().ToLowerInvariant();
        if (locale.Length > 2) locale = locale[..2];
        return new(motif, defaults, locale);
    }

    public Vector2 GetCellPosition(RosterPosition position)
    {
        var cell = FindCell(position);
        var spacing = cell is null || cell.Spacing == Vector2.Zero ? CellSpacing : cell.Spacing;
        return Position + new Vector2(position.Column, position.Row) * (CellSize + spacing)
            + (cell?.Offset ?? Vector2.Zero);
    }

    public bool SkipsCell(RosterPosition position) => FindCell(position)?.Skip == true;

    /// <summary>Applies the highest-priority cell override to a cell artwork or cursor style.</summary>
    public ScreenpackSpriteStyle GetCellSprite(RosterPosition position, ScreenpackSpriteStyle style) =>
        FindCell(position) is { } cell
            ? style with
            {
                Facing = cell.Facing == 0 ? style.Facing : cell.Facing,
                Scale = cell.Scale == Vector2.Zero ? style.Scale : cell.Scale,
                Rotation = style.Rotation with
                {
                    Angle = cell.Rotation.Angle == 0 ? style.Rotation.Angle : cell.Rotation.Angle,
                    XAngle = cell.Rotation.XAngle == 0 ? style.Rotation.XAngle : cell.Rotation.XAngle,
                    YAngle = cell.Rotation.YAngle == 0 ? style.Rotation.YAngle : cell.Rotation.YAngle,
                    Projection = cell.Projection ?? style.Rotation.Projection,
                    FocalLength = cell.Rotation.FocalLength == 0 ? style.Rotation.FocalLength : cell.Rotation.FocalLength,
                },
            }
            : style;

    public ScreenpackSelectPlayerLayout GetPlayer(int side) => side switch
    {
        1 => Player1,
        2 => Player2,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    internal IEnumerable<ScreenpackSpriteStyle> CharacterArtwork()
    {
        yield return GridPortrait.Sprite;
        foreach (var player in new[] { Player1, Player2 })
        {
            yield return player.PrimaryPortrait.Idle.Sprite;
            yield return player.PrimaryPortrait.Done.Sprite;
            yield return player.SecondaryPortrait.Idle.Sprite;
            yield return player.SecondaryPortrait.Done.Sprite;
            yield return player.PaletteMenu.PreviewFace.Sprite;
            yield return player.PaletteMenu.DoneFace.Sprite;
        }
    }

    /// <summary>Slot indicators are motif art, not sprites from the selected fighter or the grid.</summary>
    public ScreenpackSelectSpriteStyle GetPortraitSlot(int side, int member, bool secondary = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(member, 1);
        if (side is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(side));
        var pair = portraitSlots[(member <= 4 ? 2 * (member - 1) : 0) + side - 1];
        return secondary ? pair.Secondary : pair.Primary;
    }

    /// <summary>Authored select-face motion in motif units. Runtime displacement belongs to each selection view.</summary>
    public (Vector2 Velocity, Vector2 MaxDistance, Vector2 Acceleration, Vector2 Friction) GetPortraitMotion(
        int side, int member, bool secondary = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(member, 1);
        if (side is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(side));
        return portraitMotion[(member <= 4 ? 2 * (member - 1) : 0) + side - 1, secondary ? 1 : 0];
    }

    /// <summary>Final local position before AIR element and sprite-axis offsets. Member numbers start at one.</summary>
    public Vector2 GetPortraitPosition(int side, int member, int teamSize, bool secondary = false,
        ScreenpackPortraitKind kind = ScreenpackPortraitKind.Character)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(member, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(teamSize, 1);
        var team = GetPlayer(side);
        // start.lua getParams uses the team for layout and p(2*(member-1)+side) for art.
        // A roster beyond p8 falls back to the side table but has no inherited pN key.
        var offsets = portraitOffsets[(member <= 4 ? 2 * (member - 1) : 0) + side - 1];
        var art = secondary ? offsets.Secondary : offsets.Primary;
        bool overlay = kind is ScreenpackPortraitKind.Random or ScreenpackPortraitKind.Slot;
        var layer = secondary && !overlay ? team.SecondaryPortrait : team.PrimaryPortrait;
        var offset = kind switch
        {
            ScreenpackPortraitKind.Character => art.Idle,
            ScreenpackPortraitKind.Random => art.Random,
            ScreenpackPortraitKind.Loading => art.Loading,
            ScreenpackPortraitKind.Slot => art.Slot,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        // Regular layers ask about the primary offset; overlays have their own keys,
        // but both overlays use the primary layer's pos/spacing/num.
        bool inherited = member <= 4 && (overlay ? offset.Inherited : offsets.Primary.Idle.Inherited);
        int seat = layer.Count == 1 && !overlay ? 1 : member;
        var point = layer.Position + offset.Value;
        if (layer.Padding && layer.Count > 0)
            point.X += (float)((2d * seat - 1) * layer.Spacing.X * layer.Count / (2d * Math.Min(layer.Count, teamSize)));
        else if (inherited)
            point.X += (seat - 1) * layer.Spacing.X;
        point.Y += (seat - 1) * layer.Spacing.Y;
        return point;
    }

    public ScreenpackSelectPlayerLayout GetCooperativePlayer(int controller, int side = 1, int member = 0)
    {
        var player = cooperativePlayers[controller - 1];
        var team = GetPlayer(side);
        int slot = (member == 0 ? controller : member) - 1;
        // Portrait authoring uses side-relative team slots rather than the physical controller.
        var order = cooperativePortraitOrder[(slot < 4 ? 2 * slot : 0) + side - 1];
        return player with
        {
            PrimaryPortrait = Position(team.PrimaryPortrait, false) with { DrawOrder = order.Primary },
            SecondaryPortrait = Position(team.SecondaryPortrait, true) with { DrawOrder = order.Secondary },
            Name = team.Name with { Offset = team.Name.Offset + (member != 0 && team.NameCount == 1 ? 0 : slot) * team.NameSpacing },
            NameCount = 1,
            RandomName = team.RandomName,
            PaletteMenu = team.PaletteMenu
        };

        // This static layout predates team selection; the view resolves live team padding at draw time.
        ScreenpackSelectPortrait Position(ScreenpackSelectPortrait portrait, bool secondary) =>
            portrait with { Position = GetPortraitPosition(side, slot + 1, Math.Max(1, portrait.Count), secondary)
                - portrait.Idle.Sprite.Offset };
    }

    public RosterPosition GetCooperativeStart(int controller) => cooperativeStarts[controller - 1];

    public ScreenpackSpriteStyle GetPlayer1Cursor(RosterPosition position, bool done) => GetCursor(1, position, done);

    public ScreenpackSpriteStyle GetCursor(int side, RosterPosition position, bool done, int cooperativeController = 0)
    {
        var player = cooperativeController == 0 ? GetPlayer(side) : cooperativePlayers[cooperativeController - 1];
        var style = done ? player.DoneCursors.GetValueOrDefault(position, player.CursorDone)
            : player.ActiveCursors.GetValueOrDefault(position, player.CursorActive);
        return GetCellSprite(position, style);
    }

    public ScreenpackSpriteStyle GetPlayer1PaletteCursor(RosterPosition position) => GetPaletteCursor(1, position);

    public ScreenpackSpriteStyle GetPaletteCursor(int side, RosterPosition position, int cooperativeController = 0)
    {
        var player = cooperativeController == 0 ? GetPlayer(side) : GetCooperativePlayer(cooperativeController, side);
        return player.PaletteMenu.PreviewCursor.HasArt
            ? GetCellSprite(position, player.PreviewCursors.GetValueOrDefault(position, player.PaletteMenu.PreviewCursor.Sprite))
            : GetCursor(side, position, done: true, cooperativeController);
    }

    private ScreenpackSelectLayout(DesktopConfiguration motif, DesktopConfiguration? defaults, string language)
    {
        var authored = new Fields(null, motif, Section, language);
        var select = new Fields(defaults, motif, Section, language);
        var info = new Fields(defaults, motif, "Info", language);
        var files = new Fields(defaults, motif, "Files", language);
        var defaultFields = defaults is null ? null : new Fields(null, defaults, Section, language);
        Grid = RosterGridSettings.Load(authored.Value, key => defaultFields?.Value(key));
        LocalSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", DefaultLocalSize), DefaultLocalSize);
        Position = ReadVector(select, "pos", new(90, 170));
        CellSize = select.Contains("cell.size") ? select.IntegerVector("cell.size", Vector2.Zero) : new(27, 27);
        CellSpacing = ReadVector(select, "cell.spacing", new(2, 2));
        var baseSpacing = motif.GetValue(Section, "cell.spacing");
        if (baseSpacing.Length > 0 && !baseSpacing.Contains(',') && !baseSpacing.Contains('&'))
            CellSpacing = new Vector2(CellSpacing.X);

        GridBackground = SelectArt("cell.bg");
        GridRandom = SelectArt("cell.random");
        RandomCharacterSwitchTime = select.Integer("cell.random.switchtime", 4);
        RestartRandomMoveSound = select.Flag("random.move.snd.cancel");
        GridSlot = SelectArt("cell.slot");
        GridPortrait = SelectArt("portrait", characterPortrait: true, fallback: EmptySprite with { Group = 9000 });
        GridLoadingPortrait = SelectArt("portrait.loading", inherit: "portrait");
        Player1 = ReadPlayer("p1.");
        Player2 = ReadPlayer("p2.");
        CooperativeQueue = select.Flag("coopqueue");
        for (int index = 0; index < cooperativePlayers.Length; index++)
        {
            var fallback = index % 2 == 0 ? Player1 : Player2;
            var start = index % 2 == 0 ? Grid.Player1Start : Grid.Player2Start;
            string prefix = $"p{index + 1}.";
            // The original supplies 3, 2, 1, 0 for each side's four portrait slots.
            int defaultOrder = 3 - index / 2;
            cooperativePortraitOrder[index] = (select.Integer(prefix + "face.draworder", defaultOrder),
                select.Integer(prefix + "face2.draworder", defaultOrder));
            portraitSlots[index] = (Slot("face", false), Slot("face2", true));
            portraitOffsets[index] = (Offsets("face", fallback.PrimaryPortrait, portraitSlots[index].Primary),
                Offsets("face2", fallback.SecondaryPortrait, portraitSlots[index].Secondary));

            for (int layer = 0; layer < 2; layer++)
            {
                string face = layer == 0 ? "face." : "face2.";
                portraitMotion[index, layer] = (Field("velocity"), Field("maxdist"), Field("accel"), Field("friction"));

                Vector2 Field(string field)
                {
                    string key = prefix + face + field;
                    string source = $"p{index % 2 + 1}.{face}{field}";
                    if (index >= 2 && !authored.Contains(key) && (authored.Contains(source) || !select.Contains(key)))
                        key = source;
                    var fallback = field == "friction" ? Vector2.One : Vector2.Zero;
                    return ReadVector(select, key, fallback, fallback);
                }
            }

            ScreenpackSelectSpriteStyle Slot(string face, bool secondary)
            {
                // motif.go does not copy the base face's optional anim/spr into .slot.
                // Once resolved, the whole .slot block can be inherited by later members.
                string key = prefix + face + ".slot";
                if (index < 2) return SelectArt(key, inherit: prefix + face);
                var side = GetPortraitSlot(index % 2 + 1, 1, secondary);
                return new(ReadSprite(select, key, side.Sprite),
                    ScreenpackMenuStyle.PositiveSize(select.IntegerVector(key + ".localcoord", side.LocalSize), LocalSize),
                    select.Integer(key + ".layerno", side.Layer),
                    select.Contains(key + ".window") ? ReadFaceWindow(select.Window(key + ".window")) : side.Window);
            }

            PortraitOffsets Offsets(string face, ScreenpackSelectPortrait layer, ScreenpackSelectSpriteStyle slot)
            {
                string source = $"p{index % 2 + 1}.{face}";
                string target = prefix + face;
                return new(Resolve("", layer.Idle.Sprite.Offset), Resolve(".random", layer.Random.Sprite.Offset),
                    Resolve(".loading", layer.Loading?.Sprite.Offset ?? layer.Idle.Sprite.Offset),
                    Resolve(".slot", slot.Sprite.Offset));

                PortraitOffset Resolve(string variant, Vector2 inherited)
                {
                    if (index < 2) return new(inherited, false);
                    string key = target + variant + ".offset";
                    // motif.go overrideParams: user destination > user side > default destination > default side.
                    // Variants on each side inherit the side's authored offset before p3..p8 are expanded.
                    bool fromUserSide = authored.Contains(source + variant + ".offset") || authored.Contains(source + ".offset");
                    if (authored.Contains(key) || (!fromUserSide && select.Contains(key)))
                        return new(ReadVector(select, key, Vector2.Zero), false);
                    return new(inherited, true);
                }
            }
            var cursor = index < 2 || !select.Keys.Any(key => key.StartsWith(prefix + "cursor.", StringComparison.OrdinalIgnoreCase))
                ? fallback : ReadPlayer(prefix);
            var startCell = select.IntegerVector(prefix + "cursor.startcell", new(start.Row, start.Column));
            cooperativeStarts[index] = new(startCell.X >= 0 && startCell.X < Grid.Rows ? (int)startCell.X : 0,
                startCell.Y >= 0 && startCell.Y < Grid.Columns ? (int)startCell.Y : 0);
            cooperativePlayers[index] = cursor;
        }
        Title = ScreenpackMenuStyle.ReadText(select, files, "title", LocalSize,
            select.Contains("title.offset") ? Vector2.Zero : new(159, 19));
        ArcadeTitleText = select.Value("title.arcade.text") ?? "Arcade";
        TeamArcadeTitleText = select.Value("title.teamarcade.text") ?? "Team Arcade";
        TeamCoopTitleText = select.Value("title.teamcoop.text") ?? "Team Co-op";
        VersusTitleText = select.Value("title.versus.text") ?? "Versus Mode";
        TeamVersusTitleText = select.Value("title.teamversus.text") ?? "Team Versus";
        VersusCoopTitleText = select.Value("title.versuscoop.text") ?? "Versus Co-op";
        TrainingTitleText = select.Value("title.training.text") ?? "Training";
        WatchTitleText = select.Value("title.watch.text") ?? "Watch Mode";
        NetplayVersusTitleText = select.Value("title.netplayversus.text") ?? "Online Versus";
        NetplayTeamCoopTitleText = select.Value("title.netplayteamcoop.text") ?? "Online Cooperative";
        NetplaySurvivalCoopTitleText = select.Value("title.netplaysurvivalcoop.text") ?? "Online Survival";
        FreeBattleTitleText = select.Value("title.freebattle.text") ?? "Quick Match";
        BonusTitleText = select.Value("title.bonus.text") ?? "Bonus";
        SurvivalTitleText = select.Value("title.survival.text") ?? "Survival";
        SurvivalCoopTitleText = select.Value("title.survivalcoop.text") ?? "Survival Co-op";
        TimeAttackTitleText = select.Value("title.timeattack.text") ?? "Time Attack";
        IsDeclared = authored.Keys.Any(IsVisualKey);

        foreach (var index in Indices(select, "cell", allowWildcard: true))
        {
            string prefix = "cell." + index.Text;
            var spacing = select.Vector(prefix + ".spacing", Vector2.Zero);
            if (spacing.X != 0 && spacing.Y == 0) spacing.Y = spacing.X;
            cells.Add((index.Column, index.Row), new CellOverride(spacing, select.Vector(prefix + ".offset", Vector2.Zero),
                select.Vector(prefix + ".scale", Vector2.Zero), select.Integer(prefix + ".facing", 1),
                select.Flag(prefix + ".skip"), ReadRotation(select, field => prefix + field),
                ReadProjection(select.Value(prefix + ".projection"))));
        }
        ScreenpackSelectPlayerLayout ReadPlayer(string prefix)
        {
            var active = ReadSprite(select, prefix + "cursor.active", EmptySprite);
            var done = ReadSprite(select, prefix + "cursor.done", EmptySprite);
            var face = ReadPortrait(prefix + "face", EmptySprite with { Group = 9000, Number = 1 });
            var face2 = ReadPortrait(prefix + "face2", EmptySprite);
            var palette = new ScreenpackPaletteMenuLayout(select.Integer("paletteselect", 0),
                ReadVector(select, prefix + "palmenu.pos", Vector2.Zero),
                SelectArt(prefix + "palmenu.bg"), PaletteText(prefix + "palmenu.number"), PaletteText(prefix + "palmenu.text"),
                select.Value(prefix + "palmenu.text.text") ?? "Color", select.Value(prefix + "palmenu.random.text") ?? "?",
                select.Integer("palmenu.random.switchtime", 4),
                !select.Contains("palmenu.random.applypal") || select.Flag("palmenu.random.applypal"),
                SelectArt(prefix + "palmenu.preview", characterPortrait: true, inherit: prefix + "face"),
                face.Done, SelectArt(prefix + "cursor.preview"));
            return new(active, done, ReadVector(select, prefix + "cursor.tween.factor", new(.5f, .5f)),
                select.Flag(prefix + "cursor.tween.wrap.snap"), select.Flag(prefix + "cursor.reset"), face, face2,
                ScreenpackMenuStyle.ReadText(select, files, prefix + "name", LocalSize),
                select.Integer(prefix + "name.num", 4), select.Value(prefix + "name.random.text") ?? "Random", palette)
            {
                ActiveCursors = ReadCursors(prefix + "cursor.active", active),
                DoneCursors = ReadCursors(prefix + "cursor.done", done),
                PreviewCursors = ReadCursors(prefix + "cursor.preview", palette.PreviewCursor.Sprite),
                NameSpacing = select.Vector(prefix + "name.spacing", Vector2.Zero),
            };
        }

        ScreenpackSelectPortrait ReadPortrait(string prefix, ScreenpackSpriteStyle sprite) => new(
            SelectArt(prefix, characterPortrait: true, fallback: sprite),
            SelectArt(prefix + ".random", inherit: prefix),
            SelectArt(prefix + ".done", characterPortrait: true, inherit: prefix),
            select.Vector(prefix + ".pos", Vector2.Zero), select.Integer(prefix + ".num", 1),
            select.Flag(prefix + ".applypal"))
        {
            Spacing = select.Vector(prefix + ".spacing", Vector2.Zero),
            Padding = select.Flag(prefix + ".padding"),
            Loading = SelectArt(prefix + ".loading", inherit: prefix),
        };

        ScreenpackSelectSpriteStyle SelectArt(string prefix, bool characterPortrait = false,
            ScreenpackSpriteStyle? fallback = null, string? inherit = null)
        {
            string Key(string field) => inherit is not null && !authored.Contains(prefix + field) &&
                (authored.Contains(inherit + field) || !select.Contains(prefix + field)) ? inherit + field : prefix + field;
            var sprite = ReadSprite(select, prefix, fallback ?? EmptySprite) with
            {
                Offset = ReadVector(select, Key(".offset"), Vector2.Zero),
                Scale = ReadVector(select, Key(".scale"), Vector2.One, Vector2.One),
                Facing = select.Integer(Key(".facing"), 1),
                Rotation = ReadRotation(select, Key),
            };
            return new(sprite, characterPortrait ? LocalSize : ScreenpackMenuStyle.PositiveSize(
                select.IntegerVector(Key(".localcoord"), LocalSize), LocalSize),
                select.Integer(Key(".layerno"), 0), ReadFaceWindow(select.Window(Key(".window"))));
        }

        ScreenpackTextStyle PaletteText(string prefix)
        {
            var style = ScreenpackMenuStyle.ReadText(select, files, prefix, LocalSize);
            return style with { Window = ReadFaceWindow(style.Window) };
        }

        IReadOnlyDictionary<RosterPosition, ScreenpackSpriteStyle> ReadCursors(string prefix, ScreenpackSpriteStyle defaults)
        {
            var cursors = new Dictionary<RosterPosition, ScreenpackSpriteStyle>();
            foreach (var index in Indices(select, prefix, allowWildcard: false))
                cursors.Add(new(index.Row!.Value, index.Column!.Value), ReadSprite(select, prefix + "." + index.Text, defaults));
            return cursors;
        }
    }

    private CellOverride? FindCell(RosterPosition position) =>
        cells.GetValueOrDefault((position.Column, position.Row)) ?? cells.GetValueOrDefault((position.Column, null))
        ?? cells.GetValueOrDefault((null, position.Row)) ?? cells.GetValueOrDefault((null, null));

    internal static ScreenpackSpriteStyle ReadSprite(Fields fields, string prefix, ScreenpackSpriteStyle defaults)
    {
        string? sprite = fields.Value(prefix + ".spr");
        var (group, number) = (defaults.Group, defaults.Number);
        if (sprite is not null)
        {
            string[] components = fields.Parts(prefix + ".spr");
            group = Get(0, string.IsNullOrWhiteSpace(sprite) ? 0 : -1);
            number = Get(1, 0);

            int Get(int index, int fallback) => index < components.Length && int.TryParse(components[index],
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        }
        return new(fields.Integer(prefix + ".anim", defaults.Animation), group, number,
            ReadVector(fields, prefix + ".offset", defaults.Offset),
            ReadVector(fields, prefix + ".scale", defaults.Scale, Vector2.One),
            fields.Integer(prefix + ".facing", defaults.Facing), defaults.Mask)
        {
            Rotation = ReadRotation(fields, field => prefix + field, defaults.Rotation),
        };
    }

    internal static ScreenpackSpriteRotation ReadRotation(Fields fields, Func<string, string> key,
        ScreenpackSpriteRotation defaults = default)
    {
        float Number(string field, float missing) => fields.Vector(key(field), new(missing, 0)).X;
        return new(Number(".angle", defaults.Angle), Number(".xangle", defaults.XAngle),
            Number(".yangle", defaults.YAngle), ReadProjection(fields.Value(key(".projection"))) ?? defaults.Projection,
            Number(".focallength", defaults.FocalLength));
    }

    private static ScreenpackProjection? ReadProjection(string? value) => value?.ToLowerInvariant() switch
    {
        "orthographic" => ScreenpackProjection.Orthographic,
        "perspective" => ScreenpackProjection.Perspective,
        "perspective2" => ScreenpackProjection.Perspective2,
        _ => null,
    };

    private static Vector2 ReadVector(Fields fields, string key, Vector2 omitted, Vector2 partial = default)
    {
        var value = fields.Value(key);
        if (value is null) return omitted;
        // Declared partial arrays start from their struct defaults, and blank arrays are cleared.
        return string.IsNullOrWhiteSpace(value) ? Vector2.Zero : fields.Vector(key, partial);
    }

    internal static ScreenpackMenuWindow? ReadFaceWindow(ScreenpackMenuWindow? window)
    {
        if (window is not { } rect || rect == default) return null;
        return new(Math.Min(rect.Left, rect.Right), Math.Min(rect.Top, rect.Bottom),
            Math.Max(rect.Left, rect.Right), Math.Max(rect.Top, rect.Bottom));
    }

    private static bool IsVisualKey(string key)
    {
        string field = key.ToLowerInvariant();
        if (field.StartsWith("p2.", StringComparison.Ordinal)) field = "p1." + field[3..];
        if (field.Length > 3 && field[0] == 'p' && field[1] is >= '3' and <= '8' && field[2] == '.' &&
            (field[3..].StartsWith("face.", StringComparison.Ordinal) || field[3..].StartsWith("face2.", StringComparison.Ordinal)))
            return true;
        // The default surface already consumes a caption and static face reference.
        if (field is "p1.face.spr" or "title.arcade.text" or "title.teamarcade.text"
            || field.EndsWith(".snd", StringComparison.Ordinal) || field.EndsWith(".key", StringComparison.Ordinal)
            || field.EndsWith(".switchtime", StringComparison.Ordinal)) return false;
        return field is "pos" or "cell.size" or "cell.spacing" or "portrait.offset" or "portrait.scale"
            || VisualPrefixes.Any(prefix => field.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static readonly string[] VisualPrefixes =
        ["cell.bg.", "cell.random.", "cell.slot.", "p1.cursor.active.", "p1.cursor.done.", "p1.cursor.preview.",
         "p1.face.", "p1.face2.", "p1.name.", "title.", "p1.palmenu.bg.", "p1.palmenu.number.", "p1.palmenu.text.", "p1.palmenu.preview."];

    private static IEnumerable<CellIndex> Indices(Fields fields, string prefix, bool allowWildcard)
    {
        string start = prefix + ".";
        var indices = new HashSet<(int?, int?)>();
        foreach (var field in fields.Keys)
        {
            if (!field.StartsWith(start, StringComparison.OrdinalIgnoreCase)) continue;
            int dot = field.IndexOf('.', start.Length);
            if (dot < 0) continue;
            string text = field[start.Length..dot];
            var parts = text.Split('-');
            if (parts.Length != 2 || !ReadAxis(parts[0], out int? column) || !ReadAxis(parts[1], out int? row)) continue;
            if (indices.Add((column, row))) yield return new(text, column, row);
        }

        bool ReadAxis(string token, out int? coordinate)
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                && (token.Length == 1 || token[0] != '0'))
            {
                coordinate = parsed;
                return true;
            }
            coordinate = null;
            return allowWildcard && token == "*";
        }
    }

    private sealed record CellOverride(Vector2 Spacing, Vector2 Offset, Vector2 Scale, int Facing, bool Skip,
        ScreenpackSpriteRotation Rotation, ScreenpackProjection? Projection);
    private readonly record struct CellIndex(string Text, int? Column, int? Row);
}
