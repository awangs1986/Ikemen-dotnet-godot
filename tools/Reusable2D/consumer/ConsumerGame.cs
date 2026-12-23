using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Connects a game's registered mode, its two mounted sprites, and its save directory.</summary>
public abstract partial class ConsumerGame : Node2D
{
    private readonly List<CombatFrame> frames = [];
    private readonly SpriteActionImporter sprites = new();
    private readonly GodotFightSpriteWarnings spriteWarnings = new();
    private readonly Node2D fighters = new();
    private readonly Sprite2D first = new(), second = new();
    private GodotInputSource? devices;
    private DiagnosticReplay? replay;
    private CombatInputTape? tape;
    private FightingMatch match = null!;
    private MatchDefinition definition = null!;
    private MatchSoundPlayer sounds = null!;
    private readonly List<(InputBits Bit, StringName Action)>[] tapeActions = [[], []];
    private string replayPath = "";
    private string? evidencePath;
    private int seed;
    private int soundDispatches, deliveredSoundEvents;
    private bool capturedFrozenDraw;

    protected sealed record RegisteredMatch(DesktopStartupPlan Startup, MatchSetup Setup);

    protected abstract void RegisterModes(DesktopGameModes<RegisteredMatch> modes);
    protected abstract void PresentHud(CombatFrame frame);

    protected static MatchSetup ReadMatchSetup(DesktopStartupPlan startup)
    {
        const string selection = "reference/match.json";
        using var content = File.OpenRead(Path.Combine(startup.ContentRoot, selection));
        var setup = JsonSerializer.Deserialize<MatchSetup>(content, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        });
        if (setup is null || new[] { setup.Player1, setup.Player2, setup.Stage, setup.Fight }.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException($"{selection} requires player1, player2, stage and fight paths.");
        return setup with { Config = startup.ConfigPath };
    }

    public override void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            string root = arguments.Length == 0 ? Path.GetDirectoryName(OS.GetExecutablePath())! :
                Path.GetFullPath(arguments[0]);
            if (arguments is [_, "record", var input, var output])
            {
                tape = CombatInputTape.Read(input);
                evidencePath = output;
            }
            else if (arguments is [_, "replay", var replayOutput])
                evidencePath = replayOutput;
            else if (arguments.Length > 1)
                throw new ArgumentException("Use ROOT [record INPUT OUTPUT | replay OUTPUT].");

