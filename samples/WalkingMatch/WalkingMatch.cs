using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Godot;
using Ikemen.Samples;

public partial class WalkingMatch : Node2D
{
    private const ulong StartupAudioTimeoutMilliseconds = 10_000;
    private FightingMatch match = null!;
    private GodotInputSource input = null!;
    private CombatInputTape? tape;
    private MatchDefinition definition = null!;
    private int seed;
    private bool playingReplay;
    private bool outputsSaved;
    private string? recordingPath;
    private readonly List<TwoPlayerInputFrame> recordedInputs = new();
    private readonly List<CombatFrame> capture = new();
    private string? tracePath;
    private string? detailsPath;
    private ReferenceMatchContent? sampleContent;
    private AudioEffectCapture? startupAudio;
    private ulong startupAudioStartedAt;
    private bool processedStartupFrame;
    private int renderFrames;
    private string? error;
    private InputBits lastP1, lastP2;

    public CombatFrame? CurrentFrame { get; private set; }
    internal string? ContentRoot { get; set; }
    internal MatchDefinition? PreparedMatch { get; set; }
    public MatchSoundPlayer Sounds { get; private set; } = null!;
    public event Action<CombatFrame>? FrameAdvanced;
    [Export] public bool HitConfirmPractice { get; set; }
    private bool canSwitchPractice;

    public override void _Ready()
    {
        try
        {
            var args = ReadOptions(OS.GetCmdlineUserArgs());
            canSwitchPractice = args.Count == 0 && PreparedMatch is null;
            if (args.TryGetValue("--preset", out var preset))
                HitConfirmPractice = preset == "hit-confirm" ? true : throw new ArgumentException($"Unknown match preset {preset}");
            var root = ContentRoot ?? args.GetValueOrDefault("--root") ?? (sampleContent = new(typeof(WalkingMatch).Assembly)).Root;
            if (args.ContainsKey("--input") && args.ContainsKey("--replay"))
                throw new ArgumentException("--replay and --input select different input sources.");
            var replay = args.TryGetValue("--replay", out var replayPath) ? DiagnosticReplay.Read(replayPath) : null;
            playingReplay = replay is not null;
            tape = replay?.Tape;
            if (args.TryGetValue("--input", out var tapePath)) tape = CombatInputTape.Read(tapePath);
            tracePath = args.GetValueOrDefault("--trace");
            detailsPath = args.GetValueOrDefault("--details");
            recordingPath = args.GetValueOrDefault("--record");
            if ((tracePath is not null || detailsPath is not null) && tape is null && recordingPath is null)
                throw new ArgumentException("--trace and --details require a recording or a diagnostic input source.");
            string fighter = HitConfirmPractice ? "chars/hit-confirm/fighter.def" : "chars/reference-walker/reference-walker.def";
            string stage = HitConfirmPractice ? "stages/hit-confirm.def" : "stages/reference-flat.def";
            var defaults = replay?.Match ?? new MatchSetup(fighter, fighter, stage,
                "reference/fight.def", "reference/config.ini");
            var selected = PreparedMatch?.Setup ?? new MatchSetup(args.GetValueOrDefault("--p1", defaults.Player1),
                args.GetValueOrDefault("--p2", defaults.Player2), args.GetValueOrDefault("--stage", defaults.Stage),
                args.GetValueOrDefault("--fight", defaults.Fight), args.GetValueOrDefault("--config") ?? defaults.Config,
                args.TryGetValue("--round-ticks", out var ticks) ? int.Parse(ticks) : defaults.RoundTimeTicks)
            {
                Motif = defaults.Motif,
                InitialWinStreaks = defaults.InitialWinStreaks,
                ModeContext = defaults.ModeContext,
                MatchWins = args.TryGetValue("--wins", out var wins) ? int.Parse(wins) : defaults.MatchWins,
                MaxDraws = args.TryGetValue("--max-draws", out var draws) ? int.Parse(draws) : defaults.MaxDraws
            };
            definition = replay?.LoadDefinition(root, selected) ?? PreparedMatch ?? selected.Load(root);
            seed = tape?.Seed ?? 1729;
            match = definition.Start(seed, 0, 0, null, tape?.PreMatchTime ?? 0);
            Sounds = new(this, definition);
            if (!playingReplay)
            {
                DefaultInputBindings.Register();
                input = new GodotInputSource();
            }
            if (AudioServer.GetDriverName() != "Dummy")
            {
                SetPhysicsProcess(false);
                startupAudio = new AudioEffectCapture { BufferLength = 0.1f };
                AudioServer.AddBusEffect(0, startupAudio);
                startupAudioStartedAt = Time.GetTicksMsec();
            }
        }
        catch (Exception failure)
        {
            error = failure.Message;
            GD.PushError(error);
            SetPhysicsProcess(false);
            if (OS.GetCmdlineUserArgs().Length > 0) GetTree().Quit(1);
        }
    }

