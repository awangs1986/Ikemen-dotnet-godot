// Ikemen GO v1.0.0 external/script/main.lua: f_connect.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>The title theme's network progress overlay and message.</summary>
public sealed class ScreenpackNetplayConnection
{
    private readonly Fields title;
    private readonly ScreenpackTextStyle style;

    public ScreenpackNetplayConnection(DesktopStartupPlan startup)
    {
        title = new(null, startup.Motif, "Title Info", startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var size = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        style = ScreenpackMenuStyle.ReadText(title, files, "connecting", size, new(160, 120),
            new ScreenpackMenuFont(true, -1, "f-6x9.def", 0, 0, 255, 255, 255, 255, -1));
        Overlay = ScreenpackVideoDialogs.ReadOverlay(title, "connecting.overlay", size);
    }

    public ScreenpackFooterOverlay Overlay { get; }

    public ScreenpackFooterText Host(int port) =>
        new(Format(title.Value("connecting.text") ?? "Waiting for player 2... (%s)",
            port.ToString(CultureInfo.InvariantCulture)), style);

    public ScreenpackFooterText Join(string address, string name) =>
        new(Format(title.Value("connecting.join.text") ?? "Now connecting to %s... (%s)", address, name), style);

    private static string Format(string template, params string[] arguments)
    {
        var result = new System.Text.StringBuilder();
        int position = 0, argument = 0;
        while (position < template.Length)
        {
            if (template[position] == '%' && position + 1 < template.Length)
            {
                char specifier = template[position + 1];
                if (specifier == '%' || specifier == 's' && argument < arguments.Length)
                {
                    result.Append(specifier == '%' ? "%" : arguments[argument++]);
                    position += 2;
                    continue;
                }
            }
            result.Append(template[position++]);
        }
        return result.ToString();
    }
}
