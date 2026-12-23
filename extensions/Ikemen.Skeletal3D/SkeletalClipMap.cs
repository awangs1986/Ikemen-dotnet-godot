using Ikemen.Core.Animation;

namespace Ikemen.Skeletal3D;

/// <summary>One normalized clip time for each AIR element start, plus its final endpoint.</summary>
public sealed class SkeletalClipMap
{
    private readonly double[] boundaries;
    public string Clip { get; }

    public SkeletalClipMap(string clip, params double[] boundaries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clip);
        if (boundaries.Length < 2 || boundaries.Any(value => !double.IsFinite(value) || value < 0 || value > 1))
            throw new ArgumentException("Supply at least two finite clip fractions in [0, 1].", nameof(boundaries));
        Clip = clip;
        this.boundaries = (double[])boundaries.Clone();
    }

    public double SecondsAt(AirFrameSample displayed, double clipLength)
    {
        if (!double.IsFinite(clipLength) || clipLength < 0) throw new ArgumentOutOfRangeException(nameof(clipLength));
        int index = displayed.ElementIndex;
        if (index < 0 || index >= boundaries.Length - 1 || displayed.Element is null)
            throw new ArgumentOutOfRangeException(nameof(displayed), $"Clip {Clip} has no mapping for AIR element {index}.");
        double fraction = displayed.Element.Duration > 0
            ? Math.Clamp((double)displayed.ElementTime / displayed.Element.Duration, 0, 1)
            : 0;
        return (boundaries[index] + (boundaries[index + 1] - boundaries[index]) * fraction) * clipLength;
    }
}