    internal static Dictionary<string, string> ReadOptions(string[] args)
    {
        var result = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || args[i] is not ("--root" or "--config" or "--p1" or "--p2"
                or "--fight" or "--stage" or "--input" or "--trace" or "--details" or "--round-ticks" or "--wins"
                or "--max-draws" or "--record" or "--replay" or "--preset")
                || !result.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException($"Invalid match option {args[i]}");
        }
        return result;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!playingReplay && tape is not null)
        {
            var pair = tape.Frames[(int)match.NextFrame];
            SetTapeActions(1, lastP1, pair.Player1);
            SetTapeActions(2, lastP2, pair.Player2);
            (lastP1, lastP2) = (pair.Player1, pair.Player2);
        }
        var sampled = playingReplay ? tape!.Frames[(int)match.NextFrame] : input.Sample(match.NextFrame);
        var frame = match.Step(sampled);
        if (recordingPath is not null) recordedInputs.Add(frame.Input);
        CurrentFrame = frame;
        Sounds.Present(frame);
        FrameAdvanced?.Invoke(frame);
        QueueRedraw();
        if (tracePath is not null || detailsPath is not null) capture.Add(frame);
        if (match.Complete)
        {
            Sounds.StopAll();
            SetPhysicsProcess(false);
            if (tape is not null && match.NextFrame < tape.Frames.Count)
            {
                error = $"Input continues after the final battle frame {frame.Frame}.";
                GD.PushError(error);
                GetTree().Quit(1);
                return;
            }
            if (tape is null) SaveOutputs();
        }
        if (tape is not null && match.NextFrame == tape.Frames.Count)
        {
            GD.Print($"RENDER_FRAMES {renderFrames}");
            SetPhysicsProcess(false);
            GetTree().Quit(SaveOutputs() ? 0 : 1);
        }
    }

    public override void _UnhandledKeyInput(InputEvent inputEvent)
    {
        if (canSwitchPractice && inputEvent is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F2 })
        {
            GetViewport().SetInputAsHandled();
            GetTree().ChangeSceneToFile(HitConfirmPractice ? "res://WalkingMatch.tscn" : "res://HitConfirmPractice.tscn");
        }
    }

    private bool SaveOutputs()
    {
        if (outputsSaved || error is not null) return error is null;
        outputsSaved = true;
        try
        {
            if (recordingPath is not null && recordedInputs.Count > 0)
                DiagnosticReplay.Write(recordingPath, definition, seed, recordedInputs, tape?.PreMatchTime ?? 0);
            if (tracePath is not null && capture.Count > 0) CombatTrace.Write(tracePath, seed, capture);
            if (detailsPath is not null && capture.Count > 0) CombatTrace.WriteDetails(detailsPath, capture);
            return true;
        }
        catch (Exception failure)
        {
            error = failure.Message;
            GD.PushError(error);
            return false;
        }
    }

    private static void SetTapeActions(int slot, InputBits previous, InputBits next)
    {
        foreach (var bit in Enum.GetValues<InputBits>())
        {
            if (((previous ^ next) & bit) == 0) continue;
            using var action = new StringName(GodotInputSource.ActionName(slot, bit));
            if ((next & bit) != 0) Input.ActionPress(action);
            else Input.ActionRelease(action);
        }
    }

    public override void _Process(double delta)
    {
        renderFrames++;
        if (startupAudio is null) return;
        // Drain the scene load's physics work and observe a mix after the sound player was attached.
        if (!processedStartupFrame)
        {
            processedStartupFrame = true;
            return;
        }
        if (startupAudio.GetFramesAvailable() == 0)
        {
            if (Time.GetTicksMsec() - startupAudioStartedAt < StartupAudioTimeoutMilliseconds) return;
            GD.PushWarning($"No startup audio frames arrived from {AudioServer.GetDriverName()}. Starting the match.");
        }
        RemoveStartupAudio();
        SetPhysicsProcess(true);
    }

    private void RemoveStartupAudio()
    {
        if (startupAudio is null) return;
        for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
        {
            if (AudioServer.GetBusEffect(0, i) != startupAudio) continue;
            AudioServer.RemoveBusEffect(0, i);
            break;
        }
        startupAudio.Dispose();
        startupAudio = null;
    }

    public override void _ExitTree()
    {
        RemoveStartupAudio();
        SaveOutputs();
        if (!playingReplay && tape is not null)
        {
            SetTapeActions(1, lastP1, InputBits.None);
            SetTapeActions(2, lastP2, InputBits.None);
        }
        sampleContent?.Dispose();
    }

    public override void _Draw()
    {
        var size = GetViewportRect().Size;
        var ink = new Color("d8e6ef");
        var dim = new Color("8095a5");
        if (error is not null)
        {
            Text(new(24, 50), error, 17, ink);
            return;
        }
        if (CurrentFrame is not { } frame) return;
        var stage = match.Stage;
        float scale = Math.Min((size.X - 64) / (frame.ViewRight - frame.ViewLeft), (size.Y - 156) / stage.Height);
        float cameraX = (frame.ViewLeft + frame.ViewRight) / 2;
        var origin = new Vector2(size.X / 2 - cameraX * scale, 88 + stage.GroundLine * scale);
        var grid = new Color("223342");
        for (float x = MathF.Ceiling(frame.ViewLeft / 20) * 20; x <= frame.ViewRight; x += 20)
        {
            float screenX = origin.X + x * scale;
            DrawLine(new(screenX, 88), new(screenX, origin.Y), grid);
        }
        float groundLeft = origin.X + frame.ViewLeft * scale, groundRight = origin.X + frame.ViewRight * scale;
        DrawLine(new(groundLeft, origin.Y), new(groundRight, origin.Y), dim, 2);
        DrawLimit(frame.Player1.ScreenLeft * frame.Player1.StageScale, origin, scale, false);
        DrawLimit(frame.Player1.ScreenRight * frame.Player1.StageScale, origin, scale, true);
        bool firstOnLeft = frame.Player1.Position.X * frame.Player1.StageScale <= frame.Player2.Position.X * frame.Player2.StageScale;
        DrawFighter(frame.Player1, origin, scale, new Color("5cd2c3"), firstOnLeft);
        DrawFighter(frame.Player2, origin, scale, new Color("ff9773"), !firstOnLeft);
        Text(new(28, 40), HitConfirmPractice ? "Hit-confirm practice" : "Movement", 27, ink);
        if (canSwitchPractice)
            Text(new(32, 98), HitConfirmPractice ? "F2  Movement" : "F2  Hit-confirm practice", 16, ink);
        Text(new(30, 68), $"FRAME {frame.Frame:D5}     TICK {frame.Tick:D5}     TIME {frame.Time}", 15, dim);
        Text(new(size.X - 347, 42), "SIZE", 15, new Color("e8c76c"));
        Text(new(size.X - 280, 42), "HURT", 15, new Color("80b5e0"));
        Text(new(size.X - 208, 42), "ATTACK", 15, new Color("f67477"));
        Text(new(size.X - 115, 42), "•  FOOT", 15, Colors.White);
        string forward1 = frame.Player1.Facing > 0 ? "D" : "A";
        string forward2 = frame.Player2.Facing > 0 ? "→" : "←";
        string p1Keys = HitConfirmPractice ? $"F normal    S, S+{forward1}, {forward1}+R special" : $"{forward1} forward    W jump";
        string p2Keys = HitConfirmPractice ? $"J normal    ↓, ↓+{forward2}, {forward2}+U special" : $"{forward2} forward    ↑ jump";
        Text(new(30, size.Y - 33), $"P1   {p1Keys}", 18, new Color("5cd2c3"));
        Text(new(size.X - (HitConfirmPractice ? 388 : 244), size.Y - 33), $"P2   {p2Keys}", 18, new Color("ff9773"));
    }

    private void DrawLimit(float x, Vector2 origin, float scale, bool right)
    {
        float pixel = origin.X + x * scale;
        var color = new Color("717787");
        DrawDashedLine(new(pixel, 88), new(pixel, origin.Y + 8), color, 1, 7);
        Text(new(pixel - (right ? 63 : 0), origin.Y + 29), $"{(right ? "R" : "L")}  {x:0.##}", 14, color);
    }

    private void DrawFighter(FighterFrame fighter, Vector2 origin, float scale, Color color, bool labelLeft)
    {
        float units = scale * fighter.StageScale;
        var feet = origin + new Vector2(fighter.Position.X, fighter.Position.Y) * units;
        float h = 29 * units;
        DrawRect(new Rect2(feet - new Vector2(8 * units, h), new Vector2(16 * units, h)), color.Darkened(.42f));
        DrawCircle(feet - new Vector2(0, h + 6 * units), 5 * units, color);
        DrawLine(feet - new Vector2(0, h * .72f), feet + new Vector2(fighter.Facing * 13 * units, -h * .72f), color, 3);
        var size = new CombatBoxTransform(0, 0, 1, 1, fighter.Facing).ToWorld(fighter.SizeBox);
        DrawBox(size, feet, units, new Color("e8c76c"));
        if (fighter.Presented?.Element is { } element)
        {
            float gameToPixels = units / fighter.LocalScale;
            foreach (var box in element.HurtBoxes)
                DrawBox(fighter.CollisionTransform.ToWorld(box), origin, gameToPixels, new Color("80b5e0"));
            foreach (var box in element.AttackBoxes)
                DrawBox(fighter.CollisionTransform.ToWorld(box), origin, gameToPixels, new Color("f67477"));
        }
        DrawCircle(feet, 3, Colors.White);
        string label = HitConfirmPractice ? $"P{fighter.Slot}   HP {fighter.Life}   State {fighter.State}" :
            $"P{fighter.Slot}  ({fighter.Position.X:0.##}, {fighter.Position.Y:0.##})";
        float labelWidth = ThemeDB.FallbackFont.GetStringSize(label, fontSize: 15).X;
        float labelX = labelLeft ? feet.X - 20 - labelWidth : feet.X + 20;
        labelX = Math.Clamp(labelX, 8, Math.Max(8, GetViewportRect().Size.X - labelWidth - 8));
        Text(new(labelX, feet.Y - h - 16 * units), label, 15, color);
    }

    private void DrawBox(AirBox box, Vector2 origin, float scale, Color color)
    {
        var from = origin + new Vector2(box.Left, box.Top) * scale;
        var to = origin + new Vector2(box.Right, box.Bottom) * scale;
        DrawRect(new Rect2(from, to - from).Abs(), color, false, 1.5f);
    }

    private void Text(Vector2 at, string content, int size, Color color)
        => DrawString(ThemeDB.FallbackFont, at, content, HorizontalAlignment.Left, -1, size, color);
}
