using System;
using System.Linq;
using Godot;

/// <summary>Walks the normal root scene with player input, then waits for an unattended CPU demonstration.</summary>
public partial class DesktopMenuCheck : Node
{
    private int tick, step, demoStart, cancelTick, firstTitleTick, intermissionIntroStart;
    private bool releaseMoveKey;
    private readonly bool checkDemoCancel = OS.GetCmdlineUserArgs().Contains("--demo-cancel-check");
    private readonly bool checkDemoTitleFade = OS.GetCmdlineUserArgs().Contains("--demo-title-fade-check");
    private readonly bool checkDemoIntermission = OS.GetCmdlineUserArgs().Contains("--demo-intermission-check");
    private readonly bool moveFocusBetweenDemos = OS.GetCmdlineUserArgs().Contains("--demo-focus-reset-check");

    public override void _PhysicsProcess(double delta)
    {
        tick++;
        bool Title() => GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() is Button { Text: "VS Mode" };
        bool Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
            .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null) == 2;
        try
        {
            if (checkDemoTitleFade)
            {
                CheckDemoTitleFade(Title(), Fighters());
                return;
            }
            if (checkDemoIntermission)
            {
                if (releaseMoveKey)
                {
                    releaseMoveKey = false;
                    KeyEvent(Key.S, false);
                }
                var focus = GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button;
                CheckDemoIntermission(focus?.Text, Fighters());
                return;
            }
            switch (step)
            {
                case 0 when Title():
                    KeyEvent(Key.Enter, true);
                    break;
                case 1:
                    KeyEvent(Key.Enter, false);
                    break;
                case 2 when GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() is Button { Text: "Fight" }:
                    KeyEvent(Key.Enter, true);
                    break;
                case 3:
                    KeyEvent(Key.Enter, false);
                    break;
                case 4 when Fighters():
                    KeyEvent(Key.Escape, true);
                    break;
                case 5:
                    KeyEvent(Key.Escape, false);
                    break;
                case 6 when Title():
                    break;
                case 7 when Fighters():
                    demoStart = tick;
                    break;
                case 8 when checkDemoCancel:
                    if (DemoFade() is not { Visible: true, Color: { A: > 0 } })
                        throw new InvalidOperationException("The demo must begin with its authored fade.");
                    KeyEvent(Key.F, true);
                    break;
                case 9 when checkDemoCancel:
                    KeyEvent(Key.F, false);
                    break;
                case 10 when checkDemoCancel && tick - demoStart > 5:
                    if (!Fighters() || Title()) throw new InvalidOperationException("An unbound demo button left the fight.");
                    cancelTick = tick;
                    KeyEvent(Key.G, true);
                    break;
                case 11 when checkDemoCancel:
                    KeyEvent(Key.G, false);
                    break;
                case 12 when checkDemoCancel && DemoFade() is { Visible: true, Color: { R: > .25f, A: > 0 and < 1 } }:
                    if (!Fighters() || Title()) throw new InvalidOperationException("The demo battle disappeared during the fade-out.");
                    break;
                case 13 when checkDemoCancel && Title() && tick - cancelTick > 3:
                    Pass("PASS authored demo cancel binding and color fades over a live battle");
                    break;
                case 8 when !checkDemoCancel && Title() && tick > demoStart:
                    Pass("PASS native title, player selection, two visible fighters, cancel, idle CPU fight and return to title");
                    break;
                default:
                    if (tick > 2500) throw new InvalidOperationException($"Desktop menu walk stopped at step {step}.");
                    return;
            }
            step++;
        }
        catch (Exception error)
        {
            GD.PrintErr(error.Message);
            SetPhysicsProcess(false);
            GetTree().Quit(1);
        }
    }

    private void CheckDemoTitleFade(bool title, bool fighters)
    {
        const int idleTime = 600, fadeTime = 10;
        if (firstTitleTick == 0 && title) firstTitleTick = tick;
        if (firstTitleTick == 0)
        {
            if (tick > 30) throw new InvalidOperationException("The desktop did not reach its unfaded title.");
            return;
        }

        var fade = FindChildren("TitleFade", "ColorRect", true, false).OfType<ColorRect>()
            .FirstOrDefault(cover => cover.IsVisibleInTree());
        int elapsed = tick - firstTitleTick - idleTime;
        if (elapsed < 0)
        {
            if (!title || fade is not null || fighters)
                throw new InvalidOperationException($"The idle title changed before its 600th tick, at {tick - firstTitleTick}.");
            return;
        }
        if (elapsed < fadeTime)
        {
            int expectedOpacity = elapsed * 255 / fadeTime;
            if (!title || fighters || fade is null || fade.Color != Color.Color8(53, 101, 157, (byte)expectedOpacity))
                throw new InvalidOperationException($"Demo title fade tick {elapsed}: expected opacity {expectedOpacity}, got {fade?.Color.A8}.");
            return;
        }
        // The title loop consumes a final refresh after its last outgoing fade sample,
        // then dispatches the pending demo; the parent observes that refresh before the child advances.
        if (elapsed == fadeTime)
        {
            if (!title || fighters)
                throw new InvalidOperationException("The title did not retain its final refresh after the outgoing fade.");
            return;
        }
        if (title || fade is not null)
            throw new InvalidOperationException("The title survived past the demo handoff refresh.");
        if (!fighters) throw new InvalidOperationException("The first demo frame was missing after the title ended.");
        Pass("PASS 600 idle title ticks, ten outgoing fade samples, the title handoff refresh and the first visible demo tick");
    }

    private void CheckDemoIntermission(string? focus, bool fighters)
    {
        bool title = focus is "VS Mode" or "Exit";
        bool showingIntro = VisibleScreen("DesktopStoryboard");
        bool showingRanking = VisibleScreen("MenuRanking");
        int rankingStep = moveFocusBetweenDemos ? 7 : 5;
        if (step < rankingStep && showingRanking)
            throw new InvalidOperationException("The Arcade ranking opened before two consecutive demos on the same title focus.");
        if (step == rankingStep && title)
            throw new InvalidOperationException("Two consecutive demos returned to the title before showing the Arcade ranking.");
        if (step == rankingStep + 1 && title)
            throw new InvalidOperationException("The ranking must lead to the title intro storyboard.");

        bool checkpoint = (step, rankingStep) switch
        {
            (0, _) => showingIntro,
            (1 or 3, _) => title,
            (2 or 4, _) => fighters,
            (5, 7) => title && focus == "Exit",
            (6, 7) => fighters,
            _ when step == rankingStep => showingRanking,
            _ when step == rankingStep + 1 => showingIntro,
            _ when step == rankingStep + 2 => title && (!moveFocusBetweenDemos || focus == "Exit"),
            _ => false,
        };
        if (checkpoint)
        {
            if (step == rankingStep + 1) intermissionIntroStart = tick;
            if (step == rankingStep + 2 && tick - intermissionIntroStart != 11)
                throw new InvalidOperationException(
                    $"The 12-tick intro must spend 11 visible ticks before restoring the title, got {tick - intermissionIntroStart}.");
            step++;
            if (moveFocusBetweenDemos && step == 4)
            {
                // Hold across one physics tick so sampled title navigation observes the press.
                KeyEvent(Key.S, true);
                releaseMoveKey = true;
            }
            if (step == rankingStep + 3)
                Pass(moveFocusBetweenDemos
                    ? "PASS moving title focus restarts the two-demo count and preserves the new focus"
                    : "PASS the second idle demo shows the Arcade ranking, replays the intro and restores the title");
        }
        if (tick > 600 && step < rankingStep + 3)
            throw new InvalidOperationException($"The idle demo intermission stopped at checkpoint {step}.");
    }

    private bool VisibleScreen(string name) =>
        FindChildren(name, "Control", true, false).OfType<Control>().Any(control => control.IsVisibleInTree());

    private ColorRect? DemoFade() => FindChildren("DemoFade", "ColorRect", true, false).OfType<ColorRect>().FirstOrDefault();

    private void Pass(string message)
    {
        GD.Print(message);
        SetPhysicsProcess(false);
        GetTree().Quit();
    }

    private static void KeyEvent(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }
}
