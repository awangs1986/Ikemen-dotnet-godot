// Ikemen GO v1.0.0 external/script/options.lua video and port actions, and main.lua dialogs.
using System;
using System.Globalization;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Runs the video submenus, text entry and restart prompts within the Options menu.</summary>
internal sealed class DesktopOptionDialogs(DesktopStartupPlan startup, DesktopGameplayOptions options, Action<bool> changed)
{
    private readonly ScreenpackVideoDialogs dialogs = new(startup);
    private readonly DesktopShaderMenu shaders = new(startup, options);
    private ScreenpackMenu? choices, rendererPage, shaderPage;
    private bool aspect, editingPort;
    private Action? acknowledge;
    private ScreenpackFooterText? prompt;
    private int? width;
    private string typed = "";

    public string? Display(ScreenpackMenuItem item)
    {
        if (shaders.Display(item) is { } shaderOrder) return shaderOrder;
        if (item.Id == "portchange") return options.ListenPort.ToString(CultureInfo.InvariantCulture);
        if (item.Id == "renderer") return options.Renderer;
        if (item.Id == "resolution")
        {
            var size = options.Resolution;
            return FormattableString.Invariant($"{size.Width}x{size.Height}");
        }
        if (item.Id != "aspectratio") return null;
        var ratio = options.FightAspect;
        if (ratio is { Width: > 0, Height: > 0 }) return FormattableString.Invariant($"{ratio.Width}:{ratio.Height}");
        string mode = ratio is { Width: < 0, Height: < 0 } ? "stageaspect" : "defaultaspect";
        return item.Submenu?.Items.FirstOrDefault(row => row.Id == mode)?.Label ?? "";
    }

    public bool Open(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        if (item is { Id: "renderer", Submenu: { } renderers })
        {
            rendererPage = renderers;
            view.PlayMove();
            view.Open(renderers);
            return true;
        }
        if (item.Id == "shaders")
        {
            view.PlayMove();
            if (!shaders.HasChoices)
            {
                ShowWarning(view, dialogs.MissingShaders(), () => { });
                return true;
            }
            shaderPage = shaders.Build(item.Submenu ?? new(item.Label, []));
            view.Open(shaderPage);
            return true;
        }
        if (item.Id is not ("resolution" or "aspectratio") || item.Submenu is not { } page) return false;
        choices = page;
        aspect = item.Id == "aspectratio";
        view.PlayMove();
        view.Open(page);
        return true;
    }

    public bool IsConfiguredChoice(ScreenpackMenuItem item)
    {
        if (shaderPage?.Items.Contains(item) == true) return shaders.IsSelected(item);
        if (choices?.Items.Contains(item) != true) return false;
        var current = aspect ? options.FightAspect : options.Resolution;
        if (TryReadChoice(item.Id, out var size)) return size == current;
        return item.Id == CustomAction && !choices.Items.Any(row => TryReadChoice(row.Id, out var preset) && preset == current);
    }

    public bool Activate(GodotScreenpackMenu view, ScreenpackMenuItem item)
    {
        if (item.Id == "shaders") return Open(view, item);
        if (rendererPage is not null && view.IsCurrentPage(rendererPage))
        {
            var renderer = item.Id switch
            {
                "gles32" => "OpenGL ES 3.2",
                "gl33" => "OpenGL 3.3",
                "vk13" => "Vulkan 1.3",
                _ => null,
            };
            if (renderer is null) return false;
            view.PlayMove();
            options.SetRenderer(renderer);
            changed(true);
            view.Back();
            return true;
        }
        if (shaderPage is not null && view.IsCurrentPage(shaderPage))
        {
            if (item.Id == "noshader")
            {
                shaders.Disable();
                return CancelSubmenu(view);
            }
            if (shaders.Toggle(item))
            {
                view.PlayConfirm();
                view.RefreshValues();
                return true;
            }
            return false;
        }
        if (item.Id == "portchange")
        {
            editingPort = true;
            OpenInput(view, dialogs.PortInput());
            return true;
        }
        if (choices is null || !view.IsCurrentPage(choices)) return false;
        if (item.Id == CustomAction)
        {
            width = null;
            OpenInput(view, dialogs.Input(width: true, aspect));
        }
        else if (TryReadChoice(item.Id, out var size)) Apply(view, item.Id, size.Width, size.Height);
        else return false;
        return true;
    }

