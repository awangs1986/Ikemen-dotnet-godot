using System;
using System.Linq;
using Godot;
using Ikemen.Core;

/// <summary>Observes the normal idle demo, ranking, title intro and next roster draw.</summary>
public partial class DemoIntroMusicCheck : Node
{
    private const int InitialSeed = 11235;
    private VersusMode mode = null!;
    private TitleDemoSelection selection = null!;
    private int tick, step, introSeed, titleSeed;
    private ulong originalTitleStream;
    private string? menuVariant;
    private string menuCue = "option";

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length == 3 && args[1] is "--option-music" or "--replay-music")
        {
            menuVariant = args[2];
            if (args[1] == "--replay-music") menuCue = "replay";
        }
        var modes = new DesktopGameModes<VersusMode>();
        modes.Register("external/script/main.lua", startup =>
        {
            selection = new(startup, menuVariant is null ? InitialSeed : 1);
            return new VersusMode(selection) { Startup = startup };
        });
        mode = modes.Open(args[0], [], persist: false);
        AddChild(mode);
    }

    public override void _PhysicsProcess(double delta)
    {
        bool title = GetViewport().GuiGetFocusOwner() is Button { Text: "VS Mode" };
        bool fighters = mode.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
            .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null) == 2;
        var track = mode.GetNodeOrNull<AudioStreamPlayer>("BackgroundMusic")?.Stream;
        try
        {
            if (++tick > 600) throw new InvalidOperationException($"Idle demo music check stopped at checkpoint {step}.");
            if (menuVariant is not null)
            {
                CheckMenuMusic(menuVariant, track);
                return;
            }
            switch (step)
            {
                case 0 when VisibleScreen("DesktopStoryboard"):
                    break;
                case 1 when title:
                    ExpectSeed(Draw(InitialSeed, 1), "after the first title selects its music");
                    originalTitleStream = track?.GetInstanceId()
                        ?? throw new InvalidOperationException("The first title did not load its track.");
                    break;
                case 2 when fighters:
                    ExpectSeed(Draw(InitialSeed, 5), "after the first title, fighter and palette draws");
                    break;
                case 3 when VisibleScreen("MenuRanking"):
                    break;
                case 4 when VisibleScreen("DesktopStoryboard"):
                    introSeed = selection.RngState;
                    if (track?.GetInstanceId() != originalTitleStream)
                        throw new InvalidOperationException("The authored title track should continue through the demo, ranking and intro.");
                    break;
                case 5 when title:
                    titleSeed = Draw(introSeed, 1);
                    ExpectSeed(titleSeed, "after the returning title selects its music");
                    if (track?.GetInstanceId() != originalTitleStream)
                        throw new InvalidOperationException("Reselecting the currently playing title track should leave it playing.");
                    break;
                case 6 when fighters:
                    ExpectSeed(Draw(titleSeed, 4), "after the next two fighter and palette draws");
                    GD.Print("PASS the title intro reselects music and passes that draw to the next idle demo");
                    SetPhysicsProcess(false);
                    GetTree().Quit();
                    break;
                default:
                    return;
            }
            step++;
        }
        catch (InvalidOperationException error)
        {
            GD.PrintErr(error.Message);
            SetPhysicsProcess(false);
            GetTree().Quit(1);
        }
    }

    private void CheckMenuMusic(string variant, AudioStream? track)
    {
        string entry = menuCue == "replay" ? "Replay" : "Options";
        string exit = menuCue == "replay" ? "Back" : "Return Without Saving";
        string? focus = (GetViewport().GuiGetFocusOwner() as Button)?.Text;
        switch (step)
        {
            case 0 when focus == entry:
                CheckCue(1, 16000);
                originalTitleStream = track!.GetInstanceId();
                Confirm(true);
                break;
            case 1:
                Confirm(false);
                break;
            case 2 when focus == exit:
                // An omitted menu cue still draws the default empty candidate.
                CheckCue(2, variant == "multiple" ? 22050 : 16000);
                if (variant != "multiple" && track!.GetInstanceId() != originalTitleStream)
                    throw new InvalidOperationException("An unchanged menu cue restarted the title music.");
                Confirm(true);
                break;
            case 3:
                Confirm(false);
                break;
            case 4 when focus == entry:
                CheckCue(3, 32000);
                if (track!.GetInstanceId() == originalTitleStream)
                    throw new InvalidOperationException("The returning title failed to switch to the second cue.");
                GD.Print($"PASS {menuCue} music {variant}");
                SetPhysicsProcess(false);
                GetTree().Quit();
                break;
            default:
                return;
        }
        step++;

        void CheckCue(int draws, int rate)
        {
            ExpectSeed(Draw(1, draws), $"at {variant} / {step}");
            if (track is not AudioStreamWav wave || wave.MixRate != rate)
                throw new InvalidOperationException($"{variant} / {step}: expected a {rate} Hz cue.");
            GD.Print($"{menuCue} music {variant} step={step} seed={selection.RngState} rate={rate}");
        }

        static void Confirm(bool pressed)
        {
            using var key = new InputEventKey { Keycode = Key.F, PhysicalKeycode = Key.F, Pressed = pressed };
            Input.ParseInputEvent(key);
            Input.FlushBufferedEvents();
        }
    }

    private bool VisibleScreen(string name) => mode.FindChild(name, true, false) is CanvasItem { Visible: true };

    private void ExpectSeed(int expected, string phase)
    {
        if (selection.RngState != expected)
            throw new InvalidOperationException($"Expected random state {expected} {phase}, got {selection.RngState}.");
    }

    private static int Draw(int seed, int draws)
    {
        for (int index = 0; index < draws; index++) seed = (int)(seed * 16807L % 2147483647);
        return seed;
    }
}
