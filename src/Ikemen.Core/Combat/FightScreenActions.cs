// Ikemen GO v1.0.0 fightscreen.go: FightScreenAction, insertFSMsg and appendAction.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed record FightActionTeamLayout(Vector2 Position, Vector2 Spacing, FightLifeBarArt? Background,
    FightLifeBarArt Front)
{
    internal int DisplayTime { get; init; }
    internal int Maximum { get; init; }
    internal float StartX { get; init; }
    internal float ShowSpeed { get; init; }
    internal float HideStep { get; init; }
}

/// <summary>The selected Fight DEF action layouts and their fight-screen artwork.</summary>
public sealed record FightScreenActions(Vector2 LocalSize, IndexedSpriteArchive? Sprites, AirActionTable Actions,
    FightActionTeamLayout First, FightActionTeamLayout Second)
{
    internal SoundBank? Sounds { get; init; }

    internal static FightScreenActions Read(CharacterSection action, CharacterSection? info, CharacterSection? motifInfo,
        IndexedSpriteArchive? sprites, AirActionTable actions)
    {
        var fallback = FightScreenLifeBars.IntegerVector(motifInfo?.Get("localcoord"), new(320, 240));
        var local = ScreenpackMenuStyle.PositiveSize(FightScreenLifeBars.IntegerVector(info?.Get("localcoord"), fallback),
            ScreenpackMenuStyle.PositiveSize(fallback, new(320, 240)));
        float fontScale = info?.Get("doubleres")?.Text.ToLowerInvariant() is "1" or "t" or "true" ? .5f : 1;
        return new(local, sprites, actions, ReadTeam(1), ReadTeam(2));

        FightActionTeamLayout ReadTeam(int side)
        {
            string prefix = $"team{side}.";
            var layout = ResolveTeam(action, prefix);
            var position = FightScreenLifeBars.IntegerVector(layout.Get(prefix + "pos"), Vector2.Zero);
            float start = Float("start.x", 0);
            if (side == 2)
            {
                float relative = local.X - start;
                start = relative < 0 ? relative : Math.Min(position.X - start, 0);
            }
            return new(position,
                FightScreenLifeBars.IntegerVector(layout.Get(prefix + "spacing"), Vector2.Zero),
                FightScreenLifeBars.ReadArt(layout, prefix + "bg.", actions, defaultLayer: 2),
                FightScreenLifeBars.ReadArt(layout, prefix + "front.", actions, defaultLayer: 2, spriteOverride: (0, 0))!)
            {
                DisplayTime = Integer("displaytime", 90),
                Maximum = Integer("max", 8),
                StartX = start,
                ShowSpeed = Math.Max(1, Float("showspeed", 8)),
                HideStep = fontScale * Float("hidespeed", 4) * local.X / 320,
            };

            int Integer(string key, int fallback) => layout.Get(prefix + key) is { Text.Length: > 0 } field
                ? CharacterIni.ReadInteger(field.Text) : fallback;

            float Float(string key, float fallback) => layout.Get(prefix + key) is { Text.Length: > 0 } field
                ? FighterStateProgram.ReadFloat(field.Text) : fallback;
        }
    }

    private static CharacterSection ResolveTeam(CharacterSection section, string prefix)
    {
        var resolved = new CharacterSection(section.Name);
        foreach (var (key, value) in section.Values)
        {
            int dot = key.IndexOf('.');
            if (dot < 0) continue;
            string selector = key[..dot];
            foreach (string team in selector.Split('|', StringSplitOptions.TrimEntries))
                if (team == "team*" || team == prefix[..^1])
                {
                    resolved.Values[prefix + key[(dot + 1)..]] = value;
                    break;
                }
        }
        return resolved;
    }
}

/// <summary>Raw FSMsg font fields. Equality is checked before fallback and RGBA clamping.</summary>
public readonly record struct LifebarActionFont(int Number, int Bank, int Alignment, bool ColorSet,
    int Red, int Green, int Blue, int Alpha);

public sealed record LifebarActionFrame(int Team, int Group, int Number, float X, float Y, int AnimationTick)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Animation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Caption { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LifebarActionFont? CaptionFont { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FighterPaletteEffect? CaptionPalette { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesCharacterAnimation { get; init; }
    [JsonIgnore]
    public MatchFighterArt? CharacterArt { get; init; }
}

public readonly record struct LifebarActionSound(int Group, int Number, string Library);

internal readonly record struct LifebarActionSprite(int Group, int Number, int Animation = -1, string Text = "",
    bool UsesCharacterAnimation = false, LifebarActionFont? Font = null);

internal sealed class LifebarActionQueue(FightScreenActions definition)
{
    private sealed class Message(LifebarActionSprite sprite, int time, float start, CharacterPalFxDefinition? captionPalette,
        MatchFighterArt? characterArt)
    {
        internal LifebarActionSprite Sprite { get; } = sprite;
        internal CharacterPalFxDefinition? CaptionPalette { get; } = captionPalette;
        internal MatchFighterArt? CharacterArt { get; } = characterArt;
        internal int Time = time;
        internal float Offset = start;
        internal int Age;
        internal int AnimationTick = -1;
        internal bool Retired;

        internal Message Copy() => (Message)MemberwiseClone();
    }