    public bool CancelSubmenu(GodotScreenpackMenu view)
    {
        bool leavingRenderer = rendererPage is not null && view.IsCurrentPage(rendererPage);
        bool leavingShaders = shaderPage is not null && view.IsCurrentPage(shaderPage);
        if (!leavingRenderer && !leavingShaders) return false;
        // The original requires a restart after either submenu returns, even without a selection.
        changed(true);
        view.Back(playCancel: true);
        return true;
    }

    private void OpenInput(GodotScreenpackMenu view, ScreenpackFooterText text)
    {
        view.PlayMove();
        typed = "";
        prompt = text;
        view.ShowDialog(dialogs.InputOverlay, title: null, body: text);
        UpdatePrompt(view);
    }

    public void ShowWarning(GodotScreenpackMenu view, bool saved, Action dismiss) =>
        ShowWarning(view, dialogs.Warning(saved), dismiss);

    private void ShowWarning(GodotScreenpackMenu view, ScreenpackFooterText message, Action dismiss)
    {
        acknowledge = dismiss;
        view.ShowDialog(dialogs.WarningOverlay, dialogs.WarningTitle, message);
    }

    public bool HandleDialogInput(GodotScreenpackMenu view, InputEvent input, bool escape, bool cancel, bool done)
    {
        if (acknowledge is { } dismiss)
        {
            if (cancel || done || input is InputEventKey { Echo: false })
            {
                acknowledge = null;
                view.PlayCue(dialogs.WarningSound(cancel));
                view.CloseInfoBox();
                dismiss();
            }
            return true;
        }
        if (prompt is null) return false;
        if (escape)
        {
            if (editingPort) ClosePortInput(view, null);
            else CancelDimensions(view);
            return true;
        }
        if (input is not InputEventKey key) return true;
        if (GodotScreenpackMenu.MatchesAuthoredKey(key, dialogs.ConfirmKey))
        {
            bool valid = ParseInteger(typed, out int value);
            if (editingPort) ClosePortInput(view, valid ? value : null);
            else if (!valid || aspect && value <= 0) CancelDimensions(view);
            else if (width is { } selectedWidth)
            {
                prompt = null;
                view.CloseInfoBox();
                Apply(view, CustomAction, selectedWidth, value);
            }
            else
            {
                width = value;
                prompt = dialogs.Input(width: false, aspect);
                typed = "";
                view.PlayMove();
                UpdatePrompt(view);
            }
        }
        else
        {
            typed = GodotScreenpackMenu.EditText(key, typed, dialogs.TrimKey, dialogs.TruncateKey, dialogs.PasteKey);
            UpdatePrompt(view);
        }
        return true;
    }

    private void Apply(GodotScreenpackMenu view, string itemId, int width, int height)
    {
        if (aspect) options.SetFightAspect(width, height);
        else options.SetResolution(width, height);
        changed(!aspect || itemId == CustomAction);
        view.PlayConfirm(itemId);
        view.Back();
    }

    private void ClosePortInput(GodotScreenpackMenu view, int? port)
    {
        editingPort = false;
        prompt = null;
        view.CloseInfoBox();
        if (port is { } number && options.TrySetListenPort(number))
        {
            changed(false);
            view.PlayConfirm("portchange");
            view.RefreshValue();
        }
        else view.PlayCancel();
    }

    private void CancelDimensions(GodotScreenpackMenu view)
    {
        prompt = null;
        view.CloseInfoBox();
        view.Back(playCancel: true);
    }

    private void UpdatePrompt(GodotScreenpackMenu view) => view.SetDialogBody(prompt!.Text + "\\n\\n" + typed);

    private string CustomAction => aspect ? "customaspect" : "customres";

    private bool TryReadChoice(string id, out (int Width, int Height) size)
    {
        if (aspect && id is ("defaultaspect" or "stageaspect"))
        {
            size = id == "defaultaspect" ? (0, 0) : (-1, -1);
            return true;
        }
        size = default;
        int separator = id.IndexOf('x');
        return separator > 0 && int.TryParse(id.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out size.Width)
            && int.TryParse(id.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out size.Height);
    }

    private static bool ParseInteger(string text, out int value)
    {
        text = text.Trim();
        value = default;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint hex)
                || hex > int.MaxValue) return false;
            value = (int)hex;
            return true;
        }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            || number < int.MinValue || number > int.MaxValue || number != Math.Truncate(number)) return false;
        value = (int)number;
        return true;
    }
}
