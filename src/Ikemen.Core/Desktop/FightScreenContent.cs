// Ikemen GO v1.0.0 fightscreen.go: loadFightScreen and resolveLifebarPrefixOperators.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>The authored fight screen shared by the presenters of one match.</summary>
public sealed class FightScreenContent
{
    private readonly CharacterSection[] sections;
    private readonly ScreenpackMenuStyle.Settings files;
    private readonly float fontScale;
    private readonly Dictionary<int, (string? Path, int Height)> actionFonts = new();
    private readonly Lazy<AirActionTable> actions;
    private readonly Lazy<IndexedSpriteArchive?> sprites;
    private string PathName => Match.Setup.Fight;
    private string Root => Startup.ContentRoot;

    internal DesktopStartupPlan Startup { get; }
    internal MatchDefinition Match { get; }
    public Vector2 LocalSize { get; }
    internal AirActionTable Actions => actions.Value;
    internal IndexedSpriteArchive? Sprites => sprites.Value;
    internal bool HasSpriteReference => !string.IsNullOrWhiteSpace(Section("files")?.Get("sff")?.Text);

    public FightScreenContent(DesktopStartupPlan startup, MatchDefinition match)
    {
        Startup = startup;
        Match = match;
        byte[] definition = DesktopMotifFile.Read(Root, PathName);
        if (!Convert.ToHexString(SHA256.HashData(definition)).Equals(match.AssetHashes[PathName], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Fight screen '{PathName}' changed after the match was loaded.");
        sections = CharacterIni.Read(PathName, definition).ToArray();
        files = Fields(Section("files"));
        actions = new(() => match.FightActions?.Actions ?? AirActionTable.Read(PathName, definition));
        sprites = new(LoadSprites);
        var standard = new Vector2(320, 240);
        var motif = new ScreenpackMenuStyle.Settings(null, startup.Motif, "Info", startup.Language);
        var fallback = ScreenpackMenuStyle.PositiveSize(motif.IntegerVector("localcoord", standard), standard);
        var info = Section("info");
        LocalSize = ReadLocalSize(info, fallback);
        fontScale = Fields(info).Flag("doubleres") ? .5f : 1;
    }

    internal CharacterSection? Section(string name) =>
        Array.Find(sections, section => section.Name == name);

    internal static Vector2 ReadLocalSize(CharacterSection? info, Vector2 fallback) =>
        ScreenpackMenuStyle.PositiveSize(FightScreenLifeBars.IntegerVector(info?.Get("localcoord"), fallback), fallback);

    internal CharacterSection? PlayerSection(string name, string player)
    {
        var source = Section(name);
        return ResolvePrefixedSection(source, player, "p*");
    }

    internal CharacterSection? TeamPlayerSection(string name, int slot)
    {
        int side = (slot - 1) % 2 + 1;
        var simul = side == 1 ? Match.Setup.Player1SimulPartners : Match.Setup.Player2SimulPartners;
        var tag = side == 1 ? Match.Setup.Player1TagPartners : Match.Setup.Player2TagPartners;
        int? partnerCount = simul?.Count ?? tag?.Count;
        bool turns = side == 1 ? Match.Setup.Player1TurnsReserves is not null : Match.Setup.Player2TurnsReserves is not null;
        var section = Section(name);
        if (partnerCount is { } count)
        {
            bool leaderFallback = name is "powerbar" or "guardbar" or "stunbar";
            string team = tag is null ? "simul" : "tag";
            var baseTeam = TeamSection(team + " ");
            section = count == 1 ? baseTeam : TeamSection($"{team}_{count + 1}p ")
                ?? (slot <= 2 || !leaderFallback ? baseTeam : null);
            if (section is null && slot <= 2 && leaderFallback) section = Section(name);
        }
        else if (turns) section = TeamSection("turns ") ?? section;
        return ResolvePrefixedSection(section, $"p{slot}", "p*");

        CharacterSection? TeamSection(string team) => Array.Find(sections,
            value => value.Name == team && value.Subname == name);
    }

    internal IEnumerable<int> HudSlots(string name)
    {
        for (int side = 1; side <= 2; side++)
        {
            int leader = side;
            var slots = Match.ActivePlayerSlots.Where(slot => (slot - 1) % 2 + 1 == leader);
            if (Fields(TeamPlayerSection(name, leader)).Flag("leaderontop")) slots = slots.Reverse();
            foreach (int slot in slots) yield return slot;
        }
    }

    internal static CharacterSection? ResolvePrefixedSection(CharacterSection? source, string prefix, string wildcard)
    {
        if (source is null || !source.Values.Keys.Any(key => key.Contains('*') || key.Contains('|'))) return source;
        var resolved = new CharacterSection(source.Name);
        foreach (var (key, field) in source.Values)
        {
            int dot = key.IndexOf('.');
            if (dot > 0 && key[..dot].Split('|', StringSplitOptions.TrimEntries)
                .Any(selector => selector == wildcard || selector == prefix))
                resolved.Values[prefix + key[dot..]] = field;
            else
                resolved.Values[key] = field;
        }
        return resolved;
    }

    internal static ScreenpackMenuStyle.Settings Fields(CharacterSection? section) =>
        new(section?.Values.Select(field => new KeyValuePair<string, string>(field.Key, field.Value.Text))
            ?? []);

    internal ScreenpackTextStyle ReadText(ScreenpackMenuStyle.Settings section, string prefix, int defaultLayer = 0)
    {
        var style = ScreenpackMenuStyle.ReadText(section, files, prefix, LocalSize);
        int layer = section.Integer(prefix + ".layerno", defaultLayer);
        var font = style.Font;
        string? resolved = font.File is { } file ? Resolve(file, "font/") : null;
        font = resolved is null
            ? font with { IsDeclared = true, Index = -1, File = null }
            : font with { File = Path.GetFullPath(resolved, Root), Height = font.Height == 0 ? -1 : font.Height };
        var facing = new Vector2(section.Integer(prefix + ".facing", 1) < 0 ? -1 : 1,
            section.Integer(prefix + ".vfacing", 1) < 0 ? -1 : 1);
        return style with
        {
            Font = font,
            Offset = style.Offset + (Vector2.One - facing) * fontScale / 2,
            Scale = style.Scale * facing * fontScale,
            Layer = Math.Clamp(layer, -4095, 2),
            Window = style.Window == default(ScreenpackMenuWindow) ? null : style.Window,
        };
    }

    /// <summary>Resolves the default authored font and layout for a team's LifebarAction captions.</summary>
    public ScreenpackTextStyle? ReadActionCaption(int side)
    {
        string team = $"team{side}";
        var section = ResolvePrefixedSection(Section("action"), team, "team*");
        var style = ReadText(Fields(section), team + ".text", defaultLayer: 2);
        // Like FightScreenAction.draw, the default action font must name a valid Fight DEF font slot.
        return style.Font.Index >= 0 && !style.Font.IsDisabled ? style : null;
    }

    /// <summary>Apply message overrides only when [Action] enables text on the target team.
    /// A missing requested font suppresses that caption, not the rest of its HUD row.</summary>
    public ScreenpackTextStyle? ResolveActionCaption(ScreenpackTextStyle? layout, LifebarActionFont? requested)
    {
        if (layout is null || requested is not { } selector) return layout;
        var font = layout.Font;
        if (selector.Number >= 0 && selector.Number != font.Index)
        {
            if (!actionFonts.TryGetValue(selector.Number, out var slot))
            {
                var (file, height) = ScreenpackMenuStyle.FontSlot(files, selector.Number);
                if (file is null) return null; // Do not cache arbitrary script indices.
                var path = Resolve(file, "font/");
                slot = (path is null ? null : Path.GetFullPath(path, Root), height == 0 ? -1 : height);
                actionFonts.Add(selector.Number, slot);
            }
            if (slot.Path is null) return null;
            font = font with { Index = selector.Number, File = slot.Path, Height = slot.Height };
        }
        return layout with
        {
            Font = font with
            {
                Bank = selector.Bank < 0 ? font.Bank : selector.Bank,
                Alignment = selector.Alignment == int.MinValue ? font.Alignment : selector.Alignment,
                Red = selector.ColorSet ? Math.Clamp(selector.Red, 0, 255) : font.Red,
                Green = selector.ColorSet ? Math.Clamp(selector.Green, 0, 255) : font.Green,
                Blue = selector.ColorSet ? Math.Clamp(selector.Blue, 0, 255) : font.Blue,
                Alpha = selector.ColorSet ? Math.Clamp(selector.Alpha, 0, 255) : font.Alpha,
            },
        };
    }

    internal SoundBank? ReadRoundSounds()
    {
        if (Section("files")?.Get("snd") is not { Text.Length: > 0 } reference) return null;
        string name = CharacterIni.Unquote(reference.Text, files: true).Replace('\\', '/');
        return OptionalFightAsset.Read(Resolve(name, ""), path =>
            Startup.BootFightMedia.Read(Root, path, DesktopMotifFile.Read(Root, path), bytes => SoundBank.Read(path, bytes)));
    }

    private IndexedSpriteArchive? LoadSprites()
    {
        if (Match.FightActions?.Sprites is { } existing) return existing;
        if (Section("files")?.Get("sff") is not { Text.Length: > 0 } reference) return null;
        string name = CharacterIni.Unquote(reference.Text, files: true).Replace('\\', '/');
        return OptionalFightAsset.Read(Resolve(name, ""), path =>
            Startup.BootFightMedia.Read(Root, path, DesktopMotifFile.Read(Root, path), bytes => IndexedSpriteArchive.Decode(bytes, path)));
    }

    private string? Resolve(string name, string fallbackDirectory) =>
        ScreenpackAssets.Search(Root, name, fallbackDirectory, PathName, Startup.MotifPath, "", "data/");
}
