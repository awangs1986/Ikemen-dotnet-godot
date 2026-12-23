// Ikemen GO v1.0.0 external/script/main.lua joinadd and f_deleteIP.
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Runs the two title dialogs for a saved network address.</summary>
internal sealed class NetworkAddressMenu(DesktopStartupPlan startup, ScreenpackMenu authoredPage)
{
    private readonly ScreenpackNetworkJoinMenu addressBook = new(startup, authoredPage);
    private ScreenpackFooterText? prompt;
    private string? name;
    private string typed = "";

    public ScreenpackMenu Page => addressBook.Page;
    public ScreenpackMenu AuthoredPage => authoredPage;
    public string? AddressFor(ScreenpackMenuItem item) => addressBook.AddressFor(item);

    public void OpenEditor(GodotScreenpackMenu view)
    {
        view.PlayMove();
        name = null;
        OpenPrompt(view, addressBook.NamePrompt);
    }

    public bool HandleEditorInput(GodotScreenpackMenu view, InputEvent input, bool escape)
    {
        if (prompt is null) return false;
        if (escape)
        {
            CloseEditor(view, saved: false);
            return true;
        }
        if (input is not InputEventKey key) return true;
        if (!GodotScreenpackMenu.MatchesAuthoredKey(key, addressBook.ConfirmKey))
        {
            typed = GodotScreenpackMenu.EditText(key, typed, addressBook.TrimKey, addressBook.TruncateKey, addressBook.PasteKey);
            UpdatePrompt(view);
        }
        else if (name is not null)
        {
            CloseEditor(view, addressBook.TryAdd(name, typed));
        }
        else if (typed.Length == 0) CloseEditor(view, saved: false);
        else
        {
            name = typed;
            view.CloseInfoBox();
            view.PlayMove();
            OpenPrompt(view, addressBook.AddressPrompt);
        }
        return true;
    }

    public bool HandleDelete(GodotScreenpackMenu view, InputEvent input)
    {
        if (!view.IsCurrentPage(Page) || input is not InputEventKey { Echo: false } key ||
            !GodotScreenpackMenu.MatchesAuthoredKey(key, addressBook.DeleteKey))
            return false;
        if (view.SelectedItem is { } selected && addressBook.TryDelete(selected))
        {
            view.PlayCancel();
            view.RefreshRows();
        }
        return true;
    }

    private void OpenPrompt(GodotScreenpackMenu view, ScreenpackFooterText next)
    {
        typed = "";
        prompt = next;
        view.ShowDialog(addressBook.Overlay, title: null, body: next);
        UpdatePrompt(view);
    }

    private void UpdatePrompt(GodotScreenpackMenu view) => view.SetDialogBody(prompt!.Text + "\\n\\n" + typed);

    private void CloseEditor(GodotScreenpackMenu view, bool saved)
    {
        prompt = null;
        name = null;
        view.CloseInfoBox();
        if (saved)
        {
            view.PlayConfirm("default");
            view.RefreshRows();
        }
        else view.PlayCancel();
    }
}
