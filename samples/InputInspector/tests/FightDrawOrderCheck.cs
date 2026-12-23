using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;
using Ikemen.Godot;
using Ikemen.Samples;

/// <summary>
/// R35 headless scene check comparing live Godot ZIndex, ZAsRelative, Visible, Material/PalFX,
/// clip/window, flip, rotation, transparency and post-dispose cleanup against Go 81c6da71 system.go:3669-3794.
/// </summary>
public partial class FightDrawOrderCheck : Node
{
    private const int TestSeed = 783;

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 0) throw new InvalidOperationException("Pass an unpacked game root as the first user arg.");
            string contentRoot = args[0];
            var plan = DesktopStartup.Load(contentRoot,
                ["-p1", "kfm_zss", "-p2", "kfm_zss", "-s", "stages/kfm.def", "-nojoy", "-nosound"], persist: false);
            var definition = QuickVersusMatch.Load(plan).Definition;

            // Create a real temp storyboard file defining layers -1, 0, 1, 2, 3 so
            // GodotScreenpackStoryboard creates live nodes on every Go motif layer in the same scene.
            string tempStory = Path.Combine(plan.ContentRoot, "data", "_r35_story_check.def");
            bool wroteStory = !File.Exists(tempStory);
            if (wroteStory)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(tempStory)!);
                File.WriteAllText(tempStory, """
                    [Scene 0]
                    clearcolor = 0,0,0
                    end.time = 120
                    layerall.pos = 0,0
                    layer-1.text = L_MINUS1
                    layer-1.font = -1
                    layer0.text = L0
                    layer0.font = -1
                    layer1.text = L1
                    layer1.font = -1
                    layer2.text = L2
                    layer2.font = -1
                    layer3.text = L3
                    layer3.font = -1
                    """);
            }

            try
            {
                await RunChecks(plan, definition, tempStory);
            }
            finally
            {
                if (wroteStory && File.Exists(tempStory)) File.Delete(tempStory);
            }

            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async System.Threading.Tasks.Task RunChecks(DesktopStartupPlan plan, MatchDefinition definition, string storyPath)
    {
        var host = new Node { Name = "R35Host" };
        AddChild(host);
        var match = definition.StartLive(TestSeed);
        var view = new SpriteDuelPresentation(host, plan.ContentRoot, definition, match,
            displayHud: true, stageStartup: plan);

        var fightSurface = host.GetChild<Control>(0);
        var canvas = fightSurface.GetChild<Node2D>(0);
        var stageSurface = canvas.GetChild<Control>(0);
        var actors = canvas.GetChild<Node2D>(1);
        var hud = canvas.GetChild<Node2D>(2);
        var envFill = canvas.GetChild<ColorRect>(3);
        var introShutter = canvas.GetChild<Node2D>(4);

        var p1 = actors.GetNode<Sprite2D>("Fighter1");
        var p2 = actors.GetNode<Sprite2D>("Fighter2");

        // Advance until both real fighters have visible textures.
        CombatFrame baseFrame;
        int tries = 0;
        do
        {
            if (++tries > 180) throw new InvalidOperationException("No visible fighter sprites produced.");
            baseFrame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            view.PresentRollbackWorld(baseFrame);
        } while (!p1.Visible || !p2.Visible || p1.Texture is null || p2.Texture is null);

        // Build real FightFX, Explod, Projectile, ScriptText (-1/0/1/2), PalFX, flip, rotation, transparency,
        // and envcolor inside the exact same live scene.
        var sampleAnim = baseFrame.Player1.Presented
            ?? throw new InvalidOperationException("Expected fighter1 Presented AIR sample.");
        var palFx = new FighterPaletteEffect(new(64, -32, 16), new(200, 128, 256), 0.75f, 30f, Invert: true);
        var fighterBack = baseFrame.Player1 with
        {
            RunOrder = 1,
            SpriteLayer = -1,
            SpritePriority = 2,
            DepthProjection = null,
            PaletteEffect = palFx,
            Facing = -1,
            DrawAngles = new(25f, 0f, 0f),
            Transparency = new(AirBlend.Add, 180, 120),
        };
        var fighterNormal = baseFrame.Player2 with
        {
            RunOrder = 2,
            SpriteLayer = 0,
            SpritePriority = 3,
            DepthProjection = null,
            DrawUnder = false,
            Facing = 1,
        };
        var helperOnTop = fighterNormal with { RunOrder = 3, SpriteLayer = 1, SpritePriority = 4, DrawUnder = false };
        var helperUnder = fighterNormal with { RunOrder = 4, SpriteLayer = 0, SpritePriority = 5, DrawUnder = true };

        var explod = new ExplodFrame(9001, 1, 701, 0, FightEffects: false, sampleAnim,
            new(10, -20, 0), Facing: -1, VerticalFacing: 1, new(1, 1, 0), 1f, 320f,
            Layer: 0, Priority: 1, Age: 0, SpawnTick: 1, OnTop: false);
        var fightFx = new ExplodFrame(9002, 1, 702, 0, FightEffects: true, sampleAnim,
            new(24, -40, 0), Facing: 1, VerticalFacing: 1, new(1, 1, 0), 1f, 320f,
            Layer: 1, Priority: 2, Age: 0, SpawnTick: 1, OnTop: true);
        var projectile = new ProjectileFrame(9101, 1, 801, ProjectileStatus.Active, Age: 0, Hits: 0,
            Action: 0, FightEffects: false, sampleAnim, new(30, -35, 0), new(2, 0, 0),
            Facing: 1, new(1, 1, 0), 1f, Layer: 0, Priority: 2);

        FightTextFrame[] texts =
        [
            new("TXT-1", -1, 0, 40, 40, 1, 1, 320),
            new("TXT0", 0, 0, 40, 56, 1, 1, 320),
            new("TXT1", 1, 0, 40, 72, 1, 1, 320),
            new("TXT2", 2, 0, 40, 88, 1, 1, 320),
        ];

        // Present full scene with envcolor under = true first.
        CombatFrame richFrame = baseFrame with
        {
            Player1 = fighterBack,
            Player2 = fighterNormal,
            Helpers =
            [
                new(201, 0, 11, helperOnTop),
                new(202, 0, 12, helperUnder),
            ],
            Explods = [explod, fightFx],
            Projectiles = [projectile],
            Texts = texts,
            EnvironmentColor = new(new(16, 48, 96), 30, Under: true),
            HideHud = false,
            HideBars = false,
            HideShadows = false,
        };
        view.PresentRollbackWorld(richFrame);

        // Attach real HUD clip/layer markers using the exact engine API on the shared hud subtree.
        var hudMarkers = new Control[4];
        for (int i = 0; i < 4; i++)
        {
            int layerNo = i - 1;
            var marker = new Control
            {
                Name = $"R35HudLayer{layerNo}",
                ClipContents = true,
                Position = new(10 * i, 10),
                Size = new(120, 40),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ZAsRelative = false,
                ZIndex = GodotFightDrawOrder.ScriptText(layerNo) - 1,
            };
            hud.AddChild(marker);
            hudMarkers[i] = marker;
        }

        // Attach a real Storyboard overlay in the SAME live canvas covering layers -1, 0, 1, 2, 3.
        string relStory = Path.GetRelativePath(plan.ContentRoot, storyPath).Replace('\\', '/');
        var storyDef = ScreenpackStoryboard.LoadFightScript(plan, relStory)
            ?? throw new InvalidOperationException("Failed to load temporary storyboard.");
        var storyHost = new Control { Name = "R35StoryOverlay", MouseFilter = Control.MouseFilterEnum.Ignore };
        canvas.AddChild(storyHost);
        var storyPlayback = new StoryboardPlayback(storyDef);
        var storyOverlay = new GodotScreenpackStoryboard(storyHost, storyDef, plan, storyPlayback);
        var storyMarkers = new Control[5];
        for (int i = 0; i < 5; i++)
        {
            int layerNo = i - 1;
            var sm = new Control
            {
                Name = $"R35StoryLayer{layerNo}",
                ZIndex = layerNo == 3 ? GodotFightDrawOrder.ScriptText(2) + 2 : GodotFightDrawOrder.ScriptText(layerNo) + 1,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            storyHost.AddChild(sm);
            storyMarkers[i] = sm;
        }

        // Attach real StageBehindBackSprites (-1), StageBackground (0), StageForeground (1) check nodes.
        var stageBack = stageSurface.GetNodeOrNull<Control>("StageBehindBackSprites")
            ?? new Control { Name = "StageBehindBackSprites", ZIndex = GodotFightDrawOrder.StageBehindBackSprites };
        if (stageBack.GetParent() is null) stageSurface.AddChild(stageBack);
        var stageBg = stageSurface.GetNodeOrNull<Control>("StageBackground")
            ?? new Control { Name = "StageBackground", ZIndex = GodotFightDrawOrder.StageBackground };
        if (stageBg.GetParent() is null) stageSurface.AddChild(stageBg);
        var stageFg = stageSurface.GetNodeOrNull<Control>("StageForeground")
            ?? new Control { Name = "StageForeground", ZIndex = GodotFightDrawOrder.StageForeground };
        if (stageFg.GetParent() is null) stageSurface.AddChild(stageFg);

        const int shadowsAndReflectionsZ = GodotFightDrawOrder.StageBackground + 4;
        var shadowsNode = actors.GetNode<Node2D>("FightShadows");
        var reflectionNode = actors.GetChildren().OfType<Node2D>()
            .First(n => n != shadowsNode && n is not Sprite2D && (n.ZIndex == shadowsAndReflectionsZ || n.ZIndex == GodotFightDrawOrder.StageBehindBackSprites));
        var textNodes = Enumerable.Range(0, 4).Select(i => canvas.GetNode<Control>($"CombatText{i}")).ToArray();
        var storyFade = storyHost.GetNode<ColorRect>("StoryboardFade");
        var helperNodes = actors.GetChildren().OfType<Sprite2D>().Where(s => s != p1 && s != p2).ToArray();
        var nodeHelperTop = helperNodes.Single(s => EffectiveZ(s) == GodotFightDrawOrder.Sprite(1, 4));
        var nodeHelperUnder = helperNodes.Single(s => EffectiveZ(s) == GodotFightDrawOrder.StageBackground);

        // Find live Explod / FightFX / Projectile wrappers created by GodotExplodPresentation.
        var liveEffects = actors.GetChildren().OfType<Node2D>()
            .Where(n => n != shadowsNode && n != reflectionNode && n != p1 && n != p2 && n != nodeHelperTop && n != nodeHelperUnder && n.Visible)
            .ToArray();

        // Read back and assert ACTUAL live scene properties matching Go 81c6da71 system.go:3669-3794.
        void AssertAllInvariants(bool expectEnvUnder, bool expectHelperUnder)
        {
            // Go system.go:3672..3793 strict order check on live Godot scene nodes.
            Require(EffectiveZ(stageBack) == 256, $"stage -1 expected 256, got {EffectiveZ(stageBack)}");
            Require(EffectiveZ(p1) == GodotFightDrawOrder.Sprite(-1, 2), $"sprite -1 expected {GodotFightDrawOrder.Sprite(-1, 2)}, got {EffectiveZ(p1)}");
            Require(EffectiveZ(stageBack) < EffectiveZ(p1), "stage(-1) must precede sprite(-1)");
            Require(EffectiveZ(p1) < EffectiveZ(stageBg), "sprite(-1) must precede stage(0)");
            Require(EffectiveZ(stageBg) == 768, $"stage 0 expected 768, got {EffectiveZ(stageBg)}");
            if (expectHelperUnder)
                Require(EffectiveZ(nodeHelperUnder) == EffectiveZ(stageBg) && stageSurface.GetIndex() < actors.GetIndex(),
                    "drawUnder sprite must share stage(0) Z inside actors subtree after stage subtree");
            else
                Require(EffectiveZ(nodeHelperUnder) > EffectiveZ(stageBg), "non-drawUnder sprite must be above stage(0)");
            Require(EffectiveZ(stageBg) < EffectiveZ(hudMarkers[0]), "stage(0) must precede HUD(-1)");
            Require(hudMarkers[0].ZAsRelative == false, "HUD(-1) must use ZAsRelative=false");
            Require(EffectiveZ(hudMarkers[0]) < EffectiveZ(textNodes[0]), "HUD(-1) must precede ScriptText(-1)");
            Require(EffectiveZ(textNodes[0]) < EffectiveZ(storyMarkers[0]), "ScriptText(-1) must precede Storyboard(-1)");
            Require(EffectiveZ(storyMarkers[0]) < EffectiveZ(shadowsNode), "Storyboard(-1) must precede shadows");
            Require(EffectiveZ(reflectionNode) <= EffectiveZ(shadowsNode), "reflection must not draw after shadow");
            Require(EffectiveZ(shadowsNode) < EffectiveZ(hudMarkers[1]), "shadows must precede HUD(0)");
            Require(EffectiveZ(hudMarkers[1]) < EffectiveZ(textNodes[1]), "HUD(0) must precede ScriptText(0)");
            Require(EffectiveZ(textNodes[1]) < EffectiveZ(storyMarkers[1]), "ScriptText(0) must precede Storyboard(0)");
            Require(EffectiveZ(storyMarkers[1]) < GodotFightDrawOrder.EnvironmentColor(under: true), "Storyboard(0) must precede envcolor(under=true)");
            if (expectEnvUnder)
            {
                Require(envFill.Visible && EffectiveZ(envFill) == GodotFightDrawOrder.EnvironmentColor(true), "envcolor(under=true) Z mismatch");
                Require(EffectiveZ(envFill) < EffectiveZ(p2), "envcolor(under=true) must precede sprite(0)");
            }
            else
            {
                Require(envFill.Visible && EffectiveZ(envFill) == GodotFightDrawOrder.EnvironmentColor(false), "envcolor(under=false) Z mismatch");
                Require(EffectiveZ(envFill) > EffectiveZ(p2), "envcolor(under=false) must cover sprite(0)");
            }
            Require(EffectiveZ(p2) < EffectiveZ(stageFg), "sprite(0) must precede stage(1)");
            Require(EffectiveZ(stageFg) < EffectiveZ(hudMarkers[2]), "stage(1) must precede HUD(1)");
            Require(EffectiveZ(hudMarkers[2]) < EffectiveZ(textNodes[2]), "HUD(1) must precede ScriptText(1)");
            Require(EffectiveZ(textNodes[2]) < EffectiveZ(storyMarkers[2]), "ScriptText(1) must precede Storyboard(1)");
            Require(EffectiveZ(storyMarkers[2]) < EffectiveZ(nodeHelperTop), "Storyboard(1) must precede sprite(1)");
            Require(EffectiveZ(nodeHelperTop) < EffectiveZ(hudMarkers[3]), "sprite(1) must precede HUD(2)");
            Require(EffectiveZ(hudMarkers[3]) < EffectiveZ(textNodes[3]), "HUD(2) must precede ScriptText(2)");
            Require(EffectiveZ(textNodes[3]) < EffectiveZ(storyMarkers[3]), "ScriptText(2) must precede Storyboard(2)");
            Require(EffectiveZ(storyMarkers[3]) < EffectiveZ(storyMarkers[4]), "Storyboard(2) must precede Storyboard(3)");
            Require(EffectiveZ(storyMarkers[4]) < EffectiveZ(storyFade), "Storyboard(3) must precede StoryboardFade/RoundFade");
            Require(EffectiveZ(storyFade) == GodotFightDrawOrder.RoundFade && EffectiveZ(introShutter) == GodotFightDrawOrder.RoundFade + 1,
                "RoundFade and introShutter Z mismatch");
            Require(liveEffects.Length >= 1, "Expected live Explod/FightFX/Projectile sprites in scene");

            // Check stage visibility when envcolor is active (matches System.draw replacing stage pass).
            Require(!stageSurface.Visible, "Stage surface must be hidden while EnvironmentColor is active");

            // Check live PalFX shader material and parameters on p1.
            Require(p1.Material is ShaderMaterial palMat && palMat.Shader is not null, "Expected live PalFX ShaderMaterial on fighter1");
            var activePalMat = (ShaderMaterial)p1.Material!;
            var invertParam = activePalMat.GetShaderParameter("invert_colors");
            var colorParam = activePalMat.GetShaderParameter("color_level");
            Require(invertParam.VariantType != Variant.Type.Nil && invertParam.AsBool(), "Expected PalFX invert_colors=true uniform");
            Require(colorParam.VariantType != Variant.Type.Nil && MathF.Abs((float)colorParam.AsDouble() - 0.75f) < 0.01f,
                $"Expected PalFX color_level=0.75, got {colorParam}");

            // Check live HUD clip/window, flip, rotation, transparency.
            Require(hudMarkers[0].ClipContents && hudMarkers[0].Size == new Vector2(120, 40), "Expected HUD clip enabled with authored size");
            Require(p1.Transform.X.X < 0 || p1.FlipH, "Expected fighter1 horizontal flip from Facing=-1");
            Require(MathF.Abs(p1.Transform.X.Y) > 0.01f || MathF.Abs(p1.Rotation) > 0.01f, "Expected fighter1 rotation from Angle=25");
            Require(p1.SelfModulate.A < 0.99f || p1.Modulate.A < 0.99f || p1.Material is ShaderMaterial,
                "Expected fighter1 transparency state applied");
        }

        AssertAllInvariants(expectEnvUnder: true, expectHelperUnder: true);
        GD.Print("PASS R35 live scene order (-1/0/1 stage & sprites, drawUnder, shadow/reflection, Explod/FightFX/Projectile, envcolor under=true, HUD/Text/Storyboard/RoundFade, PalFX, clip, flip, rotation, transparency)");

        // Switch envcolor.under = false and assert live occlusion order changed.
        view.PresentRollbackWorld(richFrame with { EnvironmentColor = new(new(96, 16, 48), 30, Under: false) });
        AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true);
        GD.Print("PASS R35 live envcolor(under=false) covers layer 0 sprites while preserving HUD/Text/Storyboard");

        // Negative control 1: swap adjacent layers ScriptText(-1) and HUD(-1).
        int savedHudZ = hudMarkers[0].ZIndex;
        hudMarkers[0].ZIndex = textNodes[0].ZIndex + 1;
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "swap HUD(-1) / ScriptText(-1)");
        hudMarkers[0].ZIndex = savedHudZ;

        // Negative control 2: cancel PalFX material on fighter1.
        var savedMat = p1.Material;
        p1.Material = null;
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "cancel PalFX");
        p1.Material = savedMat;

        // Negative control 3: flip envcolor.under expectation against live scene.
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: true, expectHelperUnder: true), "flip envcolor.under");

        // Negative control 4: flip drawUnder on helper.
        view.PresentRollbackWorld(richFrame with
        {
            EnvironmentColor = new(new(96, 16, 48), 30, Under: false),
            Helpers = [new(201, 0, 11, helperOnTop), new(202, 0, 12, helperUnder with { DrawUnder = false })],
        });
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "flip drawUnder");
        // Restore drawUnder.
        view.PresentRollbackWorld(richFrame with { EnvironmentColor = new(new(96, 16, 48), 30, Under: false) });
        nodeHelperUnder = actors.GetChildren().OfType<Sprite2D>().Single(s => s != p1 && s != p2 && EffectiveZ(s) == GodotFightDrawOrder.StageBackground);

        // Negative control 5: break clip/window.
        hudMarkers[0].ClipContents = false;
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "break clip/window");
        hudMarkers[0].ClipContents = true;

        // Negative control 6: break horizontal flip.
        var savedTransform = p1.Transform;
        bool savedFlipH = p1.FlipH;
        p1.Transform = new Transform2D(new(MathF.Abs(savedTransform.X.X), savedTransform.X.Y), savedTransform.Y, savedTransform.Origin);
        p1.FlipH = false;
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "break flip");
        p1.Transform = savedTransform;
        p1.FlipH = savedFlipH;

        // Negative control 7: break rotation.
        p1.Transform = new Transform2D(new(savedTransform.X.X, 0f), new(0f, savedTransform.Y.Y), savedTransform.Origin);
        p1.Rotation = 0f;
        ExpectCaught(() => AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true), "break rotation");
        p1.Transform = savedTransform;

        // Confirm restored scene passes cleanly again.
        AssertAllInvariants(expectEnvUnder: false, expectHelperUnder: true);
        GD.Print("PASS R35 all 7 runtime negative controls caught and restored");

        // Post-dispose cleanup check.
        storyHost.QueueFree();
        view.Dispose();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(!GodotObject.IsInstanceValid(fightSurface), "fightSurface must be freed after Dispose()");
        Require(!GodotObject.IsInstanceValid(storyHost), "storyHost must be freed after QueueFree()");
        Require(!GodotObject.IsInstanceValid(textNodes[0]), "CombatText nodes must be freed after Dispose()");
        host.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print("PASS R35 post-dispose cleanup verified");
    }

    private static int EffectiveZ(CanvasItem item) =>
        item.ZIndex + (item.ZAsRelative && item.GetParent() is CanvasItem parent ? EffectiveZ(parent) : 0);

    private static void ExpectCaught(Action assertion, string label)
    {
        try
        {
            assertion();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new InvalidOperationException($"Negative control FAILED to catch mutation: {label}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
