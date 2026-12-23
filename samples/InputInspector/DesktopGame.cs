using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>The game's composition root. The executable passes the caller's content directory here.</summary>
public partial class DesktopGame : Node
{
    internal Viewport? GameViewport { get; private set; }

    // Linked game sources can implement this partial method; content never supplies executable code.
    static partial void RegisterNativeModules(DesktopNativeModules modules);

    // A linked consumer can select its own [Config] System and then enter the stock frontend.
    // The registry is local to this startup; neither configuration nor content provides code.
    static partial void RegisterNativeSystems(DesktopGameModes<Node> modes, Func<DesktopStartupPlan, Node> openMain);

    public override void _Ready()
    {
        try
        {
            var systemLocale = GodotDesktopBootstrap.ReadStartupLocale();
            var args = OS.GetCmdlineUserArgs();
            bool launcher = args.FirstOrDefault() == "--ikemen-launch-root";
            if (!launcher) DesktopStartup.WritePlatformBanner(Console.Error);
            string? content = null;
            if (launcher || args.FirstOrDefault() == "--ikemen-root")
            {
                if (args.Length < 2) throw new ArgumentException("Expected a content directory after " + args[0]);
                content = Path.GetFullPath(args[1]);
                args = args[2..];
            }
            var clock = GodotStartupLoading.RequestedClock(args);
            // In diagnostic runs ReadPlan rejects help, and only the stock menu factory is available.
            if (clock is null && DesktopStartup.TryShowHelp(args, Console.In, Console.Out, content ?? Directory.GetCurrentDirectory()))
            {
                GetTree().Quit();
                return;
            }
            if (args.Contains("-ikemen-inspector"))
            {
                AddChild(GD.Load<PackedScene>("res://InputInspector.tscn").Instantiate());
                return;
            }

            var modes = new DesktopGameModes<Node>();
            Node OpenMain(DesktopStartupPlan plan)
            {
                if (clock is not null && plan.LaunchMode != DesktopLaunchMode.Menu)
                    throw new InvalidOperationException("A startup clock cannot drive Quick Versus or storyboard mode.");
                DesktopInputDefaults.Initialize(plan);
                var options = new DesktopGameplayOptions(plan);
                options.ApplyStartupDifficulty();
                options.ApplyStartupSpeed();
                options.ApplyStartupFramerate();
                options.ApplyStartupAudioOptions();
                options.ApplyStartupVideoOptions();
                var modules = new DesktopNativeModules();
                RegisterNativeModules(modules);
                return CreateMode(modules.Bind(plan), clock: clock);
            }
            modes.Register("external/script/main.lua", OpenMain);
            if (clock is null)
            {
                // The controlled game's system starts its two-round duel immediately.
                modes.Register("reference/match.lua", plan => CreateMode(plan, new Dictionary<string, string>
                {
                    ["-p1"] = "hit-confirm/robot.def", ["-p2"] = "hit-confirm/robot.def",
                    ["-s"] = "stages/robot-duel.def", ["-time"] = "99", ["-rounds"] = "2"
                }));
                RegisterNativeSystems(modes, OpenMain);
            }
            AddChild(modes.Open(content ?? DesktopStartup.DefaultContentRoot(OS.GetExecutablePath()), args, launcher, systemLocale));
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            DesktopExit.Quit(this, error switch
            {
                UnknownGameModeException => UnknownGameModeException.ExitStatus,
                InvalidDesktopLaunchOptionException => InvalidDesktopLaunchOptionException.ExitStatus,
                StartupStatsFileException => StartupStatsFileException.ExitStatus,
                StartupConfigurationParseException => StartupConfigurationParseException.ExitStatus,
                _ => 1
            });
        }
    }

    private Node CreateMode(DesktopStartupPlan plan, IReadOnlyDictionary<string, string>? defaultMatch = null,
        StartupClockTape? clock = null)
    {
        GodotDesktopBootstrap.ApplyWindow(GetWindow(), plan);
        GodotDesktopSfx.Attach(this, plan.Configuration);
        var tree = GetTree();
        if (GodotDesktopSfx.HasMixer(this) && tree.AutoAcceptQuit)
        {
            var window = GetWindow();
            tree.AutoAcceptQuit = false;
            window.CloseRequested += CloseDesktop;
            TreeExiting += () =>
            {
                window.CloseRequested -= CloseDesktop;
                tree.AutoAcceptQuit = true;
            };
        }
        var shaders = new DesktopGameplayOptions(plan).ExternalShaders;
        var frame = new GodotDesktopFrame(plan, shaders);
        GameViewport = frame.GameViewport;
        Node mode = plan.LaunchMode switch
        {
            DesktopLaunchMode.Storyboard => new DesktopStoryboardMode { Startup = plan },
            _ => new VersusMode
            {
                Startup = plan, DefaultMatch = defaultMatch, SetWindowScaleFilter = frame.SetFilter, StartupClock = clock,
                LocalCombatParameters = ReadCombatParameters(plan.ContentRoot),
            }
        };
        frame.GameViewport.AddChild(mode);
        return frame.Output;
    }

    private void CloseDesktop() => DesktopExit.Quit(this);

    private static CombatParameters? ReadCombatParameters(string contentRoot)
    {
        const string name = "combat-parameters.json";
        try
        {
            return CombatParameters.Read(Path.Combine(contentRoot, name));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
