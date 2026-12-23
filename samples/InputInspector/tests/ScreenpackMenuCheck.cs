using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;

/// <summary>Operates a custom menu through the regular game scene and checks the selected INI.</summary>
public partial class ScreenpackMenuCheck : Node
{
    private sealed record Walk(string? Focus, Key Key, int? SavedTime = null, bool Fighters = false,
        string? Status = null, int? SavedLife = null, float? MenuGain = null, float? FightGain = null,
        (int Master, int Sfx)? SavedGain = null, (bool Active, bool Saved)? Fullscreen = null,
        (bool Active, bool Saved)? VSync = null, (bool Active, bool Saved)? KeepAspect = null,
        (int Credits, int QuickContinue)? SavedContinuation = null, bool? SavedDebugMode = null,
        bool KeyboardVisible = false, bool? SavedKeys = null, bool? SavedSurvivalPalette = null,
        bool ReplayDialog = false, string? NestedReplay = null, int? SavedSingleVsTeamLife = null,
        bool? SavedTeamDuplicates = null, (bool Life, bool Power)? SavedTeamSharing = null, bool RankingVisible = false,
        bool? SavedModel = null, bool RestartWarning = false, int? SavedPlayers = null, bool? SavedDebugKeys = null,
        (bool Stereo, string Range)? SavedPanning = null, string? SavedShaders = null, bool? SavedDucking = null);

    private static readonly Walk[] CustomMoves =
    [
        new("Local Duel", Key.Enter),
        new("Local Duel", Key.Up),
        new("Exit Test", Key.Down),
        new("Local Duel", Key.Down),
        new("Rulebook", Key.Down),
        new("Extras Test", Key.F),
        new("Records Test", Key.F),
        new("Records Test", Key.Escape, Status: "Unavailable action: Records Test"),
        new("Extras Test", Key.Up),
        new("Rulebook", Key.F),
        new("Match Rules", Key.Enter),
        new("Clock    99", Key.D),
        new("Clock    100", Key.Escape),
        new("Match Rules", Key.Down),
        new("Keep for This Session", Key.Enter),
        new("Rulebook", Key.F, SavedTime: 99),
        new("Match Rules", Key.Enter),
        new("Clock    100", Key.Right),
        new("Clock    101", Key.Escape),
        new("Match Rules", Key.Down),
        new("Keep for This Session", Key.Down),
        new("Write Settings", Key.Enter),
        new("Rulebook", Key.Up, SavedTime: 101),
        new("Local Duel", Key.F),
        new("Fight", Key.Enter),
        new(null, Key.Escape, Fighters: true),
        new("Local Duel", Key.None),
    ];

