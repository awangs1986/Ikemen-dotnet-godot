using System.Collections.Generic;
using Ikemen.Core.Animation;

namespace Ikemen.Core;

/// <summary>Sprite and animation references drawn from a fighter or stage archive on selection screens.</summary>
internal sealed class ScreenpackPreviewArtwork
{
    private readonly HashSet<(int, int)> sprites = new();
    private readonly HashSet<int> actions = new();

    internal ScreenpackPreviewArtwork(IEnumerable<ScreenpackSpriteStyle> styles)
    {
        foreach (var style in styles)
        {
            if (style.Animation >= 0) actions.Add(style.Animation);
            if (style.Group >= 0 && style.Number >= 0) sprites.Add((style.Group, style.Number));
        }
    }

    internal IReadOnlySet<(int, int)> ResolveSprites(AirActionTable? table)
    {
        if (table is null || actions.Count == 0) return sprites;
        var selected = new HashSet<(int, int)>(sprites);
        foreach (int number in actions)
        {
            if (table.Find(number) is not { } action) continue;
            foreach (var element in action.Elements)
                if (element.Group >= 0 && element.Number >= 0) selected.Add((element.Group, element.Number));
        }
        return selected;
    }
}
