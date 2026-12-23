using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Authoring;
using Ikemen.Core.Combat;
using Ikemen.Samples;

public partial class MoveWorkshop : Node
{
    [Export] public FighterMovesResource? Player1Moves { get; set; }
    [Export] public FighterMovesResource? Player2Moves { get; set; }

    private string gameRoot = "";
    private MatchSetup template = null!;
    private ReferenceMatchContent? embedded;
    private AuthoredMatchContent? compiled;
    private Label message = null!;
    public WalkingMatch? ActiveMatch { get; private set; }
    public string ValidationMessage { get; private set; } = "";

    public override void _Ready()
    {
        message = GetNode<Label>("Notice/ValidationMessage");
        var options = WalkingMatch.ReadOptions(OS.GetCmdlineUserArgs());
        gameRoot = options.GetValueOrDefault("--root") ?? (embedded = new(typeof(MoveWorkshop).Assembly)).Root;
        const string fighter = "chars/hit-confirm/fighter.def";
        template = new(options.GetValueOrDefault("--p1", fighter), options.GetValueOrDefault("--p2", fighter),
            options.GetValueOrDefault("--stage", "stages/hit-confirm.def"), options.GetValueOrDefault("--fight", "reference/fight.def"),
            options.GetValueOrDefault("--config", "reference/config.ini"),
            options.TryGetValue("--round-ticks", out string? value) ? int.Parse(value) : null);
        if (!ReloadMoves(false) && options.Count != 0) GetTree().Quit(1);
    }

    public bool ReloadMoves(bool readSavedResources)
    {
        AuthoredMatchContent? next = null;
        try
        {
            FighterMovesResource? Source(FighterMovesResource? current) =>
                readSavedResources && current is not null && !string.IsNullOrEmpty(current.ResourcePath)
                    ? ResourceLoader.Load(current.ResourcePath, "", ResourceLoader.CacheMode.IgnoreDeep) as FighterMovesResource
                      ?? throw new FormatException($"Cannot reload {current.ResourcePath}.")
                    : current;
            var p1 = Source(Player1Moves);
            var p2 = Source(Player2Moves);
            next = new AuthoredMatchContent(gameRoot, template, p1, p2);
            var child = GD.Load<PackedScene>("res://HitConfirmPractice.tscn").Instantiate<WalkingMatch>();
            child.ContentRoot = next.Root;
            child.PreparedMatch = next.Definition;
            if (ActiveMatch is not null)
            {
                RemoveChild(ActiveMatch);
                ActiveMatch.QueueFree();
            }
            compiled?.Dispose();
            ActiveMatch = child;
            compiled = next;
            next = null;
            AddChild(child);
            ValidationMessage = "";
            message.Text = "F4  Reload moves";
            GD.Print($"AUTHORED_FIGHTERS {(p1 is null ? 0 : 1) + (p2 is null ? 0 : 1)}");
            return true;
        }
        catch (Exception error)
        {
            next?.Dispose();
            ValidationMessage = error.Message;
            message.Text = error.Message;
            GD.PrintErr(error.Message);
            return false;
        }
    }

    public override void _UnhandledKeyInput(InputEvent inputEvent)
    {
        if (inputEvent is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F4 })
        {
            ReloadMoves(true);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _ExitTree()
    {
        compiled?.Dispose();
        embedded?.Dispose();
    }
}
