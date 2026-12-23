using System;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class FightStoryboardLayerCheck : Node
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public override void _Ready()
    {
        try
        {
            Check();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private void Check()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args.Length != 1) throw new ArgumentException("Pass one stock content root.");
        var startup = DesktopStartup.Load(args[0], Array.Empty<string>(), persist: false);
        string scratch = Directory.CreateTempSubdirectory("fight-story-z-").FullName;
        try
        {
            File.Copy(Path.Combine(args[0], "chars/kfm_zss/kfm.sff"), Path.Combine(scratch, "layers.sff"));
            File.WriteAllText(Path.Combine(scratch, "layers.def"), """
                [Info]
                localcoord = 320,240
                [SceneDef]
                spr = layers.sff
                [Scene 0]
                end.time = 2
                layer0.spr = 0,0
                layer0.offset = 160,120
                layer0.layerno = 0
                layer1.spr = 0,0
                layer1.offset = 160,120
                layer1.layerno = 1
                [Scene 1]
                clearcolor = 0,0,0
                clearlayerno = 3
                end.time = 20
                layer0.spr = 0,0
                layer0.offset = 160,120
                layer0.layerno = -1
                layer1.spr = 0,0
                layer1.offset = 160,120
                layer1.layerno = 2
                layer2.spr = 0,0
                layer2.offset = 160,120
                layer2.layerno = 3
                """);
            startup = startup with { ContentRoot = scratch };
            var definition = ScreenpackStoryboard.Load(startup, "layers.def") ??
                throw new InvalidOperationException("Could not load authored storyboard.");
            Require(definition.Sprites?.Find(0, 0) is not null, "Missing authored storyboard SFF marker.");
            var canvas = new Control { Size = new(320, 240) };
            AddChild(canvas);
            // Explicitly overlap the authored storyboard marker and a representative fighter draw item.
            var rearFighter = new ColorRect { Position = new(150, 110), Size = new(20, 20), ZIndex = GodotFightDrawOrder.Sprite(0, -255) };
            var frontFighter = new ColorRect { Position = rearFighter.Position, Size = rearFighter.Size, ZIndex = GodotFightDrawOrder.Sprite(0, 255) };
            var onTop = new ColorRect { Position = rearFighter.Position, Size = rearFighter.Size, ZIndex = GodotFightDrawOrder.Sprite(1, -255) };
            canvas.AddChild(rearFighter);
            canvas.AddChild(frontFighter);
            canvas.AddChild(onTop);
            var surface = new Control { Size = canvas.Size };
            canvas.AddChild(surface);
            var initial = new StoryboardPlayback(definition);
            var view = new GodotScreenpackStoryboard(surface, definition, startup, initial);
            int[] Z() => surface.GetNode<Control>("StoryboardScene").GetChildren().OfType<Control>()
                .Select(child => child.ZIndex).Order().ToArray();
            void FirstScene()
            {
                int[] planes = Z();
                Require(planes.Length == 2 && planes[0] < rearFighter.ZIndex &&
                    planes[1] > frontFighter.ZIndex && planes[1] < onTop.ZIndex,
                    $"Native layer 0 must precede fighters; layer 1 must follow them but precede ontop ({string.Join(",", planes)}).");
            }
            FirstScene();
            var next = new StoryboardPlayback(definition);
            next.Advance(StoryboardCommand.None);
            next.Advance(StoryboardCommand.None);
            next.Advance(StoryboardCommand.None);
            Require(next.SceneIndex == 1, "Fixture did not advance to scene 1.");
            view.PresentBattleSample(next);
            int[] later = Z();
            Require(later.Length == 4 && later[0] < rearFighter.ZIndex &&
                later[1] > GodotFightDrawOrder.Sprite(1, 255) &&
                later[2] == later[3] && later[2] > later[1] && later[3] < GodotFightDrawOrder.RoundFade,
                "Scene change dropped -1, 2, or 3, or failed to order clear and art on the same plane.");
            view.PresentBattleSample(new StoryboardPlayback(definition));
            FirstScene();
            GD.Print("PASS battle Storyboard real canvas nodes interleave normal/ontop fighters, preserve scene planes and rewind");
        }
        finally { Directory.Delete(scratch, recursive: true); }
    }
}
