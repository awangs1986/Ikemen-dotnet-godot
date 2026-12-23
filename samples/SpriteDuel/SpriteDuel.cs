using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;
using Ikemen.Samples;

public partial class SpriteDuel : Node2D
{
    private const string Fighter = "chars/hit-confirm/robot.def";
    private const string Stage = "stages/robot-duel.def", Fight = "reference/fight.def", Config = "reference/config.ini";
    private SpriteDuelPresentation? view;
    private readonly List<CombatFrame> frames = new();
    private FightingMatch match = null!;
    private MatchDefinition definition = null!;
    private GodotInputSource input = null!;
    private CombatInputTape? tape;
    private InputBits previous1, previous2;
    private string root = "", p1 = Fighter, p2 = Fighter, config = Config;
    private string? transient, trace, rounds, record, details;
    private bool saved;
    private int matchNumber;

    public override void _Ready()
    {
        try
        {
            var options = Options(OS.GetCmdlineUserArgs());
            root = options.GetValueOrDefault("--root") ?? ExtractGame();
            p1 = options.GetValueOrDefault("--p1", Fighter);
            p2 = options.GetValueOrDefault("--p2", Fighter);
            config = options.GetValueOrDefault("--config", Config);
            int? ticks = options.TryGetValue("--round-ticks", out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : null;
            int wins = int.Parse(options.GetValueOrDefault("--wins", "2"), CultureInfo.InvariantCulture);
            definition = MatchDefinition.Load(root, p1, p2, options.GetValueOrDefault("--stage", Stage),
                options.GetValueOrDefault("--fight", Fight), config, ticks, wins);
            if (options.TryGetValue("--input", out var path)) tape = CombatInputTape.Read(path);
            trace = options.GetValueOrDefault("--trace");
            rounds = options.GetValueOrDefault("--rounds");
            details = options.GetValueOrDefault("--details");
            record = options.GetValueOrDefault("--record");
            DefaultInputBindings.Register();
            input = new();
            Restart();
        }
        catch (Exception e) { Fail(e); }
    }

    private string ExtractGame()
    {
        transient = Directory.CreateTempSubdirectory("ikemen-sprite-duel-").FullName;
        using var source = typeof(SpriteDuel).Assembly.GetManifestResourceStream("duel.zip")!;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read);
        archive.ExtractToDirectory(transient);
        return transient;
    }

    private static Dictionary<string, string> Options(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i += 2)
            if (i + 1 == args.Length || args[i] is not ("--root" or "--p1" or "--p2" or "--config" or "--stage" or "--fight"
                or "--input" or "--trace" or "--rounds" or "--details" or "--record" or "--round-ticks" or "--wins")
                || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException($"Invalid sprite match option {args[i]}.");
        return options;
    }

    private void Restart()
    {
        view?.Dispose();
        match = definition.Start(tape?.Seed ?? 783, 0, 0, null, tape?.PreMatchTime ?? 0);
        view = new SpriteDuelPresentation(this, root, definition, match, controlsHint: "P1   A / D 移动   W 跳   F 拳   H 击倒           P2   ← / → 移动   ↑ 跳   J 拳   L 击倒",
            finishedHint: "比赛结束    空格 再战");
        matchNumber++;
        frames.Clear();
        saved = false;
        SetPhysicsProcess(true);
    }

    private static void ApplyInput(int slot, InputBits old, InputBits next)
    {
        foreach (InputBits bit in Enum.GetValues<InputBits>())
        {
            if (((old ^ next) & bit) == 0) continue;
            using var action = new StringName(GodotInputSource.ActionName(slot, bit));
            if ((next & bit) == 0) Input.ActionRelease(action); else Input.ActionPress(action);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        try
        {
            if (tape is not null)
            {
                var pair = tape.Frames[(int)match.NextFrame];
                ApplyInput(1, previous1, pair.Player1);
                ApplyInput(2, previous2, pair.Player2);
                (previous1, previous2) = (pair.Player1, pair.Player2);
            }
            var frame = view!.Step(input.Sample(match.NextFrame));
            if (tape is not null && match.Complete && match.NextFrame < tape.Frames.Count)
                throw new ArgumentException($"Input continues after the final battle frame {frame.Frame}.");
            if (trace is not null || rounds is not null || details is not null || record is not null) frames.Add(frame);
            if (tape is not null && match.NextFrame >= tape.Frames.Count)
            {
                Save();
                SetPhysicsProcess(false);
                GetTree().Quit();
            }
            else if (match.Complete)
            {
                Save();
                SetPhysicsProcess(false);
            }
        }
        catch (Exception e) { Fail(e); }
    }

    public override void _UnhandledKeyInput(InputEvent evt)
    {
        if (evt is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.Space && tape is null && match?.Complete == true) Restart();
        else if (key.Keycode == Key.Escape) { Save(); GetTree().Quit(); }
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void Save()
    {
        if (saved || frames.Count == 0) return;
        int seed = tape?.Seed ?? 783;
        string Output(string path) => matchNumber == 1 ? path : Path.Combine(Path.GetDirectoryName(path) ?? "",
            $"{Path.GetFileNameWithoutExtension(path)}.match-{matchNumber}{Path.GetExtension(path)}");
        if (trace is not null) CombatTrace.Write(Output(trace), seed, frames);
        if (rounds is not null) CombatTrace.WriteRounds(Output(rounds), frames);
        if (details is not null) CombatTrace.WriteDetails(Output(details), frames);
        if (record is not null) DiagnosticReplay.Write(Output(record), definition, seed, frames.ConvertAll(f => f.Input));
        saved = true;
    }

    private void Fail(Exception error)
    {
        saved = true;
        GD.PushError(error.ToString());
        SetPhysicsProcess(false);
        GetTree().Quit(1);
    }

    public override void _ExitTree()
    {
        try { Save(); } catch (Exception e) { GD.PushError(e.ToString()); }
        ApplyInput(1, previous1, InputBits.None);
        ApplyInput(2, previous2, InputBits.None);
        view?.Dispose();
        if (transient is not null && Directory.Exists(transient)) Directory.Delete(transient, true);
    }
}
