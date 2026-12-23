using System;
using System.Collections.Generic;

namespace Ikemen.Core.Sprites;

/// <summary>Immutable source-to-display palette indices for one sampled character sprite.</summary>
public sealed class SpritePaletteMap : IEquatable<SpritePaletteMap>
{
    /// <summary>Keep the sprite's authored palette indices.</summary>
    public static SpritePaletteMap Native { get; } = new([]);
    private readonly int[] mapping;
    private readonly int hashCode;

    public IReadOnlyList<int> Indices { get; }

    internal SpritePaletteMap(int[] indices)
    {
        mapping = indices;
        Indices = Array.AsReadOnly(indices);
        var hash = new HashCode();
        foreach (int index in indices) hash.Add(index);
        hashCode = hash.ToHashCode();
    }

    internal int Resolve(int source) => (uint)source < mapping.Length ? mapping[source] : source;
    public bool Equals(SpritePaletteMap? other) => other is not null &&
        mapping.AsSpan().SequenceEqual(other.mapping);
    public override bool Equals(object? obj) => obj is SpritePaletteMap other && Equals(other);
    public override int GetHashCode() => hashCode;
}