            var modes = new DesktopGameModes<RegisteredMatch>();
            RegisterModes(modes);
            var (startup, setup) = modes.Open(root, ["-config", "reference/config.ini"], persist: false);
            replayPath = ProjectSettings.GlobalizePath("user://match.json");
            if (arguments is [_, "replay", _]) replay = DiagnosticReplay.Read(replayPath);
            definition = replay?.LoadDefinition(root, setup) ?? setup.Load(root);
            seed = replay?.Tape.Seed ?? tape?.Seed ?? 783;
            match = definition.Start(seed, 0, 0, null, replay?.Tape.PreMatchTime ?? tape?.PreMatchTime ?? 0);
            if (tape is not null) RegisterTapeActions();
            else if (replay is null) devices = DefaultInputBindings.CreateSource(startup);
            sounds = new(this, definition);
            AddChild(fighters);
            fighters.AddChild(first);
            fighters.AddChild(second);
            fighters.TextureFilter = TextureFilterEnum.Nearest;
            GD.Print($"Loaded {startup.SystemScript}: {setup.Stage}; profile {OS.GetUserDataDir()}");
        }
        catch (Exception error) { Fail(error); }
    }

    public override void _Input(InputEvent input)
    {
        if (tape is not null || replay is not null) return;
        GodotInputSource.ObserveKeyboard(input);
        devices?.ObserveController(input);
    }

    public override async void _PhysicsProcess(double delta)
    {
        try
        {
            int index = checked((int)match.NextFrame);
            var input = tape is not null ? SampleTape(tape.Frames[index])
                : replay is not null ? replay.Tape.Frames[index] : devices!.Sample(index);
            var frame = match.Step(input);
            frames.Add(frame);
            DeliverSound(frame);
            DrawBattle(frame);

            if (!capturedFrozenDraw && evidencePath is not null && DisplayServer.GetName() != "headless"
                && frame.SoundEvents.Any(sound => !sound.Stopped && !sound.VolumeChanged))
            {
                capturedFrozenDraw = true;
                SetPhysicsProcess(false);
                await CheckFrozenDraw(frame);
                if (!match.Complete) SetPhysicsProcess(true);
            }

            if (!match.Complete) return;
            SetPhysicsProcess(false);
            sounds.StopAll();
            if (replay is not null && frames.Count != replay.Tape.Frames.Count)
                throw new InvalidDataException("The match finished before the recorded input ended.");
            if (replay is null)
                DiagnosticReplay.Write(replayPath, definition, seed, frames.Select(captured => captured.Input),
                    tape?.PreMatchTime ?? 0);
            if (evidencePath is not null)
            {
                Directory.CreateDirectory(evidencePath);
                CombatTrace.Write(Path.Combine(evidencePath, "battle.json"), seed, frames);
                CombatTrace.WriteDetails(Path.Combine(evidencePath, "events.json"), frames);
                CombatTrace.WriteRounds(Path.Combine(evidencePath, "rounds.json"), frames);
                await CaptureViewport("settlement.png");
                GetTree().Quit();
            }
        }
        catch (Exception error) { Fail(error); }
    }

    // Tape actions have no device bindings and belong only to this consumer instance.
    private void RegisterTapeActions()
    {
        for (int slot = 0; slot < tapeActions.Length; slot++)
        foreach (var bit in Enum.GetValues<InputBits>())
        {
            if (bit == InputBits.None) continue;
            var action = new StringName($"tape_{GetInstanceId()}_{GodotInputSource.ActionName(slot + 1, bit)}");
            InputMap.AddAction(action);
            tapeActions[slot].Add((bit, action));
        }
    }

    private TwoPlayerInputFrame SampleTape(TwoPlayerInputFrame frame)
    {
        // Axes and round-skip requests are already sampled at this tick.
        return frame with { Player1 = SampleButtons(0, frame.Player1), Player2 = SampleButtons(1, frame.Player2) };

        InputBits SampleButtons(int slot, InputBits buttons)
        {
            var sampled = InputBits.None;
            foreach (var (bit, action) in tapeActions[slot])
            {
                bool pressed = (buttons & bit) != 0;
                if (pressed != Input.IsActionPressed(action))
                {
                    if (pressed) Input.ActionPress(action);
                    else Input.ActionRelease(action);
                }
                if (Input.IsActionPressed(action)) sampled |= bit;
            }
            return sampled;
        }
    }

    private void DeliverSound(CombatFrame frame)
    {
        soundDispatches++;
        deliveredSoundEvents += sounds.Present(frame);
    }

    private void DrawBattle(CombatFrame frame)
    {
        var size = GetViewportRect().Size;
        float scale = size.X / definition.Stage.Width;
        fighters.Scale = new Vector2(scale, scale);
        fighters.Position = new Vector2(-frame.ViewLeft * scale, definition.Stage.GroundLine * scale);
        sprites.PresentForFight(first, frame.Player1, definition.GetFighterArt, PaletteForSlot, spriteWarnings);
        sprites.PresentForFight(second, frame.Player2, definition.GetFighterArt, PaletteForSlot, spriteWarnings);
        PresentHud(frame);

        int PaletteForSlot(int slot) => slot switch
        {
            1 => definition.Setup.Player1Palette ?? 1,
            2 => definition.Setup.Player2Palette ?? 2,
            _ => definition.GetFighterSource(slot).Palette ?? 1,
        };
    }

    private async Task CheckFrozenDraw(CombatFrame frame)
    {
        string ReadState() => JsonSerializer.Serialize(new
        {
            frame = frame.Frame,
            nextFrame = match.NextFrame,
            lives = new[] { frame.Player1.Life, frame.Player2.Life },
            player1Life = match.Player1Life,
            roundWins = new[] { frame.Round.FirstWins, frame.Round.SecondWins },
            matchWins = new[] { match.WinCounts.Player1, match.WinCounts.Player2 },
            rng = match.RngState,
            soundEvents = frame.SoundEvents.Count,
            soundDispatches,
            deliveredSoundEvents,
            inputFrames = frames.Count,
        });

        Directory.CreateDirectory(evidencePath!);
        using var before = JsonDocument.Parse(ReadState());
        DrawBattle(frame);
        await CaptureViewport("frozen-first.png");
        DrawBattle(frame);
        await CaptureViewport("frozen-second.png");
        using var after = JsonDocument.Parse(ReadState());
        File.WriteAllText(Path.Combine(evidencePath!, "frozen-draw.json"),
            JsonSerializer.Serialize(new { draws = 2, before = before.RootElement, after = after.RootElement }));
        if (before.RootElement.GetRawText() != after.RootElement.GetRawText())
            throw new InvalidOperationException("Redrawing a frozen frame changed combat progression or sound delivery.");
    }

    private async Task CaptureViewport(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(evidencePath!, name)) != Error.Ok)
            throw new IOException($"Could not write the frame to {name}.");
    }

    public override void _ExitTree()
    {
        foreach (var slot in tapeActions)
        {
            foreach (var (_, action) in slot)
            {
                Input.ActionRelease(action);
                InputMap.EraseAction(action);
                action.Dispose();
            }
            slot.Clear();
        }
        sounds?.Dispose();
    }

    private void Fail(Exception error)
    {
        GD.PushError(error.ToString());
        SetPhysicsProcess(false);
        GetTree().Quit(1);
    }
}
