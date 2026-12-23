// Ikemen GO v1.0.0 external/script/main.lua main.f_drawInput.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>The authored input controls, overlay and text style shared by title dialogs.</summary>
internal sealed class ScreenpackTextInput
{
    private readonly Fields fields;
    private readonly ScreenpackTextStyle style;

    public ScreenpackTextInput(DesktopStartupPlan startup)
    {
        fields = new(null, startup.Motif, "Title Info", startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var standard = new Vector2(320, 240);
        var size = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", standard), standard);
        var font = new ScreenpackMenuFont(true, -1, "f-6x9.def", 0, 1, 255, 255, 255, 255, -1);
        style = ScreenpackMenuStyle.ReadText(fields, files, "textinput", size, new(25, 33), font);
        Overlay = ScreenpackVideoDialogs.ReadOverlay(fields, "textinput.overlay", size);
    }

    public ScreenpackFooterOverlay Overlay { get; }
    public string ConfirmKey => fields.Value("textinput.confirm.keycode") ?? "RETURN";
    public string TrimKey => fields.Value("textinput.trim.keycode") ?? "DELETE";
    public string TruncateKey => fields.Value("textinput.truncate.keycode") ?? "BACKSPACE";
    public string PasteKey => fields.Value("textinput.paste.keycode") ?? "INSERT";
    public string DeleteItemKey => fields.Value("menu.item.delete.keycode") ?? "DELETE";

    public ScreenpackFooterText Prompt(string key, string fallback) =>
        new(fields.Value("textinput." + key + ".text") ?? fallback, style);
}
