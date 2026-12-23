using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;

namespace Ikemen.Godot;

/// <summary>Reports missing AIR sprites once per archive and sprite code during a fight.</summary>
public sealed class GodotFightSpriteWarnings
{
    private readonly HashSet<(string Archive, ushort Group, ushort Number)> reported = new();

    public void Inspect(ImportedSpriteAction animation, int elementIndex)
    {
        if (animation.MissingSpriteElements?.Contains(elementIndex) == true && animation.SpriteArchive is { } archive)
            Report(archive, animation.Action.Elements[elementIndex]);
    }

    internal void Report(string archive, AirElement element)
    {
        if (element.Duration == 0 || element.IsBlankSprite) return;
        ushort group = unchecked((ushort)element.Group), number = unchecked((ushort)element.Number);
        if (reported.Add((archive, group, number)))
            Console.Error.WriteLine($"WARNING: Animation missing sprite {element.Group},{element.Number} from {archive}");
    }
}
