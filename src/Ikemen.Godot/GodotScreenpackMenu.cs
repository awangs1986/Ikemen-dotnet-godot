using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Presents a content-defined menu and gives the consuming game control of its actions.</summary>
public sealed class GodotScreenpackMenu
{
    private readonly Node host;
    private readonly Action<ScreenpackMenuItem> activate;
    private readonly Func<ScreenpackMenuItem, string?> value;
    private readonly GodotScreenpackBackdrop? backdrop;
    private readonly DesktopStartupPlan? startup;
    private readonly Func<ScreenpackMenuItem, bool>? isTitleAction;
    private readonly Func<ScreenpackMenuItem, bool>? isConfiguredChoice;
    private readonly Func<ScreenpackMenuItem, bool>? openSubmenu;
    private readonly ScreenpackFooterOverlay? overlay;
    private bool resourcesDisposed;

    public GodotScreenpackMenu(
        Node host,
        ScreenpackMenu root,
        Action<ScreenpackMenuItem> activate,
        Func<ScreenpackMenuItem, string?> value,
        GodotScreenpackBackdrop? backdrop,
        DesktopStartupPlan? startup,
        Func<ScreenpackMenuItem, bool>? isTitleAction,
        string rootSection = "Title Info",
        string rootBackground = "titlebg",
        ScreenpackMenuStyle? rootStyle = null,
        Func<ScreenpackMenuItem, bool>? isConfiguredChoice = null,
        Func<ScreenpackMenuItem, bool>? openSubmenu = null,
        ScreenpackFooterOverlay? overlay = null)
    {
        this.host = host;
        this.activate = activate;
        this.value = value;
        this.backdrop = backdrop;
        this.startup = startup;
        this.isTitleAction = isTitleAction;
        this.isConfiguredChoice = isConfiguredChoice;
        this.openSubmenu = openSubmenu;
        this.overlay = overlay;
        pages = [new(root, rootBackground, rootSection, rootStyle ?? LoadStyle(startup, rootSection))];
        themeSprites = startup is null ? null : new(backdrop?.Assets ?? new ScreenpackAssets(startup));
        themeText = startup is null ? null : new(startup);
        themeSound = startup is null ? null : new(host, startup);
        host.TreeExiting += DisposeResources;
    }

    public GodotScreenpackMenu(Node host, ScreenpackMenu root, Action<ScreenpackMenuItem> activate,
        Func<ScreenpackMenuItem, string?> value, GodotScreenpackBackdrop? backdrop = null, DesktopStartupPlan? startup = null)
        : this(host, root, activate, value, backdrop, startup, null)
    { }

    private void DisposeResources()
    {
        if (resourcesDisposed) return;
        resourcesDisposed = true;
        themeSprites?.Dispose();
        themeText?.Dispose();
    }

    private sealed class Page(ScreenpackMenu menu, string background, string section, ScreenpackMenuStyle? style,
        ScreenpackMenuNavigation? previous = null)
    {
        internal ScreenpackMenu Menu { get; } = menu;
        internal string Background { get; } = background;
        internal string Section { get; } = section;
        internal ScreenpackMenuStyle? Style { get; } = style;
        internal ScreenpackMenuNavigation Navigation { get; } = new(menu, style?.Motion ?? new(0, 0), previous);
    }

    private const string TitleSection = "Title Info";
    private readonly List<Page> pages;
    private readonly GodotScreenpackSprite? themeSprites;
    private readonly GodotScreenpackText? themeText;
    private readonly GodotScreenpackMenuSound? themeSound;
    private readonly Dictionary<int, Button> choices = new();
    private readonly Dictionary<string, GodotScreenpackMenuLayout.Cursor> sectionCursors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GodotScreenpackMenuLayout.ArrowClock> sectionArrows = new(StringComparer.OrdinalIgnoreCase);
    private Control? panel;
    private Control? pageContent, footerContent, infoPanel;
    private ColorRect? fadeCover;
    private ScreenpackFadeStyle fadeStyle;
    private int? fadeAnimationTick;
    private string? dialogBody;
    private Action? redrawDialogBody;
    private Label? status;
    private GodotScreenpackMenuLayout? themedLayout;
    private bool movedSinceTick;
    private Page Current => pages[^1];

    public bool IsAtRoot => pages.Count == 1;
    public string SectionGroup => Current.Section.Replace(' ', '_').ToLowerInvariant();
    public bool IsTitleSection => string.Equals(Current.Section, TitleSection, StringComparison.OrdinalIgnoreCase);
    public bool IsVisible => panel is { Visible: true };
    public bool IsInfoBoxOpen => infoPanel is not null;
    public bool IsTitleInfoBoxOpen { get; private set; }

