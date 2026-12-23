// Ikemen GO v1.0.0: start.lua f_stageMenu, main.lua f_materializeStagePortrait, system.go Select.AddStage.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>A selectable stage's metadata and art. Reading the portrait does not load a fight.</summary>
public sealed class ScreenpackStagePortrait
{
    private readonly Lazy<IndexedSpriteArchive?> sprites;
    private readonly Lazy<AirActionTable> actions;

    private ScreenpackStagePortrait(string path, string name, int localWidth, float portraitScale,
        Func<IndexedSpriteArchive?> loadSprites, Lazy<AirActionTable> actions)
    {
        Path = path;
        Name = name;
        LocalWidth = localWidth;
        PortraitScale = portraitScale;
        sprites = new(loadSprites);
        this.actions = actions;
    }

    public string Path { get; }
    public string Name { get; }
    public int LocalWidth { get; }
    public float PortraitScale { get; }
    public IndexedSpriteArchive? Sprites => sprites.Value;
    public AirActionTable Actions => actions.Value;
    internal SelectRosterStage? RosterEntry { get; private set; }

    internal ScreenpackStagePortrait WithRosterEntry(SelectRosterStage entry)
    {
        var portrait = (ScreenpackStagePortrait)MemberwiseClone();
        portrait.RosterEntry = entry;
        return portrait;
    }

    public static ScreenpackStagePortrait Load(DesktopStartupPlan startup, string path) => Load(startup, path, null);

    internal static ScreenpackStagePortrait Load(DesktopStartupPlan startup, SelectRosterStage stage) =>
        Load(startup, stage.DefinitionPath, stage);

    internal static ScreenpackStagePortrait LoadPreview(DesktopStartupPlan startup, string path,
        ScreenpackPreviewArtwork artwork) => Load(startup, path, null, artwork);

    private static ScreenpackStagePortrait Load(DesktopStartupPlan startup, string path, SelectRosterStage? stage,
        ScreenpackPreviewArtwork? artwork = null)
    {
        string root = startup.ContentRoot;
        byte[] bytes = DesktopMotifFile.Read(root, path);
        var sections = CharacterIni.Read(path, bytes).ToArray();
        var info = Section("info");
        string name = CharacterIni.Unquote(info?.Get("displayname")?.Text ?? info?.Get("name")?.Text ?? path, files: false);
        var stageInfo = Section("stageinfo");
        int width = CharacterIni.ReadInteger((stageInfo?.Get("localcoord")?.Text ?? "").Split(',', 2)[0]);
        float scale = float.TryParse(stageInfo?.Get("portraitscale")?.Text, NumberStyles.Float, CultureInfo.InvariantCulture,
            out float authoredScale) && float.IsFinite(authoredScale) ? authoredScale : 1;
        var actions = new Lazy<AirActionTable>(() => AirActionTable.Read(path, bytes));
        return new(path, name, width > 0 ? width : 320, scale, LoadSprites, actions)
        {
            RosterEntry = stage,
        };

        CharacterSection? Section(string section) =>
            sections.FirstOrDefault(candidate => candidate.Name == $"{startup.Language}.{section}")
            ?? sections.FirstOrDefault(candidate => candidate.Name == section);

        IndexedSpriteArchive? LoadSprites()
        {
            if (Section("bgdef")?.Get("spr") is not { Text.Length: > 0 } sprite) return null;
            var resolved = ScreenpackAssets.ResolveBeside(root, path, sprite.Text);
            return resolved is null ? null : IndexedSpriteArchive.Decode(DesktopMotifFile.Read(root, resolved), resolved,
                artwork?.ResolveSprites(actions.Value));
        }
    }
}

/// <summary>The shared stage cursor, including the authored Random row before or after the stage list.</summary>
public sealed class ScreenpackStageSelection(DesktopStartupPlan startup, SelectRoster roster, int randomMode,
    ScreenpackSelectionAssets? assets = null)
{
    private readonly ScreenpackStagePortrait[] stages = roster.Stages.Where(stage =>
            !stage.Hidden && stage.IncludeStage is 1 or -1)
        .Select(stage => assets?.Stage(stage.DefinitionPath)?.WithRosterEntry(stage) ??
            ScreenpackStagePortrait.Load(startup, stage)).ToArray();

    public int Number { get; private set; } = randomMode is 0 or 2 ? 1 : 0;
    public ScreenpackStagePortrait? Current => Number > 0 && Number <= stages.Length ? stages[Number - 1] : null;

    public bool Move(int offset)
    {
        if (offset == 0 || stages.Length == 0) return false;
        int minimum = randomMode == 0 ? 1 : 0;
        int size = stages.Length - minimum + 1;
        int next = minimum + ((Number - minimum + offset) % size + size) % size;
        bool changed = next != Number;
        Number = next;
        return changed;
    }

    public ScreenpackStagePortrait? Confirm(Random random) => Current ??
        (stages.Length == 0 ? null : stages[random.Next(stages.Length)]);

    internal ScreenpackStagePortrait? Confirm(CombatRandom random, StageShuffleBags<int> stagesByMode) => Current ??
        (stages.Length == 0 ? null : stages[stagesByMode.NextIndex(0, stages.Length, random)]);

    internal ScreenpackStagePortrait? Confirm(CombatRandom random)
    {
        if (Current is { } stage) return stage;
        if (stages.Length == 0) return null;
        var bag = (ScreenpackStagePortrait[])stages.Clone();
        CampaignLineup.Shuffle(bag, random);
        return bag[^1];
    }
}