    private static readonly Walk[] DefaultOptionMoves =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Enter),
        new("Language    English", Key.Down),
        new("Difficulty Level    4", Key.Down),
        new("Time Limit    99", Key.Right),
        new("Time Limit    100", Key.Down),
        new("Life    100%", Key.Right),
        new("Life    110%", Key.Left),
        new("Life    100%", Key.Escape),
        new("Game Settings", Key.Escape),
        new("Rulebook", Key.None, SavedTime: 99),
    ];

    private static readonly Walk[] ShaderOptionsEntry =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Enter),
        new("Renderer    OpenGL 3.3", Key.Down),
        new("Resolution    320x240", Key.Down),
        new("Fullscreen    No", Key.Down),
        new("VSync    Disabled", Key.Down),
        new("Aspect Ratio    Stage", Key.Down),
        new("Keep Aspect Ratio    Enabled", Key.Down),
        new("Window Scale Mode    Bilinear", Key.Down),
        new("MSAA    Disabled", Key.Down),
    ];

    private static readonly Walk[] ShaderOptionsMoves =
    [
        ..ShaderOptionsEntry,
        new("Shaders    Disabled", Key.Right, SavedShaders: ""),
        new("HQ2x", Key.Down),
        new("HQ4x", Key.Down),
        new("Scanline", Key.Enter),
        new("Scanline    1", Key.Down),
        new("Disable", Key.Down),
        new("Back", Key.Down),
        new("HQ2x", Key.Enter),
        new("HQ2x    2", Key.Down),
        new("HQ4x", Key.Enter),
        new("HQ4x    3", Key.Down),
        new("Scanline    1", Key.Enter),
        new("Scanline", Key.Up),
        new("HQ4x    2", Key.Escape),
        new("Shaders    Enabled", Key.Left, SavedShaders: ""),
        new("HQ2x    1", Key.Up),
        new("Back", Key.Enter),
        new("Shaders    Enabled", Key.Escape),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Enter),
        new(null, Key.Enter, RestartWarning: true, SavedShaders: ""),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter, SavedShaders: ""),
        new(null, Key.Enter, RestartWarning: true, SavedShaders: "external/shaders/HQ2x, external/shaders/HQ4x"),
        new(null, Key.None, Status: "The restart warning should have exited the desktop process."),
    ];

    private static readonly Walk[] ShaderOptionsRestart =
    [
        ..ShaderOptionsEntry,
        new("Shaders    Enabled", Key.Enter),
        new("HQ2x    1", Key.Down),
        new("HQ4x    2", Key.Down),
        new("Scanline", Key.Down),
        new("Disable", Key.Enter),
        new("Shaders    Disabled", Key.Enter, SavedShaders: "external/shaders/HQ2x, external/shaders/HQ4x"),
        new("HQ2x    1", Key.Escape), // The original keeps the current session's cached row labels after Disable.
        new("Shaders    Disabled", Key.Escape),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter),
        new(null, Key.Enter, RestartWarning: true, SavedShaders: ""),
        new(null, Key.None, Status: "The restart warning should have exited the desktop process."),
    ];

    private static readonly Walk[] ShaderOptionsMissing =
    [
        ..ShaderOptionsEntry,
        new("Shaders    Disabled", Key.Enter, SavedShaders: ""),
        new(null, Key.Enter, RestartWarning: true, SavedShaders: ""),
        new("Shaders    Disabled", Key.Escape),
        new("Video Settings", Key.Escape),
        new("Rulebook", Key.None, SavedShaders: ""),
    ];

    private static readonly Walk[] DebugModeMoves =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Down),
        new("Input Settings", Key.Down),
        new("Engine Settings", Key.Enter),
        new("Players    4", Key.Down),
        new("Debug Keys    Disabled", Key.Right),
        new("Debug Keys    Enabled", Key.Left, SavedDebugKeys: false),
        new("Debug Keys    Disabled", Key.Enter),
        new("Debug Keys    Enabled", Key.Down, SavedDebugKeys: false),
        new("Debug Mode    Enabled", Key.Right),
        new("Debug Mode    Disabled", Key.Left, SavedDebugMode: true),
        new("Debug Mode    Enabled", Key.Enter),
        new("Debug Mode    Disabled", Key.Escape, SavedDebugMode: true),
        new("Engine Settings", Key.Escape),
        new("Rulebook", Key.F, SavedDebugMode: true),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Down),
        new("Input Settings", Key.Down),
        new("Engine Settings", Key.Enter),
        new("Players    4", Key.Down),
        new("Debug Keys    Enabled", Key.Down, SavedDebugKeys: false),
        new("Debug Mode    Disabled", Key.Escape),
        new("Engine Settings", Key.Up),
        new("Input Settings", Key.Up),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter),
        new("Rulebook", Key.None, SavedDebugMode: false, SavedDebugKeys: true),
    ];

    private static readonly Walk[] PlayerCountMoves =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Down),
        new("Input Settings", Key.Down),
        new("Engine Settings", Key.Enter),
        new("Players    4", Key.Left),
        new("Players    2", Key.Left, SavedPlayers: 4),
        new("Players    2", Key.Right),
        new("Players    4", Key.Right),
        new("Players    6", Key.Right),
        new("Players    8", Key.Right),
        new("Players    8", Key.Left),
        new("Players    6", Key.Enter),
        new("Players    6", Key.Escape, SavedPlayers: 4),
        new("Engine Settings", Key.Up),
        new("Input Settings", Key.Up),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter),
        new("Rulebook", Key.None, SavedPlayers: 6),
    ];

    private static readonly Walk[] KeyboardMoves =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Down),
        new("Input Settings", Key.Enter),
        new("Key Config", Key.Enter),
        new(null, Key.Down, KeyboardVisible: true),
        new(null, Key.Enter),
        new(null, Key.Insert),
        new(null, Key.F1),
        new(null, Key.Semicolon),
        new(null, Key.Escape, SavedKeys: false),
        new(null, Key.Escape),
        new("Key Config", Key.Escape),
        new("Input Settings", Key.W),
        new("Audio Settings", Key.Down),
        new("Input Settings", Key.Enter),
        new("Key Config", Key.Enter),
        new(null, Key.Down, KeyboardVisible: true),
        new(null, Key.Enter),
        new(null, Key.Insert),
        new(null, Key.Right),
        new(null, Key.Enter),
        new(null, Key.Key1),
        new(null, Key.Down),
        new(null, Key.Enter),
        new(null, Key.Space),
        new(null, Key.Escape, SavedKeys: false),
        new("Key Config", Key.Escape),
        new("Input Settings", Key.W),
        new("Input Settings", Key.Insert),
        new("Audio Settings", Key.Insert),
        new("Video Settings", Key.Insert),
        new("Game Settings", Key.Insert),
        new("Return Without Saving", Key.Insert),
        new("Save and Return", Key.Enter),
        new("Rulebook", Key.None, SavedKeys: true),
    ];

    private static readonly Walk[] StockOptionsEntry =
    [
        new("ARCADE", Key.Down),
        new("VS MODE", Key.Down),
        new("NETWORK", Key.Down),
        new("PRACTICE", Key.Down),
        new("MISSION", Key.Down),
        new("WATCH MODE", Key.Down),
        new("OPTIONS", Key.Z),
    ];

    private static readonly Walk[] StockRestoreDefaults =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Up),
        new("Default Values", Key.Z, SavedTime: 42),
        new("Default Values", Key.Down, SavedTime: 42),
        new("Save and Return", Key.Down),
        new("Return Without Saving", Key.Z, SavedTime: 42),
        new(null, Key.Z, SavedTime: 42, RestartWarning: true),
        new("OPTIONS", Key.Z, SavedTime: 42),
        new("Game Settings", Key.Z),
        new("Language    English", Key.Down),
        new("Difficulty Level    5", Key.Down),
        new("Time Limit    99", Key.Escape, SavedTime: 42),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z, SavedTime: 42),
        new(null, Key.None, SavedTime: 99, SavedGain: (80, 80), RestartWarning: true),
    ];

    private static readonly Walk[] StockReplayEntry =
    [
        new("ARCADE", Key.Down),
        new("VS MODE", Key.Down),
        new("NETWORK", Key.Down),
        new("PRACTICE", Key.Down),
        new("MISSION", Key.Down),
        new("WATCH MODE", Key.Z),
        new("CPU MATCH", Key.Down),
        new("RANDOMTEST", Key.Down),
        new("REPLAY", Key.Z),
    ];

    private static readonly Walk[] StockReplayMoves =
    [
        ..StockReplayEntry,
        new("Back", Key.Z),
        new("REPLAY", Key.Z),
        new("Back", Key.Escape),
        new("REPLAY", Key.None),
    ];

    private static readonly Walk[] StockReplayFilesMoves =
    [
        ..StockReplayEntry,
        new("away", Key.Down),
        new("opening", Key.Down),
        new("Back", Key.Down),
        new("away", Key.Up),
        new("Back", Key.Z),
        new("REPLAY", Key.None),
    ];

    private static readonly Walk[] StockReplayEditMoves =
    [
        ..StockReplayEntry,
        new("away", Key.Space, NestedReplay: "away"),
        new(null, Key.Escape, ReplayDialog: true),
        new("away", Key.Space, NestedReplay: "away"),
        new(null, Key.Delete, ReplayDialog: true),
        new(null, Key.Enter, ReplayDialog: true),
        new("way", Key.Delete, NestedReplay: "way"),
        new("opening", Key.Escape, NestedReplay: ""),
        new("REPLAY", Key.Z),
        new("opening", Key.Down, NestedReplay: ""),
        new("Back", Key.Delete),
        new("Back", Key.Z),
        new("REPLAY", Key.None),
    ];

    private static readonly Walk[] StockLifeMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Z),
        new("Language    English", Key.Down),
        new("Difficulty Level    5", Key.Down),
        new("Time Limit    99", Key.Down),
        new("Life    100%", Key.Right),
        new("Life    110%", Key.Right, SavedLife: 100),
        new("Life    120%", Key.Left, SavedLife: 100),
        new("Life    110%", Key.Down),
        new("Single VS Team Life    100%", Key.Right),
        new("Single VS Team Life    110%", Key.Z),
        new("Single VS Team Life    110%", Key.Left),
        new("Single VS Team Life    100%", Key.Right),
        new("Single VS Team Life    110%", Key.Escape),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedLife: 110, SavedSingleVsTeamLife: 110),
    ];

    private static readonly Walk[] StockTeamDuplicatesEntry =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Z),
        new("Language    English", Key.Up),
        new("Back", Key.Up),
        new("Turns Settings", Key.Up),
        new("Simul Settings", Key.Up),
        new("Tag Settings", Key.Up),
        new(null, Key.Up),
        new(null, Key.Up),
    ];

    private static readonly Walk[] StockTeamDuplicatesMoves =
    [
        ..StockTeamDuplicatesEntry,
        new("Team Duplicates    Yes", Key.Right),
        new("Team Duplicates    No", Key.Left, SavedTeamDuplicates: true),
        new("Team Duplicates    Yes", Key.Z),
        new("Team Duplicates    No", Key.Escape, SavedTeamDuplicates: true),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedTeamDuplicates: false),
    ];

    private static readonly Walk[] StockTeamDuplicatesRestart =
    [
        ..StockTeamDuplicatesEntry,
        new("Team Duplicates    No", Key.None, SavedTeamDuplicates: false),
    ];

    private static readonly Walk[] StockTeamSharingEntry =
    [
        ..StockTeamDuplicatesEntry,
        new("Team Duplicates    Yes", Key.Down),
    ];

    private static readonly Walk[] StockTeamSharingMoves =
    [
        ..StockTeamSharingEntry,
        new("Team Life Share    No", Key.Right),
        new("Team Life Share    Yes", Key.Down, SavedTeamSharing: (false, true)),
        new("Team Power Share    Yes", Key.Z),
        new("Team Power Share    No", Key.Escape, SavedTeamSharing: (false, true)),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedTeamSharing: (true, false)),
    ];

    private static readonly Walk[] StockTeamSharingRestart =
    [
        ..StockTeamSharingEntry,
        new("Team Life Share    Yes", Key.Down, SavedTeamSharing: (true, false)),
        new("Team Power Share    No", Key.None, SavedTeamSharing: (true, false)),
    ];

    private static readonly Walk[] StockContinueMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Z),
        new("Language    English", Key.Down),
        new("Difficulty Level    5", Key.Down),
        new("Time Limit    99", Key.Down),
        new("Life    100%", Key.Down),
        new("Single VS Team Life    100%", Key.Down),
        new("Game Speed    Normal", Key.Down),
        new("Rounds to Win (Single)    2", Key.Down),
        new("Max Draw Games    1", Key.Down),
        new("Credits    1", Key.Z),
        new("Credits    1", Key.Left),
        new("Credits    Disabled", Key.Left),
        new("Credits    Disabled", Key.Right),
        new("Credits    1", Key.Right),
        new("Credits    2", Key.Down, SavedContinuation: (1, 0)),
        new("Arcade Palette    Default", Key.Down),
        new("Survival Palette    Random", Key.Right, SavedSurvivalPalette: true),
        new("Survival Palette    Default", Key.Z, SavedSurvivalPalette: true),
        new("Survival Palette    Random", Key.Left, SavedSurvivalPalette: true),
        new("Survival Palette    Default", Key.Down, SavedSurvivalPalette: true),
        new("AI Ramping    Yes", Key.Down),
        new("Quick Continue    No", Key.Z),
        new("Quick Continue    Yes", Key.Left),
        new("Quick Continue    No", Key.Right),
        new("Quick Continue    Yes", Key.Escape, SavedContinuation: (1, 0)),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedContinuation: (2, 1), SavedSurvivalPalette: false),
    ];

    private static readonly Walk[] StockAudioMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Z),
        new("Master Volume    100%", Key.Right),
        new("Master Volume    101%", Key.Down, SavedGain: (100, 80)),
        new("BGM Volume    75%", Key.Down),
        new("SFX Volume    80%", Key.Left),
        new("SFX Volume    79%", Key.Escape, SavedGain: (100, 80)),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedGain: (101, 79)),
    ];

    private static readonly Walk[] StockStereoEntry =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Z),
        new("Master Volume    100%", Key.Down),
        new("BGM Volume    75%", Key.Down),
        new("SFX Volume    80%", Key.Down),
        new("Audio Ducking    Disabled", Key.Down),
    ];

    private static readonly Walk[] StockStereoMoves =
    [
        ..StockStereoEntry,
        new("Stereo Effects    Enabled", Key.Right),
        new("Stereo Effects    Disabled", Key.Left, SavedPanning: (true, "30.25")),
        new("Stereo Effects    Enabled", Key.Z),
        new("Stereo Effects    Disabled", Key.Down, SavedPanning: (true, "30.25")),
        new("Panning Range    30.25%", Key.Right),
        new("Panning Range    31.25%", Key.Z),
        new("Panning Range    31.25%", Key.Left),
        new("Panning Range    30.25%", Key.Left),
        new("Panning Range    29.25%", Key.Escape, SavedPanning: (true, "30.25")),
        new("Audio Settings", Key.Escape),
        new("OPTIONS", Key.Z, SavedPanning: (true, "30.25")),
        ..StockStereoEntry[StockOptionsEntry.Length..],
        new("Stereo Effects    Disabled", Key.Down, SavedPanning: (true, "30.25")),
        new("Panning Range    29.25%", Key.Escape),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, SavedPanning: (false, "29.25")),
    ];

    private static readonly Walk[] StockStereoRestart =
    [
        ..StockStereoEntry,
        new("Stereo Effects    Disabled", Key.Down, SavedPanning: (false, "29.25")),
        new("Panning Range    29.25%", Key.None, SavedPanning: (false, "29.25")),
    ];

    private static Walk[] StockPanningBoundary(bool upper, bool restart)
    {
        string initial = upper ? "99.25" : "0.25";
        string saved = upper ? "100.25" : "-0.75";
        string clamped = upper ? "100" : "0";
        var direction = upper ? Key.Right : Key.Left;
        return restart
            ? [..StockStereoEntry,
                new("Stereo Effects    Disabled", Key.Down, SavedPanning: (false, clamped)),
                new($"Panning Range    {clamped}%", Key.None, SavedPanning: (false, clamped))]
            : [..StockStereoEntry,
                new("Stereo Effects    Enabled", Key.Z, SavedPanning: (true, initial)),
                new("Stereo Effects    Disabled", Key.Down, SavedPanning: (true, initial)),
                new($"Panning Range    {initial}%", direction),
                new($"Panning Range    {saved}%", direction, SavedPanning: (true, initial)),
                new($"Panning Range    {saved}%", Key.Z),
                new($"Panning Range    {saved}%", Key.Escape),
                new("Audio Settings", Key.Up),
                new("Video Settings", Key.Up),
                new("Game Settings", Key.Up),
                new("Return Without Saving", Key.Up),
                new("Save and Return", Key.Z),
                new("OPTIONS", Key.None, SavedPanning: (false, saved))];
    }

    private static readonly Walk[] StockFullscreenMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Z),
        new("Renderer    OpenGL 3.3", Key.Down),
        new("Resolution", Key.Down),
        new("Fullscreen    No", Key.Right, Fullscreen: (false, false)),
        new("Fullscreen    Yes", Key.Left, Fullscreen: (true, false)),
        new("Fullscreen    No", Key.Z, Fullscreen: (false, false)),
        new("Fullscreen    Yes", Key.Escape, Fullscreen: (true, false)),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, Fullscreen: (true, true)),
    ];

    private static readonly Walk[] StockFullscreenRestart =
        [new("ARCADE", Key.None, Fullscreen: (true, true))];

    private static readonly Walk[] StockWindowedRestart =
        [new("ARCADE", Key.None, Fullscreen: (false, true))];

    private static readonly Walk[] StockVSyncMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Z),
        new("Renderer    OpenGL 3.3", Key.Down),
        new("Resolution", Key.Down),
        new("Fullscreen    No", Key.Down),
        new("VSync    Enabled", Key.Right, VSync: (true, true)),
        new("VSync    Disabled", Key.Left, VSync: (false, true)),
        new("VSync    Enabled", Key.Z, VSync: (true, true)),
        new("VSync    Disabled", Key.Escape, VSync: (false, true)),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, VSync: (false, false)),
    ];

    private static readonly Walk[] StockVSyncRestart =
        [new("ARCADE", Key.None, VSync: (false, false))];

    private static readonly Walk[] StockKeepAspectMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Z),
        new("Renderer    OpenGL 3.3", Key.Down),
        new("Resolution", Key.Down),
        new("Fullscreen    No", Key.Down),
        new("VSync    Enabled", Key.Down),
        new("Aspect Ratio", Key.Down),
        new("Keep Aspect Ratio    Enabled", Key.Right, KeepAspect: (true, true)),
        new("Keep Aspect Ratio    Disabled", Key.Left, KeepAspect: (false, true)),
        new("Keep Aspect Ratio    Enabled", Key.Z, KeepAspect: (true, true)),
        new("Keep Aspect Ratio    Disabled", Key.Escape, KeepAspect: (false, true)),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z),
        new("OPTIONS", Key.None, KeepAspect: (false, false)),
    ];

    private static readonly Walk[] StockKeepAspectRestart =
        [new("ARCADE", Key.None, KeepAspect: (false, false))];

    private static readonly Walk[] StockModelMoves =
    [
        ..StockOptionsEntry,
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Z),
        new("Renderer    OpenGL 3.3", Key.Down),
        new("Resolution    1280x720", Key.Down),
        new("Fullscreen    No", Key.Down),
        new("VSync    Enabled", Key.Down),
        new("Aspect Ratio    Stage", Key.Down),
        new("Keep Aspect Ratio    Enabled", Key.Down),
        new("Window Scale Mode    Bilinear", Key.Down),
        new("MSAA    Disabled", Key.Down),
        new("Shaders    Disabled", Key.Down),
        new("3D Model Settings", Key.Z),
        new("3D Model    Enabled", Key.Right, SavedModel: true),
        new("3D Model    Disabled", Key.Left, SavedModel: true),
        new("3D Model    Enabled", Key.Z, SavedModel: true),
        new("3D Model    Disabled", Key.Escape, SavedModel: true),
        new("3D Model Settings", Key.Escape),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Z, SavedModel: true),
        new(null, Key.None, SavedModel: false, RestartWarning: true),
    ];

    private static readonly Walk[] AudioMoves =
    [
        new("Local Duel", Key.Down),
        new("Rulebook", Key.F),
        new("Game Settings", Key.Down),
        new("Video Settings", Key.Down),
        new("Audio Settings", Key.Enter),
        new("Master Volume    199%", Key.Right),
        new("Master Volume    200%", Key.Right, MenuGain: .99f, SavedGain: (199, 99)),
        new("Master Volume    200%", Key.Down),
        new("BGM Volume    75%", Key.Down),
        new("SFX Volume    99%", Key.Right),
        new("SFX Volume    100%", Key.Right, MenuGain: 1f),
        new("SFX Volume    100%", Key.Left),
        new("SFX Volume    99%", Key.Left),
        new("SFX Volume    98%", Key.Escape, MenuGain: .98f, SavedGain: (199, 99)),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter),
        new("Rulebook", Key.Up, SavedGain: (200, 98)),
        new("Local Duel", Key.F),
        new("Fight", Key.Enter),
        new(null, Key.Escape, FightGain: .49f),
        new("Local Duel", Key.None),
    ];

    private static Walk[] StartupAudioMoves(int volume) =>
    [
        ..AudioMoves[..5],
        new($"Master Volume    {volume}%", Key.None, MenuGain: .00495f * Math.Max(0, volume), SavedGain: (199, 99)),
    ];

    private static readonly Walk[] DuckingEntry =
    [
        ..AudioMoves[..5],
        new("Master Volume    199%", Key.Down),
        new("BGM Volume    75%", Key.Down),
        new("SFX Volume    99%", Key.Down),
    ];

    private static readonly Walk[] DuckingMoves =
    [
        ..DuckingEntry,
        new("Audio Ducking    Disabled", Key.Right, SavedDucking: false),
        new("Audio Ducking    Enabled", Key.Left, SavedDucking: false),
        new("Audio Ducking    Disabled", Key.Enter, SavedDucking: false),
        new("Audio Ducking    Enabled", Key.Escape, SavedDucking: false),
        new("Audio Settings", Key.Escape),
        new("Rulebook", Key.F, SavedDucking: false),
        ..DuckingEntry[2..],
        new("Audio Ducking    Enabled", Key.Escape),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Enter),
        new("Rulebook", Key.None, SavedDucking: true),
    ];

    private static readonly Walk[] DuckingRestart =
    [
        ..DuckingEntry,
        new("Audio Ducking    Enabled", Key.Escape, SavedDucking: true),
        new("Audio Settings", Key.Up),
        new("Video Settings", Key.Up),
        new("Game Settings", Key.Up),
        new("Return Without Saving", Key.Up),
        new("Save and Return", Key.Up),
        new("Default Values", Key.Enter),
        new("Default Values", Key.Down, SavedDucking: true),
        new("Save and Return", Key.Enter),
        new(null, Key.None, RestartWarning: true, SavedDucking: false),
    ];

    private static readonly Walk[] EmptyTitleMoves =
    [
        new("Arcade", Key.Down),
        new("VS Mode", Key.F),
        new("Duel", Key.Down),
        new("Quick", Key.Down),
        new("Back", Key.Escape),
        new("VS Mode", Key.Down),
        new("Mission", Key.F),
        new("Robot Duelist", Key.Escape),
        new("Mission", Key.Down),
        new("Exit", Key.Down),
        new("Arcade", Key.None),
    ];

    private static readonly Walk[] PopulatedTitleMoves =
    [
        new("Arcade", Key.Down),
        new("VS Mode", Key.F),
        new("Duel", Key.Down),
        new("Versus Co-Op", Key.Down),
        new("Quick", Key.Down),
        new("Back", Key.Escape),
        new("VS Mode", Key.Down),
        new("Story", Key.F),
        new("River Road", Key.Down),
        new("Mountain Road", Key.Down),
        new("Back", Key.Escape),
        new("Story", Key.Down),
        new("Mission", Key.F),
        new("Survival", Key.Down),
        new("BONUS GAMES", Key.F),
        new("BRASS TRIAL", Key.Down),
        new("SLATE TRIAL", Key.Down),
        new("Back", Key.Escape),
        new("BONUS GAMES", Key.Down),
        new("Back", Key.Escape),
        new("Mission", Key.Down),
        new("Exit", Key.Down),
        new("Arcade", Key.None),
    ];

    private static readonly Walk[] RankingMoves =
    [
        new("Arcade", Key.F),
        new("Solo", Key.Enter),
        new(null, Key.Escape, RankingVisible: true),
        new("Solo", Key.Down),
        new("Team", Key.Enter),
        new(null, Key.F, RankingVisible: true),
        new("Team", Key.Down),
        new("Back", Key.Enter),
        new("Arcade", Key.None),
    ];

    private Walk[] moves = CustomMoves;
    private int? startupVolume;
    private bool stockPanningBoundary, stockPanningRestart;
    private int tick, step;
    private int nextStockInputTick = 25;
    private Key held;
    private Vector2I? windowedSize;
    private bool UsingStockTheme => moves == StockRestoreDefaults || moves == StockLifeMoves || moves == StockContinueMoves || moves == StockAudioMoves ||
        moves == StockStereoMoves || moves == StockStereoRestart || stockPanningBoundary ||
        moves == StockFullscreenMoves || moves == StockFullscreenRestart || moves == StockWindowedRestart ||
        moves == StockVSyncMoves || moves == StockVSyncRestart ||
        moves == StockKeepAspectMoves || moves == StockKeepAspectRestart || moves == StockModelMoves ||
        moves == StockTeamDuplicatesMoves || moves == StockTeamDuplicatesRestart ||
        moves == StockTeamSharingMoves || moves == StockTeamSharingRestart ||
        moves == StockReplayMoves || moves == StockReplayFilesMoves || moves == StockReplayEditMoves;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--shaders-check")) moves = ShaderOptionsMoves;
        else if (args.Contains("--shaders-restart-check")) moves = ShaderOptionsRestart;
        else if (args.Contains("--shaders-missing-check")) moves = ShaderOptionsMissing;
        else if (args.Contains("--default-options-check")) moves = DefaultOptionMoves;
        else if (args.Contains("--stock-restore-defaults-check")) moves = StockRestoreDefaults;
        else if (args.Contains("--debug-mode-check")) moves = DebugModeMoves;
        else if (args.Contains("--players-check")) moves = PlayerCountMoves;
        else if (args.Contains("--keyboard-options-check")) moves = KeyboardMoves;
        else if (args.Contains("--stock-life-check")) moves = StockLifeMoves;
        else if (args.Contains("--stock-team-duplicates-check")) moves = StockTeamDuplicatesMoves;
        else if (args.Contains("--stock-team-duplicates-restart-check")) moves = StockTeamDuplicatesRestart;
        else if (args.Contains("--stock-team-sharing-check")) moves = StockTeamSharingMoves;
        else if (args.Contains("--stock-team-sharing-restart-check")) moves = StockTeamSharingRestart;
        else if (args.Contains("--stock-replay-menu-check")) moves = StockReplayMoves;
        else if (args.Contains("--stock-replay-files-check")) moves = StockReplayFilesMoves;
        else if (args.Contains("--stock-replay-edit-check")) moves = StockReplayEditMoves;
        else if (args.Contains("--stock-continuation-options-check")) moves = StockContinueMoves;
        else if (args.Contains("--stock-audio-check")) moves = StockAudioMoves;
        else if (args.Contains("--stock-stereo-check")) moves = StockStereoMoves;
        else if (args.Contains("--stock-stereo-restart-check")) moves = StockStereoRestart;
        else if (args.Contains("--stock-panning-upper") || args.Contains("--stock-panning-lower"))
        {
            stockPanningBoundary = true;
            stockPanningRestart = args.Contains("--stock-panning-restart");
            moves = StockPanningBoundary(args.Contains("--stock-panning-upper"), stockPanningRestart);
        }
        else if (args.Contains("--stock-fullscreen-check")) moves = StockFullscreenMoves;
        else if (args.Contains("--stock-fullscreen-restart-check"))
            moves = args.Contains("-windowed") ? StockWindowedRestart : StockFullscreenRestart;
        else if (args.Contains("--stock-vsync-check")) moves = StockVSyncMoves;
        else if (args.Contains("--stock-vsync-restart-check")) moves = StockVSyncRestart;
        else if (args.Contains("--stock-keep-aspect-check")) moves = StockKeepAspectMoves;
        else if (args.Contains("--stock-keep-aspect-restart-check")) moves = StockKeepAspectRestart;
        else if (args.Contains("--stock-model-check")) moves = StockModelMoves;
        else if (args.Contains("--audio-options-check")) moves = AudioMoves;
        else if (args.Contains("--audio-ducking-check")) moves = DuckingMoves;
        else if (args.Contains("--audio-ducking-restart-check")) moves = DuckingRestart;
        else if (args.Contains("--startup-audio-check"))
        {
            int index = Array.IndexOf(args, "--startup-audio-check");
            startupVolume = int.Parse(args[index + 1], CultureInfo.InvariantCulture);
            moves = StartupAudioMoves(startupVolume.Value);
        }
        else if (args.Contains("--title-empty-check")) moves = EmptyTitleMoves;
        else if (args.Contains("--title-populated-check")) moves = PopulatedTitleMoves;
        else if (args.Contains("--menu-ranking-check")) moves = RankingMoves;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (held != Key.None)
        {
            KeyEvent(held, false);
            held = Key.None;
            return;
        }
        var move = moves[step];
        var focused = GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button;
        int limit = moves == StockModelMoves || moves == StockRestoreDefaults || moves == StockStereoMoves || stockPanningBoundary ? 1200 : 600;
        if (++tick > limit && !(move.Status is not null && GetTree().HasMeta("_ikemen_desktop_quitting") && tick <= limit + 60))
        {
            string liveAudio = string.Join(", ", FindChildren("*", "AudioStreamPlayer", true, false)
                .OfType<AudioStreamPlayer>().Where(player => player.Playing)
                .Select(player => $"{player.Name} at {player.VolumeLinear}"));
            Finish(1, $"Menu step {step} expected '{move.Focus}', got '{focused?.Text}'. Active audio: {liveAudio}. Quitting: {GetTree().HasMeta("_ikemen_desktop_quitting")}.");
            return;
        }
        if (UsingStockTheme && tick < nextStockInputTick) return;
        if (FindChildren("TitleFade", "ColorRect", true, false).OfType<ColorRect>()
                .Any(fade => fade.IsVisibleInTree() && fade.MouseFilter == Control.MouseFilterEnum.Stop)) return;
        if (move.Focus is not null && focused?.Text != move.Focus) return;
        if (move.KeyboardVisible && !FindChildren("ScreenpackKeyboardMenu", "Control", true, false)
                .OfType<Control>().Any(control => control.IsVisibleInTree())) return;
        if ((move.ReplayDialog || move.RestartWarning) && !FindChildren("ScreenpackInfoBox", "Control", true, false)
                .OfType<Control>().Any(control => control.IsVisibleInTree())) return;
        if (move.RankingVisible && !FindChildren("HiscoreHeading*", "Control", true, false)
                .OfType<Control>().Any(control => control.IsVisibleInTree())) return;
        if (move.NestedReplay is { } filename)
        {
            string folder = Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "replays", "cabinet");
            var names = Directory.GetFiles(folder).Select(Path.GetFileNameWithoutExtension).ToArray();
            if (!names.SequenceEqual(filename.Length == 0 ? [] : new[] { filename }))
            {
                Finish(1, $"Unexpected nested replay files at step {step}: {string.Join(", ", names)}.");
                return;
            }
        }
        if (move.SavedKeys is { } savedKeys && !CheckSavedKeys(savedKeys))
        {
            Finish(1, $"Key Config file has an unexpected map at menu step {step}.");
            return;
        }
        if (move.Fighters && FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
                .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null) != 2) return;
        if (move.Status is not null && !FindChildren("*", "Label", true, false).OfType<Label>()
                .Any(label => label.IsVisibleInTree() && label.Text == move.Status)) return;
        if (move.SavedShaders is { } shaders && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")), "ExternalShaders", shaders))
        {
            Finish(1, $"Expected ExternalShaders = {shaders} in save/config.ini at menu step {step}.");
            return;
        }
        if (move.SavedTime is { } saved)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            if (!HasValue(config, "Time", saved.ToString()) || !HasValue(config, "TestCustomKey", "retained"))
            {
                Finish(1, $"Expected Time = {saved} and the retained custom fields in save/config.ini.");
                return;
            }
        }
        if (move.SavedLife is { } life && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")), "Life", life.ToString()))
        {
            Finish(1, $"Expected Life = {life} in save/config.ini.");
            return;
        }
        if (move.SavedSingleVsTeamLife is { } singleVsTeamLife && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "Team.SingleVsTeamLife", singleVsTeamLife.ToString()))
        {
            Finish(1, $"Expected Team.SingleVsTeamLife = {singleVsTeamLife} in save/config.ini.");
            return;
        }
        if (move.SavedTeamDuplicates is { } teamDuplicates && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "Team.Duplicates", teamDuplicates ? "1" : "0"))
        {
            Finish(1, $"Expected Team.Duplicates = {(teamDuplicates ? 1 : 0)} in save/config.ini.");
            return;
        }
        if (move.SavedTeamSharing is { } sharing)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            if (!HasValue(config, "Team.LifeShare", sharing.Life ? "1" : "0") ||
                !HasValue(config, "Team.PowerShare", sharing.Power ? "1" : "0"))
            {
                Finish(1, $"Expected Team.LifeShare = {(sharing.Life ? 1 : 0)} and Team.PowerShare = {(sharing.Power ? 1 : 0)}.");
                return;
            }
        }
        if (move.SavedGain is { } audio)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            if (!HasValue(config, "MasterVolume", audio.Master.ToString()) || !HasValue(config, "WavVolume", audio.Sfx.ToString()))
            {
                Finish(1, $"Expected MasterVolume = {audio.Master} and WavVolume = {audio.Sfx} in save/config.ini.");
                return;
            }
        }
        if (move.SavedDucking is { } ducking && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "AudioDucking", ducking ? "1" : "0"))
        {
            Finish(1, $"Expected AudioDucking = {(ducking ? 1 : 0)} in save/config.ini at menu step {step}.");
            return;
        }
        if (move.SavedPanning is { } spatial)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            if (!HasValue(config, "StereoEffects", spatial.Stereo ? "1" : "0") ||
                !HasValue(config, "PanningRange", spatial.Range))
            {
                Finish(1, $"Unexpected saved stereo settings at menu step {step}.");
                return;
            }
        }
        if (move.SavedContinuation is { } continuation)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            if (!HasValue(config, "Credits", continuation.Credits.ToString()) || !HasValue(config, "QuickContinue", continuation.QuickContinue.ToString()))
            {
                Finish(1, $"Expected Credits = {continuation.Credits} and QuickContinue = {continuation.QuickContinue} in save/config.ini.");
                return;
            }
        }
        if (move.SavedSurvivalPalette is { } randomPalette)
        {
            var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
            bool savedRandomPalette = !HasValue(config, "AI.SurvivalColor", "0") &&
                !HasValue(config, "AI.SurvivalColor", "false");
            if (savedRandomPalette != randomPalette)
            {
                Finish(1, $"Expected AI.SurvivalColor = {(randomPalette ? 1 : 0)} in save/config.ini.");
                return;
            }
        }
        if (move.SavedDebugMode is { } debugMode && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "AllowDebugMode", debugMode ? "1" : "0"))
        {
            Finish(1, $"Expected AllowDebugMode = {(debugMode ? 1 : 0)} in save/config.ini.");
            return;
        }
        if (move.SavedDebugKeys is { } debugKeys && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "AllowDebugKeys", debugKeys ? "1" : "0"))
        {
            Finish(1, $"Expected AllowDebugKeys = {(debugKeys ? 1 : 0)} in save/config.ini.");
            return;
        }
        if (move.SavedModel is { } models && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "EnableModel", models ? "1" : "0"))
        {
            Finish(1, $"Expected EnableModel = {(models ? 1 : 0)} in save/config.ini.");
            return;
        }
        if (move.SavedPlayers is { } players && !HasValue(
                File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini")),
                "Players", players.ToString()))
        {
            Finish(1, $"Expected Players = {players} in save/config.ini.");
            return;
        }
        if (move.MenuGain is { } menuGain && !PlaysAtGain("ScreenpackMenuSound", menuGain, 2)) return;
        if (move.FightGain is { } fightGain && !PlaysAtGain("P1_Voice", fightGain, 1, processedGain: .5f)) return;
        if (move.Fullscreen is { } fullscreen && !WindowMatches(fullscreen.Active, fullscreen.Saved)) return;
        if (move.VSync is { } vsync && !VSyncMatches(vsync.Active, vsync.Saved)) return;
        if (move.KeepAspect is { } aspect && !KeepAspectMatches(aspect.Active, aspect.Saved)) return;
        if (move.Key == Key.None)
        {
            Finish(0, moves switch
            {
                _ when startupVolume is { } volume =>
                    $"PASS startup master volume {volume}%, active menu cues and untouched saved volume",
                var sequence when sequence == DefaultOptionMoves =>
                    "PASS an authored Options layout inherits the Time Limit and Life actions, including the Life percentage",
                var sequence when sequence == ShaderOptionsMissing =>
                    "PASS missing shaders show a warning and leave the current option and INI unchanged",
                var sequence when sequence == StockRestoreDefaults =>
                    "PASS Default Values updates the current session, preserves the INI on unsaved return and saves with a restart warning",
                var sequence when sequence == DebugModeMoves =>
                    "PASS Debug Keys and Debug Mode toggle independently and save only on Save and Return",
                var sequence when sequence == PlayerCountMoves =>
                    "PASS Players adjusts the configured input slots in the desktop menu and saves explicitly",
                var sequence when sequence == KeyboardMoves =>
                    "PASS Key Config captures for both players, restores the entry snapshot, unbinds, applies live, and saves explicitly",
                var sequence when sequence == StockLifeMoves =>
                    "PASS stock Life and Single VS Team Life apply percentage steps and persist on Save and Return",
                var sequence when sequence == StockReplayMoves =>
                    "PASS the empty stock replay list returns to the selected Watch Mode row via Back or Escape",
                var sequence when sequence == StockReplayFilesMoves =>
                    "PASS stock replay selection lists nested recordings and wraps through Back",
                var sequence when sequence == StockReplayEditMoves =>
                    "PASS stock replay rename cancellation, persistence, deletion and return",
                var sequence when sequence == StockTeamDuplicatesMoves =>
                    "PASS stock Team Duplicates toggles by left, right and confirm and persists only on Save and Return",
                var sequence when sequence == StockTeamDuplicatesRestart =>
                    "PASS restart restores the saved Team Duplicates option",
                var sequence when sequence == StockTeamSharingMoves =>
                    "PASS stock Team Life Share and Team Power Share toggle and save explicitly",
                var sequence when sequence == StockTeamSharingRestart =>
                    "PASS restart restores the saved Team Life Share and Team Power Share options",
                var sequence when sequence == StockContinueMoves =>
                    "PASS stock Credits, Quick Continue and Survival Palette change by the original keys and save explicitly",
                var sequence when sequence == StockAudioMoves =>
                    "PASS stock Audio Settings adjust master and SFX volume and persist on Save and Return",
                _ when stockPanningBoundary => stockPanningRestart
                    ? "PASS stock panning startup clamps the previous saved overshoot and retains stereo toggle"
                    : "PASS stock panning boundary overshoots once, ignores repeated/confirm keys and persists only on Save",
                var sequence when sequence == StockStereoMoves =>
                    "PASS stock Stereo Effects and Panning Range update in session and save explicitly",
                var sequence when sequence == StockStereoRestart =>
                    "PASS restart restores the saved stereo setting and fractional panning range",
                var sequence when sequence == StockFullscreenMoves =>
                    "PASS stock Fullscreen changes the active window, restores size, and persists on Save and Return",
                var sequence when sequence == StockFullscreenRestart =>
                    "PASS restart restores the saved fullscreen mode",
                var sequence when sequence == StockWindowedRestart =>
                    "PASS -windowed keeps the restarted window windowed and preserves the saved fullscreen option",
                var sequence when sequence == StockVSyncMoves =>
                    "PASS stock VSync toggles the window presentation mode immediately and persists on Save and Return",
                var sequence when sequence == StockVSyncRestart =>
                    "PASS restart restores the saved VSync mode",
                var sequence when sequence == StockKeepAspectMoves =>
                    "PASS stock Keep Aspect Ratio changes the live viewport while keeping the client size and saves explicitly",
                var sequence when sequence == StockKeepAspectRestart =>
                    "PASS restart restores the saved aspect-ratio mode",
                var sequence when sequence == StockModelMoves =>
                    "PASS stage models toggle with left, right and confirm, save explicitly and request a restart",
                var sequence when sequence == AudioMoves =>
                    "PASS live master/SFX updates change active menu voices, persist explicitly, and reach the next fight",
                var sequence when sequence == DuckingMoves =>
                    "PASS Audio Ducking toggles by left, right and confirm, stays live after unsaved return, and saves explicitly",
                var sequence when sequence == DuckingRestart =>
                    "PASS desktop reloads the saved Audio Ducking value and Default Values clears it on save",
                var sequence when sequence == EmptyTitleMoves =>
                    "PASS title hides empty story and bonus branches and opens the sole Mission action directly",
                var sequence when sequence == PopulatedTitleMoves =>
                    "PASS title preserves selectable story, bonus and Versus Co-Op rows in roster and Screenpack order",
                var sequence when sequence == RankingMoves =>
                    "PASS Solo and Team browse saved Arcade ranks, resume their focus, and Start still confirms Back",
                _ => "PASS content menu order, spacer, submenu, unavailable route, in-session and persisted options, local duel and focus return"
            });
            return;
        }
        held = move.Key;
        KeyEvent(held, true);
        if (UsingStockTheme) nextStockInputTick = tick + 15;
        step++;
    }

    private static bool CheckSavedKeys(bool updated)
    {
        var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
        return Matches("Keys_P1", "up", updated ? "INSERT" : "w") &&
            Matches("Keys_P2", "up", updated ? "1" : "UP") &&
            Matches("Keys_P2", "down", updated ? "Not used" : "DOWN");

        bool Matches(string section, string field, string value) =>
            HasValue(config.SkipWhile(line => line.Trim() != $"[{section}]").Skip(1)
                .TakeWhile(line => !line.TrimStart().StartsWith('[')).ToArray(), field, value);
    }

    private bool PlaysAtGain(string prefix, float expected, int count, float processedGain = 1)
    {
        var voices = FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()
            .Where(player => player.Playing && player.Name.ToString().StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (voices.Length < count) return false;
        if (!ClassDB.ClassExists("IkemenSfxEffect"))
            return voices.All(player => player.Bus == "Master" && Math.Abs(player.VolumeLinear - expected) < .0001f);
        var pilot = GetNode<AudioStreamPlayer>("DesktopGame/SoundMixerClock");
        int bus = AudioServer.GetBusIndex(pilot.Bus);
        return bus > 0 && AudioServer.GetBusSend(bus) == "Master" && AudioServer.GetBusEffectCount(bus) == 1
            && AudioServer.GetBusEffect(bus, 0).GetClass() == "IkemenSfxEffect"
            && voices.All(player => player.Bus == pilot.Bus && Math.Abs(player.VolumeLinear - processedGain) < .0001f);
    }

    private bool WindowMatches(bool fullscreen, bool saved)
    {
        var window = GetWindow();
        int id = window.GetWindowId();
        var nativeMode = DisplayServer.WindowGetMode(id);
        var expected = fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
        if (nativeMode != expected || Input.MouseMode != (fullscreen ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible))
            return false;
        if (fullscreen && DisplayServer.WindowGetSize(id) != DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen(id)))
            return false;
        if (!fullscreen)
        {
            windowedSize ??= DisplayServer.WindowGetSize(id);
            if (DisplayServer.WindowGetSize(id) != windowedSize) return false;
        }
        var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
        if (!HasValue(config, "Fullscreen", saved ? "1" : "0"))
        {
            Finish(1, $"Expected Fullscreen = {(saved ? 1 : 0)} in save/config.ini.");
            return false;
        }
        GD.Print($"Window {nativeMode}, client {DisplayServer.WindowGetSize(id)}, cursor {Input.MouseMode}, saved fullscreen {saved}");
        return true;
    }

    private bool VSyncMatches(bool enabled, bool saved)
    {
        var actual = DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId());
        var expected = enabled ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
        if (actual != expected) return false;
        var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
        if (!HasValue(config, "VSync", saved ? "1" : "0"))
        {
            Finish(1, $"Expected VSync = {(saved ? 1 : 0)} in save/config.ini.");
            return false;
        }
        GD.Print($"Window VSync {actual}, saved VSync {saved}");
        return true;
    }

    private bool KeepAspectMatches(bool enabled, bool saved)
    {
        var window = GetWindow();
        var expected = enabled ? Window.ContentScaleAspectEnum.Keep : Window.ContentScaleAspectEnum.Ignore;
        if (window.ContentScaleAspect != expected || window.Size != new Vector2I(960, 720)
            || window.ContentScaleSize != new Vector2I(1280, 720)) return false;
        var config = File.ReadAllLines(Path.Combine(OS.GetCmdlineUserArgs()[1], "save", "config.ini"));
        if (!HasValue(config, "KeepAspect", saved ? "1" : "0"))
        {
            Finish(1, $"Expected KeepAspect = {(saved ? 1 : 0)} in save/config.ini.");
            return false;
        }
        GD.Print($"Window aspect {window.ContentScaleAspect}, client {window.Size}, saved KeepAspect {saved}");
        return true;
    }

    private static bool HasValue(string[] lines, string key, string value)
    {
        foreach (var line in lines)
        {
            var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && pair[0] == key && pair[1] == value) return true;
        }
        return false;
    }

    private void Finish(int status, string message)
    {
        SetPhysicsProcess(false);
        if (status == 0) GD.Print(message); else GD.PrintErr(message);
        GetTree().Quit(status);
    }

    private static void KeyEvent(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }
}
