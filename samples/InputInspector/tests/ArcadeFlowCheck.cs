using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core.Sprites;

/// <summary>Enters the regular title, operates the roster, and observes real match results.</summary>
public partial class ArcadeFlowCheck : Node
{
    private int stage, ticks, lastAttack = -30;
    private Key held;
    private bool lossCase, teamCase, teamSimul, quickContinue, noVersus, cancelledVersus, fought;
    private bool versusLoading, sawPreparedMatch, sawWaitScreen;
    private int firstVersusTick = -1, storyStep;
    private bool hasStoryboard, naturalStoryboardEnd, sawEnding, sawCredits, sawGameOver;
    private bool extendedContinue, advancedContinue, selectedNo, sawWinningHelper;
    private int continueSettleTicks;
    private bool expectContinueSound, heardBattleLoop;
    private bool rosterMusic, heardOpponentMusic, heardStageMusic;
    private int teamEntry;
    private bool stickRoster;
    private int stickStep, stickTick;
    private byte[] selectedPalettePixels = [];
    private readonly Queue<string> recent = new();

    public override void _Ready()
    {
        var arguments = OS.GetCmdlineUserArgs();
        stickRoster = arguments.Contains("-arcade-check-stick-roster");
        lossCase = arguments.Contains("-arcade-check-loss");
        teamCase = arguments.Contains("-team-arcade-check");
        teamSimul = arguments.Contains("-team-arcade-simul-check");
        quickContinue = arguments.Contains("-arcade-check-quick-continue");
        noVersus = arguments.Contains("-arcade-check-no-vs");
        versusLoading = arguments.Contains("-arcade-check-vs-loading");
        hasStoryboard = arguments.Contains("-arcade-check-storyboard");
        naturalStoryboardEnd = arguments.Contains("-arcade-check-natural-storyboard-end");
        extendedContinue = arguments.Contains("-arcade-check-counter");
        expectContinueSound = arguments.Contains("-arcade-check-counter-sound");
        rosterMusic = arguments.Contains("-arcade-check-roster-music");
        var path = Path.Combine(arguments[1], "chars", "hit-confirm", "robot.sff");
        var archive = IndexedSpriteArchive.Decode(File.ReadAllBytes(path), path);
        selectedPalettePixels = archive.Rgba(archive.Find(0, 0)!, 2);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++ticks > 2800)
        {
            Fail($"Arcade walk stalled at step {stage} (team entry {teamEntry}). Recent views:\n{string.Join("\n", recent)}");
            return;
        }
        if (held != Key.None)
        {
            KeyEvent(held, false);
            held = Key.None;
            return;
        }
        var button = Focus();
        string visible = $"{stage}: {button?.Text} | {string.Join(", ", Labels())}";
        if (recent.LastOrDefault() != visible)
        {
            if (recent.Count == 8) recent.Dequeue();
            recent.Enqueue(visible);
        }
        if (teamCase && teamEntry < (teamSimul ? 14 : 13))
        {
            WalkTeamEntry(button);
            return;
        }
        bool showingVersus = VisibleControl("ArcadeVersus");
        sawPreparedMatch |= VisibleControl("VersusLoadReady");
        sawWaitScreen |= VisibleControl("VersusLoadWaiting");
        if (noVersus && showingVersus)
        {
            Fail("The selected opponent explicitly disabled the VS Screen.");
            return;
        }
        if (hasStoryboard && stage == 5 && storyStep < 2)
        {
            if (showingVersus)
            {
                Fail("The player bypassed the selected character's intro storyboard.");
                return;
            }
            var shown = FindChildren("StoryboardScene", "Control", true, false).OfType<ColorRect>()
                .FirstOrDefault(panel => panel.IsVisibleInTree());
            if (shown?.Color == Color.Color8(16, 42, 82) && storyStep == 0)
            {
                storyStep++;
                Tap(Key.Tab); // The default storyboard Skip key is Start.
            }
            else if (shown?.Color == Color.Color8(82, 42, 16) && storyStep == 1)
            {
                storyStep++;
                Tap(Key.H); // Button C cancels the whole intro and opens VS.
            }
            return;
        }
        switch (stage)
        {
            case 0 when button?.Text == "Camp":
                Next(Key.F);
                break;
            case 1 when button is { Text: "Grove", Icon: not null }:
                Next(Key.Escape);
                break;
            case 2 when button?.Text == "Camp":
                Next(Key.F);
                break;
            case 3 when stickRoster:
                WalkStickRoster(button);
                break;
            case 3 when button?.Text == "Grove":
                Next(teamSimul ? Key.F : Key.D);
                break;
            case 4 when button is { Text: "Rider", Icon: not null } && HasPreview():
                if (stickRoster)
                {
                    Stick(3, 0);
                    GD.Print("PASS Arcade roster ignores threshold and P2, but selects Rider on P1 left stick");
                }
                Next(Key.G);
                break;
            case 5 when noVersus:
                stage++;
                break;
            case 5 when teamCase && VisibleControl("TeamModeMenu"):
                Tap(Key.F); // The opponent format is chosen separately.
                break;
            case 5 when showingVersus && !cancelledVersus && !teamCase:
                cancelledVersus = true;
                stage = 11;
                Tap(Key.Escape);
                break;
            case 5:
                if (!showingVersus)
                {
                    if (firstVersusTick >= 0) Fail("Unbound A skipped the authored VS Screen.");
                }
                else if (firstVersusTick < 0)
                {
                    firstVersusTick = ticks;
                    Tap(teamSimul ? Key.G : Key.F);
                }
                else if (ticks - firstVersusTick >= 22)
                    Next(teamSimul ? Key.Tab : Key.G);
                break;
            case 6:
                if (lossCase && fought && VisibleControl("ArcadeContinue"))
                {
                    if (extendedContinue && !advancedContinue)
                    {
                        if (!sawWinningHelper)
                        {
                            Fail("The winning side never showed the helper before Continue.");
                            break;
                        }
                        if (VisibleFightSprites().Length != 1)
                        {
                            if (++continueSettleTicks > 6) Fail("The winning side's helper stayed visible during Continue.");
                            break;
                        }
                        if (!heardBattleLoop || PlayingSample(12000) || PlayingSample(16000) != expectContinueSound)
                        {
                            Fail($"Continue audio expected battle loop observed and stopped, pose loop playing={expectContinueSound}. " +
                                 $"Actual pre-settlement loop={heardBattleLoop}, battle loop now={PlayingSample(12000)}, pose loop now={PlayingSample(16000)}.");
                            break;
                        }
                        GD.Print($"PASS Arcade continue stopped the battle loop and played the pose loop={expectContinueSound}");
                        advancedContinue = true;
                        Tap(Key.F); // The action button skips the counter but does not spend a credit.
                        break;
                    }
                    Next(extendedContinue ? Key.Tab : Key.F);
                    if (quickContinue) stage = 8;
                }
                else if (!lossCase && fought && showingVersus)
                {
                    fought = false;
                    Next(Key.G);
                }
                else if (noVersus && fought && VisibleControl("ArcadeWinScreen"))
                {
                    stage = 8;
                    Tap(Key.F);
                }
                else ObserveFight(attack: !lossCase);
                break;
            case 7 when lossCase && button?.Text == "Rider":
                Next(Key.G);
                break;
            case 7 when !lossCase:
                if (fought && VisibleControl("ArcadeWinScreen"))
                    Next(Key.F);
                else ObserveFight(attack: true);
                break;
            case 8 when lossCase && showingVersus:
                fought = false;
                Next(Key.G);
                break;
            case 8 when !lossCase:
                if (VisibleControl("ArcadeRanking")) Tap(Key.F);
                else if (StoryboardColor() == Color.Color8(22, 75, 48))
                {
                    if (!sawEnding && !naturalStoryboardEnd) Tap(Key.F);
                    sawEnding = true;
                }
                else if (StoryboardColor() == Color.Color8(73, 30, 91))
                {
                    // An extra confirmation is a new input; don't send it while the
                    // previous scene's cancel is waiting on its refresh boundary.
                    if (!sawCredits && !naturalStoryboardEnd) Tap(Key.F);
                    sawCredits = true;
                }
                else if (button?.Text == (teamCase ? "Crew" : "Camp"))
                {
                    if (versusLoading)
                    {
                        if (noVersus ? !sawWaitScreen : !sawPreparedMatch)
                        {
                            Fail("The enabled loading option never showed its authored ready or wait state.");
                            break;
                        }
                        GD.Print("PASS the selected battle uses the VS Screen Loading flow");
                    }
                    if (hasStoryboard && (!sawEnding || !sawCredits))
                    {
                        Fail("Expected the character's Ending and the theme Credits before returning to Arcade.");
                        break;
                    }
                    if (rosterMusic)
                    {
                        if (!heardOpponentMusic || !heardStageMusic)
                        {
                            Fail($"Arcade expected the opponent and stage WAV streams. Heard opponent={heardOpponentMusic}, stage={heardStageMusic}.");
                            break;
                        }
                        GD.Print("PASS Arcade selected and played the opponent's music and the next stage roster row's music");
                    }
                    Pass(noVersus
                        ? "PASS native Arcade enters both fights directly with vsscreen=0"
                        : hasStoryboard
                            ? "PASS Arcade uses the authored Intro, Win Screen, character Ending and Credits before restoring focus"
                            : teamCase
                                ? $"PASS Team Arcade {(teamSimul ? "Simul" : "Single")} selects the authored roster, chooses the CPU format and clears two real matches"
                                : "PASS native Arcade cancel/re-enter, skip blank cell, portrait, authored VS keys, Esc re-selection and two real matches");
                }
                break;
            case 9 when lossCase:
                if (StoryboardColor() == Color.Color8(20, 80, 110))
                {
                    if (extendedContinue) Fail("Continue with gameover.enabled=0 played the separate Game Over storyboard.");
                    else
                    {
                        if (!sawGameOver) Tap(Key.F);
                        sawGameOver = true;
                    }
                }
                else if (fought && button?.Text == "Camp")
                {
                    if (extendedContinue)
                        Pass("PASS Arcade counter skips after an action key, accepts through Start and returns to title after the no-credit tail");
                    else if (!sawGameOver)
                        Fail("Expected the theme Game Over storyboard before returning to Arcade.");
                    else Pass(quickContinue
                        ? "PASS native Arcade Quick Continue skips character re-selection, retries the same opponent and spends the last credit"
                        : "PASS native Arcade loss, continue, remembered selection, same opponent retry and authored Game Over");
                }
                else if (VisibleControl("ArcadeRanking")) Tap(Key.F);
                else if (!extendedContinue && fought && VisibleControl("ArcadeContinue"))
                {
                    if (!selectedNo)
                    {
                        selectedNo = true;
                        Tap(Key.D);
                    }
                    else Tap(Key.F);
                }
                else ObserveFight(attack: false);
                break;
            case 11 when button?.Text == "Rider":
                storyStep = 0;
                stage = 5;
                Tap(Key.G);
                break;
        }
    }

    private void WalkStickRoster(Button? focused)
    {
        if (stickStep == 0 && focused is null) return;
        if (focused?.Text != "Grove")
        {
            Fail($"Arcade roster moved before P1 crossed the left-stick threshold: {focused?.Text} (step {stickStep}).");
            return;
        }
        if (stickStep != 0 && ticks - stickTick < 8) return;
        switch (stickStep++)
        {
            case 0:
                Stick(3, .5f); // +63 stays neutral at the default .5 threshold.
                break;
            case 1:
                Stick(3, 0);
                Stick(4, .75f); // An active P2 stick must not direct P1's roster.
                break;
            case 2:
                Stick(4, 0);
                stage++;
                Stick(3, 64.5f / 127); // +64 is the first active positive byte.
                break;
        }
        stickTick = ticks;
    }

    private static void Stick(int device, float value)
    {
        using var input = new InputEventJoypadMotion { Device = device, Axis = JoyAxis.LeftX, AxisValue = value };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private void WalkTeamEntry(Button? focused)
    {
        bool chooserReady = VisibleControl("TeamModeMenu") && !VisibleControl("TeamSelectionFade");
        Key next = teamEntry switch
        {
            0 when focused?.Text == "Camp" => Key.F,
            1 when focused?.Text == "Solo" => Key.Down,
            2 when focused?.Text == "Crew" => Key.F,
            3 when chooserReady => Key.Escape,
            4 when focused?.Text == "Crew" => Key.F,
            5 when chooserReady => Key.S,
            6 when chooserReady => Key.D,
            7 when chooserReady => Key.A,
            8 when chooserReady => Key.W,
            9 when chooserReady => Key.F,
            10 when focused?.Text == "Grove" && HasLabel("Team Trials") => Key.Escape,
            11 when focused?.Text == "Crew" => Key.F,
            12 when chooserReady => teamSimul ? Key.S : Key.F,
            13 when chooserReady && teamSimul => Key.F,
            _ => Key.None
        };
        if (next == Key.None) return;
        teamEntry++;
        Tap(next);
        if (teamEntry == (teamSimul ? 14 : 13)) stage = 3;
    }

    private bool VisibleControl(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private Button? Focus() => GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button;

    private bool HasPreview() => FindChildren("*", "TextureRect", true, false).OfType<TextureRect>()
        .Any(image => image.IsVisibleInTree() && image.Texture is not null);

    private Color? StoryboardColor() => FindChildren("StoryboardScene", "Control", true, false).OfType<ColorRect>()
        .FirstOrDefault(panel => panel.IsVisibleInTree())?.Color;

    private string[] Labels() => FindChildren("*", "Label", true, false).OfType<Label>()
        .Where(label => label.IsVisibleInTree()).Select(label => label.Text).ToArray();

    private bool HasLabel(string label) => Labels().Contains(label);

    private void ObserveFight(bool attack)
    {
        var visible = VisibleFightSprites();
        if (visible.Length < (teamSimul ? 3 : 2)) return;
        if (rosterMusic && stage == 6) heardOpponentMusic |= PlayingSample(32000);
        if (rosterMusic && stage == 7) heardStageMusic |= PlayingSample(22050);
        if (extendedContinue)
        {
            if (visible.Length > 2) sawWinningHelper = true;
            heardBattleLoop |= PlayingSample(12000);
        }
        if (!fought)
        {
            // The authored fixture spawns P1 to the left of P2. Render draw order is not player slot order.
            var players = visible.OrderBy(sprite => sprite.Position.X).Take(teamSimul ? 2 : 1);
            if (!players.Any(sprite =>
                {
                    using var texture = sprite.Texture.GetImage();
                    return texture.GetData().SequenceEqual(selectedPalettePixels);
                }))
            {
                Fail("The confirmed B palette did not reach P1's first visible sprite.");
                return;
            }
        }
        fought = true;
        if (attack && ticks - lastAttack >= 12)
        {
            lastAttack = ticks;
            Tap(Key.F);
        }
    }

    private bool PlayingSample(int rate) => FindChildren("*", owned: false).Any(node => node switch
    {
        AudioStreamPlayer { Playing: true, Stream: AudioStreamWav wave } => wave.MixRate == rate,
        AudioStreamPlayer2D { Playing: true, Stream: AudioStreamWav wave } => wave.MixRate == rate,
        _ => false,
    });

    private Sprite2D[] VisibleFightSprites() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Where(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null).ToArray();

    private void Next(Key key)
    {
        stage++;
        Tap(key);
    }

    private void Tap(Key key)
    {
        held = key;
        KeyEvent(key, true);
    }

    private static void KeyEvent(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }

    private void Fail(string message)
    {
        GD.PrintErr(message);
        SetPhysicsProcess(false);
        GetTree().Quit(1);
    }

    private void Pass(string message)
    {
        GD.Print(message);
        SetPhysicsProcess(false);
        if (GetTree().CurrentScene?.FindChildren("*", recursive: true, owned: false).OfType<VersusMode>().FirstOrDefault() is { } mode)
            mode.QuitGracefully();
        else GetTree().Quit();
    }
}
