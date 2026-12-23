using System.Collections.Generic;

namespace Ikemen.Core;

public sealed record ScreenpackTrainingPause(ScreenpackMenu Menu, ScreenpackMenuStyle Style,
    ScreenpackFooterOverlay Overlay, IReadOnlyDictionary<string, string> ValueNames, bool HideBars)
{
    public const string Section = "Training Pause Menu";

    public string ValueName(string option, string value, string fallback) =>
        ValueNames.TryGetValue($"menu.valuename.{option}_{value}", out var name) ? name : fallback;

    public static ScreenpackTrainingPause Load(DesktopStartupPlan startup)
    {
        var pause = ScreenpackPauseMenu.Load(startup, "training");
        return new(pause.Menu, pause.Style, pause.Overlay with { Layer = 0 }, pause.ValueNames, pause.HideBars);
    }
}
