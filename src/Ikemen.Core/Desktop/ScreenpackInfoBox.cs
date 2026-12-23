// Ikemen GO v1.0.0 motif.go preprocessINIContent and main.lua f_warning.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ikemen.Core;

/// <summary>The title help and first-run message authored in a Screenpack.</summary>
public sealed record ScreenpackInfoBox(string KeyCode, ScreenpackFooterOverlay Overlay,
    ScreenpackFooterText Title, ScreenpackFooterText Body, ScreenpackSoundCue ConfirmSound, ScreenpackSoundCue CancelSound)
{
    private static readonly Regex RawText = new(
        @"^[\t ]*\[[\t ]*((?:[a-z]{2}\.)?)infobox[\t ]+text[\t ]*\][\t ]*(?:[;#][^\n]*)?\n(.*?)(?=\n[\t ]*\[|\z)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    internal static string ReadRawTextSections(string motif) => RawText.Replace(motif.ReplaceLineEndings("\n"), match =>
    {
        string body = match.Groups[2].Value.Trim().Replace("\n", "\\n", StringComparison.Ordinal);
        body = ReplaceVersionToken(body, DesktopStartup.ReleaseVersion);
        body = ReplaceVersionToken(body, DesktopStartup.ReleaseBuildTime);
        return $"[{match.Groups[1].Value}InfoBox]\ntext.text = {body}";
    });

    public static ScreenpackInfoBox? Load(DesktopStartupPlan startup)
    {
        var settings = new ScreenpackMenuStyle.Settings(null, startup.Motif, "InfoBox", startup.Language);
        var files = new ScreenpackMenuStyle.Settings(null, startup.Motif, "Files", startup.Language);
        var warning = new ScreenpackMenuStyle.Settings(null, startup.Motif, "Warning Info", startup.Language);
        var info = new ScreenpackMenuStyle.Settings(null, startup.Motif, "Info", startup.Language);
        var motifSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        string title = settings.Value("title.text") ?? "";
        string body = settings.Value("text.text") ?? "";
        if (title.Length == 0 && body.Length == 0) return null;

        const string overlay = "overlay";
        var alpha = settings.IntegerVector(overlay + ".alpha", new(0, 128));
        var color = settings.Parts(overlay + ".col");
        var background = new ScreenpackFooterOverlay(
            ScreenpackMenuStyle.PositiveSize(settings.IntegerVector(overlay + ".localcoord", motifSize), motifSize),
            settings.Window(overlay + ".window"), Channel(Color(0)), Channel(Color(1)), Channel(Color(2)),
            Channel((int)alpha.X), Channel((int)alpha.Y), 0);
        return new(settings.Value("keycode") ?? "F1", background,
            Text("title", title, new(159, 19), "f-6x9.def", 0, 255),
            Text("text", body, new(25, 131), "default-3x5.def", 1, 191),
            Sound("done.snd", 0), Sound("cancel.snd", 2));

        ScreenpackFooterText Text(string prefix, string text, Vector2 offset, string font, int alignment, int tint) =>
            new(text, ScreenpackMenuStyle.ReadText(settings, files, prefix, motifSize, offset,
                new ScreenpackMenuFont(true, -1, font, 0, alignment, tint, tint, tint, 255, -1)) with { Layer = 0 });

        ScreenpackSoundCue Sound(string key, int number)
        {
            var cue = warning.IntegerVector(key, new(100, number));
            return new((int)cue.X, (int)cue.Y);
        }

        int Color(int index) => index < color.Length && int.TryParse(color[index], out int channel) ? channel : 0;
    }

    private static string ReplaceVersionToken(string text, string value)
    {
        int token = text.IndexOf("%s", StringComparison.Ordinal);
        return token < 0 ? text : text[..token] + value + text[(token + 2)..];
    }

    private static byte Channel(int value) => (byte)Math.Clamp(value, 0, 255);
}
