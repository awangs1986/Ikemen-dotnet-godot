using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Plays storyboards in order on the desktop game's menu clock.</summary>
internal sealed class DesktopStoryboardSequence(
    Node host, DesktopStartupPlan startup, GodotDesktopMusic music, GodotInputSource devices, IEnumerable<string> paths,
    Func<StoryboardScene, BackgroundMusicTrack?>? selectMusic = null, bool stepOnLoad = false,
    bool useAllControllers = false, bool stopOnCancel = false, bool? usePreviousRefreshInput = null,
    bool stepFollowingFilesOnEnd = false, TitleEvidence? evidence = null) : IDisposable
{
    private readonly Queue<string> remaining = new(paths);
    private GodotScreenpackStoryboard? playback;
    private Control? surface;
    private StoryboardCommand command, previousRefreshCommand;
    private static readonly InputBits[] ButtonBits = Enum.GetValues<InputBits>();
    private InputBits skip, cancel;
    private InputBits pendingFileButtons;
    private bool pendingFileEscape;
    private bool canCancel;
    private string? observedPath;
    private int? commandTick, previousCommandTick, pendingFileTick;
    private int fileOrdinal;

    private bool Step(StoryboardCommand applied, bool ready, int? sourceTick)
    {
        var active = playback!;
        if (evidence is null) return active.Advance(applied, ready);
        int scene = active.SceneIndex, time = active.SceneTime;
        bool running = active.Advance(applied, ready, out var decision);
        evidence.Record("story-step", new
        {
            path = observedPath, fileOrdinal, scene, time, sourceTick, command = applied.ToString(),
            decision.Cancel, decision.SkipScene, ready, running, nextScene = active.SceneIndex, nextTime = active.SceneTime
        });
        return running;
    }

    public bool WasCanceled { get; private set; }

    public bool Advance(bool loadingReady = true)
    {
        int? pendingTick = pendingFileTick, sourceTick = commandTick;
        pendingFileTick = commandTick = null;
        var pendingButtons = pendingFileButtons;
        bool pendingEscape = pendingFileEscape;
        pendingFileButtons = InputBits.None;
        pendingFileEscape = false;
        var current = command;
        command = StoryboardCommand.None;
        // main.f_storyboard calls runStoryboard() before refresh() polls the next input.
        // Loading the first scene and consuming the previous refresh are separate policies:
        // the title queues its first step, whereas campaign intros can step on load.
        if (usePreviousRefreshInput ?? stepOnLoad)
        {
            (current, previousRefreshCommand) = (previousRefreshCommand, current);
            (sourceTick, previousCommandTick) = (previousCommandTick, sourceTick);
        }
        // A title queues the first file, but main.f_storyboard returns without a
        // refresh on the last step. The next file runs before the next refresh.
        bool follow = stepFollowingFilesOnEnd && playback is not null;
        if (playback is not null)
        {
            WasCanceled |= canCancel && current == StoryboardCommand.Cancel;
            if (Step(current, loadingReady, sourceTick)) return true;
            if (WasCanceled && stopOnCancel)
            {
                Dispose();
                return false;
            }
        }

        CloseScene();
        previousRefreshCommand = StoryboardCommand.None;
        previousCommandTick = null;

        while (remaining.TryDequeue(out string? path))
        {
            if (path.Length == 0) continue;

            ScreenpackStoryboard? definition;
            try
            {
                definition = ScreenpackStoryboard.Load(startup, path, deferMusicSelection: selectMusic is not null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                GD.Print($"Warning: {error.Message}");
                continue;
            }
            if (definition is null) continue;

            skip = definition.CanSkip ? ScreenpackMenuKeys.ParseMask(definition.SkipKeys) : InputBits.None;
            cancel = ScreenpackMenuKeys.ParseMask(definition.CancelKeys);
            canCancel = definition.CanCancel;
            surface = new() { Name = "DesktopStoryboard", MouseFilter = Control.MouseFilterEnum.Ignore };
            host.AddChild(surface);
            surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            playback = new(surface, definition, music, startup, selectMusic: selectMusic);
            if (evidence is not null)
            {
                observedPath = path;
                fileOrdinal++;
                evidence.Record("story-load", new { path, fileOrdinal, follow, stepOnLoad, pendingButtons, pendingTick });
            }
            // The terminal command belongs to the old file. A new press polled on
            // that refresh belongs to the next step, using the NEW file's bindings.
            if (follow && (usePreviousRefreshInput ?? stepOnLoad))
            {
                previousRefreshCommand = Decode(pendingButtons, pendingEscape);
                if (previousRefreshCommand != StoryboardCommand.None) previousCommandTick = pendingTick;
                evidence?.Record("story-transfer", new { path, fileOrdinal, pendingButtons, pendingTick,
                    command = previousRefreshCommand.ToString() });
            }
            if (!(stepOnLoad || follow) || Step(StoryboardCommand.None, loadingReady, null)) return true;
            CloseScene();
        }
        return false;
    }

    public void Dispose()
    {
        remaining.Clear();
        CloseScene();
    }

    private void CloseScene()
    {
        if (surface is not null)
        {
            host.RemoveChild(surface);
            surface.QueueFree();
            surface = null;
        }
        if (playback is not null) evidence?.Record("story-close", new { path = observedPath, fileOrdinal });
        playback = null;
    }

    public void HandleInput(InputEvent input)
    {
        bool escape = input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false };
        if (stepFollowingFilesOnEnd && remaining.Count != 0)
        {
            pendingFileEscape |= escape;
            foreach (var bit in ButtonBits)
                if (bit != InputBits.None && MatchesPress(input, bit)) pendingFileButtons |= bit;
        }
        if (canCancel && (escape || MatchesPress(input, cancel)))
        {
            command = StoryboardCommand.Cancel;
            commandTick = evidence?.InputTick;
        }
        else if (command == StoryboardCommand.None && MatchesPress(input, skip))
        {
            command = StoryboardCommand.SkipScene;
            commandTick = evidence?.InputTick;
        }
        if (evidence is not null)
        {
            if (pendingFileButtons != InputBits.None || pendingFileEscape) pendingFileTick = evidence.InputTick;
            evidence.Record("story-input", new { path = observedPath, fileOrdinal, pendingFileButtons, pendingFileTick,
                command = command.ToString(), commandTick });
        }
    }

    private bool MatchesPress(InputEvent input, InputBits buttons) => useAllControllers
        ? devices.MatchesAnyPress(input, buttons) : devices.MatchesPress(input, buttons);

    private StoryboardCommand Decode(InputBits pressed, bool escape = false) =>
        canCancel && (escape || (pressed & cancel) != 0) ? StoryboardCommand.Cancel :
        (pressed & skip) != 0 ? StoryboardCommand.SkipScene : StoryboardCommand.None;

    public void HandlePress(InputBits pressed)
    {
        if (stepFollowingFilesOnEnd && remaining.Count != 0) pendingFileButtons |= pressed;
        var next = Decode(pressed);
        if (next == StoryboardCommand.Cancel || command == StoryboardCommand.None) command = next;
    }
}