    private readonly List<Message> first = new(), second = new();
    private readonly List<LifebarActionSound> sounds = new();

    internal void AddSound(LifebarActionSound sound) => sounds.Add(sound);
    internal IReadOnlyList<LifebarActionSound>? CaptureSounds() => sounds.Count == 0 ? null : sounds.ToArray();
    internal void BeginTick() => sounds.Clear();

    internal LifebarActionQueue Copy()
    {
        var copy = new LifebarActionQueue(definition);
        copy.first.AddRange(first.ConvertAll(message => message.Copy()));
        copy.second.AddRange(second.ConvertAll(message => message.Copy()));
        copy.sounds.AddRange(sounds);
        return copy;
    }

    internal void Add(int side, LifebarActionSprite sprite, bool top, int time, float timeMultiplier, int refresh,
        CharacterPalFxDefinition? captionPalette = null, MatchFighterArt? characterArt = null)
    {
        if (sprite.Group == -1 && sprite.Animation == -1 && sprite.Text.Length == 0) return;
        var layout = side == 1 ? definition.First : definition.Second;
        var messages = side == 1 ? first : second;
        int lifetime = (int)((time < 0 ? layout.DisplayTime : time) * timeMultiplier);
        float start = layout.StartX * 2;

        if (refresh is 1 or 2 && messages.Find(message => !message.Retired && message.Sprite == sprite) is { } previous)
        {
            previous.Time = lifetime;
            previous.Age = 0;
            if (refresh == 2) previous.Offset = start;
            return;
        }

        int count = 0, oldest = 0, oldestAge = 0;
        for (int index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            if (message.Retired) continue;
            count++;
            if (message.Time > 0 && message.Age > oldestAge)
                (oldest, oldestAge) = (index, message.Age);
        }
        if (count >= layout.Maximum && messages.Count > 0) messages[oldest].Time = 0;

        int insertion = 0;
        if (!top)
        {
            insertion = messages.FindIndex(IsRetired);
            if (insertion < 0) insertion = messages.Count;
            else messages.RemoveAt(insertion);
        }
        int vacancy = insertion == 0 ? messages.FindIndex(IsRetired) : messages.FindLastIndex(IsRetired);
        if (vacancy >= insertion) messages.RemoveAt(vacancy);
        messages.Insert(insertion, new(sprite, lifetime, start, captionPalette, characterArt));
    }

    private static bool IsRetired(Message message) => message.Retired;

    internal void Step()
    {
        StepSide(first, definition.First);
        StepSide(second, definition.Second);
    }

    private static void StepSide(List<Message> messages, FightActionTeamLayout layout)
    {
        foreach (var message in messages)
        {
            if (message.Time > 0) message.Offset -= message.Offset / layout.ShowSpeed;
            else
            {
                message.Offset -= layout.HideStep;
                if (message.Offset < layout.StartX * 2) message.Retired = true;
            }
            if (Math.Abs(message.Offset) < 1) message.Time--;
            message.Age++;
            message.AnimationTick++;
        }
        if (messages.Count > 0 && messages[^1].Retired) messages.RemoveAt(messages.Count - 1);
    }

    internal IReadOnlyList<LifebarActionFrame>? Capture(bool hideFirst, bool hideSecond)
    {
        if ((hideFirst || first.Count == 0) && (hideSecond || second.Count == 0)) return null;
        var frames = new List<LifebarActionFrame>();
        if (!hideFirst) CaptureSide(1, first, definition.First);
        if (!hideSecond) CaptureSide(2, second, definition.Second);
        return frames.Count == 0 ? null : frames.AsReadOnly();

        void CaptureSide(int side, List<Message> messages, FightActionTeamLayout layout)
        {
            for (int index = 0; index < messages.Count; index++)
            {
                var message = messages[index];
                if (message.Time <= 0 && message.Offset == layout.StartX * 2) continue;
                var position = layout.Position + index * layout.Spacing;
                if (layout.StartX <= 0) position.X += side == 1 ? message.Offset : -message.Offset;
                frames.Add(new(side, message.Sprite.Group, message.Sprite.Number, position.X, position.Y, message.AnimationTick)
                {
                    Animation = message.Sprite.Animation == -1 ? null : message.Sprite.Animation,
                    Caption = message.Sprite.Text.Length == 0 ? null : message.Sprite.Text,
                    CaptionFont = message.Sprite.Font,
                    // Unlike refresh Age, the palette clock runs for the entire life of this row.
                    CaptionPalette = FightLifeBarArt.SamplePalette(message.CaptionPalette, message.AnimationTick),
                    UsesCharacterAnimation = message.Sprite.UsesCharacterAnimation,
                    CharacterArt = message.CharacterArt,
                });
            }
        }
    }

    internal void Clear()
    {
        first.Clear();
        second.Clear();
        sounds.Clear();
    }
}
