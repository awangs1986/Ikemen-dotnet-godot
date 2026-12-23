namespace Ikemen.Core;

/// <summary>The original desktop debug display options read by the match presenter.</summary>
public sealed record DesktopDebugDisplaySettings(bool Enabled, string Font, float FontScale, int ClipboardRows)
{
    public static DesktopDebugDisplaySettings Load(DesktopStartupPlan startup) => new(
        startup.Configuration.GetFlag("Debug", "AllowDebugMode"),
        startup.Configuration.GetValue("Debug", "Font"),
        startup.Configuration.GetFloat("Debug", "FontScale", .5f),
        startup.Configuration.GetInt("Debug", "ClipboardRows"));
}