    public int FadeAnimationLength(int animation) => animation >= 0 ? themeSprites?.AnimationLength(animation) ?? 0 : 0;

    public void DrawFade(ScreenpackFadeStyle style, byte opacity, bool blocksInput, int? animationTick = null)
    {
        if (panel is null) return;
        if (fadeCover is null)
        {
            // The reference submits global fades after every queued UI layer.
            fadeCover = new ColorRect
            {
                Name = "TitleFade", ZIndex = 4096, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            };
            fadeCover.Draw += DrawFadeAnimation;
            panel.AddChild(fadeCover);
            fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        fadeStyle = style;
        fadeAnimationTick = animationTick;
        fadeCover.Visible = opacity != 0 || animationTick.HasValue || blocksInput;
        fadeCover.Color = Color.Color8(style.Red, style.Green, style.Blue, opacity);
        fadeCover.MouseFilter = blocksInput ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        themedLayout?.HideCursor(fadeCover.Visible);
        fadeCover.QueueRedraw();
    }

    private void DrawFadeAnimation()
    {
        if (fadeAnimationTick is { } tick && fadeCover is { } cover)
            DrawThemeFade(cover, fadeStyle, tick);
    }

    /// <summary>Draw a global motif action on the caller's canvas, even while the title panel is hidden.</summary>
    public void DrawThemeFade(Control cover, ScreenpackFadeStyle style, int tick)
    {
        if (!cover.Size.IsFinite() || cover.Size.X <= 0 || cover.Size.Y <= 0) return;
        var localSize = style.AnimationLocalSize;
        if (localSize.X <= 0 || localSize.Y <= 0)
            localSize = Current.Style?.LocalSize ?? new(320, 240);
        var viewport = GodotScreenpackViewport.ForAnimation(cover.Size, localSize);
        themeSprites?.DrawAnimation(cover, style.Animation, viewport.At(Vector2.Zero), viewport.Scale, tick);
    }

    public void ClearFade()
    {
        fadeAnimationTick = null;
        fadeCover?.Hide();
        themedLayout?.HideCursor(false);
    }

    public static bool IsInfoBoxKey(InputEvent input, ScreenpackInfoBox box) =>
        input is InputEventKey { Pressed: true, Echo: false } key && MatchesAuthoredKey(key, box.KeyCode);

    public static bool MatchesAuthoredKey(InputEventKey key, string name) =>
        DesktopKeyboardKey.Parse(name) is { Code: not Key.None } binding && binding.Matches(key);

    public static string EditText(InputEventKey key, string text, string trim, string truncate, string paste)
    {
        if (MatchesAuthoredKey(key, trim))
        {
            Rune.DecodeFromUtf16(text, out _, out int length);
            return text[length..];
        }
        if (MatchesAuthoredKey(key, truncate))
        {
            Rune.DecodeLastFromUtf16(text, out _, out int length);
            return text[..^length];
        }
        if (MatchesAuthoredKey(key, paste)) return text + DisplayServer.ClipboardGet();
        return Rune.TryCreate((int)key.Unicode, out var character) && !Rune.IsControl(character)
            ? text + character : text;
    }

    public GodotScreenpackKeyboardMenu OpenKeyboard(GodotInputSource devices, ScreenpackKeyboardMenu theme,
        ScreenpackKeyboardControls keys, Action changed, Action closed)
    {
        var plan = startup ?? throw new InvalidOperationException("Key Config requires a desktop startup plan.");
        return new(this, OpenSubmenuSurface("ScreenpackKeyboardMenu"), plan, devices, theme, keys,
            themeText!, themeSprites!, changed, closed);
    }

    public GodotScreenpackCommandList OpenCommandList(ScreenpackCommandList layout, CommandListNavigation navigation)
    {
        var plan = startup ?? throw new InvalidOperationException("Command List requires a desktop startup plan.");
        return new(OpenSubmenuSurface("ScreenpackCommandList"), layout, navigation, new ScreenpackAssets(plan),
            themeText!, themeSprites!);
    }

    public void CloseCommandList(GodotScreenpackCommandList commandList) => CloseSubmenuSurface(commandList.Surface);

    private Control OpenSubmenuSurface(string name)
    {
        var parent = panel ?? throw new InvalidOperationException("Show the menu before opening a submenu surface.");
        HidePageContents();
        var surface = AddLayer(parent, name, Control.MouseFilterEnum.Stop);
        parent.MoveChild(surface, pageContent!.GetIndex() + 1);
        return surface;
    }

    internal void HidePageContents()
    {
        pageContent?.Hide();
        footerContent?.Hide();
    }

    internal void CloseSubmenuSurface(Control surface)
    {
        surface.Hide();
        surface.QueueFree();
        pageContent?.Show();
        footerContent?.Show();
        GrabSelectedFocus();
    }

    public void ShowInfoBox(ScreenpackInfoBox box) => OpenDialog(box.Overlay, box.Title, box.Body, titleInfoBox: true);

    public void ShowDialog(ScreenpackFooterOverlay overlay, ScreenpackFooterText? title, ScreenpackFooterText body) =>
        OpenDialog(overlay, title, body, titleInfoBox: false);

    private void OpenDialog(ScreenpackFooterOverlay overlay, ScreenpackFooterText? title, ScreenpackFooterText body,
        bool titleInfoBox)
    {
        if (infoPanel is not null || panel is null || pageContent is null || themeText is null) return;
        HidePageContents();
        infoPanel = AddLayer(panel, "ScreenpackInfoBox", Control.MouseFilterEnum.Stop);
        IsTitleInfoBoxOpen = titleInfoBox;
        GodotScreenpackMenuFooter.AttachOverlay(infoPanel, overlay, "ScreenpackInfoBoxOverlay");
        if (title is not null) GodotScreenpackMenuFooter.AttachText(infoPanel, title, themeText, "ScreenpackInfoBoxTitle");
        redrawDialogBody = GodotScreenpackMenuFooter.AttachText(infoPanel, body, themeText, "ScreenpackInfoBoxText", () => dialogBody);
    }

    public void SetDialogBody(string content)
    {
        dialogBody = content;
        redrawDialogBody?.Invoke();
    }

    public void CloseInfoBox()
    {
        if (infoPanel is null) return;
        infoPanel.Hide();
        infoPanel.QueueFree();
        infoPanel = null;
        IsTitleInfoBoxOpen = false;
        dialogBody = null;
        redrawDialogBody = null;
        pageContent!.Show();
        footerContent?.Show();
        GrabSelectedFocus();
    }

    /// <summary>The active item, excluding spacers, if the current page has any actions.</summary>
    public ScreenpackMenuItem? SelectedItem => Current.Navigation.SelectedItem;

    public bool ContainsPage(ScreenpackMenu menu) => pages.Exists(page => ReferenceEquals(page.Menu, menu));
    public bool IsCurrentPage(ScreenpackMenu menu) => ReferenceEquals(Current.Menu, menu);

    /// <summary>Returns the title loop owning a nested page while its title parent remains on the stack.</summary>
    public string? TitleGroupForPage(ScreenpackMenu title, ScreenpackMenu menu)
    {
        if (!ReferenceEquals(pages[0].Menu, title)) return null;
        int index = pages.FindLastIndex(page => ReferenceEquals(page.Menu, menu));
        if (index <= 0) return null;
        for (int i = 0; i < index; ++i)
            if (!string.Equals(pages[i].Section, TitleSection, StringComparison.OrdinalIgnoreCase)) return null;
        return pages[index - 1].Section.Replace(' ', '_').ToLowerInvariant();
    }

    public void Open(ScreenpackMenu page, string? background = null, string? styleSection = null)
    {
        var style = styleSection is null ? Current.Style : LoadStyle(startup, styleSection);
        pages.Add(new(page, background ?? Current.Background, styleSection ?? Current.Section, style));
        Show();
    }

    public bool Back(bool playCancel = false)
    {
        if (IsAtRoot) return false;
        if (playCancel) PlayCancel();
        pages.RemoveAt(pages.Count - 1);
        Show();
        return true;
    }

    /// <summary>Rebuilds the current page after editing rows while keeping its scroll and focus.</summary>
    public void RefreshRows()
    {
        var page = Current;
        pages[^1] = new(page.Menu, page.Background, page.Section, page.Style, page.Navigation);
        Show();
    }

    public void Hide()
    {
        panel?.Hide();
    }

    /// <summary>Restores the existing page and focus after a temporary screen closes.</summary>
    public void Resume()
    {
        panel?.Show();
        GrabSelectedFocus();
    }

    public void Show()
    {
        bool resetBackground = !IsVisible;
        if (panel is not null)
        {
            panel.Hide();
            panel.QueueFree();
        }
        choices.Clear();
        footerContent = null;
        infoPanel = null;
        IsTitleInfoBoxOpen = false;
        dialogBody = null;
        redrawDialogBody = null;
        fadeCover = null;
        fadeAnimationTick = null;
        themedLayout = null;
        movedSinceTick = false;
        var page = Current;
        page.Navigation.Step();
        panel = AddLayer(host, "ScreenpackMenu");
        if (overlay is { } shade) GodotScreenpackMenuFooter.AttachOverlay(panel, shade, "ScreenpackMenuOverlay");
        pageContent = AddLayer(panel, "Page");

        if (page.Style is { IsDeclared: true } style && themeText is not null)
            BuildThemedPage(pageContent, page, style);
        else
            BuildDefaultPage(pageContent, page);
        backdrop?.Attach(panel, page.Background, resetBackground);
        if (page.Style?.Footer is { } footer && themeText is not null)
        {
            // The foreground and footer can share a draw layer. The footer is submitted after it.
            footerContent = AddLayer(panel, "Footer");
            GodotScreenpackMenuFooter.Attach(footerContent, footer, themeText);
        }
        GrabSelectedFocus();
    }

    private static Control AddLayer(Node parent, string name, Control.MouseFilterEnum mouse = Control.MouseFilterEnum.Ignore)
    {
        var layer = new Control { Name = name, MouseFilter = mouse };
        parent.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return layer;
    }

    private void BuildThemedPage(Control parent, Page page, ScreenpackMenuStyle style)
    {
        for (int i = 0; i < page.Menu.Items.Count; i++)
            if (!page.Menu.Items[i].IsSpacer) AddChoice(page, i);
        GodotScreenpackMenuLayout.Cursor? cursor = null;
        if (style.BoxCursor is { } paint && !sectionCursors.TryGetValue(page.Section, out cursor))
            sectionCursors.Add(page.Section, cursor = new(paint));
        GodotScreenpackMenuLayout.ArrowClock? arrows = null;
        if ((style.ArrowUp is not null || style.ArrowDown is not null) && !sectionArrows.TryGetValue(page.Section, out arrows))
            sectionArrows.Add(page.Section, arrows = new());
        themedLayout = new(parent, page.Menu, page.Navigation, style, themeText!, choices, value, cursor,
            isConfiguredChoice, themeSprites!, arrows);
        status = new Label
        {
            Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ZIndex = 2, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        parent.AddChild(status);
        status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        status.OffsetTop = -42;
    }

    private void BuildDefaultPage(Control parent, Page page)
    {
        var frame = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(frame);
        frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var viewport = host.GetViewport().GetVisibleRect().Size;
        var box = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(Math.Clamp(viewport.X - 24, 1, 360), 0)
        };
        frame.AddChild(box);
        if (!string.IsNullOrWhiteSpace(page.Menu.Title))
            box.AddChild(new Label { Text = page.Menu.Title, HorizontalAlignment = HorizontalAlignment.Center });
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, Math.Clamp(viewport.Y * 0.55f, 1, 380)),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        box.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(rows);
        status = new Label { Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(status);

        for (int index = 0; index < page.Menu.Items.Count; index++)
        {
            var item = page.Menu.Items[index];
            if (item.IsSpacer)
            {
                rows.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6), MouseFilter = Control.MouseFilterEnum.Ignore });
                continue;
            }
            rows.AddChild(AddChoice(page, index));
        }
    }

    private Button AddChoice(Page page, int index)
    {
        var item = page.Menu.Items[index];
        var button = new Button { Text = Display(item), ClipText = true };
        choices.Add(index, button);
        button.FocusEntered += () =>
        {
            if (!ReferenceEquals(page, Current) || page.Navigation.SelectedIndex == index) return;
            if (page.Navigation.TryFocus(index)) themedLayout?.Refresh();
        };
        button.Pressed += () => Select(item);
        return button;
    }

    /// <summary>Advance the themed menu's scroll and artwork once per UI tick.</summary>
    public void Advance()
    {
        if (IsVisible && !IsInfoBoxOpen) themedLayout?.AdvanceArrows();
        if (movedSinceTick)
        {
            movedSinceTick = false;
            return;
        }
        if (!IsVisible || themedLayout is null) return;
        themedLayout.AdvanceCursor();
        var navigation = Current.Navigation;
        if (navigation.ScrollOffset == navigation.TargetScrollOffset) return;
        navigation.Step();
        themedLayout.Refresh();
    }

    public void Move(int direction)
    {
        if (choices.Count == 0) return;
        var movement = Current.Navigation.Step(next: direction > 0, previous: direction < 0);
        if (movement.PlayMoveSound) PlayMove();
        movedSinceTick = true;
        themedLayout?.AdvanceCursor(wrapped: movement.Wrapped);
        themedLayout?.Refresh();
        GrabSelectedFocus();
        Report(null);
    }

    public void Confirm()
    {
        if (SelectedItem is { } item) Select(item);
    }

    public bool FocusItem(string id)
    {
        foreach (var index in choices.Keys)
        {
            if (Current.Menu.Items[index].Id != id) continue;
            Current.Navigation.TryFocus(index);
            themedLayout?.Refresh();
            GrabSelectedFocus();
            Report(null);
            return true;
        }
        return false;
    }

    public void RefreshValue()
    {
        if (SelectedItem is { } item && choices.TryGetValue(Current.Navigation.SelectedIndex, out var button))
            button.Text = Display(item);
        themedLayout?.Refresh();
    }

    public void RefreshValues()
    {
        foreach (var (index, button) in choices)
            button.Text = Display(Current.Menu.Items[index]);
        themedLayout?.Refresh();
    }

    public void RefreshSoundGain() => themeSound?.RefreshGain();
    /// <summary>Reads current menu voice counts without starting, stopping or loading a cue.</summary>
    public (long Submitted, int Voices, int Playing, bool Mixer, double Gain) ReadCuePlayback() =>
        themeSound?.ReadPlayback() ?? default;

    private void GrabSelectedFocus()
    {
        if (choices.TryGetValue(Current.Navigation.SelectedIndex, out var button)) button.GrabFocus();
    }

    public void Report(string? message)
    {
        if (status is null) return;
        status.Text = message ?? "";
        status.Visible = message is not null;
    }

    public void PlayMove() => PlayMove(Current.Section);
    internal void PlayMove(string section) => themeSound?.Move(section);

    public void PlayConfirm(string? itemId = null) => PlayConfirm(Current.Section, itemId);
    internal void PlayConfirm(string section, string? itemId) => themeSound?.Confirm(section, itemId);

    public void PlayCue(ScreenpackSoundCue cue) => themeSound?.Play(cue);
    public void PlayCharacterWave(Ikemen.Core.Audio.SoundEntry entry) => themeSound?.PlayCharacterWave(entry);

    /// <summary>Stops this menu's motif voices without discarding the pool or decoded sounds.</summary>
    public void StopCues() => themeSound?.StopPlayingVoices();

    /// <summary>Stops earlier instances of this cue before playing it again.</summary>
    public void RestartCue(ScreenpackSoundCue cue) => themeSound?.Play(cue, restart: true);

    public void PlayCancel() => PlayCancel(Current.Section);
    internal void PlayCancel(string section) => themeSound?.Cancel(section);

    private string Display(ScreenpackMenuItem item) =>
        value(item) is { } display ? $"{item.Label}    {display}" : item.Label;

    private static ScreenpackMenuStyle? LoadStyle(DesktopStartupPlan? startup, string section) =>
        startup is null ? null : ScreenpackMenuStyle.Load(startup, section);

    private void Select(ScreenpackMenuItem item)
    {
        Report(null);
        if (item.Submenu is not { } submenu)
        {
            activate(item);
            return;
        }
        if (openSubmenu?.Invoke(item) == true) return;
        if (Current.Section.Equals(TitleSection, StringComparison.OrdinalIgnoreCase) && isTitleAction is { } isAction)
        {
            if (item.Id is "back" or "exit" || isAction(item))
            {
                activate(item);
                return;
            }
            if (SingleTitleAction(item.Id, submenu, isAction) is { } shortcut)
            {
                activate(shortcut);
                return;
            }
        }
        if (submenu.Items.Count > 0) PlayConfirm(item.Id);
        Open(submenu);
    }

    // main.f_getSingleMenuAction counts every visible non-Back row, including spacer and unknown actions.
    private static ScreenpackMenuItem? SingleTitleAction(string group, ScreenpackMenu submenu,
        Func<ScreenpackMenuItem, bool> isAction)
    {
        if (group == "bonusgames") return null;
        ScreenpackMenuItem? shortcut = null;
        foreach (var row in submenu.Items)
        {
            if (row.Id == "back") continue;
            if (shortcut is not null || row.Id == "joinadd" || !isAction(row)) return null;
            shortcut = row;
        }
        return shortcut;
    }
}