/// <summary>Screenpack stage portrait and text shared by character select and the pre-match VS screen.</summary>
public sealed record ScreenpackStagePreviewLayout(Vector2 Position, ScreenpackSelectSpriteStyle Portrait,
    ScreenpackSelectSpriteStyle Background, ScreenpackSelectSpriteStyle RandomPortrait, ScreenpackTextStyle Text,
    ScreenpackTextStyle Active, ScreenpackTextStyle Active2, ScreenpackTextStyle Done, string Format, string RandomText,
    int RandomMode, int BlinkTicks)
{
    public ScreenpackSelectSpriteStyle? LoadingPortrait { get; init; }

    public static ScreenpackStagePreviewLayout Load(DesktopStartupPlan startup, string section)
    {
        bool selecting = section == "Select Info";
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var local = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        var text = ScreenpackMenuStyle.ReadText(fields, files, "stage", local);
        return new(fields.Vector("stage.pos", new(local.X / 2, local.Y - 13)),
            Art("stage.portrait", new(-1, 9000, 1, Vector2.Zero, Vector2.One)),
            Art("stage.portrait.bg", MissingSprite), Art("stage.portrait.random", MissingSprite),
            text, TextVariant("stage.active"), TextVariant("stage.active2"), TextVariant("stage.done"),
            fields.Value("stage.text") ?? (selecting ? "Stage %i: %s" : "Next Stage: %s"),
            fields.Value("stage.random.text") ?? "Stage: Random",
            fields.Integer("stage.randomselect", 1), Math.Max(0, fields.Integer("stage.active.switchtime", 2)))
        {
            LoadingPortrait = LoadingArt(),
        };

        ScreenpackSelectSpriteStyle LoadingArt()
        {
            const string prefix = "stage.portrait.loading";
            const string parent = "stage.portrait";
            var inherited = new Fields(fields.Keys.Where(key => key.StartsWith(parent + ".", StringComparison.OrdinalIgnoreCase) &&
                    !key.Equals(parent + ".anim", StringComparison.OrdinalIgnoreCase) &&
                    !key.Equals(parent + ".spr", StringComparison.OrdinalIgnoreCase))
                .Select(key => KeyValuePair.Create(key, fields.Value(key)!))
                .Concat(fields.Keys.Where(key => key.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase))
                    .Select(key => KeyValuePair.Create(parent + key[prefix.Length..], fields.Value(key)!))));
            // Transform settings inherit from the normal portrait. The animation and sprite belong to the motif.
            return Art(parent, MissingSprite, inherited);
        }

        ScreenpackSelectSpriteStyle Art(string key, ScreenpackSpriteStyle fallback, Fields? source = null)
        {
            source ??= fields;
            return new(ScreenpackSelectLayout.ReadSprite(source, key, fallback),
                ScreenpackMenuStyle.PositiveSize(source.IntegerVector(key + ".localcoord", local), local),
                source.Integer(key + ".layerno", 0), source.Window(key + ".window"));
        }

        ScreenpackTextStyle TextVariant(string key)
        {
            var variant = ScreenpackMenuStyle.ReadText(fields, files, key, text.LocalSize, text.Offset, text.Font);
            return variant with
            {
                Layer = fields.Integer(key + ".layerno", text.Layer),
                Scale = fields.Vector(key + ".scale", text.Scale),
                Window = fields.Window(key + ".window") ?? text.Window,
            };
        }
    }

    private static readonly ScreenpackSpriteStyle MissingSprite = new(-1, -1, 0, Vector2.Zero, Vector2.One);

    /// <summary>Select the text object at a one-based stage preview tick, independent of redraw count.</summary>
    public ScreenpackTextStyle CaptionStyleAt(long tick, bool selected)
    {
        if (selected) return Done;
        // start.lua f_selectScreen begins on active with stageActiveState=false.
        // The first expiration selects active again; only the second switches to active2.
        long switches = tick / (Math.Max(0, BlinkTicks) + 1L);
        return switches > 0 && switches % 2 == 0 ? Active2 : Active;
    }

    public string Caption(int number, ScreenpackStagePortrait? stage) => stage is null
        ? RandomText
        : Format.Replace("%i", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%s", stage.Name, StringComparison.Ordinal);
}
