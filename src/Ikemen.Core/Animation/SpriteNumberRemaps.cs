using System.Collections.Generic;

namespace Ikemen.Core.Animation;

/// <summary>A group and image number in a sprite archive.</summary>
public readonly record struct SpriteNumber(int Group, int Number);

// Ikemen GO v1.0.0 anim.go Animation.UpdateSprite and char.go Char.remapSprite.
// See ../THIRD-PARTY-NOTICES.txt.
internal sealed class SpriteNumberRemaps
{
    private readonly Dictionary<SpriteNumber, SpriteNumber> entries;

    internal SpriteNumberRemaps() => entries = new();
    private SpriteNumberRemaps(Dictionary<SpriteNumber, SpriteNumber> entries) => this.entries = new(entries);
    internal SpriteNumberRemaps Copy() => new(entries);

    internal void Set(SpriteNumber source, SpriteNumber destination)
    {
        if (source.Group != -1 && source.Number != -1 && destination.Group != -1 && destination.Number != -1)
            entries[source] = destination;
    }

    internal void ApplyPreset(Dictionary<SpriteNumber, SpriteNumber> preset)
    {
        foreach (var (source, destination) in preset)
            Set(source, destination);
    }

    internal static AirFrameSample? Apply(SpriteNumberRemaps? remaps, AirFrameSample? frame)
    {
        if (remaps is not null && frame is { Element: { } element } sample &&
            remaps.entries.TryGetValue(new(element.Group, element.Number), out var replacement))
            return sample with { SpriteRemap = replacement };
        return frame;
    }
}
