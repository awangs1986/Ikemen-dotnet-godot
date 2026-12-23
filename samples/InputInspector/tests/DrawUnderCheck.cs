using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;
using Ikemen.Samples;

/// <summary>Checks the actual two stage subtrees and sprite queue, not rendered pixels.</summary>
public partial class DrawUnderCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var plan = DesktopStartup.Load(OS.GetCmdlineUserArgs()[0],
                ["-p1", "kfm_zss", "-p2", "kfm_zss", "-s", "stages/kfm.def", "-nojoy", "-nosound"], persist: false);
            var definition = QuickVersusMatch.Load(plan).Definition;
            Check(plan, definition, authored: false);
            Check(plan, definition, authored: true);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private void Check(DesktopStartupPlan plan, MatchDefinition definition, bool authored)
    {
        var host = new Node();
        AddChild(host);
        var match = definition.StartLive(783);
        using var view = new SpriteDuelPresentation(host, plan.ContentRoot, definition, match,
            displayHud: false, stageStartup: authored ? plan : null);
        var canvas = host.GetChild<Control>(0).GetChild<Node2D>(0);
        var stage = canvas.GetChild<CanvasItem>(0);
        var actors = canvas.GetChild<Node2D>(1);
        var p1 = actors.GetNode<Sprite2D>("Fighter1");
        var p2 = actors.GetNode<Sprite2D>("Fighter2");
        CanvasItem bg = authored ? stage.GetNode<Control>("StageBackground") : stage;
        var hudMarker = new ColorRect { ZAsRelative = false, ZIndex = GodotFightDrawOrder.ScriptText(-1) - 1 };
        canvas.GetChild<Node2D>(2).AddChild(hudMarker);
        CombatFrame frame;
        int tries = 0;
        do
        {
            if (++tries > 180) throw new InvalidOperationException("No pair of visible KFM sprites.");
            frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            view.PresentRollbackWorld(frame);
        } while (!p1.Visible || !p2.Visible || p1.Texture is null || p2.Texture is null);

        // Reuse an actual pose. Deliberately reverse helper insertion order vs draw order.
        FighterFrame first = frame.Player1 with { RunOrder = 1, SpriteLayer = 0, SpritePriority = 3, DepthProjection = null };
        FighterFrame second = frame.Player2 with { RunOrder = 2, SpriteLayer = 0, SpritePriority = 3, DepthProjection = null };
        void Show(FighterFrame one, FighterFrame two, bool underHelpers = false) =>
            view.PresentRollbackWorld(frame with
            {
                Player1 = one, Player2 = two,
                Helpers = [new(101, 0, 7, first with { RunOrder = 3, DrawUnder = underHelpers }),
                           new(102, 0, 8, first with { RunOrder = 4, DrawUnder = underHelpers })]
            });
        Show(first, second);
        var helpers = actors.GetChildren().OfType<Sprite2D>().Where(n => n != p1 && n != p2).ToArray();
        Require(helpers.Length == 2 && helpers.All(n => n.Visible && n.Texture is not null), "Missing helper bodies");
        var older = helpers[0];
        var newer = helpers[1];
        CheckOrdinary();

        // Same parent and depth as late video/model surfaces. They must remain before even
        // the lowest priority under sprite. No codecs or frame capture are required here.
        var lateVideo = new TextureRect { Texture = p1.Texture };
        var lateModel = new Sprite2D { Texture = p2.Texture };
        bg.AddChild(lateVideo);
        bg.AddChild(lateModel);
        var low = first with { DrawUnder = true, DepthProjection = new(0, 0, 1, -701) };
        var under = second with { DrawUnder = true };
        Show(low, under, true);
        Require(!canvas.YSortEnabled && !actors.YSortEnabled && stage.GetIndex() == 0 && actors.GetIndex() == 1 &&
            stage.GetParent() == actors.GetParent() && stage.IsAncestorOf(lateVideo) && stage.IsAncestorOf(lateModel) &&
            Z(lateVideo) == Z(p1) && Z(lateModel) == Z(p1) && Z(p1) == GodotFightDrawOrder.StageBackground &&
            Z(newer) == Z(p1) && Z(older) == Z(p1) && Z(p2) == Z(p1) && Z(p1) < Z(hudMarker),
            "The under pass must follow the whole stage subtree and precede HUD -1");
        Require(p1.GetIndex() < newer.GetIndex() && newer.GetIndex() < older.GetIndex() &&
            older.GetIndex() < p2.GetIndex(), "Under priority and reverse run order");
        Show(first with { DrawUnder = true, SpritePriority = 700 }, under with { SpritePriority = 701 });
        Require(p1.GetIndex() < p2.GetIndex(), "Distinct under priorities outside the ordinary Z band");
        Show(first, second);
        CheckOrdinary();

        var history = new AfterImageFrame(0, 0, 1, default, 1, 1, 0, -10,
            new(default, new(256, 256, 256), 1, 0, false), new(AfterImageBlendKind.Opaque, 255, 0), 0)
            { DrawUnder = true };
        Show(first with { AfterImages = [history] }, under);
        var ghost = actors.GetChildren().OfType<Node2D>().Single(node =>
            node is not Sprite2D && node.Visible && Z(node) == Z(p2));
        Require(ghost.GetIndex() < p2.GetIndex() && Z(p2) < Z(hudMarker) && Z(hudMarker) < Z(p1),
            "The recorded under pose must not follow the current normal body");
        Show(first with { DrawUnder = true, AfterImages = [history with { DrawUnder = false }] }, second);
        Require(Z(ghost) == GodotFightDrawOrder.Sprite(0, -10) && Z(ghost) > Z(p1), "Normal trail stayed under");
        Show(first with { DrawUnder = true, SpriteLayer = -1 }, second with { DrawUnder = true, SpriteLayer = 1 });
        Require(Z(p1) == GodotFightDrawOrder.Sprite(-1, 3) && Z(p2) == GodotFightDrawOrder.Sprite(1, 3),
            "DrawUnder must not remap an outer layer");
        Show(first, second);
        CheckOrdinary();
        GD.Print($"PASS DrawUnder authored={authored} stage subtree, full priority, ties, trails and restore");

        void CheckOrdinary() => Require(Z(p1) == GodotFightDrawOrder.Sprite(0, 3) && Z(p1) == Z(p2) &&
            Z(older) == Z(p1) && Z(newer) == Z(p1) && p2.GetIndex() < p1.GetIndex() &&
            p1.GetIndex() < older.GetIndex() && older.GetIndex() < newer.GetIndex(), "Ordinary actor order changed");
    }

    private static int Z(CanvasItem item) =>
        item.ZIndex + (item.ZAsRelative && item.GetParent() is CanvasItem parent ? Z(parent) : 0);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
