using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Operates the real 2D battle host and checks the authored dialogue's visible opening frames.</summary>
public partial class FightDialogueCheck : Node
{
    private static readonly Color Panel = Color.Color8(29, 67, 81);
    private static readonly Color Highlight = Color.Color8(237, 167, 67);
    private static readonly Color Glyph = Color.Color8(241, 205, 154);
    private static readonly Color Talking = Color.Color8(49, 205, 220);
    private static readonly Color CuedFace = Color.Color8(12, 165, 111);
    private static readonly Color Hud = new("152128");
    private int dialogueWidth = 320;
    private VersusBattle? battle;
    private SubViewport gameViewport = null!;
    private bool checkedDialogue;

    public override async void _Ready()
    {
        (string Original, string Moved)? motifArchive = null;
        try
        {
            string[] arguments = OS.GetCmdlineUserArgs();
            string content = arguments[1];
            bool wide = Array.IndexOf(arguments, "--dialogue-wide") >= 0;
            if (wide) dialogueWidth = 426;
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var startup = modes.Open(content, arguments[2..], persist: false);
            GodotDesktopBootstrap.ApplyWindow(GetWindow(), startup);
            var desktop = new GodotDesktopFrame(startup.Video.LinearWindowScale);
            AddChild(desktop.Output);
            gameViewport = desktop.GameViewport;
            // A menu match loads the motif dialogue. The direct command-line match skips it.
            var selection = QuickVersusMatch.Load(startup, startup.CommandLine, default, new(1, 1) { Name = "versus" });
            battle = new(gameViewport, startup, selection, DefaultInputBindings.CreateSource(startup),
                displayHud: true, diagnosticOptions: true);
            // The original has already loaded the motif before the first battle tick.
            string archive = Path.Combine(content, "reference", "authored-dialogue.sff");
            string moved = archive + ".loaded";
            File.Move(archive, moved);
            motifArchive = (archive, moved);
            var panel = wide ? Color.Color8(22, 50, 61) : Panel;
            await WaitFor(image => At(image, 25, 160, panel) && !At(image, 42, 185, Glyph),
                content, "01-panel-before-text");
            await WaitFor(image => At(image, 42, 185, Glyph) && At(image, 34, 169, Glyph)
                && At(image, 141, 207, Highlight) && At(image, 103, 177, Talking)
                && !At(image, 48, 185, Glyph) && !At(image, 10 + (dialogueWidth - 320) / 2, 5, Hud),
                content, "02-first-glyph-and-hidden-hud");

            KeyEvent(Key.F, true);
            await WaitFor(image => At(image, 48, 185, Glyph) && At(image, 103, 177, CuedFace),
                content, "03-skip-reveals-second-glyph");
            KeyEvent(Key.F, false);
            await DrawFrame();

            KeyEvent(Key.G, true);
            await WaitFor(image => !At(image, 25, 160, panel) && At(image, 10, 5, Hud, 320),
                content, "04-cancel-restores-hud");
            KeyEvent(Key.G, false);
            checkedDialogue = true;
            GD.Print("PASS authored battle dialogue, player input, bitmap glyphs, background, active artwork, portraits and HUD restoration");
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            battle?.Dispose();
            battle = null;
            GetTree().Quit(1);
        }
        finally
        {
            if (motifArchive is { } archive) File.Move(archive.Moved, archive.Original);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (battle is not { } playing || !playing.Advance(Engine.PhysicsTicksPerSecond, out _)) return;
        playing.Dispose();
        battle = null;
        GetTree().Quit(checkedDialogue ? 0 : 1);
    }

    private async Task WaitFor(Func<Image, bool> check, string content, string checkpoint)
    {
        for (int frames = 0; frames < 60; frames++)
        {
            await DrawFrame();
            using var image = gameViewport.GetTexture().GetImage();
            if (!check(image)) continue;
            if (image.SavePng(Path.Combine(content, checkpoint + ".png")) != Error.Ok)
                throw new IOException($"Could not save '{checkpoint}'.");
            return;
        }
        throw new InvalidOperationException($"Dialogue did not show '{checkpoint}'.");
    }

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private bool At(Image image, int x, int y, Color expected, int? width = null)
    {
        int logicalWidth = width ?? dialogueWidth;
        if (Math.Abs(image.GetWidth() - image.GetHeight() * logicalWidth / 240f) > 1) return false;
        var actual = image.GetPixel(x * image.GetWidth() / logicalWidth, y * image.GetHeight() / 240);
        return Math.Abs(actual.R8 - expected.R8) <= 1 && Math.Abs(actual.G8 - expected.G8) <= 1
            && Math.Abs(actual.B8 - expected.B8) <= 1;
    }

    private static void KeyEvent(Key key, bool pressed) => Input.ParseInputEvent(new InputEventKey
    { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
}
