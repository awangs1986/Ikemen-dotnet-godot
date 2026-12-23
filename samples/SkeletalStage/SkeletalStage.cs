using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;
using Ikemen.Samples;
using Ikemen.Skeletal3D;

public partial class SkeletalStage : Node2D
{
    private const string DefaultFighter = "chars/reference-walker/reference-walker.def";
    private readonly Dictionary<(int Slot, int Action), SpriteFrames> spriteActions = new();
    private readonly Sprite2D[] sprites = [new(), new()];
    private readonly Node2D battleLayer = new(), overlay = new();
    private readonly List<CombatFrame> captured = new();
    private FightingMatch match = null!;
    private GodotInputSource input = null!;
    private ReferenceMatchContent? embedded;
    private CombatInputTape? tape;
    private string root = "", config = "", p1 = "", p2 = "";
    private string? tracePath;
    private int modelSlot;
    private bool paused;

    public CombatFrame? CurrentFrame { get; private set; }
    public SkeletalFighterPresenter? Model { get; private set; }

    public override void _Ready()
    {
        AddChild(battleLayer);
        foreach (var sprite in sprites) battleLayer.AddChild(sprite);
        AddChild(overlay);
        overlay.Draw += DrawOverlay;
        try
        {
            var args = ParseOptions(OS.GetCmdlineUserArgs());
            root = args.GetValueOrDefault("--root") ?? (embedded = new(typeof(SkeletalStage).Assembly)).Root;
            config = args.GetValueOrDefault("--config", "reference/config.ini");
            p1 = args.GetValueOrDefault("--p1", DefaultFighter);
            p2 = args.GetValueOrDefault("--p2", DefaultFighter);
            var definition = MatchDefinition.Load(root, p1, p2,
                args.GetValueOrDefault("--stage", "stages/reference-flat.def"),
                args.GetValueOrDefault("--fight", "reference/fight.def"), config);
            if (args.TryGetValue("--input", out var inputPath)) tape = CombatInputTape.Read(inputPath);
            tracePath = args.GetValueOrDefault("--trace");
            if (tracePath is not null && tape is null) throw new ArgumentException("--trace requires --input");
            match = definition.Start(tape?.Seed ?? 1729, 0, 0, null, tape?.PreMatchTime ?? 0);
            DefaultInputBindings.Register();
            input = new GodotInputSource();
            SetModelSlot(int.Parse(args.GetValueOrDefault("--model-slot", "1")));
            LayoutStage();
            GetViewport().SizeChanged += LayoutStage;
        }
        catch (Exception error)
        {
            SetPhysicsProcess(false);
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] values)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < values.Length; i += 2)
            if (i + 1 == values.Length || values[i] is not ("--root" or "--config" or "--p1" or "--p2"
                or "--stage" or "--fight" or "--input" or "--trace" or "--model-slot")
                || !options.TryAdd(values[i], values[i + 1]))
                throw new ArgumentException($"Invalid stage option {values[i]}");
        return options;
    }

    private void LayoutStage()
    {
        var size = GetViewportRect().Size;
        float scale = Math.Min(size.X / (match.Stage.Width * 0.75f), size.Y / (match.Stage.Height * 0.60f));
        battleLayer.Scale = Vector2.One * scale;
        battleLayer.Position = new Vector2(size.X / 2, size.Y * 0.78f);
        QueueRedraw();
        overlay.QueueRedraw();
    }

    public void SetModelSlot(int slot)
    {
        if (slot < 0 || slot > 2) throw new ArgumentOutOfRangeException(nameof(slot));
        modelSlot = slot;
        if (slot == 0 && Model is not null)
        {
            Model.Image.Free();
            Model = null;
        }
        else if (slot != 0 && Model is null)
            Model = new SkeletalFighterPresenter(battleLayer, RobotSkin.Load());
        if (CurrentFrame is { } frame) Present(frame);
    }

    public CombatFrame Step(TwoPlayerInputFrame pair)
    {
        var frame = match.Step(pair);
        Present(frame);
        return frame;
    }

    public void Present(CombatFrame frame)
    {
        CurrentFrame = frame;
        DrawPlayer(frame.Player1);
        DrawPlayer(frame.Player2);
        overlay.QueueRedraw();
    }

    private void DrawPlayer(FighterFrame player)
    {
        var sprite = sprites[player.Slot - 1];
        sprite.Visible = player.Slot != modelSlot && player.Presented?.Element is not null;
        if (player.Slot == modelSlot)
        {
            Model!.Present(player);
            return;
        }
        if (!sprite.Visible) return;
        var key = (player.Slot, player.Action);
        if (!spriteActions.TryGetValue(key, out var action))
        {
            var imported = new SpriteActionImporter().Reload(root, player.Slot == 1 ? p1 : p2, config, player.Action, 1);
            spriteActions.Add(key, action = imported.Frames);
        }
        SpriteActionImporter.Present(sprite, action, player.Presented!.Value.ElementIndex,
            new Vector2(player.Position.X, player.Position.Y) * player.StageScale, player.Facing, player.StageScale);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!paused) Advance();
    }

    private void Advance()
    {
        if (match.Complete) return;
        try
        {
            var pair = tape is null ? input.Sample(match.NextFrame) : tape.Frames[(int)match.NextFrame];
            var frame = Step(pair);
            if (tracePath is not null) captured.Add(frame);
            if (match.Complete)
            {
                SetPhysicsProcess(false);
                if (tape is not null && match.NextFrame < tape.Frames.Count)
                    throw new ArgumentException($"Input continues after the final battle frame {frame.Frame}.");
            }
            if (tape is not null && match.NextFrame == tape.Frames.Count)
            {
                if (tracePath is not null) CombatTrace.Write(tracePath, tape.Seed, captured);
                SetPhysicsProcess(false);
                GetTree().Quit();
            }
        }
        catch (Exception error)
        {
            SetPhysicsProcess(false);
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || match is null || tape is not null) return;
        switch (key.Keycode)
        {
            case Key.F2: SetModelSlot((modelSlot + 1) % 3); break;
            case Key.P: paused = !paused; break;
            case Key.Period when paused: Advance(); break;
            default: return;
        }
        overlay.QueueRedraw();
        GetViewport().SetInputAsHandled();
    }

    public override void _ExitTree()
    {
        if (match is not null) GetViewport().SizeChanged -= LayoutStage;
        overlay.Draw -= DrawOverlay;
        embedded?.Dispose();
    }

    public override void _Draw()
    {
        var size = GetViewportRect().Size;
        float ground = battleLayer.Position.Y, unit = battleLayer.Scale.X;
        DrawRect(new Rect2(Vector2.Zero, size), new Color("19252d"));
        DrawRect(new Rect2(0, 69, size.X, Math.Max(0, ground - 69)), new Color("24343b"));
        // Grid divisions are 20 combat-stage units, with the thick centerline at x=0.
        if (unit > 0)
        {
            for (int offset = 0; offset <= size.X / (2 * unit) + 20; offset += 20)
            {
                float x = size.X / 2 + offset * unit;
                DrawLine(new(x, 69), new(x, ground), new Color("34454a"), offset == 0 ? 2 : 1);
                DrawLine(new(size.X - x, 69), new(size.X - x, ground), new Color("34454a"));
            }
            for (float y = ground - 20 * unit; y > 69; y -= 20 * unit)
                DrawLine(new(0, y), new(size.X, y), new Color("314147"));
        }
        DrawRect(new Rect2(0, ground, size.X, Math.Max(0, size.Y - ground)), new Color("233337"));
        DrawLine(new(0, ground), new(size.X, ground), new Color("bfbd9a"), 2);
    }

    private void DrawOverlay()
    {
        if (CurrentFrame is not { } frame) return;
        var size = GetViewportRect().Size;
        var ink = new Color("e8e6d4");
        var dim = new Color("a5b9bd");
        void Text(Vector2 at, string text, int height, Color color) =>
            overlay.DrawString(ThemeDB.FallbackFont, at, text, HorizontalAlignment.Left, -1, height, color);
        Text(new(23, 29), "侧视骨骼预览", 23, ink);
        Text(new(24, 54), $"战斗帧 {frame.Frame}   ·   逻辑 tick {frame.Tick}   ·   1 舞台单位 = {battleLayer.Scale.X:0.##} px", 14, dim);
        string mode = modelSlot == 0 ? "双精灵" : $"P{modelSlot} 模型";
        Text(new(size.X - 232, 37), $"{mode}   /   {(paused ? "已暂停" : "运行中")}", 18, ink);
        foreach (var fighter in new[] { frame.Player1, frame.Player2 })
        {
            var foot = battleLayer.ToGlobal(new Vector2(fighter.Position.X, fighter.Position.Y) * fighter.StageScale);
            var color = fighter.Slot == modelSlot ? new Color("ffc56c") : new Color("8adad5");
            overlay.DrawLine(foot + new Vector2(-7, 0), foot + new Vector2(7, 0), color, 1);
            overlay.DrawLine(foot + new Vector2(0, -4), foot + new Vector2(0, 5), color, 1);
            Text(foot + new Vector2(-16, 23), $"P{fighter.Slot}", 15, color);
        }
        var active = modelSlot == 2 ? frame.Player2 : frame.Player1;
        var sample = active.Presented;
        Text(new(23, size.Y - 47), $"动作 {active.Action}   ·   AIR 元素 {(sample?.ElementIndex ?? -1) + 1}   ·   元素内 {sample?.ElementTime ?? 0} tick"
            + (Model is null ? "" : $"   ·   {Model.Clip} {Model.ClipSeconds:0.000} s"), 17, ink);
        Text(new(23, size.Y - 19), "P1  A / D，W 跳     P2  ← / →，↑ 跳     F2  切换模型绑定     P  暂停     .  单帧", 15, dim);
    }
}
