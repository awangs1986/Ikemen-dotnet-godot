// Ikemen GO v1.0.0 Options Info text input and Warning Info from motif.go and defaultMotif.ini.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>Screenpack artwork and controls for the Options text fields and warnings.</summary>
public sealed class ScreenpackVideoDialogs
{
    private readonly Fields warning, options, files;
    private readonly Vector2 localSize;

    public ScreenpackVideoDialogs(DesktopStartupPlan startup)
    {
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        localSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        warning = new(null, startup.Motif, "Warning Info", startup.Language);
        options = new(null, startup.Motif, "Option Info", startup.Language);
        files = new(null, startup.Motif, "Files", startup.Language);
    }

    public ScreenpackFooterOverlay WarningOverlay => ReadOverlay(warning, "overlay", localSize);
    public ScreenpackFooterOverlay InputOverlay => ReadOverlay(options, "textinput.overlay", localSize);
    public ScreenpackFooterText WarningTitle => Text(warning, "title", warning.Value("title.text") ?? "WARNING",
        new(159, 19), "f-6x9.def", alignment: 0, tint: 255);

    public ScreenpackFooterText Warning(bool saved)
    {
        string key = saved ? "text.reload.text" : "text.noreload.text";
        string action = saved ? "exit the program" : "continue";
        return Text(warning, "text", warning.Value(key) ??
            $"Some selected options require Ikemen to be restarted.\\nPress any key to {action}.",
            new(25, 33), "f-6x9.def", alignment: 1, tint: 255);
    }

    public ScreenpackFooterText KeyConflict() => Text(warning, "text",
        warning.Value("text.keys.text") ?? "Conflict between button keys detected.\\nAll keys should have unique assignment.\\n\\nPress any key to continue.\\nPress ESC to reset.",
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText MissingController() => Text(warning, "text",
        warning.Value("text.pad.text") ?? "Controller not detected.\\nCheck if your controller is plugged in.",
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText MissingShaders() => Text(warning, "text",
        warning.Value("text.shaders.text") ?? "No external OpenGL shaders detected.\\nIkemen GO supports files with .vert and .frag extensions.\\nShaders are loaded from './external/shaders' directory.",
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText SessionMismatch(string detail) => Text(warning, "text",
        (warning.Value("text.config.text") ?? "Netplay/replay startup config mismatch:\\n%s")
            .Replace("%s", detail, StringComparison.Ordinal),
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText RollbackPeerDisconnected(int player) => Text(warning, "text",
        (warning.Value("text.disconnect.text") ?? "Player %d disconnected.")
            .Replace("%d", player.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText RollbackDesync() => Text(warning, "text",
        warning.Value("text.desync.text") ?? "Desync error.\\nIf the problem persists, please report it at:\\nhttps://github.com/ikemen-engine/Ikemen-GO/issues.\\nThank you for your patience.",
        new(25, 33), "f-6x9.def", alignment: 1, tint: 255);

    public ScreenpackFooterText Input(bool width, bool aspect)
    {
        string axis = width ? "width" : "height";
        string key = $"textinput.{(aspect ? "aspect" : "res")}{axis}.text";
        string subject = aspect ? "aspect" : "screen";
        return OptionInput(key, $"Type in {subject} {axis}.\\nPress ENTER to accept.\\nPress ESC to cancel.");
    }

    public ScreenpackFooterText PortInput() => OptionInput("textinput.port.text",
        "Type in Host Port, e.g. 7500.\\nPress ENTER to accept.\\nPress ESC to cancel.");

    private ScreenpackFooterText OptionInput(string key, string fallback) =>
        Text(options, "textinput", options.Value(key) ?? fallback, new(25, 33),
            "default-3x5.def", alignment: 1, tint: 191);

    public string ConfirmKey => options.Value("textinput.confirm.keycode") ?? "RETURN";
    public string TrimKey => options.Value("textinput.trim.keycode") ?? "DELETE";
    public string TruncateKey => options.Value("textinput.truncate.keycode") ?? "BACKSPACE";
    public string PasteKey => options.Value("textinput.paste.keycode") ?? "INSERT";

    public ScreenpackSoundCue WarningSound(bool cancel)
    {
        var cue = warning.IntegerVector(cancel ? "cancel.snd" : "done.snd", new(100, cancel ? 2 : 0));
        return new((int)cue.X, (int)cue.Y);
    }

    private ScreenpackFooterText Text(Fields settings, string prefix, string content, Vector2 offset, string font,
        int alignment, int tint) => new(content, ScreenpackMenuStyle.ReadText(settings, files, prefix, localSize, offset,
            new ScreenpackMenuFont(true, -1, font, 0, alignment, tint, tint, tint, 255, -1)));

    internal static ScreenpackFooterOverlay ReadOverlay(Fields settings, string prefix, Vector2 localSize)
    {
        var alpha = settings.IntegerVector(prefix + ".alpha", new(0, 128));
        string[] colors = settings.Parts(prefix + ".col");
        return new(ScreenpackMenuStyle.PositiveSize(settings.IntegerVector(prefix + ".localcoord", localSize), localSize),
            settings.Window(prefix + ".window"), Color(0), Color(1), Color(2),
            Byte((int)alpha.X), Byte((int)alpha.Y), settings.Integer(prefix + ".layerno", 0));

        byte Color(int index) => index < colors.Length && int.TryParse(colors[index], NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? Byte(value) : (byte)0;
        static byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);
    }
}
